using System.Collections.ObjectModel;
using System.Windows.Input;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Les six moments de l'écran simple : avant, pendant et après le test, puis la confirmation, le travail et la fin.</summary>
public enum SimpleStep
{
    Ready,
    Testing,
    Results,
    Confirm,
    Working,
    Done,
}

/// <summary>Les deux familles de l'écran simple : réparer (ce qui ne va pas) et optimiser (ce qui marche mais peut aller mieux).</summary>
public enum SimpleFamily
{
    Repair,
    Optimize,
}

/// <summary>Une ligne de l'écran simple : un titre court et le « pourquoi ». <see cref="Tag"/> garde ce que le branchement veut retrouver.</summary>
public sealed class SimpleLine(string title, string why, bool undoable = false, object? tag = null) : ObservableObject
{
    private bool _isChecked = true;

    public string Title { get; } = title;

    public string Why { get; } = why;

    public bool HasWhy => !string.IsNullOrWhiteSpace(Why);

    /// <summary>Se défait d'un clic : la feuille de confirmation le dit en toutes lettres, pas seulement par une couleur.</summary>
    public bool Undoable { get; } = undoable;

    public object? Tag { get; } = tag;

    /// <summary>Coché d'avance dans la feuille de confirmation ; la personne peut décocher.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }

    public SimpleLine Copy() => new(Title, Why, Undoable, Tag);
}

/// <summary>Une des cinq étapes du test, dite en mots simples, avec son pictogramme (fait, en cours, à venir).</summary>
public sealed class SimpleCheckStep(string label) : ObservableObject
{
    private const string DoneGlyph = "";
    private const string CurrentGlyph = "";
    private const string WaitingGlyph = "";
    private bool _isDone;
    private bool _isCurrent;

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
/// Modèle de l'écran simple (« Tester mon PC », le constat, Réparer ou Optimiser). Il ne lance rien lui-même : le test, l'arrêt,
/// l'application des corrections, l'annulation et l'ouverture des autres écrans passent par les actions que <c>MainViewModel</c>
/// branchera (<see cref="StartTest"/>, <see cref="Apply"/>…). Seuls les passages entre le constat et la feuille de confirmation sont
/// faits ici, et la feuille n'applique rien sans le bouton « Réparer maintenant » ou « Optimiser maintenant ».
/// </summary>
public sealed class SimpleHomeViewModel : ObservableObject
{
    /// <summary>Lignes montrées sur une carte avant « … et {0} autres ».</summary>
    public const int PreviewCount = 3;

    private SimpleStep _step = SimpleStep.Ready;
    private DateTimeOffset? _lastTest;
    private double _progress;
    private int _doItYourselfCount;
    private int _okCount;
    private int? _score;
    private SimpleFamily _confirmFamily;
    private int _doneCount;
    private bool _canUndo;
    private bool _needsPermission = true;

    public SimpleHomeViewModel()
    {
        CheckSteps = new ObservableCollection<SimpleCheckStep>(StepLabels().Select(label => new SimpleCheckStep(label)));
        StartTestCommand = new AsyncCommand(() => Run(StartTest));
        StopTestCommand = new AsyncCommand(() => Run(StopTest));
        RepairCommand = new AsyncCommand(() => OpenConfirm(SimpleFamily.Repair));
        OptimizeCommand = new AsyncCommand(() => OpenConfirm(SimpleFamily.Optimize));
        NotNowCommand = new AsyncCommand(() => Step = SimpleStep.Results);
        ConfirmCommand = new AsyncCommand(ConfirmAsync);
        RetestCommand = new AsyncCommand(() => Run(StartTest));
        UndoCommand = new AsyncCommand(() => Run(Undo));
        SeeDetailsCommand = new AsyncCommand(() => Run(SeeDetails));
        MoreToolsCommand = new AsyncCommand(() => Run(MoreTools));
        DoItYourselfCommand = new AsyncCommand(() => Run(ShowDoItYourself));
    }

    // Textes fixes (XAML : {x:Static vm:SimpleHomeViewModel.Nom}).
    public static string HelloText => T("Bonjour");

    public static string QuestionText => T("On vérifie votre PC ?");

    public static string PromiseText => T("Une minute, sans rien changer.");

    public static string PrivacyText => T("Rien n'est envoyé sur Internet.");

    public static string TestButtonText => T("Tester mon PC");

    public static string MoreToolsText => T("Plus d'outils");

    public static string LookingText => T("Je regarde votre PC…");

    public static string NothingChangedText => T("Rien n'est modifié pendant le test.");

    public static string StopText => T("Arrêter");

    public static string RepairHeading => T("À réparer");

    public static string RepairSubtitle => T("Ce qui ne va pas");

    public static string OptimizeHeading => T("À optimiser");

    public static string OptimizeSubtitle => T("Ça marche, mais ça peut aller un peu mieux");

    public static string SeeDetailsText => T("Voir tout le détail");

    public static string RestorePointText => T("Avant, MAUS crée un point de restauration de Windows. Ce qui est marqué « annulable » se défait d'un clic.");

    public static string PermissionText => T("Windows va vous demander l'autorisation : c'est normal, MAUS en a besoin pour réparer.");

    public static string NotNowText => T("Pas maintenant");

    public static string UndoableText => T("annulable");

    public static string DoneTitle => T("C'est fait");

    public static string RetestText => T("Refaire le test");

    public static string UndoText => T("Annuler ces réparations");

    // Actions branchées ensuite sur MainViewModel. Sans elles, les boutons ne font rien : jamais de correction appliquée d'ici.
    public Func<Task>? StartTest { get; set; }

    public Func<Task>? StopTest { get; set; }

    /// <summary>Applique les lignes cochées de la famille, par le chemin existant (point de restauration, confirmations du moteur).</summary>
    public Func<SimpleFamily, IReadOnlyList<SimpleLine>, Task>? Apply { get; set; }

    public Func<Task>? Undo { get; set; }

    public Func<Task>? SeeDetails { get; set; }

    public Func<Task>? MoreTools { get; set; }

    public Func<Task>? ShowDoItYourself { get; set; }

    public ICommand StartTestCommand { get; }

    public ICommand StopTestCommand { get; }

    public ICommand RepairCommand { get; }

    public ICommand OptimizeCommand { get; }

    public ICommand NotNowCommand { get; }

    public ICommand ConfirmCommand { get; }

    public ICommand RetestCommand { get; }

    public ICommand UndoCommand { get; }

    public ICommand SeeDetailsCommand { get; }

    public ICommand MoreToolsCommand { get; }

    public ICommand DoItYourselfCommand { get; }

    public SimpleStep Step
    {
        get => _step;
        set
        {
            if (SetProperty(ref _step, value))
            {
                foreach (var name in new[] { nameof(IsReady), nameof(IsTesting), nameof(IsResults), nameof(IsConfirm), nameof(IsWorking), nameof(IsDone) })
                {
                    OnPropertyChanged(name);
                }
            }
        }
    }

    public bool IsReady => Step == SimpleStep.Ready;

    public bool IsTesting => Step == SimpleStep.Testing;

    public bool IsResults => Step == SimpleStep.Results;

    public bool IsConfirm => Step == SimpleStep.Confirm;

    public bool IsWorking => Step == SimpleStep.Working;

    public bool IsDone => Step == SimpleStep.Done;

    public DateTimeOffset? LastTest
    {
        get => _lastTest;
        set
        {
            if (SetProperty(ref _lastTest, value))
            {
                OnPropertyChanged(nameof(LastTestText));
            }
        }
    }

    public string LastTestText => LastTest is { } at ? T("Dernier test : {0:g}", at.LocalDateTime) : T("Dernier test : jamais");

    // Pendant le test.
    public ObservableCollection<SimpleCheckStep> CheckSteps { get; }

    /// <summary>De 0 à 100, pour l'anneau.</summary>
    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    // Le constat.
    public ObservableCollection<SimpleLine> RepairLines { get; } = [];

    public ObservableCollection<SimpleLine> OptimizeLines { get; } = [];

    public IEnumerable<SimpleLine> RepairPreview => RepairLines.Take(PreviewCount);

    public IEnumerable<SimpleLine> OptimizePreview => OptimizeLines.Take(PreviewCount);

    public bool HasRepair => RepairLines.Count > 0;

    public bool HasOptimize => OptimizeLines.Count > 0;

    public bool HasRepairMore => RepairLines.Count > PreviewCount;

    public bool HasOptimizeMore => OptimizeLines.Count > PreviewCount;

    public string RepairMoreText => More(RepairLines.Count - PreviewCount);

    public string OptimizeMoreText => More(OptimizeLines.Count - PreviewCount);

    public string RepairButtonText => T("Réparer ({0})", RepairLines.Count);

    public string OptimizeButtonText => T("Optimiser ({0})", OptimizeLines.Count);

    public int DoItYourselfCount => _doItYourselfCount;

    public bool HasDoItYourself => DoItYourselfCount > 0;

    public string DoItYourselfText => T("À faire vous-même : {0}, expliqué pas à pas", DoItYourselfCount);

    public int OkCount => _okCount;

    public bool HasOkCount => OkCount > 0;

    public string RestText => Plural(OkCount, T("Le reste va bien : {0} point vérifié."), T("Le reste va bien : {0} points vérifiés."));

    /// <summary>Le score reste, en petit.</summary>
    public int? Score => _score;

    public bool HasScore => Score is not null;

    public string ScoreText => Score is { } score ? T("Score : {0} sur 100.", score) : string.Empty;

    /// <summary>Le verdict en une phrase : « 3 choses à réparer, 5 à optimiser », ou « Votre PC va bien : rien à réparer. ».</summary>
    public string Verdict
    {
        get
        {
            if (RepairLines.Count == 0)
            {
                return T("Votre PC va bien : rien à réparer.");
            }

            var repair = Plural(RepairLines.Count, T("{0} chose à réparer"), T("{0} choses à réparer"));
            return OptimizeLines.Count == 0 ? repair : T("{0}, {1}", repair, T("{0} à optimiser", OptimizeLines.Count));
        }
    }

    /// <summary>Pictogramme du verdict : la couleur n'est jamais le seul signal.</summary>
    public string VerdictIcon => RepairLines.Count == 0 ? "" : "";

    // La feuille de confirmation.
    public SimpleFamily ConfirmFamily
    {
        get => _confirmFamily;
        private set => SetProperty(ref _confirmFamily, value);
    }

    public ObservableCollection<SimpleLine> ConfirmLines { get; } = [];

    public string ConfirmTitle => ConfirmFamily == SimpleFamily.Repair
        ? Plural(ConfirmLines.Count, T("Réparer {0} chose"), T("Réparer {0} choses"))
        : Plural(ConfirmLines.Count, T("Optimiser {0} chose"), T("Optimiser {0} choses"));

    public string ConfirmButtonText => ConfirmFamily == SimpleFamily.Repair ? T("Réparer maintenant") : T("Optimiser maintenant");

    /// <summary>L'autorisation de Windows n'est annoncée que si les droits ne sont pas encore ouverts.</summary>
    public bool NeedsPermission
    {
        get => _needsPermission;
        set => SetProperty(ref _needsPermission, value);
    }

    public string WorkingText => ConfirmFamily == SimpleFamily.Repair ? T("Réparation en cours…") : T("Optimisation en cours…");

    // La fin.
    public int DoneCount => _doneCount;

    public string DoneText => Plural(DoneCount, T("{0} réparation faite."), T("{0} réparations faites."));

    public bool CanUndo => _canUndo;

    /// <summary>Le test commence : les cinq étapes repartent de zéro.</summary>
    public void BeginTest()
    {
        ReportProgress(0, 0);
        Step = SimpleStep.Testing;
    }

    /// <summary>Avancement du test : l'étape en cours (0 à 4) et le pourcentage de l'anneau.</summary>
    public void ReportProgress(int currentStep, double percent)
    {
        for (var i = 0; i < CheckSteps.Count; i++)
        {
            CheckSteps[i].IsDone = i < currentStep;
            CheckSteps[i].IsCurrent = i == currentStep;
        }

        Progress = Math.Clamp(percent, 0, 100);
    }

    /// <summary>Le constat, déjà rangé (par <c>SimpleVerdict</c> au branchement).</summary>
    public void ShowResults(IEnumerable<SimpleLine> repair, IEnumerable<SimpleLine> optimize, int doItYourself, int ok, int? score, DateTimeOffset at)
    {
        Fill(RepairLines, repair);
        Fill(OptimizeLines, optimize);
        _doItYourselfCount = Math.Max(0, doItYourself);
        _okCount = Math.Max(0, ok);
        _score = score;
        ReportProgress(CheckSteps.Count, 100);
        LastTest = at;
        Refresh(nameof(RepairPreview), nameof(OptimizePreview), nameof(HasRepair), nameof(HasOptimize), nameof(HasRepairMore), nameof(HasOptimizeMore),
            nameof(RepairMoreText), nameof(OptimizeMoreText), nameof(RepairButtonText), nameof(OptimizeButtonText), nameof(DoItYourselfCount),
            nameof(HasDoItYourself), nameof(DoItYourselfText), nameof(OkCount), nameof(HasOkCount), nameof(RestText), nameof(Score), nameof(HasScore),
            nameof(ScoreText), nameof(Verdict), nameof(VerdictIcon));
        Step = SimpleStep.Results;
    }

    /// <summary>Le travail commence (après « Réparer maintenant ») : l'anneau tourne, rien d'autre à cliquer.</summary>
    public void BeginWork()
    {
        Progress = 0;
        Step = SimpleStep.Working;
    }

    /// <summary>La fin : combien de corrections ont été faites, et si on peut les annuler.</summary>
    public void ShowDone(int done, bool canUndo)
    {
        _doneCount = Math.Max(0, done);
        _canUndo = canUndo && done > 0;
        Refresh(nameof(DoneCount), nameof(DoneText), nameof(CanUndo));
        Step = SimpleStep.Done;
    }

    /// <summary>Retour à l'écran d'accueil (test arrêté, par exemple).</summary>
    public void Reset() => Step = SimpleStep.Ready;

    /// <summary>Ouvre la feuille de confirmation : toutes les lignes de la famille, cochées d'avance. Rien n'est appliqué.</summary>
    public void OpenConfirm(SimpleFamily family)
    {
        var source = family == SimpleFamily.Repair ? RepairLines : OptimizeLines;
        if (source.Count == 0)
        {
            return;
        }

        ConfirmFamily = family;
        Fill(ConfirmLines, source.Select(line => line.Copy()));
        Refresh(nameof(ConfirmTitle), nameof(ConfirmButtonText), nameof(WorkingText));
        Step = SimpleStep.Confirm;
    }

    private async Task ConfirmAsync()
    {
        var chosen = ConfirmLines.Where(line => line.IsChecked).ToList();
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

    private static void Fill(ObservableCollection<SimpleLine> target, IEnumerable<SimpleLine> lines)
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
