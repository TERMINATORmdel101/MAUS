using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Maus.App.Controls;
using Maus.Core;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>Une ligne du détail du score : points retirés, constat, gravité.</summary>
/// <param name="FindingId">Le constat de la ligne ; <c>null</c> pour celle qui compte les optimisations ensemble.</param>
public sealed record ScoreRow(string Points, string Title, string Detail, Brush Brush, string? FindingId = null)
{
    public bool HasFinding => FindingId is not null;

    public string SeeFindingName => T("Voir le constat : {0}", Title);

    public override string ToString() => Title;
}

/// <summary>« Pourquoi ce score ? » : ce qui a coûté des points, selon quelle gravité, et le barème de MAUS.</summary>
public partial class ScoreWindow : Window
{
    /// <param name="limitedNote">Audit sans droits administrateur : la phrase qui dit que le score est partiel ; avec droits, celle des contrôles non lus.</param>
    public ScoreWindow(ScoreBreakdown breakdown, string? limitedNote = null)
    {
        ArgumentNullException.ThrowIfNull(breakdown);

        InitializeComponent();
        Controls.ScreenFit.Apply(this);
        Controls.OwnedWindow.Apply(this);
        Controls.DialogLayer.Apply(this);
        ScoreValue.Text = breakdown.Score.ToString(CultureInfo.CurrentCulture);
        ScoreWord.Text = HealthScore.Describe(breakdown.Score);
        Summary.Text = breakdown.Points <= 0
            ? breakdown.IsPartial
                ? T("Aucun des constats lus ne retire de points, mais une partie du PC n'a pas pu être vérifiée (voir ci-dessous).")
                : T("Aucun constat ne retire de points : tout est conforme, simple information, indéterminé ou marqué « voulu ».")
            : breakdown.Cap is { } limit
                ? T("Les constats retirent {0} points au total, mais chaque point de plus pèse un peu moins : cela donnerait {1} sur 100. Le score est plafonné à {2} à cause d'un constat de gravité {3}.",
                    Format(breakdown.Points), HealthScore.Uncapped(breakdown.Points), limit, HealthScore.GravityName(limit == HealthScore.CriticalCap ? Severity.Critical : Severity.High))
                : breakdown.Points == 1
                    ? T("Les constats retirent 1 point au total : cela donne {0} sur 100.", breakdown.Score)
                    : T("Les constats retirent {0} points au total, mais chaque point de plus pèse un peu moins : cela donne {1} sur 100.", Format(breakdown.Points), breakdown.Score);

        var rows = breakdown.Lines
            .Select(l => new ScoreRow("−" + Format(l.Points), l.Title, T("gravité {0} · {1}", HealthScore.GravityName(l.Gravity), Place(l.FindingId)), BrushOf(l.Gravity), l.FindingId))
            .ToList();
        if (breakdown.OptimisationCount > 0)
        {
            rows.Add(new ScoreRow("−" + Format(breakdown.OptimisationPoints), breakdown.OptimisationCount == 1 ? T("1 optimisation possible") : T("{0} optimisations possibles", breakdown.OptimisationCount),
                T("gravité faible · 1 point chacune, {0} points au plus pour l'ensemble", Format(HealthScore.OptimisationCap)), BrushOf(Severity.Low)));
        }

        Rows.ItemsSource = rows;
        NothingLost.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (breakdown.Cap is { } cap)
        {
            CapNote.Text = T("Plafond : un constat de gravité {0} limite le score à {1}, même si peu de points ont été retirés.",
                HealthScore.GravityName(cap == HealthScore.CriticalCap ? Severity.Critical : Severity.High), cap);
            CapNote.Visibility = Visibility.Visible;
        }

        // Score partiel : les modules en erreur ou en délai dépassé sont nommés, avec la raison (donnée illisible = gris).
        if (string.Join(Environment.NewLine, new[] { limitedNote, HealthScore.PartialDetail(breakdown) }.OfType<string>()) is { Length: > 0 } partial)
        {
            PartialNote.Text = partial;
            PartialPanel.Visibility = Visibility.Visible;
        }

        Loaded += (_, _) => Appearance.Motion.Enter(Page, offset: 12);
    }

    /// <summary>Où trouver le constat : sa partie dans la page Constats ; en mode technicien, son identifiant.</summary>
    private static string Place(string findingId) =>
        Appearance.AppearanceManager.Current.TechnicianMode ? findingId : ModuleNames.Plain(findingId.Split('.')[0]);

    private static string Format(double points) => points.ToString("0.#", CultureInfo.CurrentCulture);

    private static SolidColorBrush BrushOf(Severity gravity) => gravity switch
    {
        Severity.Critical or Severity.High => Palette.Red,
        Severity.Medium => Palette.Gold,
        _ => Palette.Blue,
    };

    /// <summary>Le constat que la personne a demandé à voir ; la fenêtre s'est fermée pour lui laisser la place.</summary>
    internal string? FindingToShow { get; private set; }

    private void OnSeeFinding(object sender, RoutedEventArgs e)
    {
        FindingToShow = ((sender as FrameworkElement)?.DataContext as ScoreRow)?.FindingId;
        Close();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
