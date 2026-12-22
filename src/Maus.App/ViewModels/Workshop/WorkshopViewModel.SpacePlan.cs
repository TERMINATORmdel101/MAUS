using System.Windows.Input;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Une ligne de « Par où commencer ? » : ce qu'on perd, la taille, un seul bouton, et au plus cinq gros fichiers.</summary>
public sealed class SpaceLineViewModel
{
    public SpaceLineViewModel(SpaceLine line, ICommand? command, IReadOnlyList<SpaceEntryViewModel> files)
    {
        Title = ShownText.For(line.Title)!;
        Loss = ShownText.For(line.Loss)!;
        Size = ShownText.For(line.Size)!;
        Button = ShownText.For(line.Button)!;
        Command = command;
        Files = files;
    }

    public override string ToString() => Title;

    public string Title { get; }

    /// <summary>« Ce que vous perdez », lu avant la taille.</summary>
    public string Loss { get; }

    public string Size { get; }

    public string Button { get; }

    public ICommand? Command { get; }

    public bool HasButton => Command is not null;

    public IReadOnlyList<SpaceEntryViewModel> Files { get; }

    public bool HasFiles => Files.Count > 0;

    /// <summary>Le nom du bouton pour un lecteur d'écran : son texte, puis la ligne dont il parle.</summary>
    public string ButtonName => T("{0} : {1}", Button, Title);
}

/// <summary>
/// Atelier, onglet Stockage, « Je n'ai plus de place » : cinq endroits fixes en tête de la page, du plus simple au plus délicat. MAUS
/// ne supprime rien : chaque bouton ouvre la Corbeille, un dossier ou une page de Windows, ou lance l'analyse déjà proposée dessous.
/// </summary>
public sealed partial class WorkshopViewModel
{
    private RecycleBinContent? _recycleBin;
    private bool _recycleBinRead;
    private SpaceReport? _lastReport;

    /// <summary>Contenu de la Corbeille d'après Windows ; remplaçable pour les tests.</summary>
    internal Func<RecycleBinContent?> ReadRecycleBin { get; init; } = RecycleBin.Read;

    /// <summary>Dossier de la personne ; remplaçable pour les tests.</summary>
    internal string? ProfileFolder { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Ouvre l'endroit d'une ligne ; remplaçable pour les tests, qui n'ouvrent rien.</summary>
    internal Action<SpaceAction> OpenSpacePlace { get; init; } = action =>
    {
        switch (action)
        {
            case SpaceAction.OpenRecycleBin:
                ShellLauncher.OpenRecycleBin();
                break;
            case SpaceAction.OpenDownloads:
                ShellLauncher.OpenDownloads();
                break;
            case SpaceAction.OpenCleanupPage:
                ShellLauncher.OpenSettings(SpacePlan.CleanupPage);
                break;
            case SpaceAction.OpenInstalledApps:
                ShellLauncher.OpenSettings(SpacePlan.InstalledAppsPage);
                break;
        }
    };

    /// <summary>Les cinq lignes, refaites à chaque lecture : elles dépendent de la langue, de la Corbeille et de la dernière analyse.</summary>
    public IReadOnlyList<SpaceLineViewModel> SpaceLines => [.. SpacePlan.Build(_recycleBin, _recycleBinRead, _lastReport, IsScanning, ProfileFolder, FormatSize).Select(line =>
        new SpaceLineViewModel(line, CommandOf(line.Action), [.. line.Files.Select(file =>
            new SpaceEntryViewModel(file.Name, file.Path, file.Bytes, _lastReport?.Root.Bytes ?? 0, false, SpaceHints.Describe(file.Path), null))]))];

    private AsyncCommand? CommandOf(SpaceAction? action) => action switch
    {
        null => null,
        SpaceAction.Analyze => new AsyncCommand(() =>
        {
            ScanCommand.Execute(null);
        }),
        { } place => new AsyncCommand(() =>
        {
            OpenSpacePlace(place);
        }),
    };

    /// <summary>
    /// La Corbeille est relue, après la liste des lecteurs, à chaque entrée dans la page Stockage. Contenu inchangé : la liste n'est pas
    /// refaite, le clavier et le lecteur d'écran gardent leur place.
    /// </summary>
    private async Task ReadRecycleBinAsync()
    {
        var content = await Task.Run(ReadRecycleBin);
        if (_recycleBinRead && content == _recycleBin)
        {
            return;
        }

        (_recycleBin, _recycleBinRead) = (content, true);
        OnPropertyChanged(nameof(SpaceLines));
    }

    /// <summary>MAUS revient devant : la Corbeille a pu être vidée depuis, avec le bouton de cette page. Rien pendant un test ou une analyse.</summary>
    internal Task RefreshRecycleBinAsync() =>
        !_stopped && _recycleBinRead && IsShown && Section == SectionStorage && !IsScanning && !TestOrBenchmark && !_seriesConfirmed
            ? ReadRecycleBinAsync()
            : Task.CompletedTask;
}
