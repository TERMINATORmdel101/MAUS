using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Modules.M20Software;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Workshop;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Maus.App.Tests;

/// <summary>Les ViewModels vivent sur le fil de la fenêtre : chaque test tourne sur un vrai fil WPF, avec son répartiteur.</summary>
internal static class UiThread
{
    public static void Run(Func<Task> test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await test();
                }
                catch (Exception ex)
                {
                    failure = ExceptionDispatchInfo.Capture(ex);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "le test n'a pas fini en une minute (fenêtre ouverte ?)");
        failure?.Throw();
    }
}

/// <summary>Moteur d'essai : note chaque opération et répond ce que le test a prévu (une exception prévue devient une tâche en échec).</summary>
public class FakeEngine : DispatchProxy
{
    private static readonly MethodInfo FromResult = typeof(Task).GetMethods().Single(m => m.Name == nameof(Task.FromResult));
    private static readonly MethodInfo FromException = typeof(Task).GetMethods().Single(m => m.Name == nameof(Task.FromException) && m.IsGenericMethod);

    public List<string> Calls { get; } = [];

    public Dictionary<string, Func<object?[], object?>> Answers { get; } = new(StringComparer.Ordinal);

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        Calls.Add(targetMethod.Name);
        var result = Answers.TryGetValue(targetMethod.Name, out var answer) ? answer(args ?? []) : null;
        var type = targetMethod.ReturnType;
        if (result is Task || !typeof(Task).IsAssignableFrom(type))
        {
            return result;
        }

        if (!type.IsGenericType)
        {
            return result is Exception failure ? Task.FromException(failure) : Task.CompletedTask;
        }

        var value = type.GetGenericArguments()[0];
        return result is Exception error
            ? FromException.MakeGenericMethod(value).Invoke(null, [error])
            : FromResult.MakeGenericMethod(value).Invoke(null, [result]);
    }
}

/// <summary>Explorateur d'essai : aucun processus n'est arrêté ; Windows est censé le relancer tout de suite.</summary>
internal sealed class FakeShell : IShellProcesses
{
    public int Stops { get; private set; }

    public bool AutoRestart { get; set; } = true;

    public bool AutoRestartEnabled() => AutoRestart;

    public int Count() => 1;

    public void StopShell() => Stops++;
}

/// <summary>Un ViewModel complet, branché sur un moteur d'essai ; ses historiques et ses journaux vont dans un dossier temporaire.</summary>
internal sealed class TestBench : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("maus-vm-").FullName;
    private readonly AuditHistories _histories;

    /// <param name="kept">Audits déjà gardés sur ce PC à l'ouverture de la fenêtre.</param>
    public TestBench(params AuditSnapshot[] kept)
    {
        Directory.CreateDirectory(_folder);
        var snapshots = new AuditSnapshotStore(Path.Combine(_folder, "snapshots.json"));
        foreach (var snapshot in kept)
        {
            snapshots.Add(snapshot);
        }

        var engine = DispatchProxy.Create<IMausEngine, FakeEngine>();
        Engine = engine;
        Fake = (FakeEngine)(object)engine;
        CrashLog.UseFolder(LogFolder);
        EngineHost.Current = engine;
        EngineHost.Preferences = Store;
        Fake.Answers["RunAuditAsync"] = args => RunAsync((IProgress<ModuleResult>?)args[0]);
        Fake.Answers["PlanAsync"] = _ => Plan;
        Fake.Answers["RunModuleAsync"] = args => Results.Find(r => r.ModuleId == (string)args[0]!);
        Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing(Sessions, 0);
        Fake.Answers["GetScheduleAsync"] = _ => new ScheduleState(null, null);
        _histories = new AuditHistories(
            new BenchmarkHistory(Path.Combine(_folder, "health.json")),
            new BenchmarkHistory(Path.Combine(_folder, "measures.json")),
            snapshots,
            HealthLog: new Maus.Core.Follow.HealthLogStore(HealthLogPath),
            HealthNotes: new Maus.Core.Follow.HealthNoteStore(HealthNotesPath));
        ViewModel = new MainViewModel(_histories)
        {
            Engine = engine,
            PreferencesStore = Store,

            // Jamais le vrai Explorateur arrêté par un test : un faux, qui revient tout de suite.
            NewExplorerRestart = () => new ExplorerRestart(Shell, (_, _) => Task.CompletedTask),

            // Jamais le vrai écran changé par un test : le retour de fréquence est seulement noté, avec son fil.
            UndoRefreshRate = kept =>
            {
                RefreshUndoThreads.Add(Environment.CurrentManagedThreadId);
                return new Maus.Core.Modules.M14Display.RefreshRateUndo.Outcome(true, kept.Label + " : fait");
            },
            Confirm = Ask,
            // Jamais la vraie boîte d'enregistrement : elle attendrait un clic. Sans dossier prévu, l'utilisateur renonce.
            PickCheckReportPath = suggested =>
            {
                CheckReportQuestions.Add(suggested);
                return CheckReportPath;
            },
            PickReportPath = _ => ReportPath,

            // Jamais le vrai winget ni la vraie liste à cocher.
            ListSoftwareUpdates = async _ =>
            {
                await Task.Yield();
                return SoftwareList();
            },
            PickSoftwareUpdates = updates => PickSoftware(updates),
            AskLaptopChoice = () =>
            {
                LaptopQuestions++;
                return null;
            },

            // Jamais la vraie fenêtre recréée dans un test : le changement de langue est seulement noté.
            SwitchLanguage = (code, _) => NoteLanguage(code),
        };
    }

    /// <summary>MAUS fermé puis rouvert : une autre fenêtre, sur les mêmes fichiers.</summary>
    /// <param name="sessionOpened">Ouverture de la session Windows à faire lire ; par défaut, la vraie.</param>
    /// <param name="preferences">Choix enregistrés ailleurs que dans <see cref="Store"/> (un magasin qui refuse, par exemple).</param>
    /// <param name="switchLanguage">Ce que fait un changement de langue ; par défaut, il est seulement noté.</param>
    /// <param name="laptopChoice">Réponse à la question du portable ; par défaut, aucune.</param>
    public MainViewModel Reopen(MissedAlertNote? missed = null, Func<DateTimeOffset?>? sessionOpened = null, IPreferencesStore? preferences = null, Func<string, bool>? switchLanguage = null, LaptopPowerChoice? laptopChoice = null) =>
        new(_histories with { MissedAlert = missed }, sessionOpened)
        {
            Engine = Engine,
            PreferencesStore = preferences ?? Store,
            Confirm = Ask,
            AskLaptopChoice = () => laptopChoice,
            SwitchLanguage = (code, _) => (switchLanguage ?? NoteLanguage)(code),
        };

    /// <summary>Jamais la vraie fenêtre de question : elle attendrait un clic.</summary>
    private bool Ask(string title, string message)
    {
        Questions.Add((title, message));
        return Answer(title, message);
    }

    private bool NoteLanguage(string code)
    {
        LanguageSwitches.Add(code);
        return !RefuseWindowChange;
    }

    /// <summary>Fils sur lesquels un retour de fréquence d'écran a été demandé.</summary>
    public System.Collections.Concurrent.ConcurrentBag<int> RefreshUndoThreads { get; } = [];

    /// <summary>Langues demandées par la fenêtre (fenêtre recréée), dans l'ordre.</summary>
    public List<string> LanguageSwitches { get; } = [];

    /// <summary>La fenêtre n'a pas été remplacée (sa fermeture a été refusée).</summary>
    public bool RefuseWindowChange { get; set; }

    /// <summary>Noms proposés pour le contrôle technique, un par demande d'emplacement.</summary>
    public List<string> CheckReportQuestions { get; } = [];

    /// <summary>Emplacement choisi pour le contrôle technique ; <c>null</c> = l'utilisateur renonce.</summary>
    public string? CheckReportPath { get; set; }

    /// <summary>Emplacement choisi pour le rapport d'audit ; <c>null</c> = l'utilisateur renonce.</summary>
    public string? ReportPath { get; set; }

    /// <summary>Liste que winget est censé donner ; vide par défaut.</summary>
    public Func<SoftwareListing> SoftwareList { get; set; } = () => new(true, []);

    /// <summary>Choix dans la liste à cocher ; <c>null</c> = l'utilisateur renonce.</summary>
    public Func<IReadOnlyList<SoftwareUpdate>, IReadOnlyList<SoftwareUpdate>?> PickSoftware { get; set; } = _ => null;

    /// <summary>Dossier temporaire de ce test.</summary>
    public string Folder => _folder;

    public IMausEngine Engine { get; }

    public int LaptopQuestions { get; private set; }

    /// <summary>Carnet de santé : il note aussi un audit sans droits, à part des historiques ci-dessous.</summary>
    public string HealthLogPath => Path.Combine(_folder, "carnet", "health-log.json");

    /// <summary>Notes écrites par l'utilisateur dans le carnet.</summary>
    public string HealthNotesPath => Path.Combine(_folder, "carnet", "health-notes.json");

    /// <summary>Explorateur d'essai : compte ses arrêts, ne touche à rien.</summary>
    public FakeShell Shell { get; } = new();

    /// <summary>Fichiers d'historique écrits : scores, mesures, résumés d'audit.</summary>
    public IEnumerable<string> HistoryFiles => Directory.GetFiles(_folder).Select(Path.GetFileName)!;

    /// <summary>L'audit de la semaine se fait dans un autre processus : il écrit son résumé pendant que cette fenêtre est ouverte.</summary>
    public void AddKept(AuditSnapshot snapshot) => new AuditSnapshotStore(Path.Combine(_folder, "snapshots.json")).Add(snapshot);

    public IReadOnlyList<AuditSnapshot> KeptSnapshots => new AuditSnapshotStore(Path.Combine(_folder, "snapshots.json")).Load();

    public FakeEngine Fake { get; }

    public MainViewModel ViewModel { get; }

    public MemoryPreferencesStore Store { get; } = new();

    public string LogFolder => Path.Combine(_folder, "logs");

    public List<ModuleResult> Results { get; } = [];

    public List<PlannedChange> Plan { get; } = [];

    public List<JournalSession> Sessions { get; } = [];

    public EngineSnapshot Snapshot { get; set; } = new(
        DateTimeOffset.Now,
        new WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000),
        new HardwareProfile { FormFactor = FormFactor.Desktop },
        IsElevated: true,
        ElevatedAsAnotherUser: false,
        BlockingReason: null,
        UserPreferences.Default);

    public List<(string Title, string Message)> Questions { get; } = [];

    /// <summary>Réponse aux demandes de confirmation ; par défaut, oui.</summary>
    public Func<string, string, bool> Answer { get; set; } = (_, _) => true;

    /// <summary>Le texte tel que l'écran le montre : un signe ne se retrouve jamais seul en début de ligne.</summary>
    public static string Shown(string text) => ShownText.WithSignsKept(text)!;

    public static Finding Finding(string id, FindingStatus status = FindingStatus.Improvable, bool fixable = true) => new()
    {
        Id = id,
        Title = "Titre de " + id,
        Status = status,
        Severity = Severity.Medium,
        Current = "valeur lue",
        Expected = "valeur attendue",
        Explanation = "Pourquoi",
        Fixable = fixable,
    };

    public static PlannedChange Change(string id, bool recommended = true, bool advanced = false, string? warning = null) => new()
    {
        Id = id,
        ModuleId = "M06",
        Title = "Corriger " + id,
        Description = "Explication",
        Recommended = recommended,
        Advanced = advanced,
        Warning = warning,
        Writes = [],
    };

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Dossier temporaire encore ouvert : Windows le videra.
        }
    }

    /// <summary>Comme le vrai moteur : les résultats arrivent un par un, avant la fin de l'audit.</summary>
    private async Task<AuditRun> RunAsync(IProgress<ModuleResult>? progress)
    {
        foreach (var result in Results)
        {
            progress?.Report(result);
        }

        await Task.Yield();
        return new AuditRun(Snapshot, [.. Results]);
    }
}
