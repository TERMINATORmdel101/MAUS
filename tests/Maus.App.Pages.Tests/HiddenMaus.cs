using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Maus.App.Appearance;
using Maus.App.Tests;
using Maus.App.ViewModels;
using Maus.App.Views;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Engine.Broker;
using Maus.Core.Follow;
using Maus.Core.Platform;
using Maus.Core.Preferences;

namespace Maus.App.Pages.Tests;

/// <summary>
/// De quoi construire les vraies fenêtres de MAUS sans rien montrer : une <c>Application</c> ordinaire (jamais <c>new App()</c>,
/// qui lancerait le vrai démarrage), les ressources d'<c>App.xaml</c>, un moteur d'essai et un profil emprunté. Les fenêtres
/// sont construites et mesurées, jamais affichées ni fermées ; le dessin se fait sans carte graphique.
/// </summary>
public sealed partial class HiddenMaus : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    private readonly string _profile = Path.Combine(AppContext.BaseDirectory, "profil-emprunte", Guid.NewGuid().ToString("N"));
    private readonly TaskCompletionSource<Dispatcher> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HiddenMaus()
    {
        // Avant tout appel à MAUS : si Windows ne suit pas, le test s'arrête ici et rien de MAUS n'est construit.
        BorrowProfile(_profile);
        UserData.UseFolder(DataFolder);
        var thread = new Thread(Live) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Dossier où MAUS range ses données dans ce processus.</summary>
    public string DataFolder => Path.Combine(_profile, "AppData", "Local", "MAUS");

    /// <summary>Journal d'erreurs de MAUS dans ce processus.</summary>
    private string LogFolder => Path.Combine(DataFolder, "logs");

    /// <summary>Ce que WPF signale sans l'annoncer au code qui construit la page : erreurs du fil et liaisons introuvables.</summary>
    internal List<string> Errors { get; } = [];

    internal TestBench Bench { get; private set; } = null!;

    internal OnDemandMausEngine Engine { get; private set; } = null!;

    public async Task RunAsync(Func<Task> work)
    {
        var dispatcher = await _ready.Task.WaitAsync(Limit);
        await dispatcher.InvokeAsync(() =>
        {
            // Les erreurs d'un test déjà en échec ne comptent pas pour le suivant.
            Errors.Clear();
            TakeLoggedErrors();
            return work();
        }).Task.Unwrap().WaitAsync(Limit);
    }

    /// <summary>Une erreur est arrivée dans la page (<see cref="Errors"/>) ou dans le journal de MAUS.</summary>
    internal bool HasProblems => Errors.Count > 0 || LoggedFiles().Length > 0;

    /// <summary>
    /// Toutes les erreurs en un seul texte, puis les deux listes sont vidées. Le journal d'abord : quand un bouton échoue, la raison
    /// est là, et <see cref="Errors"/> dit seulement que la fenêtre du message a été refusée.
    /// </summary>
    internal string TakeProblems()
    {
        var problems = string.Join(Environment.NewLine + Environment.NewLine, TakeLoggedErrors().Concat(Errors.Distinct()));
        Errors.Clear();
        return problems;
    }

    private string[] LoggedFiles() => Directory.Exists(LogFolder) ? Directory.GetFiles(LogFolder, "erreur-*.txt") : [];

    /// <summary>
    /// Les erreurs que MAUS a notées dans son journal : celles des tâches lancées sans être attendues
    /// (<see cref="BackgroundTasks.Forget"/>) et des boutons. Le journal est vidé en même temps.
    /// </summary>
    private List<string> TakeLoggedErrors()
    {
        var files = LoggedFiles();
        var errors = files.SelectMany(UiThread.ErrorsInLog).ToList();
        foreach (var file in files)
        {
            File.Delete(file);
        }

        return errors;
    }

    /// <summary>Applique les choix d'affichage, comme les Paramètres.</summary>
    internal static void UseMode(bool technician) =>
        AppearanceManager.Apply(UserPreferences.Default with { Theme = ThemeChoice.Dark, Animations = AnimationChoice.Off, TechnicianMode = technician });

    /// <summary>
    /// La fenêtre principale, avec les historiques du profil emprunté et des pièces inventées : après un audit, MAUS lirait
    /// sinon celles de ce PC.
    /// </summary>
    internal static (MainWindow Window, MainViewModel Model) Open()
    {
        var model = new MainViewModel(AuditHistories.Default) { NewPartStore = PartsCardStore.CreateDefault(), ReadNewParts = _ => InventedPc.Parts };
        return (new MainWindow { DataContext = model }, model);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_profile, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fichier encore ouvert : ce dossier est dans les fichiers de compilation, vidés avec eux.
        }
    }

    /// <summary>Détourne le profil pour ce processus seulement, puis demande à Windows où il est maintenant.</summary>
    private static void BorrowProfile(string profile)
    {
        var local = Path.Combine(profile, "AppData", "Local");
        var roaming = Path.Combine(profile, "AppData", "Roaming");
        var temp = Path.Combine(local, "Temp");
        Directory.CreateDirectory(temp);
        Directory.CreateDirectory(roaming);
        Environment.SetEnvironmentVariable("USERPROFILE", profile);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", local);
        Environment.SetEnvironmentVariable("APPDATA", roaming);
        Environment.SetEnvironmentVariable("TEMP", temp);
        Environment.SetEnvironmentVariable("TMP", temp);

        Assert.Equal(local, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ignoreCase: true);
        Assert.Equal(roaming, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ignoreCase: true);
        Assert.Equal(temp, Path.TrimEndingDirectorySeparator(Path.GetTempPath()), ignoreCase: true);
    }

    private void Live()
    {
        try
        {
            Prepare();
            _ready.SetResult(Dispatcher.CurrentDispatcher);
        }
        catch (Exception ex)
        {
            _ready.SetException(ex);
            return;
        }

        Dispatcher.Run();
    }

    private void Prepare()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        dispatcher.UnhandledException += (_, e) =>
        {
            Errors.Add(e.Exception.ToString());
            e.Handled = true;
        };

        ForbidWindows();
        QuestionWindow.FallbackForTests = (title, text) => Errors.Add($"MAUS a voulu afficher un message de Windows : {title} : {text}");
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // « /Assets/… » est cherché dans le programme lancé : ici, c'est MAUS et non le lanceur de tests.
        var maus = typeof(MainWindow).Assembly;
        Assembly.SetEntryAssembly(maus);
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Assert.Same(maus, Application.ResourceAssembly);
        application.Resources = AppResources();
        UseMode(technician: false);

        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Information;
        PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingErrors(Errors));

        // Le moteur d'essai répond par un PC inventé ; aucun programme n'est lancé et aucun droit n'est demandé.
        Bench = new TestBench();
        Bench.Fake.Answers["ReadInventoryAsync"] = _ => InventedPc.Inventory;
        Bench.Fake.Answers["ReadDriversAsync"] = _ => InventedPc.Drivers;
        Bench.Fake.Answers["SampleSensorsAsync"] = _ => InventedPc.Sensors();
        Bench.Fake.Answers["ReadProcessesAsync"] = _ => InventedPc.Processes;

        Engine = new OnDemandMausEngine(
            Bench.Engine,
            _ => Task.FromResult(new ElevatedEngineSession(Bench.Engine, () => false)),
            _ => Task.FromResult(new ModuleResult("M20", "Logiciels", [], TimeSpan.Zero)));
        EngineHost.Current = Engine;
        CrashLog.UseFolder(LogFolder);
    }

    /// <summary>
    /// Aucune fenêtre de MAUS ne peut s'afficher dans ce processus, question comprise : <c>Show</c> et <c>ShowDialog</c> passent
    /// par la propriété <c>Visibility</c>, refusée ici avant que Windows ne crée la fenêtre. Le refus est aussi noté dans
    /// <see cref="Errors"/> : un code de MAUS qui l'attraperait ne le cacherait pas au test.
    /// </summary>
    private void ForbidWindows()
    {
        foreach (var type in typeof(MainWindow).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(Window))))
        {
            UIElement.VisibilityProperty.OverrideMetadata(type, new FrameworkPropertyMetadata
            {
                CoerceValueCallback = (window, value) =>
                {
                    if (value is not Visibility.Visible)
                    {
                        return value;
                    }

                    var refused = new WindowRefusedException(window.GetType().Name);
                    Errors.Add(refused.Message);
                    throw refused;
                },
            });
        }
    }

    /// <summary>
    /// Les ressources d'<c>App.xaml</c>, lues dans le fichier : le charger tel quel créerait un <c>App</c>. Une ressource ajoutée ou
    /// retirée là-bas l'est donc aussi ici.
    /// </summary>
    private static ResourceDictionary AppResources([CallerFilePath] string here = "")
    {
        var xaml = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Maus.App", "App.xaml")));
        var namespaces = string.Join(' ', Regex.Matches(xaml, @"xmlns(:\w+)?=""[^""]+""").Select(m => m.Value));
        var start = xaml.IndexOf("<ResourceDictionary>", StringComparison.Ordinal);
        var end = xaml.LastIndexOf("</ResourceDictionary>", StringComparison.Ordinal);
        var resources = $"<ResourceDictionary {namespaces}>" + xaml[(start + "<ResourceDictionary>".Length)..end] + "</ResourceDictionary>";
        return (ResourceDictionary)XamlReader.Parse(Regex.Replace(resources, @"clr-namespace:[\w.]+", "$0;assembly=MAUS")
            .Replace("Source=\"", "Source=\"pack://application:,,,/MAUS;component/", StringComparison.Ordinal));
    }

    /// <summary>Les liaisons qui n'ont pas pu donner leur valeur : chemin introuvable, valeur refusée ou du mauvais type.</summary>
    private sealed partial class BindingErrors(List<string> errors) : TraceListener
    {
        /// <summary>Message d'erreur de WPF : la valeur est refusée par la propriété.</summary>
        private const int Refused = 5;

        /// <summary>Simple information de WPF : aucune valeur utilisable. C'est la seule trace d'une valeur du mauvais type.</summary>
        private const int NothingUsable = 10;

        /// <summary>
        /// Liaison qui vient de donner <c>null</c> : la propriété garde sa valeur par défaut, c'est sans effet. WPF ajoute aussitôt
        /// l'information <see cref="NothingUsable"/> pour elle.
        /// </summary>
        private string? _absent;

        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message)
        {
            var text = message ?? string.Empty;
            if (id == Refused && RefusedNull().Match(text) is { Success: true } refused)
            {
                _absent = refused.Groups["binding"].Value;
            }
            else if (id == NothingUsable && _absent is { } absent && text.Contains(absent, StringComparison.Ordinal))
            {
                _absent = null;
            }
            else if (id == NothingUsable ? AlwaysReadable().IsMatch(text) : eventType <= TraceEventType.Warning)
            {
                errors.Add($"liaison ({id}) : {text}");
            }
        }

        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
            TraceEvent(eventCache, source, eventType, id, args is null ? format : string.Format(System.Globalization.CultureInfo.InvariantCulture, format ?? string.Empty, args));

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
        }

        [GeneratedRegex(@"\. null (?<binding>BindingExpression:.+)$", RegexOptions.Singleline)]
        private static partial Regex RefusedNull();

        /// <summary>
        /// Une propriété lue directement sur un objet présent. Plus loin dans un chemin (« Gauge.Value »), l'objet du milieu peut
        /// manquer exprès, et WPF le dit avec le même message.
        /// </summary>
        [GeneratedRegex(@"\bBindingExpression:Path=(Workshop\.(Live\.)?)?\w+; DataItem='")]
        private static partial Regex AlwaysReadable();
    }
}
