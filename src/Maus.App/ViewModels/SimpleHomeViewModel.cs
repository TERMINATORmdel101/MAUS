using System.Collections.ObjectModel;
using System.Windows.Input;
using Maus.App.Appearance;
using Maus.Core;
using Maus.Core.Fixes;
using Maus.Core.Reporting;
using Maus.Core.Simple;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Les moments de l'écran simple : avant, pendant et après le test, la confirmation, le travail, la fin, et « À faire vous-même ».</summary>
public enum SimpleStep
{
    Ready,
    Testing,
    Results,
    Confirm,
    Working,
    Done,
    DoItYourself,
}

/// <summary>Le bouton de l'outil qui répond à un constat : ce qu'il dit, et ce qu'il ouvre ou lance.</summary>
public sealed record SimpleTool(string Label, ICommand Command);

/// <summary>Une ligne de l'écran simple : un titre court, le « pourquoi » et, pour « À faire vous-même », la marche à suivre.</summary>
public sealed class SimpleRow(string title, string why, bool undoable = false, object? tag = null, string? advice = null, string? warning = null, string? effect = null, string? risk = null, string? gain = null) : ObservableObject
{
    private bool _isChecked = true;

    public override string ToString() => Title;

    public string Title { get; } = ShownText.WithSignsKept(title)!;

    public string Why { get; } = ShownText.WithSignsKept(why)!;

    public bool HasWhy => !string.IsNullOrWhiteSpace(Why);

    /// <summary>Ce que la ligne apporte (« Gain : … »), écrit en gris sous la raison ; <c>null</c> si la correction n'en dit pas.</summary>
    public string? Gain { get; } = ShownText.WithSignsKept(gain);

    public bool HasGain => !string.IsNullOrWhiteSpace(Gain);

    /// <summary>Peut être défait ensuite : la feuille de confirmation le dit en toutes lettres, pas seulement par une couleur.</summary>
    public bool Undoable { get; } = undoable;

    /// <summary>Ce que le branchement veut retrouver (la correction proposée, ou la ligne du constat).</summary>
    public object? Tag { get; } = tag;

    /// <summary>Ce que la personne peut faire elle-même (conseil du constat).</summary>
    public string? Advice { get; } = ShownText.WithSignsKept(advice);

    public bool HasAdvice => !string.IsNullOrWhiteSpace(Advice);

    /// <summary>Le constat d'une ligne « À faire vous-même » : son encadré et ses pages à ouvrir ; <c>null</c> pour les autres lignes.</summary>
    public Finding? Finding { get; init; }

    /// <summary>Encadré à lire avant d'agir (BitLocker avant une mise à jour du BIOS), comme sur la carte du constat.</summary>
    public string? Callout => ShownText.WithShortLinks(Finding?.Callout);

    public bool HasCallout => !string.IsNullOrWhiteSpace(Callout);

    public Uri? CalloutLink => LinkText.FirstLink(Finding?.Callout);

    public bool HasCalloutLink => CalloutLink is not null;

    public ICommand OpenCalloutLinkCommand => new AsyncCommand(() => OpenLink(CalloutLink));

    /// <summary>Première adresse web du conseil : comme sur la carte du constat, jamais une adresse venue de l'explication.</summary>
    public Uri? Link => LinkText.FirstLink(Finding?.Advice);

    public bool HasLink => Link is not null;

    public ICommand OpenLinkCommand => new AsyncCommand(() => OpenLink(Link));

    /// <summary>
    /// Le nom des boutons de la ligne pour un lecteur d'écran, dans le bloc rouge comme dans « À faire vous-même » : le texte du bouton,
    /// puis le constat (comme sur sa carte). Sans lui, chaque ligne répète « Ouvrir dans Windows, bouton ».
    /// </summary>
    public string OpenLinkName => T("{0} : {1}", Ui.OpenWebPage, Title);

    public string OpenCalloutLinkName => FindingViewModel.NamedLink(OpenLinkName, CalloutLink);

    public string OpenSettingsPageName => T("{0} : {1}", Ui.OpenInWindows, Title);

    public string SeeFixName => T("{0} : {1}", SimpleHomeViewModel.SeeFixText, Title);

    public string ReadFirstName => T("{0} : {1}", SimpleHomeViewModel.ReadFirstText, Title);

    public string RecheckName => T("{0} : {1}", SimpleHomeViewModel.RecheckText, Title);

    /// <summary>Un bouton « Lire la page de Microsoft » par numéro KB, comme sur la carte du constat.</summary>
    public IReadOnlyList<UpdatePageLink> UpdatePages => UpdatePageLink.For(Finding);

    public bool HasUpdatePages => UpdatePages.Count > 0;

    public bool HasSettingsPage => Finding?.SettingsPage is not null;

    /// <summary>Ouvre la page des Paramètres de Windows du constat : aucun réglage n'est écrit.</summary>
    public ICommand OpenSettingsPageCommand => new AsyncCommand(() =>
    {
        if (Finding?.SettingsPage is { } page)
        {
            ShellLauncher.OpenSettings(page);
        }
    });

    /// <summary>MAUS a une correction pour ce point, non cochée d'avance : la montrer dans l'onglet Corrections ; <c>null</c> sans correction.</summary>
    public ICommand? SeeFixCommand { get; init; }

    public bool HasFix => SeeFixCommand is not null;

    /// <summary>L'outil que nomme le conseil (redémarrer, mettre à jour, réparer…) ; <c>null</c> sans outil à ouvrir.</summary>
    public SimpleTool? Tool { get; init; }

    public bool HasTool => Tool is not null;

    public string ToolName => T("{0} : {1}", Tool?.Label ?? string.Empty, Title);

    /// <summary>
    /// Bloc rouge : la première adresse du conseil se trouve dans la partie du conseil que le bloc montre. Sinon, la personne verrait
    /// « Ouvrir la page web » sans rien lire qui dise quelle page s'ouvre : le bouton reste à la page « À faire vous-même ».
    /// </summary>
    public bool LinkIsShown { get; init; } = true;

    /// <summary>
    /// Bloc rouge : un point qui a un encadré à lire avant d'agir (BitLocker avant une mise à jour du BIOS) n'ouvre ni la page de Windows
    /// ni la page web d'ici, puisque l'encadré n'y est pas montré ; <see cref="ReadFirstCommand"/> mène à la page qui le montre.
    /// </summary>
    public bool ShowsWebPageButton => HasLink && LinkIsShown && !HasCallout;

    public bool ShowsSettingsPageButton => HasSettingsPage && !HasCallout;

    public bool ShowsToolButton => HasTool && !HasCallout;

    /// <summary>Bloc rouge, point avec encadré : ouvre la page « À faire vous-même », où l'encadré précède le conseil ; <c>null</c> ailleurs.</summary>
    public ICommand? ReadFirstCommand { get; init; }

    public bool HasReadFirst => ReadFirstCommand is not null && HasCallout;

    /// <summary>« C'est fait, vérifiez » : relit ce point seul, sans rien changer ; <c>null</c> sur un point qui ne se relit pas (un fait daté).</summary>
    public ICommand? RecheckCommand { get; init; }

    public bool HasRecheck => RecheckCommand is not null;

    /// <summary>
    /// « Voir le constat » : la page Constats, où se trouve « C'est voulu ». Seulement sur une ligne qui n'a aucun autre bouton (un ancien
    /// plantage, par exemple), celui de son outil mis à part.
    /// </summary>
    public ICommand? SeeFindingCommand { get; init; }

    public bool HasSeeFinding => SeeFindingCommand is not null
        && !(HasRecheck || HasFix || HasSettingsPage || HasLink || HasCalloutLink || HasUpdatePages);

    public string SeeFindingName => T("Voir le constat : {0}", Title);

    private static void OpenLink(Uri? link)
    {
        if (link is not null)
        {
            ShellLauncher.OpenUrl(link);
        }
    }

    /// <summary>Ce que la correction peut faire perdre (« À savoir : … ») ; <c>null</c> sans risque connu.</summary>
    public string? Risk { get; } = ShownText.WithSignsKept(risk);

    public bool HasRisk => !string.IsNullOrWhiteSpace(Risk);

    /// <summary>Ce qu'il faut lire avant de laisser la ligne cochée (l'avertissement de la correction). La feuille est la seule confirmation.</summary>
    public string? Warning { get; } = ShownText.WithSignsKept(warning);

    public bool HasWarning => !string.IsNullOrWhiteSpace(Warning);

    /// <summary>Quand l'effet sera complet, s'il n'est pas immédiat (après un redémarrage, par exemple).</summary>
    public string? Effect { get; } = effect;

    public bool HasEffect => !string.IsNullOrWhiteSpace(Effect);

    /// <summary>Tout ce que la ligne dit sous son titre, pour un lecteur d'écran : la raison, le gain, ce qu'il faut savoir, l'avertissement, le moment de l'effet.</summary>
    public string Help => string.Join(" ", new[] { Why, Gain, Risk, Warning, Effect }.Where(part => !string.IsNullOrWhiteSpace(part)));

    /// <summary>Coché d'avance dans la feuille de confirmation ; la personne peut décocher.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }
}

/// <summary>Une des cinq étapes du test, dite en mots simples, avec son pictogramme (fait, en cours, à venir).</summary>
public sealed class SimpleCheckStep(string label) : ObservableObject
{
    private const string DoneGlyph = "";
    private const string CurrentGlyph = "";
    private const string WaitingGlyph = "";
    private bool _isDone;
    private bool _isCurrent;

    public override string ToString() => T("{0} : {1}", Label, StateText);

    public string Label { get; } = label;

    public bool IsDone
    {
        get => _isDone;
        set
        {
            if (SetProperty(ref _isDone, value))
            {
                OnPropertyChanged(nameof(Icon));
                OnPropertyChanged(nameof(StateText));
            }
        }
    }

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (SetProperty(ref _isCurrent, value))
            {
                OnPropertyChanged(nameof(Icon));
                OnPropertyChanged(nameof(StateText));
            }
        }
    }

    public string Icon => IsDone ? DoneGlyph : IsCurrent ? CurrentGlyph : WaitingGlyph;

    /// <summary>L'état en mots, pour le lecteur d'écran (le pictogramme ne se lit pas).</summary>
    public string StateText => IsDone ? T("Fait") : IsCurrent ? T("En cours") : T("À venir");
}

/// <summary>
/// Modèle de l'écran simple (« Tester mon PC », le constat, Réparer ou Optimiser). Il ne lance rien lui-même : le test, l'arrêt, la
/// préparation et l'application des corrections, l'annulation et l'ouverture des autres écrans passent par les actions que
/// <c>MainViewModel</c> branche (<see cref="StartTest"/>, <see cref="Prepare"/>, <see cref="Apply"/>…). Rien n'est appliqué sans le
/// bouton « Réparer maintenant » ou « Optimiser maintenant », puis la confirmation habituelle de MAUS.
/// </summary>
public sealed class SimpleHomeViewModel : ObservableObject
{
    /// <summary>Lignes montrées sur une carte avant « … et {0} autres ».</summary>
    public const int PreviewCount = 3;

    /// <summary>Au-delà, la liste de ce qui a été changé reste repliée sur l'écran de fin ; les échecs, eux, sont toujours dits au-dessus.</summary>
    public const int DoneChangedOpenUpTo = 5;

    private const string WrongGlyph = "";
    private const string FineGlyph = "";

    private SimpleStep _step = SimpleStep.Ready;
    private DateTimeOffset? _lastTest;
    private DateTimeOffset? _lastFix;
    private string? _restartNote;
    private bool _windowsWaitsForRestart;
    private bool _moreToolsShown;
    private double _progress;
    private string _verdict = string.Empty;
    private string _verdictIcon = FineGlyph;
    private string? _fineText;
    private string? _notCheckedText;
    private string? _doItYourselfText;
    private string? _doItYourselfShareText;
    private string? _wantedNote;
    private IReadOnlyList<string> _weeklyProblems = [];
    private string _weeklyProblemsTitle = string.Empty;
    private string _scoreText = string.Empty;
    private int? _scoreValue;
    private bool _isVerdictWrong;
    private bool _isVerdictRed;
    private SimpleFamily _confirmFamily;
    private SimpleFamily _doneFamily;
    private int _repairFixCount;
    private int _optimizeFixCount;
    private int _doneCount;
    private int _failedCount;
    private int _leftOutCount;
    private int _noEffectCount;
    private bool _isDoneVerified = true;
    private ChangeEffect _doneEffect;
    private IReadOnlyList<string> _doneDetails = [];
    private IReadOnlyList<string> _doneChanged = [];
    private bool _doneChangedOpen;
    private bool _canUndo;
    private bool _needsPermission = true;
    private bool _canStop;
    private bool _canAskPermission = true;
    private string _workingText = string.Empty;
    private string? _workingDetail;
    private string? _waitingText;
    private string? _notice;
    private string? _stepNotice;
    private bool _mustRestartExplorer;

    public SimpleHomeViewModel()
    {
        CheckSteps = new ObservableCollection<SimpleCheckStep>(StepLabels().Select(label => new SimpleCheckStep(label)));
        StartTestCommand = new AsyncCommand(() => Run(StartTest));
        StopTestCommand = new AsyncCommand(() => Run(StopTest));
        CheckRestCommand = new AsyncCommand(() => Run(CheckRest));
        RepairCommand = new AsyncCommand(() => PrepareAsync(SimpleFamily.Repair));
        OptimizeCommand = new AsyncCommand(() => PrepareAsync(SimpleFamily.Optimize));
        NotNowCommand = new AsyncCommand(() => Step = SimpleStep.Results);
        ConfirmCommand = new AsyncCommand(ConfirmAsync);
        RetestCommand = new AsyncCommand(() => Run(StartTest));
        UndoCommand = new AsyncCommand(() => Run(Undo));
        SeeRemainingCommand = new AsyncCommand(() => Run(SeeRemaining));
        SaveReportCommand = new AsyncCommand(() => Run(SaveReport));
        ShowSavedReportCommand = new AsyncCommand(() => Run(ShowSavedReport));
        RestartExplorerCommand = new AsyncCommand(() => Run(RestartExplorer));
        RestartPcCommand = new AsyncCommand(() => Run(RestartPc));
        SeeDetailsCommand = new AsyncCommand(() => Run(SeeDetails));
        SeeHistoryCommand = new AsyncCommand(() => Run(SeeHistory));
        MoreToolsCommand = new AsyncCommand(() => Run(MoreTools));
        SymptomsCommand = new AsyncCommand(() => Run(Symptoms));
        DoItYourselfCommand = new AsyncCommand(() => Step = SimpleStep.DoItYourself);
        BackCommand = new AsyncCommand(() => Step = SimpleStep.Results);
    }

    // Textes fixes (XAML : {x:Static vm:SimpleHomeViewModel.Nom}).
    public static string HelloText => T("Bonjour");

    public static string QuestionText => T("On vérifie votre PC ?");

    public static string PromiseText => T("Environ une minute, sans rien changer.");

    /// <summary>Pas « rien n'est envoyé » : le test interroge Windows Update et winget (voir PRIVACY). Ce qui reste sur le PC, ce sont les résultats.</summary>
    public static string PrivacyText => T("Vos résultats restent sur votre PC.");

    public static string TestButtonText => T("Tester mon PC");

    public static string MoreToolsText => T("Plus d'outils");

    /// <summary>Mène à la page où les corrections s'annulent ; il n'annule rien lui-même.</summary>
    public static string SeeHistoryText => T("Voir l'Historique");

    /// <summary>Le chemin vers « Que se passe-t-il ? », la liste des symptômes, qui se trouve plus bas que l'écran.</summary>
    public static string SymptomsText => T("Un souci précis ?");

    /// <summary>Après un premier test : l'invitation à ouvrir le reste de MAUS, à la place du petit bouton « Plus d'outils ».</summary>
    public static string GoFurtherTitle => T("Envie d'aller plus loin ?");

    public static string GoFurtherText => T("Le reste de MAUS est juste là : réponses à un souci précis, corrections une par une, tests du matériel, benchmark, suivi de votre PC.");

    public static string LookingText => T("MAUS regarde votre PC…");

    public static string NothingChangedText => T("Le test ne change aucun réglage.");

    /// <summary>Trois minutes : le délai laissé au module des mises à jour (<c>WindowsUpdateModule.Timeout</c>).</summary>
    public static string WindowsUpdateWaitText => T("MAUS attend la réponse de Windows Update : cela peut prendre jusqu'à trois minutes.");

    public static string StopText => T("Arrêter");

    /// <summary>Le titre de la carte et son nombre de lignes : la carte n'en montre que <see cref="PreviewCount"/>.</summary>
    public string RepairHeading => T("À réparer ({0})", RepairLines.Count);

    public static string RepairSubtitle => T("Ce qui ne va pas");

    public string OptimizeHeading => T("À optimiser ({0})", OptimizeLines.Count);

    public static string OptimizeSubtitle => T("Ça marche, mais ça peut aller un peu mieux");

    public static string SeeDetailsText => T("Voir tout le détail");

    public static string RestorePointText => ShownText.For(T("Avant, MAUS essaie de créer un point de restauration de Windows et vous prévient s'il n'y arrive pas. Ce qui est marqué « annulable » peut être défait ensuite."))!;

    /// <summary>« peut » : droits déjà ouverts, Windows ne demande rien. « modifier Windows » : la même phrase sert pour Optimiser.</summary>
    public static string PermissionText => ShownText.For(T("Windows peut vous demander l'autorisation : c'est normal, MAUS en a besoin pour modifier Windows."))!;

    /// <summary>« Certains » : d'autres points restent non vérifiés même avec l'autorisation (matériel absent, lecture impossible).</summary>
    public static string CheckRestIntro => T("Certains points ne se lisent qu'avec l'autorisation de Windows, qui peut vous être demandée. MAUS refait alors le test, sans rien modifier.");

    public static string CheckRestText => T("Vérifier aussi ces points");

    public static string NotNowText => T("Pas maintenant");

    public static string UndoableText => T("annulable");

    public static string RetestText => T("Refaire le test");

    public static string SeeRemainingText => T("Voir ce qu'il reste");

    /// <summary>Où annuler plus tard. La barre revenue, « Historique » y est déjà, et le bouton « Plus d'outils » n'est plus là.</summary>
    public string UndoLaterText => ShownText.For(MoreToolsShown
        ? T("Vous pourrez encore annuler plus tard, dans « Historique ».")
        : T("Vous pourrez encore annuler plus tard : « Plus d'outils », puis « Historique »."))!;

    public static string DoItYourselfTitle => T("À faire vous-même");

    /// <summary>Le bloc rouge du constat : les points les plus graves, déjà comptés dans la bande « À faire vous-même ». Un titre à lui, pour ne pas la répéter.</summary>
    public static string UrgentTitle => T("À faire vous-même en priorité");

    /// <summary>Pas « MAUS ne peut pas » : pour certains de ces points, une correction existe, à choisir soi-même.</summary>
    public static string DoItYourselfIntro => T("Ces points demandent votre décision ou votre geste. Voici ce que MAUS a vu, et ce que vous pouvez faire.");

    /// <summary>La bande du constat : elle annonce la liste, qui s'ouvre avec son bouton.</summary>
    public static string DoItYourselfBand => T("Ces points demandent votre décision ou votre geste. La liste dit ce que MAUS a vu, et ce que vous pouvez faire.");

    /// <summary>Sous la liste : où se trouvent la page et le bouton que citent certains conseils, la barre de gauche étant cachée ici. Sans les droits, ce bouton est gris.</summary>
    public static string DoItYourselfWhere => ShownText.For(T("Un point est normal pour vous ? « Voir tout le détail » ouvre la page Constats : le bouton « C'est voulu », sous ce point, dit à MAUS de ne plus le signaler tant que la situation ne change pas. S'il est grisé, cliquez d'abord sur « Toutes les fonctionnalités », en haut de la fenêtre. La page Corrections apparaît aussi dans la barre de gauche."))!;

    public static string FixExistsText => T("MAUS a une correction pour ce point. Elle n'est pas cochée d'avance : c'est à vous de décider.");

    public static string SeeFixText => T("Voir la correction");

    public static string RecheckText => T("C'est fait, vérifiez");

    public static string ReadFirstText => T("Lire avant d'agir");

    public static string ReadFirstTip => T("Ouvre la page « {0} » : ce qu'il faut lire avant d'agir y est écrit en haut de ce point.", DoItYourselfTitle);

    public static string RecheckTip => T("MAUS relit ce point sans refaire tout le test, ne change rien, et dit en une phrase ce qu'il voit.");

    public static string BackText => T("Retour");

    // Actions branchées sur MainViewModel. Sans elles, les boutons ne font rien : jamais de correction appliquée d'ici.
    public Func<Task>? StartTest { get; set; }

    public Func<Task>? StopTest { get; set; }

    /// <summary>« Vérifier aussi ces points » : droits, puis test avec droits ; rien n'est appliqué.</summary>
    public Func<Task>? CheckRest { get; set; }

    /// <summary>« Réparer » ou « Optimiser » : droits, test avec droits, puis <see cref="OpenConfirm"/> avec les corrections prêtes.</summary>
    public Func<SimpleFamily, Task>? Prepare { get; set; }

    /// <summary>« Voir le constat » : la page Constats, sur le module de la ligne.</summary>
    public Func<SimpleLine, Task>? SeeFinding { get; set; }

    /// <summary>Applique les lignes cochées de la famille, par le chemin habituel (point de restauration, confirmations du moteur).</summary>
    public Func<SimpleFamily, IReadOnlyList<SimpleRow>, Task>? Apply { get; set; }

    public Func<Task>? Undo { get; set; }

    /// <summary>« Voir ce qu'il reste » : le constat de l'audit de vérification, sans refaire de test.</summary>
    public Func<Task>? SeeRemaining { get; set; }

    /// <summary>« Enregistrer le rapport » : le même qu'ailleurs dans MAUS ; la réponse vient dans <see cref="Notice"/>.</summary>
    public Func<Task>? SaveReport { get; set; }

    /// <summary>« Afficher dans le dossier », à côté de la réponse « Rapport enregistré ».</summary>
    public Func<Task>? ShowSavedReport { get; set; }

    public Func<Task>? RestartExplorer { get; set; }

    public Func<Task>? RestartPc { get; set; }

    /// <summary>Le bouton de l'outil d'un point à faire soi-même ; <c>null</c> pour un point sans outil.</summary>
    public Func<Finding, SimpleTool?>? ToolOf { get; set; }

    public Func<Task>? SeeDetails { get; set; }

    /// <summary>Ouvre la page Historique, où chaque correction ou chaque séance s'annule.</summary>
    public Func<Task>? SeeHistory { get; set; }

    /// <summary>« Voir la correction » : l'onglet Corrections, avec celle de ce constat cochée ; rien n'est appliqué.</summary>
    public Func<Finding, Task>? SeeFix { get; set; }

    /// <summary>« C'est fait, vérifiez » : MAUS relit le point et le dit dans le bandeau ; rien n'est modifié.</summary>
    public Func<SimpleLine, Task>? Recheck { get; set; }

    public Func<Task>? MoreTools { get; set; }

    /// <summary>« Un souci précis ? » : « Plus d'outils », et la page va à la liste des symptômes.</summary>
    public Func<Task>? Symptoms { get; set; }

    public ICommand StartTestCommand { get; }

    public ICommand StopTestCommand { get; }

    public ICommand CheckRestCommand { get; }

    public ICommand RepairCommand { get; }

    public ICommand OptimizeCommand { get; }

    public ICommand NotNowCommand { get; }

    public ICommand ConfirmCommand { get; }

    public ICommand RetestCommand { get; }

    public ICommand UndoCommand { get; }

    public ICommand SeeRemainingCommand { get; }

    public ICommand SaveReportCommand { get; }

    public ICommand ShowSavedReportCommand { get; }

    public ICommand RestartExplorerCommand { get; }

    public ICommand RestartPcCommand { get; }

    public ICommand SeeDetailsCommand { get; }

    public ICommand SeeHistoryCommand { get; }

    public ICommand MoreToolsCommand { get; }

    public ICommand SymptomsCommand { get; }

    public ICommand DoItYourselfCommand { get; }

    public ICommand BackCommand { get; }

    public SimpleStep Step
    {
        get => _step;
        set
        {
            if (SetProperty(ref _step, value))
            {
                EndStepNotice();
                Refresh(nameof(IsReady), nameof(ShowSymptomsOnReady), nameof(ShowLastFix), nameof(ShowRestartNote), nameof(IsTesting), nameof(IsResults), nameof(IsConfirm), nameof(IsWorking), nameof(IsDone), nameof(IsDoItYourself), nameof(ShowStop), nameof(ShowConfetti),
                    nameof(ShowGoFurther), nameof(ShowSmallMoreTools), nameof(ShowWeeklyProblems), nameof(ShowRestartPcInNotice));
            }
        }
    }

    public bool IsReady => Step == SimpleStep.Ready;

    public bool IsTesting => Step == SimpleStep.Testing;

    public bool IsResults => Step == SimpleStep.Results;

    public bool IsConfirm => Step == SimpleStep.Confirm;

    public bool IsWorking => Step == SimpleStep.Working;

    public bool IsDone => Step == SimpleStep.Done;

    public bool IsDoItYourself => Step == SimpleStep.DoItYourself;

    /// <summary>
    /// Ce que le lecteur d'écran dit en arrivant sur l'étape, en une seule annonce : ce que les autres lisent d'un coup d'œil, jamais les
    /// lignes une à une. <c>null</c> quand le bouton ou le titre qui reçoit le clavier le dit déjà.
    /// </summary>
    public string? StepAnnouncement => Step switch
    {
        SimpleStep.Testing => LookingText,
        SimpleStep.Confirm => Announcer.Join(ConfirmTitle),
        SimpleStep.Working => Announcer.Join(WorkingText, WorkingDetail),
        SimpleStep.Done => Announcer.Join(
            DoneTitle,
            DoneText,
            HasFailed ? FailedText : null,
            _noEffectCount > 0 ? MainViewModel.NoEffectText(_noEffectCount) : null,
            _isDoneVerified ? null : MainViewModel.VerificationFailedText,
            DoneEffectText),
        _ => null,
    };

    public DateTimeOffset? LastTest
    {
        get => _lastTest;
        set
        {
            if (SetProperty(ref _lastTest, value))
            {
                Refresh(nameof(LastTestText), nameof(ShowSymptomsOnReady), nameof(ShowGoFurther), nameof(ShowSmallMoreTools));
            }
        }
    }

    /// <summary>
    /// Fin des dernières corrections faites avec MAUS et pas encore toutes annulées, d'après ce que MAUS en a gardé ; <c>null</c> sinon.
    /// Le journal reste la seule source de ce qui s'annule : cette date ne sert qu'à retrouver la page qui le montre.
    /// </summary>
    public DateTimeOffset? LastFix
    {
        get => _lastFix;
        set
        {
            if (SetProperty(ref _lastFix, value))
            {
                Refresh(nameof(LastFixText), nameof(ShowLastFix));
            }
        }
    }

    /// <summary>
    /// Début de corrections que l'arrêt de MAUS ou du PC a coupées, tant que le journal n'a pas dit lesquelles sont faites ; <c>null</c> sinon.
    /// </summary>
    public DateTimeOffset? FixesCutAt
    {
        get => _fixesCutAt;
        set
        {
            if (SetProperty(ref _fixesCutAt, value))
            {
                Refresh(nameof(LastFixText), nameof(ShowLastFix));
            }
        }
    }

    private DateTimeOffset? _fixesCutAt;

    public string LastFixText => FixesCutAt is { } cut ? T("Corrections interrompues : {0:g}", cut.LocalDateTime)
        : LastFix is { } at ? T("Dernières corrections : {0:g}", at.LocalDateTime) : string.Empty;

    /// <summary>Accueil seulement : le lendemain d'une correction, le chemin vers l'Historique n'est plus sous les yeux.</summary>
    public bool ShowLastFix => IsReady && (FixesCutAt ?? LastFix) is not null;

    /// <summary>
    /// Des corrections, des annulations ou une réparation de Windows attendent encore un redémarrage du PC, peut-être demandé avant que MAUS se
    /// ferme ; <c>null</c> sinon.
    /// Sur l'accueil et sur le constat, qui peut ne pas dire l'effet réel ; l'écran de fin d'une réparation le dit déjà.
    /// </summary>
    public string? RestartNote
    {
        get => _restartNote;
        set
        {
            if (SetProperty(ref _restartNote, value))
            {
                Refresh(nameof(ShowRestartNote), nameof(MustRestartPc));
            }
        }
    }

    /// <summary>La dernière réponse de « C'est fait, vérifiez » dit que Windows attend un redémarrage. Faux dès qu'un test ou un travail commence.</summary>
    public bool WindowsWaitsForRestart
    {
        get => _windowsWaitsForRestart;
        set
        {
            if (SetProperty(ref _windowsWaitsForRestart, value))
            {
                Refresh(nameof(MustRestartPc), nameof(ShowRestartPcInNotice));
            }
        }
    }

    /// <summary>« Redémarrer le PC » : sur l'accueil, le constat et la fin d'une réparation, tant que ce redémarrage est attendu.</summary>
    public bool MustRestartPc => RestartNote is not null || WindowsWaitsForRestart;

    /// <summary>« À faire vous-même » n'a pas ce bouton en bas de sa liste, souvent longue : il est dans le bandeau, à côté de cette réponse.</summary>
    public bool ShowRestartPcInNotice => IsDoItYourself && WindowsWaitsForRestart;

    /// <summary>Après « Voir ce qu'il reste », le bandeau le demande déjà : une seule fois par écran.</summary>
    public bool ShowRestartNote => RestartNote is not null
        && (IsReady || (IsResults && !(DoneEffect == ChangeEffect.Restart && Notice?.Contains(DoneEffectText!, StringComparison.Ordinal) == true)));

    /// <summary>PC déjà testé : « Un souci précis ? » se montre aussi sur l'accueil. Avant, rien ne détourne de « Tester mon PC ».</summary>
    public bool ShowSymptomsOnReady => IsReady && LastTest is not null;

    /// <summary>La barre de gauche est déjà revenue (« Plus d'outils » a été cliqué) : il n'y a plus rien à proposer.</summary>
    public bool MoreToolsShown
    {
        get => _moreToolsShown;
        set
        {
            if (SetProperty(ref _moreToolsShown, value))
            {
                Refresh(nameof(ShowGoFurther), nameof(ShowSmallMoreTools), nameof(UndoLaterText));
            }
        }
    }

    /// <summary>
    /// L'invitation « Envie d'aller plus loin ? » : dès qu'un premier test a été fait (accueil d'un PC déjà testé, constat où MAUS
    /// n'a plus rien à faire seul, fin d'une réparation). Tant qu'il reste à réparer ou à optimiser, rien ne détourne de ces boutons ;
    /// ni d'un problème à régler soi-même (<see cref="HasUrgent"/>).
    /// </summary>
    public bool ShowGoFurther => !MoreToolsShown && ((IsReady && LastTest is not null) || (IsResults && !ShowFixActions && !HasUrgent) || IsDone);

    /// <summary>Le petit bouton « Plus d'outils » de l'accueil et du constat : là où l'invitation n'est pas montrée, tant que la barre n'est pas revenue.</summary>
    public bool ShowSmallMoreTools => !MoreToolsShown && !ShowGoFurther;

    /// <summary>
    /// Les problèmes de l'audit de la semaine, quand aucun test n'a été fait depuis : c'est ici que mène « Ouvrir MAUS » de son alerte. Vide sinon.
    /// </summary>
    public IReadOnlyList<string> WeeklyProblems
    {
        get => _weeklyProblems;
        set
        {
            if (SetProperty(ref _weeklyProblems, value))
            {
                Refresh(nameof(HasWeeklyProblems), nameof(ShowWeeklyProblems), nameof(WeeklyProblemsPreview), nameof(HasWeeklyProblemsMore), nameof(WeeklyProblemsMoreText));
            }
        }
    }

    public bool HasWeeklyProblems => WeeklyProblems.Count > 0;

    /// <summary>
    /// Sur l'accueil, et au-dessus de ce qui est plus ancien que cet audit (MAUS resté ouvert sur un constat, « À faire vous-même » ou l'écran
    /// de fin) ; jamais pendant un travail ou une question.
    /// </summary>
    public bool ShowWeeklyProblems => HasWeeklyProblems && (IsReady || IsResults || IsDone || IsDoItYourself);

    public IEnumerable<string> WeeklyProblemsPreview => WeeklyProblems.Take(PreviewCount);

    /// <summary>« Dernier audit : audit de la semaine du… » : daté, jamais présenté comme l'état actuel.</summary>
    public string WeeklyProblemsTitle
    {
        get => _weeklyProblemsTitle;
        set => SetProperty(ref _weeklyProblemsTitle, value);
    }

    public static string WeeklyProblemsIntro => T("Ce jour-là, MAUS a trouvé ceci. Testez votre PC pour voir où il en est maintenant.");

    public bool HasWeeklyProblemsMore => WeeklyProblems.Count > PreviewCount;

    public string WeeklyProblemsMoreText => More(WeeklyProblems.Count - PreviewCount);

    public string LastTestText => LastTest is { } at ? T("Dernier test : {0:g}", at.LocalDateTime) : T("Dernier test : jamais");

    /// <summary>Une phrase à dire en haut de l'écran (droits refusés, rien n'a été changé, test arrêté…) ; <c>null</c> sinon.</summary>
    public string? Notice
    {
        get => _stepNotice ?? _notice;
        set => SetNotice(string.IsNullOrWhiteSpace(value) ? null : value, passing: null);
    }

    public bool HasNotice => Notice is not null;

    /// <summary>La phrase du bandeau, sans celle qui ne fait que passer (<see cref="SayDuringStep"/>) : elle revient après elle.</summary>
    public string? LastingNotice => _notice;

    /// <summary>Le bandeau montre une phrase qui ne fait que passer.</summary>
    public bool HasStepNotice => _stepNotice is not null;

    /// <summary>
    /// Une phrase qui ne vaut que pour l'étape en cours (« Attendez la fin… ») : elle part avec elle, ou avec <see cref="EndStepNotice"/>, et
    /// rend la place à la phrase qu'elle couvrait.
    /// </summary>
    public void SayDuringStep(string text) => SetNotice(_notice, passing: text);

    public void EndStepNotice() => SetNotice(_notice, passing: null);

    private void SetNotice(string? lasting, string? passing)
    {
        var shown = Notice;
        _hasSavedReport &= lasting == _notice;
        (_notice, _stepNotice) = (lasting, passing);
        if (Notice != shown)
        {
            Refresh(nameof(Notice), nameof(HasNotice), nameof(HasSavedReport), nameof(ShowRestartNote));
        }
    }

    private bool _hasSavedReport;

    /// <summary>Le bandeau dit où est le rapport : le bouton qui le montre va avec cette phrase, et part avec elle.</summary>
    public bool HasSavedReport
    {
        get => _hasSavedReport && !HasStepNotice;
        set
        {
            _hasSavedReport = value;
            Refresh(nameof(HasSavedReport));
        }
    }

    // Pendant le test.
    public ObservableCollection<SimpleCheckStep> CheckSteps { get; }

    /// <summary>De 0 à 100, pour l'anneau.</summary>
    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    /// <summary>Le test en cours peut être arrêté (il se fait sans droits).</summary>
    public bool CanStop
    {
        get => _canStop;
        set
        {
            if (SetProperty(ref _canStop, value))
            {
                OnPropertyChanged(nameof(ShowStop));
            }
        }
    }

    public bool ShowStop => IsTesting && CanStop;

    /// <summary>
    /// Pourquoi l'anneau n'avance plus, quand il ne reste qu'une réponse à attendre ; <c>null</c> sinon. À part de <see cref="WorkingDetail"/> :
    /// pendant une réparation, l'étape en cours reste écrite.
    /// </summary>
    public string? WaitingText
    {
        get => _waitingText;
        set
        {
            if (SetProperty(ref _waitingText, value))
            {
                Refresh(nameof(HasWaitingText), nameof(TestingNote));
            }
        }
    }

    public bool HasWaitingText => WaitingText is not null;

    /// <summary>Sous les étapes du test.</summary>
    public string TestingNote => WaitingText ?? NothingChangedText;

    // Le constat.
    public ObservableCollection<SimpleRow> RepairLines { get; } = [];

    public ObservableCollection<SimpleRow> OptimizeLines { get; } = [];

    public ObservableCollection<SimpleRow> DoItYourselfLines { get; } = [];

    /// <summary>
    /// Les problèmes (en rouge) que MAUS ne corrige pas seul, un disque défaillant par exemple : montrés avant les cartes. Ce sont
    /// des lignes de <see cref="DoItYourselfLines"/>, déjà comptées avec elles.
    /// </summary>
    public ObservableCollection<SimpleRow> UrgentLines { get; } = [];

    public IEnumerable<SimpleRow> RepairPreview => RepairLines.Take(PreviewCount);

    public IEnumerable<SimpleRow> OptimizePreview => OptimizeLines.Take(PreviewCount);

    public IEnumerable<SimpleRow> UrgentPreview => UrgentLines.Take(PreviewCount);

    public bool HasUrgent => UrgentLines.Count > 0;

    public bool HasUrgentMore => UrgentLines.Count > PreviewCount;

    public string UrgentMoreText => More(UrgentLines.Count - PreviewCount);

    public bool HasRepair => RepairLines.Count > 0;

    public bool HasOptimize => OptimizeLines.Count > 0;

    public bool HasRepairMore => RepairLines.Count > PreviewCount;

    public bool HasOptimizeMore => OptimizeLines.Count > PreviewCount;

    public string RepairMoreText => More(RepairLines.Count - PreviewCount);

    public string OptimizeMoreText => More(OptimizeLines.Count - PreviewCount);

    /// <summary>
    /// Le titre de la feuille que ce bouton ouvre, avec le même nombre : des corrections, un point pouvant en demander plusieurs. Avant
    /// l'autorisation, ce nombre n'est pas connu : il n'est donné qu'une fois la liste exacte prête.
    /// </summary>
    public string RepairButtonText => IsEstimate || _repairFixCount == 0 ? T("Réparer") : SheetTitle(SimpleFamily.Repair, _repairFixCount);

    public string OptimizeButtonText => IsEstimate || _optimizeFixCount == 0 ? T("Optimiser") : SheetTitle(SimpleFamily.Optimize, _optimizeFixCount);

    /// <summary>
    /// Les cartes viennent d'un test sans droits : MAUS les range d'après l'indication « corrigeable » des constats, sans avoir pu
    /// préparer les corrections. La liste exacte vient après l'autorisation (la feuille de confirmation).
    /// </summary>
    public bool IsEstimate { get; private set; }

    public static string EstimateText => T("Cette liste est une première estimation : après l'autorisation, MAUS refait le test et vous montre exactement ce qu'il peut faire seul.");

    public bool ShowEstimateNote => IsEstimate && ShowFixActions;

    public bool HasDoItYourself => DoItYourselfLines.Count > 0;

    public string? DoItYourselfText => _doItYourselfText;

    /// <summary>Ce que ces points pèsent dans le total du titre (<see cref="SimpleVerdict.DoItYourselfShareText"/>).</summary>
    public string? DoItYourselfShareText => _doItYourselfShareText;

    public bool HasDoItYourselfShareText => _doItYourselfShareText is not null;

    /// <summary>Des points sont marqués « voulu » : combien ne comptent pas, ou, après un test sans droits, pourquoi ils reviennent dans les listes ; <c>null</c> sinon.</summary>
    public string? WantedNote
    {
        get => _wantedNote;
        set
        {
            if (SetProperty(ref _wantedNote, value))
            {
                OnPropertyChanged(nameof(HasWantedNote));
            }
        }
    }

    public bool HasWantedNote => WantedNote is not null;

    public string? FineText => _fineText;

    public bool HasFineText => _fineText is not null;

    /// <summary>Ce qui n'a pas pu être vérifié : dit à côté du verdict, pour que « va bien » ne promette pas plus que le test.</summary>
    public string? NotCheckedText => _notCheckedText;

    public bool HasNotCheckedText => _notCheckedText is not null;

    /// <summary>MAUS peut demander les droits sur ce PC ; faux sur un PC géré par une organisation, ou si cela n'a pas pu être lu.</summary>
    public bool CanAskPermission
    {
        get => _canAskPermission;
        set
        {
            if (SetProperty(ref _canAskPermission, value))
            {
                OnPropertyChanged(nameof(ShowCheckRest));
            }
        }
    }

    /// <summary>
    /// Test sans droits, des points non vérifiés et plus rien à réparer ni à optimiser : le bouton pour finir la vérification. Sinon,
    /// « Réparer » et « Optimiser » refont déjà le test avec les droits.
    /// </summary>
    public bool ShowCheckRest => IsEstimate && HasNotCheckedText && !ShowFixActions && CanAskPermission;

    /// <summary>Le score reste, en petit.</summary>
    public string ScoreText => _scoreText;

    public bool HasScore => _scoreText.Length > 0;

    /// <summary>Le score en nombre, pour le petit anneau (sur 100) ; absent sans score.</summary>
    public double ScoreValue => _scoreValue ?? 0;

    /// <summary>Le score en entier, pour la couleur de l'anneau (vert, or, rouge) ; -1 sans score.</summary>
    public int ScoreForColor => _scoreValue ?? -1;

    public string ScoreNumber => _scoreValue is { } score ? score.ToString(Culture) : string.Empty;

    public bool HasScoreRing => _scoreValue is not null;

    /// <summary>Quelque chose ne va pas (le rond du verdict est doré, ou rouge avec <see cref="IsVerdictRed"/>, sinon vert ; son pictogramme le dit aussi).</summary>
    public bool IsVerdictWrong => _isVerdictWrong;

    /// <summary>Au moins un point est un problème : le rond est rouge, comme ce point sur la page Constats.</summary>
    public bool IsVerdictRed => _isVerdictRed;

    /// <summary>
    /// Le verdict, calculé par <see cref="SimpleVerdict"/> : « Votre PC va bien » seulement si tout a été vérifié et si aucun Problème ni
    /// À surveiller n'a été vu, même parmi ce qui est à faire soi-même.
    /// </summary>
    public string Verdict => _verdict;

    /// <summary>Pictogramme du verdict : la couleur n'est jamais le seul signal.</summary>
    public string VerdictIcon => _verdictIcon;

    /// <summary>Annonce de l'autorisation de Windows, avant le clic sur « Réparer » : c'est là qu'elle viendra.</summary>
    public bool NeedsPermission
    {
        get => _needsPermission;
        set
        {
            if (SetProperty(ref _needsPermission, value))
            {
                OnPropertyChanged(nameof(ShowUnsignedNote));
            }
        }
    }

    /// <summary>Copie hors Store, pas encore signée : la fenêtre de Windows affichera « Éditeur : Inconnu ». <c>null</c> sinon.</summary>
    public string? UnsignedNote { get; init; }

    public bool ShowUnsignedNote => NeedsPermission && UnsignedNote is not null;

    public bool ShowFixActions => HasRepair || HasOptimize;

    // La feuille de confirmation.
    public SimpleFamily ConfirmFamily
    {
        get => _confirmFamily;
        private set => SetProperty(ref _confirmFamily, value);
    }

    public ObservableCollection<SimpleRow> ConfirmLines { get; } = [];

    /// <summary>Le rappel légal des corrections : la feuille est la seule confirmation, elle le porte donc.</summary>
    public static string ChangeReminderText => ShownText.For(Maus.Core.Legal.Disclaimer.ChangeReminder)!;

    /// <summary>À dire avant d'appliquer quand une correction pose une stratégie de Windows ; <c>null</c> sinon.</summary>
    public string? ConfirmPolicyNotice { get; private set; }

    public bool HasConfirmPolicyNotice => !string.IsNullOrWhiteSpace(ConfirmPolicyNotice);

    /// <summary>Droits venus d'un autre compte : pourquoi la feuille ne propose aucun réglage du profil ; <c>null</c> sinon.</summary>
    public string? ConfirmAccountNotice { get; private set; }

    public bool HasConfirmAccountNotice => !string.IsNullOrWhiteSpace(ConfirmAccountNotice);

    public int ConfirmCheckedCount => ConfirmChosen().Count;

    /// <summary>Les lignes cochées, sans une correction qui n'en accompagne aucune autre (<see cref="FollowingChanges"/>).</summary>
    private List<SimpleRow> ConfirmChosen() => FollowingChanges.Kept(ConfirmLines.Where(line => line.IsChecked), ChangeOf);

    private static PlannedChange? ChangeOf(SimpleRow row) => (row.Tag as SimpleRepairChoice)?.Change;

    public string ConfirmTitle => SheetTitle(ConfirmFamily, ConfirmCheckedCount);

    /// <summary>« Faire 2 réparations » : la feuille compte des corrections, comme l'écran de fin (« 2 réparations faites »), pas les points des cartes.</summary>
    internal static string SheetTitle(SimpleFamily family, int fixes) => family == SimpleFamily.Repair
        ? Plural(fixes, T("Faire {0} réparation"), T("Faire {0} réparations"))
        : Plural(fixes, T("Faire {0} optimisation"), T("Faire {0} optimisations"));

    /// <summary>
    /// Sous le titre, quand la feuille s'est ouverte avec plus de corrections que la carte n'a de lignes : la carte compte des points, la
    /// feuille des corrections. Décocher une ligne n'y change rien.
    /// </summary>
    public bool HasSeveralFixesPerPoint { get; private set; }

    public static string SeveralFixesPerPointText => T("Un même point peut demander plusieurs corrections.");

    public string ConfirmButtonText => ConfirmFamily == SimpleFamily.Repair ? T("Réparer maintenant") : T("Optimiser maintenant");

    public bool CanConfirm => ConfirmCheckedCount > 0;

    // Le travail.
    public string WorkingText => _workingText;

    /// <summary>L'étape du travail en cours, sous le titre ; <c>null</c> tant qu'il n'y a rien à ajouter.</summary>
    public string? WorkingDetail
    {
        get => _workingDetail;
        set
        {
            if (SetProperty(ref _workingDetail, value))
            {
                OnPropertyChanged(nameof(HasWorkingDetail));
            }
        }
    }

    public bool HasWorkingDetail => WorkingDetail is not null;

    // La fin.
    public int DoneCount => _doneCount;

    public int FailedCount => _failedCount;

    /// <summary>« C'est fait » seulement si tout a réussi ; sinon « C'est terminé ».</summary>
    public string DoneTitle => IsDoneGood ? T("C'est fait") : T("C'est terminé");

    public string DoneText => (_doneFamily == SimpleFamily.Repair
        ? Plural(DoneCount, T("{0} réparation faite."), T("{0} réparations faites."))
        : Plural(DoneCount, T("{0} optimisation faite."), T("{0} optimisations faites.")))
        + (_leftOutCount > 0 ? Environment.NewLine + LeftOutText(_leftOutCount) : string.Empty);

    /// <summary>Corrections choisies que MAUS ne proposait plus au moment d'appliquer : ni faites, ni en échec, mais dites.</summary>
    internal static string LeftOutText(int count) =>
        Plural(count, T("{0} correction n'a pas été appliquée : le nouveau contrôle ne la propose plus."), T("{0} corrections n'ont pas été appliquées : le nouveau contrôle ne les propose plus."));

    public string FailedText => _doneFamily == SimpleFamily.Repair
        ? Plural(FailedCount, T("{0} réparation n'a pas pu être faite."), T("{0} réparations n'ont pas pu être faites."))
        : Plural(FailedCount, T("{0} optimisation n'a pas pu être faite."), T("{0} optimisations n'ont pas pu être faites."));

    public bool HasFailed => FailedCount > 0;

    /// <summary>
    /// Tout a réussi : la coche verte ; sinon le point d'exclamation (jamais une coche sur un échec, une correction sans effet ou un audit
    /// de vérification raté). Un effet qui ne peut pas être relu, courant sur Windows Famille, n'enlève pas la coche.
    /// </summary>
    public bool IsDoneGood => _failedCount == 0 && _noEffectCount == 0 && _isDoneVerified && _doneCount > 0;

    /// <summary>Ce qui n'a pas marché, une ligne par correction avec sa raison ; vide si tout a réussi.</summary>
    public IReadOnlyList<string> DoneDetails => _doneDetails;

    public bool HasDoneDetails => _doneDetails.Count > 0;

    /// <summary>
    /// Ce que MAUS a changé, une ligne par correction : la même liste que le nombre « {0} réparations faites » (ni en échec, ni sans effet,
    /// ni déjà en place). Chaque ligne dit ce qui a été fait, sans dire si cela a été vérifié.
    /// </summary>
    public IReadOnlyList<string> DoneChanged => _doneChanged;

    public bool HasDoneChanged => _doneChanged.Count > 0;

    public string DoneChangedHeading => T("Ce que MAUS a changé ({0})", _doneChanged.Count);

    /// <summary>La liste est dépliée jusqu'à <see cref="DoneChangedOpenUpTo"/> lignes, repliée au-delà ; la personne peut la replier ou la déplier.</summary>
    public bool DoneChangedOpen
    {
        get => _doneChangedOpen;
        set => SetProperty(ref _doneChangedOpen, value);
    }

    /// <summary>Ce que les corrections faites demandent encore : redémarrer le PC, rouvrir la session, redémarrer l'Explorateur.</summary>
    public ChangeEffect DoneEffect => _doneEffect;

    public string? DoneEffectText => MainViewModel.EffectText(_doneEffect);

    public bool HasDoneEffect => DoneEffectText is not null;

    public bool ShowRestartExplorer => _doneEffect == ChangeEffect.ExplorerRestart;

    /// <summary>Sur le constat, où l'écran de fin n'est plus sous les yeux : des corrections attendent encore le redémarrage de l'Explorateur.</summary>
    public bool MustRestartExplorer
    {
        get => _mustRestartExplorer;
        set => SetProperty(ref _mustRestartExplorer, value);
    }

    /// <summary>L'audit de vérification a réussi : son constat est à jour, « Voir ce qu'il reste » le montre. Sinon, « Refaire le test » est le bouton principal.</summary>
    public bool CanSeeRemaining => _isDoneVerified;

    public bool MustRetest => !_isDoneVerified;

    /// <summary>Des confettis à l'arrivée sur la fin, seulement si tout a réussi ; la valeur retombe en quittant la fin.</summary>
    public bool ShowConfetti => IsDone && IsDoneGood;

    /// <summary>Une correction écrite sans effet s'annule aussi : elle compte dans le nombre.</summary>
    public string UndoText => _doneFamily == SimpleFamily.Repair
        ? Plural(_doneCount + _noEffectCount, T("Annuler cette réparation"), T("Annuler ces réparations"))
        : Plural(_doneCount + _noEffectCount, T("Annuler cette optimisation"), T("Annuler ces optimisations"));

    /// <summary>Sur le constat, où ces corrections ne sont plus sous les yeux.</summary>
    public string UndoLastText => _doneFamily == SimpleFamily.Repair ? T("Annuler les dernières réparations") : T("Annuler les dernières optimisations");

    /// <summary>Changement de langue : ces deux boutons gardent le bon mot (réparations ou optimisations).</summary>
    internal void KeepDoneFamilyOf(SimpleHomeViewModel replaced) => _doneFamily = replaced._doneFamily;

    /// <summary>Quelque chose reste à annuler dans la dernière séance faite d'ici : proposé sur l'écran de fin, puis sur le constat.</summary>
    public bool CanUndo
    {
        get => _canUndo;
        set => SetProperty(ref _canUndo, value);
    }

    /// <summary>Le test commence : les cinq étapes repartent de zéro.</summary>
    public void BeginTest(bool canStop)
    {
        Notice = null;
        WindowsWaitsForRestart = false;
        WaitingText = null;
        CanStop = canStop;
        ReportProgress([], 0);
        Step = SimpleStep.Testing;
    }

    /// <summary>
    /// Avancement : les étapes finies, dans l'ordre affiché, et le pourcentage de l'anneau. Plusieurs modules tournent en même temps : toute
    /// étape qui n'est pas finie est en cours.
    /// </summary>
    public void ReportProgress(IReadOnlyList<bool> done, double percent)
    {
        ArgumentNullException.ThrowIfNull(done);

        for (var i = 0; i < CheckSteps.Count; i++)
        {
            CheckSteps[i].IsDone = i < done.Count && done[i];
            CheckSteps[i].IsCurrent = !CheckSteps[i].IsDone;
        }

        Progress = Math.Clamp(percent, 0, 100);
    }

    /// <summary>
    /// Le constat, rangé par <see cref="SimpleVerdict"/>. Avant l'ouverture des droits, les cartes sont une estimation (indication
    /// « corrigeable » des constats) ; la feuille de confirmation, préparée après le test avec droits, donne la liste exacte.
    /// <paramref name="stay"/> : les listes sont remplies de nouveau sans changer d'étape (un choix vient d'être fait sur une autre page, ou un point vient d'être relu).
    /// </summary>
    public void ShowResults(SimpleVerdict verdict, string scoreText, DateTimeOffset at, bool estimated, int? score = null, bool stay = false)
    {
        ArgumentNullException.ThrowIfNull(verdict);

        IsEstimate = estimated;
        Fill(RepairLines, verdict.Repair.Select(line => new SimpleRow(line.Heading, CardWhy(line), tag: line)));
        Fill(OptimizeLines, verdict.Optimize.Select(line => new SimpleRow(line.Heading, CardWhy(line), tag: line)));
        _repairFixCount = verdict.RepairChanges.Count;
        _optimizeFixCount = verdict.OptimizeChanges.Count;
        Fill(DoItYourselfLines, verdict.DoItYourself.Select(ToDoRow));
        Fill(UrgentLines, verdict.DoItYourself.Where(line => line.Status == FindingStatus.Problem).Select(UrgentRow));
        _verdict = verdict.Headline;
        _verdictIcon = verdict.HasSomethingWrong ? WrongGlyph : FineGlyph;
        _fineText = verdict.FineText;
        _notCheckedText = verdict.NotCheckedText;
        _doItYourselfText = verdict.DoItYourselfText;
        _doItYourselfShareText = verdict.DoItYourselfShareText;
        _scoreText = scoreText;
        _scoreValue = score is { } value ? Math.Clamp(value, 0, 100) : null;
        _isVerdictWrong = verdict.HasSomethingWrong;
        _isVerdictRed = verdict.HasProblem;
        WaitingText = null;
        ReportProgress([.. CheckSteps.Select(_ => true)], 100);
        LastTest = at;

        // Ce constat répond à l'audit de la semaine ; s'il est plus ancien que lui, l'appelant remet la carte.
        WeeklyProblems = [];
        Refresh(nameof(RepairPreview), nameof(OptimizePreview), nameof(HasRepair), nameof(HasOptimize), nameof(HasRepairMore), nameof(HasOptimizeMore),
            nameof(RepairMoreText), nameof(OptimizeMoreText), nameof(RepairButtonText), nameof(OptimizeButtonText), nameof(HasDoItYourself),
            nameof(RepairHeading), nameof(OptimizeHeading), nameof(DoItYourselfShareText), nameof(HasDoItYourselfShareText),
            nameof(UrgentPreview), nameof(HasUrgent), nameof(HasUrgentMore), nameof(UrgentMoreText),
            nameof(DoItYourselfText), nameof(FineText), nameof(HasFineText), nameof(NotCheckedText), nameof(HasNotCheckedText), nameof(ScoreText),
            nameof(HasScore), nameof(Verdict), nameof(VerdictIcon), nameof(ShowFixActions), nameof(ShowGoFurther), nameof(ShowSmallMoreTools), nameof(IsEstimate), nameof(ShowEstimateNote), nameof(ShowCheckRest),
            nameof(ScoreValue), nameof(ScoreForColor), nameof(ScoreNumber), nameof(HasScoreRing), nameof(IsVerdictWrong), nameof(IsVerdictRed));
        if (!stay || (IsDoItYourself && !HasDoItYourself))
        {
            Step = SimpleStep.Results;
        }

        if (stay)
        {
            ListsRefilled++;
            OnPropertyChanged(nameof(ListsRefilled));
        }
    }

    /// <summary>
    /// Nombre de fois où les listes ont été refaites sans changer d'étape : la ligne dont le bouton vient d'être pressé n'existe plus, et
    /// l'écran remet le clavier sur le titre.
    /// </summary>
    public int ListsRefilled { get; private set; }

    /// <summary>Sous le titre d'une ligne de carte : l'état constaté et l'état visé quand ils lèvent un doute, puis la raison.</summary>
    private static string CardWhy(SimpleLine line) => (line.State is null ? string.Empty : line.State + Environment.NewLine) + ShownText.For(line.Why);

    /// <summary>
    /// Un problème à régler soi-même, montré avant les cartes : son état, et le conseil, limité à ses premières phrases s'il est long
    /// (sans conseil, la raison). Après un test sans droits, c'est le conseil qui dit que MAUS peut faire le changement. Quand MAUS a une
    /// correction, non cochée d'avance, la ligne le dit à la place du conseil, et son bouton « Voir la correction » est là, sous le
    /// texte ; la raison reste alors affichée sous l'état, puisque le conseil ne l'est pas. Les boutons sont une partie de ceux de la
    /// page « À faire vous-même » (<see cref="ToDoRow"/>) : la page de Windows, la page web (si son adresse est dans le conseil montré),
    /// la correction, l'outil, « C'est fait, vérifiez ». Les boutons des pages de Microsoft (numéros KB) et celui de l'encadré restent à cette page :
    /// un point avec encadré n'ouvre rien d'ici, il mène à la page qui montre l'encadré avant le conseil.
    /// </summary>
    private SimpleRow UrgentRow(SimpleLine line)
    {
        var advice = line.HasOtherFix ? FixExistsText
            : ShownText.WithShortLinks(line.Finding.Advice) is { Length: > 0 } text ? SimpleVerdict.FirstSentences(text) : ShownText.For(line.Why);

        // Le nom du site remplace l'adresse dans le texte montré : il y est, ou l'adresse est dans la partie coupée.
        var link = LinkText.FirstLink(line.Finding.Advice);
        return new SimpleRow(
            line.Title,
            string.Join(Environment.NewLine, new[]
            {
                line.State ?? (line.Finding.Current is { } current ? T("Constaté : {0}", current) : null),
                line.HasOtherFix ? ShownText.For(line.Why) : null,
            }.Where(part => !string.IsNullOrEmpty(part))),
            tag: line,
            advice: advice)
        {
            Finding = line.Finding,
            SeeFixCommand = SeeFixOf(line),
            Tool = ToolOf?.Invoke(line.Finding),
            RecheckCommand = RecheckOf(line),
            ReadFirstCommand = DoItYourselfCommand,
            LinkIsShown = !line.HasOtherFix && link is not null && advice is not null && advice.Contains(link.Host, StringComparison.Ordinal),
        };
    }

    /// <summary>Une ligne « À faire vous-même » : l'état, la raison, le conseil, et ce que la carte du constat propose d'ouvrir.</summary>
    private SimpleRow ToDoRow(SimpleLine line) => new(line.Title, CardWhy(line), tag: line, advice: ShownText.WithShortLinks(line.Finding.Advice))
    {
        Finding = line.Finding,
        SeeFixCommand = SeeFixOf(line),
        Tool = ToolOf?.Invoke(line.Finding),
        RecheckCommand = RecheckOf(line),
        SeeFindingCommand = new AsyncCommand(() => SeeFinding is null ? Task.CompletedTask : SeeFinding(line)),
    };

    /// <summary>Le bouton « Voir la correction » d'une ligne que MAUS sait corriger au choix de la personne : il ouvre la page Corrections, rien n'est appliqué.</summary>
    private AsyncCommand? SeeFixOf(SimpleLine line) => line.HasOtherFix ? new AsyncCommand(() => SeeFix is null ? Task.CompletedTask : SeeFix(line.Finding)) : null;

    /// <summary>Le bouton « C'est fait, vérifiez » d'une ligne que la personne peut avoir réglée : jamais sur un fait daté (<see cref="FindingRecheck.CanRecheck"/>).</summary>
    private AsyncCommand? RecheckOf(SimpleLine line) => FindingRecheck.CanRecheck(line.Finding) ? new AsyncCommand(() => Recheck is null ? Task.CompletedTask : Recheck(line)) : null;

    /// <summary>Travail en cours (préparation, réparation, annulation) : l'anneau, rien d'autre à cliquer.</summary>
    public void BeginWork(string text)
    {
        Notice = null;
        WindowsWaitsForRestart = false;
        _workingText = text;
        OnPropertyChanged(nameof(WorkingText));
        WorkingDetail = null;
        WaitingText = null;
        Progress = 0;
        Step = SimpleStep.Working;
    }

    /// <summary>Avancement du travail (l'audit de vérification qui suit les corrections).</summary>
    public void ReportWork(double percent) => Progress = Math.Clamp(percent, 0, 100);

    /// <summary>La fin : combien de corrections ont été faites, combien ont échoué, et si on peut les annuler.</summary>
    /// <param name="noEffect">Corrections écrites mais sans effet d'après le nouvel audit : pas comptées dans <paramref name="done"/>.</param>
    /// <param name="verified">Le nouvel audit a pu se faire.</param>
    /// <param name="effect">Ce que les corrections faites demandent encore, celles d'avant comprises.</param>
    /// <param name="details">Une ligne par correction qui n'a pas marché, avec sa raison.</param>
    /// <param name="changed">Une ligne par correction faite : celles que compte <paramref name="done"/>.</param>
    public void ShowDone(SimpleFamily family, int done, int failed, bool canUndo, int leftOut = 0, int noEffect = 0, bool verified = true,
        ChangeEffect effect = ChangeEffect.Immediate, IReadOnlyList<string>? details = null, IReadOnlyList<string>? changed = null)
    {
        _doneFamily = family;
        _doneCount = Math.Max(0, done);
        _failedCount = Math.Max(0, failed);
        _leftOutCount = Math.Max(0, leftOut);
        _noEffectCount = Math.Max(0, noEffect);
        _isDoneVerified = verified;
        _doneEffect = effect;
        _doneDetails = details ?? [];
        _doneChanged = [.. (changed ?? []).Select(line => ShownText.WithSignsKept(line)!)];
        DoneChangedOpen = _doneChanged.Count <= DoneChangedOpenUpTo;
        WaitingText = null;
        CanUndo = canUndo;
        Refresh(nameof(DoneCount), nameof(FailedCount), nameof(DoneTitle), nameof(DoneText), nameof(FailedText), nameof(HasFailed), nameof(IsDoneGood), nameof(ShowConfetti), nameof(UndoText),
            nameof(UndoLastText), nameof(DoneDetails), nameof(HasDoneDetails), nameof(DoneChanged), nameof(HasDoneChanged), nameof(DoneChangedHeading), nameof(CanSeeRemaining), nameof(MustRetest));
        RefreshDoneEffect();
        Step = SimpleStep.Done;
    }

    /// <summary>L'Explorateur a redémarré, d'ici ou d'ailleurs : l'écran de fin ne le demande plus.</summary>
    public void ExplorerRestarted()
    {
        if (ShowRestartExplorer)
        {
            _doneEffect = ChangeEffect.Immediate;
            RefreshDoneEffect();
        }
    }

    private void RefreshDoneEffect() => Refresh(nameof(DoneEffect), nameof(DoneEffectText), nameof(HasDoneEffect), nameof(ShowRestartExplorer));

    /// <summary>Retour à l'écran d'accueil (test arrêté, par exemple), avec une phrase éventuelle.</summary>
    public void Reset(string? notice = null)
    {
        Step = SimpleStep.Ready;
        Notice = notice;
    }

    /// <summary>Retour au constat, avec une phrase éventuelle (droits refusés, rien n'a été changé…).</summary>
    public void BackToResults(string? notice)
    {
        Step = HasResults ? SimpleStep.Results : SimpleStep.Ready;
        Notice = notice;
    }

    /// <summary>Un constat a déjà été montré (les cartes sont remplies, même vides).</summary>
    public bool HasResults => _verdict.Length > 0;

    /// <summary>
    /// Ouvre la feuille de confirmation : les corrections prêtes, cochées d'avance. Rien n'est appliqué. C'est la seule confirmation
    /// avant d'appliquer (décision du porteur, 12/12/2026) : elle porte donc les avertissements des corrections, le moment de leur
    /// effet, l'avis sur les stratégies de Windows (<paramref name="policyNotice"/>), sur les droits venus d'un autre compte
    /// (<paramref name="accountNotice"/>) et le rappel légal.
    /// </summary>
    public void OpenConfirm(SimpleFamily family, IEnumerable<SimpleRow> rows, string? policyNotice = null, string? accountNotice = null)
    {
        foreach (var line in ConfirmLines)
        {
            line.PropertyChanged -= OnConfirmLineChanged;
        }

        Fill(ConfirmLines, rows);
        if (ConfirmLines.Count == 0)
        {
            return;
        }

        foreach (var line in ConfirmLines)
        {
            line.PropertyChanged += OnConfirmLineChanged;
        }

        ConfirmFamily = family;
        ConfirmPolicyNotice = policyNotice;
        ConfirmAccountNotice = accountNotice;
        HasSeveralFixesPerPoint = ConfirmLines.Count > (family == SimpleFamily.Repair ? RepairLines : OptimizeLines).Count;
        Refresh(nameof(ConfirmTitle), nameof(HasSeveralFixesPerPoint), nameof(ConfirmButtonText), nameof(ConfirmCheckedCount), nameof(CanConfirm), nameof(ConfirmPolicyNotice), nameof(HasConfirmPolicyNotice),
            nameof(ConfirmAccountNotice), nameof(HasConfirmAccountNotice));
        Notice = null;
        Step = SimpleStep.Confirm;
    }

    private void OnConfirmLineChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SimpleRow.IsChecked))
        {
            if (sender is SimpleRow clicked)
            {
                FollowingChanges.Sync(ConfirmLines, clicked, ChangeOf, row => row.IsChecked, (row, isChecked) => row.IsChecked = isChecked);
            }

            Refresh(nameof(ConfirmTitle), nameof(ConfirmCheckedCount), nameof(CanConfirm));
        }
    }

    private Task PrepareAsync(SimpleFamily family) =>
        Prepare is null || (family == SimpleFamily.Repair ? RepairLines : OptimizeLines).Count == 0 ? Task.CompletedTask : Prepare(family);

    private async Task ConfirmAsync()
    {
        var chosen = ConfirmChosen();
        if (chosen.Count == 0 || Apply is null)
        {
            return;
        }

        await Apply(ConfirmFamily, chosen);
    }

    private static IEnumerable<string> StepLabels() =>
        [T("Windows et ses mises à jour"), T("Le démarrage"), T("Les disques"), T("La sécurité"), T("Le matériel")];

    private static string More(int count) => count <= 0 ? string.Empty : Plural(count, T("… et {0} autre"), T("… et {0} autres"));

    private static Task Run(Func<Task>? action) => action is null ? Task.CompletedTask : action();

    private static void Fill(ObservableCollection<SimpleRow> target, IEnumerable<SimpleRow> lines)
    {
        target.Clear();
        foreach (var line in lines)
        {
            target.Add(line);
        }
    }

    private void Refresh(params string[] names)
    {
        foreach (var name in names)
        {
            OnPropertyChanged(name);
        }
    }
}
