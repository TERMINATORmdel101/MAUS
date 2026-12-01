using System.Windows.Input;
using Maus.Core.Follow;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une ligne du bilan après montage, avec le bouton qui ouvre les constats de son module.</summary>
public sealed record AfterBuildRow(string Text, bool ToCheck, ICommand OpenFinding, string OpenLabel, string OpenName)
{
    public override string ToString() => Text;
}

/// <summary>
/// Suivi, « Bilan après montage » (0.8.7.2) : une carte que l'on ouvre soi-même, à côté de « J'ai changé une pièce ». Elle ne lit
/// rien : elle reprend les constats de l'audit de cette fenêtre (voir <see cref="AfterBuildReview"/>).
/// </summary>
public sealed partial class MainViewModel
{
    private bool _showAfterBuild;
    private ICommand? _toggleAfterBuild;

    public static string AfterBuildTitle => T("Bilan après montage");

    public static string AfterBuildIntro => T("Après un montage ou un changement de pièce, certains réglages restent souvent à leur valeur de départ : écran resté à 60 Hz alors qu'il peut plus, mémoire sans son profil XMP ou EXPO, écran branché sur la carte mère… Ce bilan réunit ce que l'audit en a déjà relevé. Il ne mesure rien de nouveau.");

    public static string AfterBuildLimit => T("MAUS ne connaît ni la qualité du câble ni le maximum de la carte mère : « rien à signaler » veut dire que l'audit n'a rien relevé, pas que tout est au mieux.");

    public static string AfterBuildAuditLabel => T("Lancer l'audit");

    /// <summary>La carte est ouverte : elle ne s'ouvre que sur demande.</summary>
    public bool ShowAfterBuild => _showAfterBuild;

    public string AfterBuildToggleLabel => _showAfterBuild ? T("Masquer le bilan") : T("Afficher le bilan");

    public ICommand ToggleAfterBuildCommand => _toggleAfterBuild ??= new ParameterCommand(_ =>
    {
        _showAfterBuild = !_showAfterBuild;
        RaiseAfterBuild();
    });

    /// <summary>Les lignes, recalculées à chaque audit de cette fenêtre ; vide tant que la carte est fermée ou sans audit.</summary>
    public IReadOnlyList<AfterBuildRow> AfterBuildRows => _showAfterBuild && HasAudit
        ? [.. AfterBuildReview.Build(PartCheck.From(_results)).Select(line => new AfterBuildRow(
            line.Text,
            line.ToCheck,
            new ParameterCommand(_ => ShowModuleFindings(line.ModuleId)),
            T("Voir le constat"),
            T("Voir le constat : {0}", line.Text)))]
        : [];

    /// <summary>Sans audit, la carte le dit ; avec, elle dit de quel audit viennent ses lignes.</summary>
    public string AfterBuildStatus
    {
        get
        {
            if (!_showAfterBuild)
            {
                return string.Empty;
            }

            if (_lastContext is not { } audit)
            {
                return T("L'audit n'a pas encore été lancé dans cette fenêtre : le bilan reprend ses constats. L'audit ne modifie rien.");
            }

            return AfterBuildRows.Count == 0
                ? T("L'audit n'a relevé aucun de ces réglages sur ce PC (écran, mémoire, carte graphique).")
                : T("D'après l'audit du {0:g}. Un réglage changé depuis n'apparaît qu'au prochain audit.", audit.Now.LocalDateTime);
        }
    }

    public bool HasAfterBuildStatus => AfterBuildStatus.Length > 0;

    public bool AfterBuildNeedsAudit => _showAfterBuild && !HasAudit;

    private void RaiseAfterBuild()
    {
        OnPropertyChanged(nameof(ShowAfterBuild));
        OnPropertyChanged(nameof(AfterBuildToggleLabel));
        OnPropertyChanged(nameof(AfterBuildRows));
        OnPropertyChanged(nameof(AfterBuildStatus));
        OnPropertyChanged(nameof(HasAfterBuildStatus));
        OnPropertyChanged(nameof(AfterBuildNeedsAudit));
    }
}
