using System.Windows.Input;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Core.Simple;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>
/// « Pourquoi mon PC est lent ? », autour de la minute de mesure : ce que le dernier test a vu, à lire pendant qu'elle tourne, une seule
/// action en tête ensuite, et ce qui occupe la mémoire quand elle est presque pleine. Lecture seule.
/// </summary>
public sealed partial class WorkshopViewModel
{
    /// <summary>Le module dont les constats portent la correction du démarrage.</summary>
    private const string StartupModuleId = "M12";

    private SlowPcAnswer? _testSeen;
    private string _testSeenText = string.Empty;
    private SlowPcStep? _firstStep;

    /// <summary>Ce que le dernier test a vu (donné par la fenêtre principale) ; <c>null</c> sans test.</summary>
    public Func<SlowPcAnswer?>? TestSeen { get; init; }

    /// <summary>Programmes réglés pour se lancer avec Windows ; remplacé dans les tests.</summary>
    internal Func<StartupPrograms> ReadStartupPrograms { get; init; } =
        () => new StartupAppsModule().ReadPrograms(new WindowsRegistryReader(), new LocalFileSystemReader(), new WinRtPackageInventory());

    public string TestSeenTitle => ShownText.WithSignsKept(_testSeen?.Title) ?? string.Empty;

    public bool HasTestSeenTitle => _testSeen is not null;

    public string TestSeenText => _testSeenText;

    public bool HasTestSeen => _testSeenText.Length > 0;

    /// <summary>« Par quoi commencer » ; <c>null</c> pendant la mesure, et quand rien ne ressort.</summary>
    private SlowPcStep? FirstStep
    {
        get => _firstStep;
        set
        {
            _firstStep = value;
            OpenFirstStepCommand = OpenFindingsOf(value?.ModuleId);
            OnPropertyChanged(nameof(HasFirstStep));
            OnPropertyChanged(nameof(FirstStepText));
            OnPropertyChanged(nameof(FirstStepModule));
            OnPropertyChanged(nameof(OpenFirstStepCommand));
            OnPropertyChanged(nameof(HasFirstStepModule));
        }
    }

    public bool HasFirstStep => FirstStep is not null;

    public string FirstStepText => ShownText.WithSignsKept(FirstStep?.Text) ?? string.Empty;

    public string FirstStepModule => SeeFindingsOf(FirstStep?.ModuleId);

    public ICommand? OpenFirstStepCommand { get; private set; }

    public bool HasFirstStepModule => OpenFirstStepCommand is not null;

    /// <summary>Le bouton vers les constats d'un module ; vide sans module.</summary>
    private static string SeeFindingsOf(string? moduleId) =>
        moduleId is null ? string.Empty : T("Voir les constats du module {0}", ModuleNames.Quoted(moduleId));

    private AsyncCommand? OpenFindingsOf(string? moduleId) =>
        moduleId is null ? null : new AsyncCommand(() =>
        {
            OpenModuleFindings?.Invoke(moduleId);
        });

    /// <param name="seen"><c>null</c> : aucun test depuis l'ouverture de la fenêtre, et l'écran le dit.</param>
    internal void ShowTestSeen(SlowPcAnswer? seen)
    {
        _testSeen = seen;
        _testSeenText = ShownText.WithSignsKept(seen is null ? SlowPcAnswer.NoTestText : string.Join(Environment.NewLine, seen.Lines))!;
        OnPropertyChanged(nameof(TestSeenTitle));
        OnPropertyChanged(nameof(HasTestSeenTitle));
        OnPropertyChanged(nameof(TestSeenText));
        OnPropertyChanged(nameof(HasTestSeen));
    }

    private async Task ReadLastRestartAsync()
    {
        try
        {
            LastRestartText = await Task.Run(() => LastRestart.Read(new WindowsEventLogReader(), new WmiCimReader(), new WindowsRegistryReader()).Text);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LastRestartText = T("La date du dernier vrai redémarrage de Windows n'a pas pu être lue.");
        }
    }

    /// <summary>Ce qui occupe la mémoire ; <c>null</c> si la liste du démarrage n'a pas pu être lue : la cause reste affichée sans ce détail.</summary>
    private async Task<MemoryShare?> ReadMemoryShareAsync(IReadOnlyList<ProcessSample> processes)
    {
        try
        {
            return await Task.Run(() => MemoryShare.Of(processes, ReadStartupPrograms(), SystemFolders.Current, ProcessRules.CurrentSessionId));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("diagnostic de lenteur : liste du démarrage non lue (" + ex.GetType().Name + ")");
            return null;
        }
    }
}
