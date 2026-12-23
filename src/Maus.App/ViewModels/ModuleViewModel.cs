using System.Windows;
using System.Windows.Input;
using Maus.Core;
using Maus.Core.Fixes;
using Maus.Core.Modules.M14Display;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Ce que l'onglet Constats peut demander à la fenêtre pour un constat : le marquer « voulu », le corriger.</summary>
public interface IFindingActions
{
    Task AcknowledgeAsync(string moduleId, Finding finding, bool acknowledge);

    /// <summary>L'utilisateur coche ou décoche ce module pour les prochains audits.</summary>
    void SetModuleAudited(string moduleId, bool audited);

    /// <summary>Au moins une correction proposée corrige ce constat.</summary>
    bool CanFix(Finding finding);

    /// <summary>Coche les corrections de ce constat et ouvre l'onglet Corrections.</summary>
    void Fix(Finding finding);
}

/// <summary>Pictogramme de chaque état, à côté de sa couleur et de son mot.</summary>
public static class StatusGlyphs
{
    public static string Of(FindingStatus status) => status switch
    {
        FindingStatus.Ok => "\uE73E",
        FindingStatus.Info => "\uE946",
        FindingStatus.Improvable => "\uE74A",
        FindingStatus.Warning => "\uE7BA",
        FindingStatus.Problem => "\uEA39",
        _ => "\uE9CE",
    };
}

/// <summary>Un constat affiché en carte.</summary>
public sealed class FindingViewModel
{
    public override string ToString() => Title;

    private readonly Finding finding;

    /// <param name="module">Module d'origine (« M01 · … »), affiché dans la liste par importance de l'onglet Constats.</param>
    public FindingViewModel(Finding finding, string moduleId, IFindingActions actions, string? module = null)
    {
        ArgumentNullException.ThrowIfNull(actions);

        this.finding = finding;
        ModuleId = moduleId;
        Module = module;
        UpdatePages = UpdatePageLink.For(finding);
        CanFix = actions.CanFix(finding);
        FixCommand = new AsyncCommand(() =>
        {
            actions.Fix(finding);
        });
        AcknowledgeCommand = new AsyncCommand(() => actions.AcknowledgeAsync(moduleId, finding, true));
        UnacknowledgeCommand = new AsyncCommand(() => actions.AcknowledgeAsync(moduleId, finding, false));
        TryRefreshCommand = new AsyncCommand(() =>
        {
            var target = RefreshRateTargets.Find(finding.Id);
            var answer = target is null
                ? T("L'écran a changé depuis l'audit ou tourne déjà à sa fréquence maximale : relancez l'audit.")
                : Views.RefreshTrialWindow.Run(target);
            if (answer is not null)
            {
                Views.QuestionWindow.Inform("MAUS", answer, Views.QuestionTone.Information);
            }
        });
        OpenSettingsPageCommand = new AsyncCommand(() =>
        {
            if (finding.SettingsPage is { } page)
            {
                ShellLauncher.OpenSettings(page);
            }
        });
    }

    public string Title => ShownText.WithSignsKept(finding.Title)!;

    public string Id => finding.Id;

    public string? Module { get; }

    public string ModuleId { get; }

    private readonly List<string> _alsoIn = [];

    /// <summary>« Aussi signalé par M08 · BIOS » quand d'autres modules décrivent le même sujet ; vide sinon.</summary>
    public string AlsoIn => _alsoIn.Count == 0 ? string.Empty : T("Aussi signalé par : {0}", string.Join(", ", _alsoIn));

    public bool HasAlsoIn => _alsoIn.Count > 0;

    /// <summary>Ajoute un autre module qui signale le même sujet (avant l'affichage de la carte).</summary>
    public void AddAlsoIn(string? module)
    {
        if (module is not null && !_alsoIn.Contains(module, StringComparer.Ordinal))
        {
            _alsoIn.Add(module);
        }
    }

    public bool HasModule => Module is not null;

    internal Finding Finding => finding;

    public FindingStatus Status => finding.Status;

    /// <summary>Pictogramme de l'état : la couleur n'est jamais le seul signal (daltonisme).</summary>
    public string StatusIcon => StatusGlyphs.Of(finding.Status);

    public string StatusHelp => finding.Status switch
    {
        FindingStatus.Problem => T("À corriger en priorité : ce point peut gêner ou exposer votre PC."),
        FindingStatus.Warning => T("À regarder : pas urgent, mais à ne pas oublier."),
        FindingStatus.Improvable => T("Tout marche, mais un réglage peut faire mieux."),
        FindingStatus.Unknown => T("MAUS n'a pas pu vérifier ce point."),
        // Marqué « voulu », le conseil ne fait que rappeler la marque : il n'y a rien à faire.
        FindingStatus.Info when finding.Advice is not null && !IsAcknowledged => T("Simple information, avec un conseil à lire."),
        FindingStatus.Info => T("Simple information, rien à faire."),
        _ => T("Tout va bien ici."),
    };

    public string StatusLabel => Labels.Of(finding);

    /// <summary>Un écart peut être marqué « voulu » : il ne sera plus signalé tant que la situation ne change pas.</summary>
    public bool CanAcknowledge => finding.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem;

    public bool IsAcknowledged => finding.AcknowledgedFrom is not null;

    /// <summary>MAUS sait corriger ce constat : bouton « Corriger » (coche la correction et ouvre l'onglet Corrections).</summary>
    public bool CanFix { get; }

    /// <summary>Le nom du bouton qui mène à la correction : un réglage laissé au choix n'est pas à « corriger ».</summary>
    public string FixLabel => finding.IsChoice ? SimpleHomeViewModel.SeeFixText : Ui.FixThis;

    /// <summary>Le nom du bouton qui retire la marque « voulu » : un réglage laissé au choix n'est pas « signalé », avec ou sans marque.</summary>
    public string UnacknowledgeLabel => finding.IsChoice ? T("Retirer la marque") : Ui.ReportAgain;

    /// <summary>
    /// Le nom des boutons de la carte pour un lecteur d'écran : le texte du bouton, puis le constat. Sans lui, vingt cartes donnent
    /// vingt fois « C'est voulu », sans dire de quoi.
    /// </summary>
    public string FixName => Named(FixLabel);

    public string TryRefreshName => Named(Ui.TryMaxRefresh);

    public string OpenLinkName => Named(Ui.OpenWebPage);

    /// <summary>Une carte peut mener à deux pages (l'aide sur la clé, puis les étapes de Microsoft) : l'adresse les distingue à l'oreille.</summary>
    public string OpenCalloutLinkName => NamedLink(OpenLinkName, CalloutLink);

    public string OpenSideNoteLinkName => NamedLink(OpenLinkName, SideNoteLink);

    public string OpenSettingsPageName => Named(Ui.OpenInWindows);

    public string AcknowledgeName => Named(Ui.Wanted);

    public string UnacknowledgeName => Named(UnacknowledgeLabel);

    public string DetailsName => Named(Ui.TechnicalDetails);

    private string Named(string label) => T("{0} : {1}", label, Title);

    /// <summary>Le nom d'un bouton qui ouvre une page web, suivi du site et du chemin de la page (sans « https:// »).</summary>
    internal static string NamedLink(string name, Uri? link) => link is null ? name : T("{0} : {1}", name, link.Host + link.AbsolutePath.TrimEnd('/'));

    public ICommand FixCommand { get; }

    public ICommand AcknowledgeCommand { get; }

    public ICommand UnacknowledgeCommand { get; }

    /// <summary>Le constat renvoie vers une page des Paramètres de Windows (bouton « Ouvrir dans Windows »).</summary>
    public bool HasSettingsPage => finding.SettingsPage is not null;

    /// <summary>Écran sous sa fréquence maximale (Module 14) : bouton « Essayer la fréquence maximale », avec retour automatique.</summary>
    public bool CanTryRefresh => RefreshRateTargets.IsRefreshFinding(finding.Id) && finding.Fixable && finding.AcknowledgedFrom is null;

    public ICommand TryRefreshCommand { get; }

    public ICommand OpenSettingsPageCommand { get; }

    /// <summary>Longueur du « Constaté » montré sous le titre : trois ou quatre lignes au plus dans une petite fenêtre.</summary>
    private const int MaximumFound = 300;

    /// <summary>« Constaté » et « Attendu » en entier : sous « Détails techniques », quand le titre n'en montre que le début.</summary>
    public string Values => ShownText.WithSignsKept(Labels.FoundAndExpected(finding))!;

    public bool HasValues => finding.Current is not null;

    /// <summary>Ce qui a été vu, sous le titre ; une longue liste s'arrête sur « … » et se lit en entier dans <see cref="Values"/>.</summary>
    public string Found => ShownText.WithSignsKept(IsFoundCut ? Beginning(finding.Current!) : finding.Current) ?? string.Empty;

    public bool IsFoundCut => finding.Current is { Length: > MaximumFound };

    public string Expected => ShownText.WithSignsKept(finding.Expected) ?? string.Empty;

    public bool HasExpected => HasValues && finding.Expected is not null;

    private static string Beginning(string text)
    {
        // Entre deux mots ; un texte sans espace (un chemin) se coupe sans séparer les deux moitiés d'un même signe.
        var space = text.LastIndexOf(' ', MaximumFound - 1);
        var end = space > MaximumFound / 2 ? space : char.IsHighSurrogate(text[MaximumFound - 2]) ? MaximumFound - 2 : MaximumFound - 1;
        return text[..end].TrimEnd(' ', ',', ';') + "…";
    }

    /// <summary>Problème ou point à surveiller : l'explication est précédée de « Pourquoi ça compte ».</summary>
    public bool ShowWhy => finding.Status is FindingStatus.Problem or FindingStatus.Warning;

    /// <summary>Identité technique du constat, repliée sous « Détails techniques ».</summary>
    public string Identity => finding.Category is { Length: > 0 } category
        ? T("Identifiant : {0} · module {1} · {2}", finding.Id, ModuleId, category)
        : T("Identifiant : {0} · module {1}", finding.Id, ModuleId);

    /// <summary>Les mots techniques de la carte, expliqués sous « Détails techniques » : la bulle au survol ne sert qu'à la souris.</summary>
    public string WordsExplained => ShownText.For(Controls.Glossary.WordsIn(Explanation, Advice, Callout))!;

    public bool HasWordsExplained => WordsExplained.Length > 0;

    /// <summary>D'où vient le seuil de ce constat : sa source, ou « choisi par MAUS ».</summary>
    public string? ThresholdNote => ThresholdNotes.For(finding.Id);

    public bool HasThresholdNote => ThresholdNote is not null;

    /// <summary>
    /// Explication, les adresses web réduites au nom du site (bouton « Ouvrir la page web » pour l'adresse complète) et les modules
    /// nommés. Un texte lu sur le PC reste exact : l'écran montre la commande telle qu'elle est. Les noms lus dans le Registre sont
    /// à part, dans <see cref="RegistryNote"/>.
    /// </summary>
    public string Explanation => finding.ExplanationHasPcData ? finding.Explanation : ShownText.WithShortLinks(AdviceTexts.SplitRegistry(finding.Explanation).Explanation)!;

    /// <summary>« Dans le Registre de Windows : … », pour un technicien : sous « Détails techniques ».</summary>
    public string? RegistryNote => finding.ExplanationHasPcData ? null : ShownText.WithSignsKept(AdviceTexts.SplitRegistry(finding.Explanation).Registry);

    public bool HasRegistryNote => RegistryNote is not null;

    public string? Advice => finding.Advice is null ? null : $"→ {ShownText.WithShortLinks(finding.Advice)}";

    /// <summary>
    /// Première adresse web du conseil : bouton « Ouvrir la page web ». Les adresses de MAUS sont écrites dans les conseils ;
    /// une explication peut citer un nom lu sur le PC, elle ne donne donc jamais de lien.
    /// </summary>
    public Uri? Link => LinkText.FirstLink(finding.Advice);

    public bool HasLink => Link is not null;

    public ICommand OpenLinkCommand => new AsyncCommand(() =>
    {
        if (Link is { } link)
        {
            ShellLauncher.OpenUrl(link);
        }
    });

    /// <summary>Un bouton « Lire la page de Microsoft » par numéro KB cité dans un constat sur les mises à jour.</summary>
    public IReadOnlyList<UpdatePageLink> UpdatePages { get; }

    public bool HasUpdatePages => UpdatePages.Count > 0;

    public bool HasAdvice => finding.Advice is not null;

    /// <summary>Encadré d'avertissement : toujours dans la couleur d'un point à regarder, quel que soit l'état du constat.</summary>
    public string? Callout => ShownText.WithShortLinks(finding.Callout);

    public bool HasCallout => finding.Callout is not null;

    public FindingStatus CalloutStatus => HasCallout ? FindingStatus.Warning : finding.Status;

    public Uri? CalloutLink => LinkText.FirstLink(finding.Callout);

    public bool HasCalloutLink => CalloutLink is not null;

    public ICommand OpenCalloutLinkCommand => new AsyncCommand(() =>
    {
        if (CalloutLink is { } link)
        {
            ShellLauncher.OpenUrl(link);
        }
    });

    /// <summary>Note d'information : son seul bouton ouvre une page web, rien n'agit sur le PC.</summary>
    public string? SideNote => ShownText.WithShortLinks(finding.SideNote);

    public bool HasSideNote => finding.SideNote is not null;

    public Uri? SideNoteLink => LinkText.FirstLink(finding.SideNote);

    public bool HasSideNoteLink => SideNoteLink is not null;

    public ICommand OpenSideNoteLinkCommand => new AsyncCommand(() =>
    {
        if (SideNoteLink is { } link)
        {
            ShellLauncher.OpenUrl(link);
        }
    });

    /// <summary>Valeur montrée ici seulement : aucun bouton ne la copie.</summary>
    public string? ScreenOnlyNote => finding.ScreenOnlyNote;

    public bool HasScreenOnlyNote => finding.ScreenOnlyNote is not null;
}

/// <summary>Où en est un module pendant l'audit (squelette de l'accueil, 0.8.6).</summary>
public enum AuditState
{
    Pending,
    Running,
    Done,
}

public sealed class ModuleViewModel : ObservableObject
{
    public override string ToString() => Header;

    private AuditState _auditState;

    public AuditState AuditState
    {
        get => _auditState;
        set
        {
            if (SetProperty(ref _auditState, value))
            {
                OnPropertyChanged(nameof(AuditStateIcon));
                OnPropertyChanged(nameof(IsAuditDone));
                OnPropertyChanged(nameof(AuditStateLabel));
            }
        }
    }

    public bool IsAuditDone => AuditState == AuditState.Done;

    private bool _isAudited = true;

    /// <summary>Case « auditer ce module » : décochée, l'audit l'indique comme non vérifié.</summary>
    public bool IsAudited
    {
        get => _isAudited;
        set
        {
            if (SetProperty(ref _isAudited, value))
            {
                _actions.SetModuleAudited(Id, value);
            }
        }
    }

    /// <summary>Affiche le choix enregistré, sans déclencher d'écriture.</summary>
    public void ShowAudited(bool audited)
    {
        _isAudited = audited;
        OnPropertyChanged(nameof(IsAudited));
    }

    public string AuditStateIcon => AuditState switch
    {
        AuditState.Done => "\uE73E",
        AuditState.Running => "\uE768",
        _ => "\uEA3A",
    };

    public string AuditStateLabel => AuditState switch
    {
        AuditState.Done => T("terminé"),
        AuditState.Running => T("en cours"),
        _ => T("en attente"),
    };

    private readonly IFindingActions _actions;
    private ModuleResult? _result;

    public ModuleViewModel(IAuditModule module, IFindingActions actions)
    {
        ArgumentNullException.ThrowIfNull(module);

        Id = module.Id;
        Title = module.Title;
        _actions = actions;
    }

    public string Id { get; }

    public string Title { get; }

    public string Header => $"{Id} · {Title}";

    public FindingStatus Status => _result?.Verdict ?? FindingStatus.Unknown;

    public string StatusIcon => StatusGlyphs.Of(Status);

    public string StatusLabel => Labels.Of(Status);

    public string Summary => _result switch
    {
        null => T("En attente"),
        { Error: not null } => _result.Error,
        _ => Describe(_result),
    };

    public IReadOnlyList<FindingViewModel> Findings =>
        _result?.Findings
            .OrderByDescending(f => f.Status.Rank())
            .Select(f => new FindingViewModel(f, Id, _actions))
            .ToList() ?? [];

    public void SetResult(ModuleResult? result)
    {
        _result = result;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StatusIcon));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Findings));
    }

    private static string Describe(ModuleResult result)
    {
        var parts = new List<string>();
        Add(parts, result.Count(FindingStatus.Problem), T("{0} problème"), T("{0} problèmes"));
        Add(parts, result.Count(FindingStatus.Warning), T("{0} à surveiller"), T("{0} à surveiller"));
        Add(parts, result.Count(FindingStatus.Improvable), T("{0} optimisation"), T("{0} optimisations"));
        Add(parts, result.Count(FindingStatus.Unknown), T("{0} indéterminé"), T("{0} indéterminés"));
        return parts.Count == 0 ? T("Tout est conforme") : string.Join(" · ", parts);
    }

    private static void Add(List<string> parts, int count, string singular, string plural)
    {
        if (count > 0)
        {
            parts.Add(string.Format(Culture, count == 1 ? singular : plural, count));
        }
    }
}
