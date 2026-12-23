using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Maus.App.Appearance;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Engine;
using Maus.Core.Localization;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Workshop;

namespace Maus.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        // Processus élevé (moteur, fenêtre, benchmark) : rien de ce qu'il lit ou lance ne dépend de l'environnement du compte.
        if (Environment.IsPrivilegedProcess)
        {
            SystemPaths.ResetEnvironment();
        }

        // Filet de sécurité : fil de l'interface, autres fils (l'erreur ferme MAUS, la trace reste) et tâches jamais attendues.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // Réglages régionaux de Windows (séparateur de liste, virgule décimale), gardés pour les exports CSV avant que
        // UseLanguage ne remplace la culture du fil par celle de la langue de MAUS.
        Texts.UseRegionalCulture(CultureInfo.CurrentCulture);

        base.OnStartup(e);

        if (e.Args.Length > 0 && e.Args[0].Equals(EngineArgument, StringComparison.OrdinalIgnoreCase))
        {
            // Moteur administrateur (0.8.0) : aucune fenêtre ; il sert l'interface qui l'a lancé, puis s'arrête avec elle.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // Jamais une fenêtre à la place d'un moteur mal lancé.
            if (e.Args.Length != 4)
            {
                Shutdown(2);
                return;
            }

            RunEngineAsync(e.Args[1], e.Args[2], e.Args[3]).Forget("moteur", _ => Shutdown(1));
            return;
        }

        if (e.Args.Contains(ScheduledAudit.Argument, StringComparer.OrdinalIgnoreCase))
        {
            // Audit planifié : sans droits depuis la 0.8.6, il lit les choix lui-même (le benchmark reçoit sa langue).
            Breadcrumbs.Add("audit hebdomadaire : protections de Windows (" + ProcessHardening.HardenEngine().Describe() + ")");
            if (ProcessElevation.IsElevated())
            {
                // Tâche d'une version précédente, pas encore recréée.
                Breadcrumbs.Add(CrashLog.UseProtectedFolder() ? "audit hebdomadaire : journal de diagnostic protégé" : "audit hebdomadaire : journal de diagnostic en mémoire seulement");
            }

            var own = ScheduledAuditPreferences();
            UseLanguage(own.Language);
            AppearanceManager.DetectComponents();
            AppearanceManager.Apply(own);

            // Audit planifié : pas de fenêtre, sauf si un problème rouge mérite d'être signalé.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // Une erreur qui échapperait à l'audit ne doit pas laisser un MAUS invisible tourner indéfiniment.
            RunScheduledAuditAsync().Forget("audit hebdomadaire", _ => Shutdown(1));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0].Equals("--benchmark", StringComparison.OrdinalIgnoreCase))
        {
            // Benchmark visuel : processus séparé lancé par l'Atelier, avec sa propre fenêtre plein écran (pas de WPF).
            // Lancé par le moteur, il a les droits administrateur : mêmes protections de Windows que le moteur.
            var hardening = ProcessElevation.IsElevated() ? ProcessHardening.HardenEngine() : ProcessHardening.HardenInterface();
            Breadcrumbs.Add("benchmark : protections de Windows (" + hardening.Describe() + ")");
            if (ProcessElevation.IsElevated())
            {
                Breadcrumbs.Add(CrashLog.UseProtectedFolder() ? "benchmark : journal de diagnostic protégé" : "benchmark : journal de diagnostic en mémoire seulement");
            }

            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(Maus.Bench.BenchmarkProgram.Run(e.Args[1..]));
            return;
        }

        s_interactive = true;

        // Les protections ci-dessous refusent les bibliothèques venues du réseau, dont celles de WPF si MAUS.exe y est rangé :
        // mieux vaut le dire que laisser MAUS tomber plus loin. La protection reste, moteur compris.
        if (Environment.ProcessPath is { } executable && FinalPath.IsOnNetworkDrive(executable))
        {
            UseLanguage(null);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Views.QuestionWindow.Inform("MAUS", Texts.T("MAUS doit être lancé depuis un disque de ce PC, pas depuis le réseau : copiez son dossier sur ce PC, puis relancez-le."), Views.QuestionTone.Warning);
            Shutdown(3);
            return;
        }

        // Protections de Windows sur la fenêtre de MAUS (bibliothèques venues du réseau ou d'intégrité basse refusées).
        var windowProtections = ProcessElevation.IsElevated() ? ProcessHardening.HardenElevatedWindow() : ProcessHardening.HardenInterface();
        Breadcrumbs.Add("fenêtre : protections de Windows (" + windowProtections.Describe() + ")");
        if (windowProtections.RequiredMissing)
        {
            // MAUS lancé « en tant qu'administrateur » : le moteur vit dans ce processus. Sans une protection indispensable, même
            // règle que pour le processus moteur (décision du porteur du 21/12/2026) : MAUS le dit et se ferme. Ouvert
            // normalement, il fonctionne en mode limité ; une fenêtre sans droits n'a aucune protection indispensable.
            UseLanguage(null);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Views.QuestionWindow.Inform("MAUS", Ui.ElevatedWindowRefused, Views.QuestionTone.Warning);
            Shutdown(ProcessHardening.RefusedExitCode);
            return;
        }

        if (ProcessElevation.IsElevated())
        {
            // MAUS lancé « en tant qu'administrateur » : son journal de diagnostic va, comme celui du moteur, dans le dossier protégé,
            // ou nulle part sur le disque si ce dossier ne peut pas être protégé.
            Breadcrumbs.Add(CrashLog.UseProtectedFolder() ? "fenêtre administrateur : journal de diagnostic protégé" : "fenêtre administrateur : journal de diagnostic en mémoire seulement");

            // Moteur précédent tué en pleine mesure de latence : sa session du noyau, restée ouverte, est refermée.
            Task.Run(EtwDriverLatencyTracer.CloseLeftoverSession).Forget("latence : session précédente");
        }


        // MAUS s'arrête quand sa fenêtre principale se ferme, même si une fenêtre annexe traîne encore.
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        // La question d'un autre MAUS bloqué arrive avant la lecture des choix : dans la langue de Windows.
        UseLanguage(null);
        if (!AcquireSingleInstance())
        {
            Shutdown(0);
            return;
        }

        // Écran de démarrage : le logo s'affiche tout de suite, pendant que la fenêtre principale se prépare.
        SplashScreen? splash = new SplashScreen(typeof(App).Assembly, "Assets/splash.png");
        splash.Show(autoClose: false);

        // 0.8.1 : aucune autorisation demandée à l'ouverture ; le moteur administrateur attend la première action qui en a besoin.
        EngineHost.Configure();

        // Le moteur s'est coupé lui-même après des connexions refusées : l'utilisateur est prévenu (rien d'autre n'est fait).
        EngineHost.StoppedForSecurity += (_, _) => Dispatcher.InvokeAsync(() =>
            Views.QuestionWindow.Inform("MAUS", Ui.EngineSecurityStop, Views.QuestionTone.Warning));
        var preferences = LoadPreferences();
        // Fichier des choix d'affichage absent : toute première ouverture (pas de « Quoi de neuf »).
        s_firstOpening = (EngineHost.Preferences as SplitPreferencesStore)?.State == PreferencesFileState.Absent;
        UseLanguage(preferences.Language);
        AppearanceManager.DetectComponents();
        AppearanceManager.Apply(preferences);

        if (MustAskDisclaimer(preferences))
        {
            splash.Close(TimeSpan.Zero);
            splash = null;
            if (!AskWelcome(preferences))
            {
                Shutdown(0);
                return;
            }

            ShutdownMode = ShutdownMode.OnMainWindowClose;
        }

        // Avant la fenêtre : un démarrage figé se note aussi.
        UiWatchdog.Start(Dispatcher);
        ShowMainWindow(splash);
    }

    /// <summary>
    /// Argument du processus « moteur » : <c>--engine &lt;canal&gt; &lt;processus de l'interface&gt; &lt;empreinte&gt;</c>
    /// (empreinte SHA-256 de la clé de signature des messages, <see cref="Maus.Core.Engine.Broker.EngineKey"/>).
    /// </summary>
    internal const string EngineArgument = "--engine";

    private static UserPreferences LoadPreferences()
    {
        try
        {
            return EngineHost.Preferences.Load();
        }
        catch (Exception ex) when (ex is IOException or Maus.Core.Engine.Broker.EngineException or Maus.Core.Fixes.JournalUnsafeException)
        {
            return UserPreferences.Default;
        }
    }

    /// <summary>Le processus moteur : sert le canal privé jusqu'à la fermeture de l'interface, puis rend tout à Windows.</summary>
    private async Task RunEngineAsync(string pipe, string clientPid, string keyFingerprint)
    {
        if (!Maus.Core.Engine.Broker.EngineCommandLine.TryParse(pipe, clientPid, keyFingerprint, out var pid))
        {
            Shutdown(2);
            return;
        }

        // Protections de Windows sur le moteur, avant toute demande (Maus.Core.Platform.ProcessHardening).
        var protections = ProcessHardening.HardenEngine();
        Breadcrumbs.Add("moteur : protections de Windows (" + protections.Describe() + ")");
        if (protections.RequiredMissing)
        {
            // Sans une protection indispensable, pas de moteur administrateur (décision du porteur du 20/12/2026) : rien n'est
            // ouvert, et le code de sortie dit à la fenêtre pourquoi. Elle prévient l'utilisateur et reste en mode limité.
            Shutdown(ProcessHardening.RefusedExitCode);
            return;
        }

        // Journal de diagnostic du moteur dans %ProgramData%\MAUS\logs, réservé aux administrateurs (0.8.6) ; jamais dans le profil.
        Breadcrumbs.Add(CrashLog.UseProtectedFolder() ? "moteur : journal de diagnostic protégé" : "moteur : journal de diagnostic en mémoire seulement");
        var engine = new Maus.Core.Engine.Broker.LocalMausEngine
        {
            ProtectedProcessId = pid,
            // Questions du moteur dans sa propre fenêtre, sur ce fil (0.8.6) ; sans elle, la réponse est « Non ».
            Confirmation = new EngineConfirmationPrompt(),
        };

        // Moteur précédent tué en pleine mesure de latence : sa session du noyau, restée ouverte, est refermée.
        Task.Run(EtwDriverLatencyTracer.CloseLeftoverSession).Forget("latence : session précédente");
        var server = new Maus.Core.Engine.Broker.EngineServer(engine, pipe, pid, keyFingerprint);
        try
        {
            await server.RunAsync(CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            // Arrêt par sécurité : le code de sortie permet à l'interface de prévenir l'utilisateur, même si la fermeture se passe mal.
            var code = server.StoppedForSecurity ? Maus.Core.Engine.Broker.EngineServer.SecurityStopExitCode : 0;
            await Maus.Core.Engine.Broker.EngineServer.ReleaseWithinAsync(engine.Dispose, TimeSpan.FromSeconds(15)).ConfigureAwait(true);
            Shutdown(code);
        }
    }

    /// <summary>Tenu tant que MAUS est ouvert (signale aux lancements suivants qu'une fenêtre existe déjà).</summary>
    private static Mutex? s_singleInstance;
    private static int s_crashing;

    /// <summary>Une fenêtre de MAUS est (ou va être) affichée : une erreur fatale s'annonce par un message.</summary>
    private static volatile bool s_interactive;

    /// <summary>
    /// Une seule fenêtre de MAUS à la fois : deux MAUS ouverts se disputeraient le pilote et le bus des barrettes. Prend le
    /// verrou <c>Local\MAUS.FenetrePrincipale</c>, ou ramène devant le MAUS déjà ouvert.
    /// </summary>
    /// <returns><c>true</c> si ce MAUS peut afficher sa fenêtre.</returns>
    private static bool AcquireSingleInstance()
    {
        try
        {
            s_singleInstance = new Mutex(true, SingleInstanceLock, out var first);
            return first || TakeOverFromWindowlessInstance();
        }
        catch (UnauthorizedAccessException)
        {
            return WaitForAdministratorInstance();
        }
    }

    private const string SingleInstanceLock = @"Local\MAUS.FenetrePrincipale";

    /// <summary>
    /// Verrou créé par un MAUS lancé en administrateur : ce MAUS-ci ne peut ni l'ouvrir ni le fermer. Il ramène sa fenêtre devant ;
    /// s'il n'en a pas, il attend sa fin quand il finit une opération, et sinon le dit : un lancement ne reste jamais sans réponse.
    /// </summary>
    private static bool WaitForAdministratorInstance()
    {
        // Le verrou disparaît avec l'autre MAUS : il se crée alors comme à une ouverture normale.
        static bool TryCreateLock()
        {
            try
            {
                var created = new Mutex(true, SingleInstanceLock, out var first);
                if (first)
                {
                    s_singleInstance = created;
                    return true;
                }

                created.Dispose();
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        if (BringsExistingToFront())
        {
            return false;
        }

        // Il démarre ou il se termine peut-être : le même instant que pour un MAUS sans droits.
        for (var i = 0; i < 12; i++)
        {
            Thread.Sleep(250);
            if (TryCreateLock())
            {
                return true;
            }
        }

        if (BringsExistingToFront())
        {
            return false;
        }

        AppearanceManager.Apply(UserPreferences.Default);
        if (Maus.Core.Platform.SingleInstance.IsAnotherFinishing() && WaitForFinishingInstance(TryCreateLock) is { } answer)
        {
            return answer;
        }

        WarnOfWindowlessInstance();
        return false;
    }

    /// <summary>Un MAUS fermé finit ce qu'il avait commencé : celui-ci le dit, attend et s'ouvre ensuite, sans jamais proposer de le fermer.</summary>
    /// <returns><c>true</c> : verrou obtenu ; <c>false</c> : la personne a renoncé ; <c>null</c> : l'opération est finie, mais l'autre MAUS est toujours là.</returns>
    private static bool? WaitForFinishingInstance(Func<bool> tryTakeLock)
    {
        var watch = new Maus.Core.Platform.FinishingWatch(tryTakeLock, () => Maus.Core.Platform.SingleInstance.IsAnotherFinishing());
        var waited = Views.QuestionWindow.WaitWhile(
            Texts.T("MAUS finit avant de se fermer"),
            Texts.T("Le MAUS fermé il y a un instant termine ce qu'il avait commencé : une correction, une annulation, un point de restauration ou la redétection d'une carte graphique. Celui-ci s'ouvrira tout seul dès que ce sera fini, en moins de deux minutes."),
            Texts.T("Ne pas attendre"),
            watch.KeepWaiting);
        return watch.Taken ? true : waited ? null : false;
    }

    /// <summary>Le verrou de l'autre MAUS, s'il se libère à temps. Fermé sans l'avoir rendu, Windows le dit « abandonné » : il est à nous.</summary>
    private static bool TryTakeLock(TimeSpan wait)
    {
        try
        {
            return s_singleInstance!.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    /// <summary>
    /// Ramène devant la fenêtre de l'autre MAUS. Si elle reste réduite (Windows limite ce qu'un programme sans droits peut faire à celle d'un
    /// programme administrateur), le dire : un lancement ne reste jamais sans réponse.
    /// </summary>
    /// <returns><c>false</c> si l'autre MAUS n'a aucune fenêtre.</returns>
    private static bool BringsExistingToFront()
    {
        var answer = Maus.Core.Platform.SingleInstance.BringExistingToFront();
        if (answer == Maus.Core.Platform.ExistingWindow.StillMinimized)
        {
            Breadcrumbs.Add("ouverture : la fenêtre de l'autre MAUS est restée réduite");
            AppearanceManager.Apply(UserPreferences.Default);
            Views.QuestionWindow.Inform(Texts.T("Un autre MAUS est déjà ouvert"), Texts.T("Sa fenêtre est réduite : cliquez sur son icône dans la barre des tâches."), Views.QuestionTone.Information);
        }

        return answer != Maus.Core.Platform.ExistingWindow.None;
    }

    /// <summary>Un autre MAUS garde le verrou, sans fenêtre, et MAUS ne peut pas le fermer : le dire, plutôt qu'un lancement sans effet visible.</summary>
    private static void WarnOfWindowlessInstance()
    {
        Breadcrumbs.Add("ouverture : un autre MAUS sans fenêtre garde le verrou");
        AppearanceManager.Apply(UserPreferences.Default);
        Views.QuestionWindow.Inform(Texts.T("Un autre MAUS est déjà ouvert"), Texts.T("Un autre MAUS tourne encore, sans fenêtre. Attendez quelques secondes, puis relancez MAUS. Si ce message revient, fermez l'autre MAUS dans le Gestionnaire des tâches ou redémarrez le PC."), Views.QuestionTone.Warning);
    }

    /// <summary>
    /// Avertissements à montrer : jamais acceptés, ou texte changé depuis. Un fichier des choix présent mais momentanément
    /// illisible n'est pas un premier lancement : la fenêtre ne revient pas pour autant.
    /// </summary>
    private static bool MustAskDisclaimer(UserPreferences preferences) =>
        preferences.DisclaimerAccepted < Maus.Core.Legal.Disclaimer.Version
        && (EngineHost.Preferences as SplitPreferencesStore)?.State != PreferencesFileState.Unavailable;

    /// <summary>Choix du mode fait sur l'écran d'ouverture (0.8.6) ; <c>null</c> = pas proposé, la fenêtre habituelle le fera.</summary>
    private static bool? s_welcomeChoice;

    /// <summary>
    /// Écran d'ouverture du premier lancement (et après chaque changement de fond des avertissements) : avertissements et
    /// choix du mode en une seule fenêtre (0.8.6).
    /// </summary>
    /// <returns><c>false</c> si l'utilisateur n'accepte pas les avertissements : MAUS doit alors se fermer.</returns>
    private bool AskWelcome(UserPreferences preferences)
    {
        // Pendant cette fenêtre, fermer celle-ci ne doit pas être pris pour la fermeture de MAUS par Windows.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        // Mode simple (0.8.8) : les avertissements seuls, sans le choix du mode.
        var answer = Views.WelcomeWindow.Ask(offerModes: OpeningOffer.ShouldOfferModes(preferences, EngineHost.OnDemand is not null));
        if (!answer.Accepted)
        {
            return false;
        }

        s_welcomeChoice = answer.AllFeatures;

        // Accord non enregistré : les avertissements reviendront au prochain lancement, MAUS s'ouvre quand même.
        TrySavePreferences(p => p with
        {
            DisclaimerAccepted = Maus.Core.Legal.Disclaimer.Version,
            OfferAllFeatures = !answer.DontAskAgain && p.OfferAllFeatures,
        });
        return true;
    }

    /// <summary>
    /// Enregistre un choix de l'ouverture. Un échec (fichier tenu par un antivirus, dossier refusé, moteur absent) ne doit
    /// jamais interrompre l'ouverture de MAUS : le choix sera simplement redemandé au prochain lancement.
    /// </summary>
    private static void TrySavePreferences(Func<UserPreferences, UserPreferences> change)
    {
        try
        {
            EngineHost.Preferences.Update(change);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Maus.Core.Fixes.JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("choix de l'ouverture non enregistré");
        }
    }

    /// <summary>
    /// Un autre MAUS tourne. S'il a une fenêtre, elle revient devant et ce lancement s'arrête. S'il n'en a aucune (MAUS
    /// bloqué), l'utilisateur peut le fermer et continuer avec celui-ci.
    /// </summary>
    /// <returns><c>true</c> si ce MAUS peut démarrer.</returns>
    private static bool TakeOverFromWindowlessInstance()
    {
        if (BringsExistingToFront())
        {
            return false;
        }

        // Il démarre ou il se termine peut-être : on lui laisse un instant avant de le dire bloqué.
        if (TryTakeLock(TimeSpan.FromSeconds(3)))
        {
            return true;
        }

        if (BringsExistingToFront())
        {
            return false;
        }

        // Tout début de l'ouverture : les préférences ne sont pas encore lues, le thème par défaut suffit pour cette question.
        AppearanceManager.Apply(UserPreferences.Default);
        if (Maus.Core.Platform.SingleInstance.IsAnotherFinishing() && WaitForFinishingInstance(() => TryTakeLock(TimeSpan.Zero)) is { } answer)
        {
            return answer;
        }

        if (!Views.QuestionWindow.Ask(Texts.T("Un autre MAUS est déjà ouvert"), Texts.T("Un autre MAUS est déjà en cours d'exécution, mais sans fenêtre : il est sans doute bloqué, et il peut empêcher la lecture de la mémoire. Le fermer et ouvrir celui-ci ?"), Views.QuestionTone.Warning, yesIsDefault: true))
        {
            return false;
        }

        Maus.Core.Platform.SingleInstance.CloseWindowlessOthers();
        if (TryTakeLock(TimeSpan.FromSeconds(10)))
        {
            return true;
        }

        // Windows n'a pas pu l'arrêter (bloqué dans un pilote, par exemple) : le dire, plutôt qu'un lancement sans effet visible.
        if (!BringsExistingToFront())
        {
            WarnOfWindowlessInstance();
        }

        return false;
    }

    /// <summary>Windows s'arrête, redémarre ou ferme la session : MAUS se ferme sans poser de question.</summary>
    internal static bool WindowsIsEnding { get; private set; }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        WindowsIsEnding = true;
        base.OnSessionEnding(e);
    }

    /// <summary>
    /// Fin de MAUS : le processus se termine vraiment. Un fil d'une bibliothèque tierce ne doit jamais le garder en vie
    /// sans fenêtre, verrous du matériel pris (constaté chez le porteur : un MAUS invisible bloquait le bus des barrettes).
    /// </summary>
    protected override void OnExit(ExitEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        base.OnExit(e);
        EngineHost.Close(WindowsIsEnding);
        PresentMonCapture.WaitForBackgroundStops(TimeSpan.FromSeconds(8));
        Environment.Exit(e.ApplicationExitCode);
    }

    private static void ShowMainWindow(SplashScreen? splash = null)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var window = new MainWindow();
        Breadcrumbs.Add("fenêtre : créée en " + clock.ElapsedMilliseconds + " ms");
        window.Loaded += (_, _) => Breadcrumbs.Add("fenêtre : Loaded à " + clock.ElapsedMilliseconds + " ms");
        window.ContentRendered += (_, _) => Breadcrumbs.Add("fenêtre : ContentRendered à " + clock.ElapsedMilliseconds + " ms");
        Current.MainWindow = window;
        if (splash is not null)
        {
            // L'écran de démarrage s'efface en douceur une fois la fenêtre dessinée. Secours : une fenêtre ouverte réduite
            // n'est pas dessinée tout de suite, l'écran de démarrage ne doit pas rester affiché pour autant.
            var closed = false;
            var fallback = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            void CloseSplash(TimeSpan fade)
            {
                fallback.Stop();
                if (!closed)
                {
                    closed = true;
                    splash.Close(fade);
                }
            }

            window.ContentRendered += (_, _) => CloseSplash(TimeSpan.FromMilliseconds(350));
            fallback.Tick += (_, _) => CloseSplash(TimeSpan.Zero);
            fallback.Start();
        }

        window.Show();
        Breadcrumbs.Add("fenêtre : Show terminé à " + clock.ElapsedMilliseconds + " ms");

        // Une fois la fenêtre dessinée : les nouveautés d'une nouvelle version, puis (MAUS sans droits administrateur) la
        // proposition d'activer toutes les fonctionnalités. La demande d'autorisation de Windows ne vient qu'après « Oui ».
        void Dialogs(object? sender, EventArgs e)
        {
            window.ContentRendered -= Dialogs;
            window.Dispatcher.BeginInvoke(() => StartupDialogsAsync().Forget("fenêtres d'ouverture"));
        }

        window.ContentRendered += Dialogs;
    }

    /// <summary>Toute première ouverture de MAUS sur ce compte (fichier des choix d'affichage absent).</summary>
    private static bool s_firstOpening;

    private static async Task StartupDialogsAsync()
    {
        if (Current.MainWindow?.DataContext is ViewModels.MainViewModel opened)
        {
            opened.CheckScheduleAtOpeningAsync().Forget("audit hebdomadaire : lecture à l'ouverture");
        }

        var preferences = LoadPreferences();

        // Écran bleu ou arrêt brutal depuis la dernière fois : lu à part, la fenêtre est déjà dessinée.
        if (Current.MainWindow?.DataContext is ViewModels.MainViewModel restarted)
        {
            restarted.ShowLastCrashAsync(preferences, s_firstOpening).Forget("dernier plantage : lecture à l'ouverture");
        }

        if (!string.Equals(preferences.LastSeenVersion, AppVersion.Display, StringComparison.Ordinal))
        {
            // 0.8.4 : les nouveautés s'affichent en carte sur l'accueil (fermée par « Compris »), plus en fenêtre.
            var card = s_firstOpening ? null : Current.MainWindow?.DataContext as ViewModels.MainViewModel;
            card?.ShowWhatsNewFor(AppVersion.Display, preferences.LastSeenVersion);
            if (card is not { ShowWhatsNew: true })
            {
                // Rien à montrer : la version est notée tout de suite. Sinon, l'accueil la note quand il a montré la carte.
                await Task.Run(() => TrySavePreferences(p => p with { LastSeenVersion = AppVersion.Display }));
            }
        }

        // Du 24/12/2026 au 31/01/2027 : la carte « MAUS a 3 mois », jusqu'à ce que l'utilisateur la ferme.
        if (Current.MainWindow?.DataContext is ViewModels.MainViewModel thanked)
        {
            thanked.ShowThreeMonthsAsync(preferences).Forget("carte des 3 mois");
        }

        if (s_welcomeChoice is { } chosenOnWelcome)
        {
            // Le mode a été choisi sur l'écran d'ouverture : pas de seconde fenêtre.
            s_welcomeChoice = null;
            await ElevateIfWantedAsync(chosenOnWelcome);
        }
        else if (OpeningOffer.ShouldOfferModes(preferences, EngineHost.OnDemand is not null))
        {
            // Mode technicien seulement (0.8.8) : en mode simple, l'autorisation n'est demandée qu'au moment de réparer, ou de vérifier le reste.
            await OfferAllFeaturesAsync();
        }
    }

    private static async Task OfferAllFeaturesAsync()
    {
        var (accept, dontAskAgain) = Views.ElevationOfferWindow.Ask();
        if (dontAskAgain)
        {
            // Choix non enregistré : la proposition reviendra à la prochaine ouverture.
            await Task.Run(() => TrySavePreferences(p => p with { OfferAllFeatures = false }));
        }

        await ElevateIfWantedAsync(accept);
    }

    /// <summary>« Toutes les fonctionnalités » choisi : la demande d'autorisation de Windows vient maintenant, et seulement maintenant.</summary>
    private static async Task ElevateIfWantedAsync(bool accept)
    {
        if (accept && EngineHost.OnDemand is { } onDemand)
        {
            try
            {
                await onDemand.EnsureElevatedAsync(CancellationToken.None);
            }
            catch (Maus.Core.Engine.Broker.EngineException ex)
            {
                Views.QuestionWindow.Inform("MAUS", ex.Message, Views.QuestionTone.Information);
            }
        }
    }

    /// <summary>Sans droits, le fichier protégé ne se lit pas : ses choix sont recopiés dans celui de l'utilisateur à chaque enregistrement.</summary>
    private static UserPreferences ScheduledAuditPreferences() => ProcessElevation.IsElevated()
        ? FilePreferencesStore.CreateDefault().Load()
        : new FilePreferencesStore(FilePreferencesStore.UserDirectory, new UserDirectoryProtector()).Load();

    /// <summary>
    /// Audit hebdomadaire lancé par le Planificateur de tâches : lecture seule, score gardé dans l'historique (sauf score
    /// partiel), résumé gardé pour la carte « Dernier audit », notification seulement s'il y a un problème rouge, avec les
    /// modules non vérifiés. Rien n'est envoyé.
    /// </summary>
    private async Task RunScheduledAuditAsync()
    {
        try
        {
            if (ProcessElevation.IsElevated() && await TaskSchedulerClient.DropRightsOfOldTaskAsync())
            {
                Shutdown(0);
                return;
            }

            // Noté dès le début : un audit coupé (PC éteint, erreur) laisse cette trace, que la page Suivi sait dire.
            var startedAt = DateTimeOffset.Now;
            var attempts = Maus.Core.Reporting.WeeklyAttempts.CreateDefault();
            await Task.Run(() => attempts.Start(startedAt));

            // Personne n'a cliqué : aucun accès réseau (Windows Update lu d'après sa dernière recherche, pas de liste winget).
            var preferences = ScheduledAuditPreferences();
            var context = await Task.Run(() => AuditContext.CreateDefault().WithoutNetwork().WithPreferences(preferences));
            var results = await AuditEngine.CreateWithBuiltInModules().RunAsync(context);

            // Un score partiel (module en erreur ou en délai dépassé, ou contrôles réservés aux administrateurs non lus) n'est pas
            // enregistré : il paraîtrait meilleur que la réalité.
            var complete = ProcessElevation.IsElevated();
            if (complete && ScoreTrends.HealthEntry(results, DateTimeOffset.Now) is { } entry)
            {
                await Task.Run(() =>
                {
                    try
                    {
                        BenchmarkHistory.CreateHealth().Add(entry with { Kind = ScoreTrends.WeeklyHealthKind });
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // Historique non écrit, ou fichier du profil abîmé : jamais une raison de se taire.
                    }
                });
            }

            // La notification mène à ce résumé, même si un module n'a pas pu être vérifié : marqué « semaine » (sans réseau), il ne se
            // compare pas aux audits lancés à la main.
            var summary = Maus.Core.Reporting.AuditSnapshot.ForWeeklyAudit(results, context.Windows.FullBuild, DateTimeOffset.Now, complete, context.Preferences);
            await Task.Run(() =>
            {
                try
                {
                    Maus.Core.Reporting.AuditSnapshotStore.CreateDefault().Add(summary);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Résumé non écrit : la notification dit quand même ce qu'elle a trouvé.
                }
            });

            await Task.Run(() => attempts.Finish(startedAt, DateTimeOffset.Now, [.. Maus.Core.Reporting.HealthScore.UncheckedModules(results).Select(m => m.ModuleId)]));

            // Le carnet de santé note ce qui se lit sans droits : au moins la place libre, sauf si Windows ne la donne pas.
            await Task.Run(() =>
            {
                try
                {
                    Maus.Core.Follow.HealthLogStore.CreateDefault().AddAudit(results, DateTimeOffset.Now, weekly: true, elevated: complete);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Ligne non écrite : la notification dit quand même ce qu'elle a trouvé.
                }
            });

            var problems = ScheduledAudit.WorthNotifying(results);
            var level = context.Preferences.WeeklyNotification;
            if (level == WeeklyNotification.Never || (problems.Count == 0 && level != WeeklyNotification.Always))
            {
                Shutdown(0);
                return;
            }

            // Le score n'est cité que s'il est complet (même règle que l'historique).
            int? score = complete && Maus.Core.Reporting.HealthScore.UncheckedModules(results).Count == 0 ? Maus.Core.Reporting.HealthScore.Compute(results) : null;
            var text = problems.Count == 0 ? ScheduledAudit.SummaryText(score, results)
                : (score is { } value ? Texts.T("Score : {0} sur 100.", value) + Environment.NewLine : string.Empty) + ScheduledAudit.NotificationText(problems, results);
            // Écrite avant d'afficher : Windows arrête la tâche au bout de 30 minutes, sans laisser le temps de l'écrire ensuite.
            var missedAlert = problems.Count > 0 ? Maus.Core.Reporting.MissedAlertNote.CreateDefault() : null;
            missedAlert?.Write(DateTimeOffset.Now, problems.Count);

            // Pas par-dessus un jeu, un film ou une présentation. Moment jamais venu : l'alerte notée ci-dessus sera dite à la prochaine ouverture
            // de MAUS ; un résumé sans problème rouge n'est pas noté, il reste sur la page Suivi et sur la carte « Dernier audit ».
            // MAUS ouvert pendant l'attente : son accueil vient de dire l'alerte, elle n'est pas répétée.
            bool SaidMeanwhile() => missedAlert is { TakenByAnother: true };
            if (!await UserAttention.WaitForGoodMomentAsync(UserAttention.ReadState, () => DateTimeOffset.Now - startedAt, Task.Delay, SaidMeanwhile))
            {
                Breadcrumbs.Add(SaidMeanwhile()
                    ? "audit de la semaine : alerte non affichée, MAUS ouvert entre-temps l'a dite"
                    : "audit de la semaine : alerte non affichée, l'écran est resté occupé");
                Shutdown(0);
                return;
            }

            var notification = new Views.NotificationWindow(problems.Count == 0 ? Ui.WeeklyAuditDoneTitle : Ui.NotificationTitle, text);
            notification.Closed += (_, _) =>
            {
                if (notification.Answered)
                {
                    missedAlert?.Clear();
                }

                if (notification.OpenRequested)
                {
                    OpenAfterScheduledAudit();
                }
                else
                {
                    Shutdown(0);
                }
            };
            notification.Show();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CrashLog.Write(ex, "Audit hebdomadaire interrompu : MAUS s'arrête");
            Shutdown(1);
        }
    }

    /// <summary>
    /// « Ouvrir » après l'audit hebdomadaire : MAUS est relancé normalement, sans droits, par l'Explorateur (comme un
    /// double-clic), même si la tâche date d'une version qui lui donnait des droits ; ce processus s'arrête. L'utilisateur
    /// choisit ensuite « Toutes les fonctionnalités » s'il veut corriger. La fenêtre s'ouvre sur l'accueil, où est le résumé
    /// de cet audit, même si l'utilisateur l'avait laissée ailleurs ; déjà ouverte, elle y revient, sauf si un travail y est en cours
    /// (demande écrite par l'alerte avant de se fermer).
    /// </summary>
    private void OpenAfterScheduledAudit()
    {
        try
        {
            new FilePreferencesStore(FilePreferencesStore.UserDirectory, new UserDirectoryProtector()).Update(p => p with { LastTab = 0 });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Maus.Core.Fixes.JournalUnsafeException)
        {
            Breadcrumbs.Add("onglet d'ouverture non enregistré après l'audit de la semaine");
        }

        if (Environment.ProcessPath is { } exe)
        {
            ShellLauncher.OpenFile(exe);
        }

        Shutdown(0);
    }

    /// <summary>Active la langue choisie (ou celle de Windows), y compris pour les dates et les nombres.</summary>
    public static void UseLanguage(string? code) => Texts.UseWithCulture(code);

    /// <summary>
    /// Change de langue : la fenêtre est recréée dans la nouvelle langue, puis l'audit est relancé s'il avait été fait.
    /// Renvoie <c>false</c>, sans rien changer, si l'ancienne fenêtre ne doit pas ou n'a pas pu se fermer : jamais deux fenêtres.
    /// </summary>
    public static bool SwitchLanguage(string code, bool rerunAudit)
    {
        var old = Current.MainWindow;

        // Une opération suivie dans cette fenêtre (réparation, annulation, point de restauration…) : elle n'est pas remplacée.
        if (old is MainWindow { DataContext: ViewModels.MainViewModel { IsBusyForLanguageChange: true } })
        {
            return false;
        }

        var previous = Texts.Language;
        var cultures = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture, CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture);
        UseLanguage(code);

        // La nouvelle fenêtre reprend la place et l'onglet de celle qu'elle remplace.
        if (old is MainWindow { DataContext: ViewModels.MainViewModel view } oldWindow)
        {
            AppearanceManager.Remember(AppearanceManager.Current with
            {
                MainWindow = oldWindow.CurrentPlacement(),
                LastTab = view.SelectedTab,
                LastWorkshopSection = view.Workshop.Section,
            });
        }

        var window = new MainWindow();
        if (old is MainWindow { DataContext: ViewModels.MainViewModel before } && window.DataContext is ViewModels.MainViewModel next)
        {
            next.KeepMoreToolsOf(before);
        }

        Current.MainWindow = window;
        window.Show();
        if (old is not null && !Closes(old))
        {
            // Fermeture refusée : l'ancienne fenêtre reste seule, dans sa langue.
            Current.MainWindow = old;
            window.Close();
            UseLanguage(previous);
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture, CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture) = cultures;
            return false;
        }

        // Moteur arrêté : cet audit se fait sans droits, il ne demande aucune autorisation.
        if (rerunAudit && window.DataContext is ViewModels.MainViewModel model && model.RerunAuditForLanguageCommand.CanExecute(null))
        {
            model.RerunAuditForLanguageCommand.Execute(null);
        }

        // Après le départ de cet audit : il vide le bandeau de l'accueil simple et remplace la phrase d'état, et le refus se lira à sa fin.
        if (old is MainWindow { DataContext: ViewModels.MainViewModel left } && window.DataContext is ViewModels.MainViewModel opened)
        {
            opened.SayRefusedLanguageOf(left);
        }

        // La carte « MAUS a 3 mois » reste dans la nouvelle fenêtre ; sa fête, déjà jouée, ne revient pas.
        if (window.DataContext is ViewModels.MainViewModel thanked)
        {
            thanked.ShowThreeMonthsAsync(LoadPreferences()).Forget("carte des 3 mois");
        }

        return true;
    }

    /// <summary>Ferme une fenêtre et dit si elle s'est vraiment fermée (sa question de fermeture a pu recevoir « Non »).</summary>
    private static bool Closes(Window window)
    {
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        return closed;
    }

    /// <summary>
    /// Filet de sécurité : une erreur imprévue s'affiche en clair et laisse une trace,
    /// au lieu de fermer MAUS sans explication.
    /// </summary>
    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Une seconde erreur pendant le message de la première : notée seulement, MAUS s'arrête déjà.
        if (Interlocked.Exchange(ref s_crashing, 1) != 0)
        {
            CrashLog.Write(e.Exception, "Seconde erreur pendant l'arrêt de MAUS");
            e.Handled = true;
            return;
        }

        var logPath = CrashLog.Write(e.Exception, "Erreur sur le fil de l'interface : MAUS s'arrête");
        ShowCrashMessage(e.Exception, logPath);
        e.Handled = true;
        Shutdown(1);
    }

    /// <summary>
    /// Erreur sur un autre fil (mesure, test, bibliothèque tierce) : Windows ferme MAUS juste après, rien ne peut l'empêcher.
    /// La trace est écrite avant, y compris pendant l'audit hebdomadaire sans fenêtre ; le message ne s'affiche que si une
    /// fenêtre de MAUS était ouverte.
    /// </summary>
    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception
            ?? new InvalidOperationException(Convert.ToString(e.ExceptionObject, CultureInfo.InvariantCulture));
        var logPath = CrashLog.Write(exception, "Erreur sur un fil d'arrière-plan : MAUS s'arrête");
        if (s_interactive && e.IsTerminating)
        {
            ShowCrashMessage(exception, logPath);
        }
    }

    /// <summary>
    /// Tâche en erreur que personne n'a attendue : MAUS continue, l'erreur est notée dans le journal au lieu de disparaître.
    /// </summary>
    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Maus.Core.Diagnostics.Breadcrumbs.Add("tâche d'arrière-plan en erreur, jamais attendue (" + e.Exception.InnerException?.GetType().Name + ")");
        CrashLog.Write(e.Exception, "Tâche d'arrière-plan en erreur, jamais attendue : MAUS continue");
        e.SetObserved();
    }

    private static void ShowCrashMessage(Exception exception, string? logPath) =>
        MessageBox.Show(
            Texts.T("MAUS a rencontré une erreur inattendue et doit s'arrêter. Les corrections déjà faites sont enregistrées : la page Historique permet de les annuler au prochain lancement, sauf mention contraire.") +
            "\n\n" + exception.Message +
            (logPath is null ? string.Empty : "\n\n" + Texts.T("Détails enregistrés dans :") + "\n" + logPath),
            Texts.T("MAUS — erreur"),
            MessageBoxButton.OK,
            MessageBoxImage.Error);
}
