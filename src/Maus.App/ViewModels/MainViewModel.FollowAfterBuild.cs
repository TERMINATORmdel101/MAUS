using System.Windows.Input;
using Maus.Core.Follow;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une ligne du bilan après montage, avec le bouton qui ouvre les constats de son module.</summary>
/// <param name="CanOpen">La ligne vient de l'audit de cette fenêtre : son constat peut s'ouvrir. Pour un audit gardé, il faut relancer l'audit.</param>
public sealed record AfterBuildRow(string Text, bool ToCheck, ICommand OpenFinding, string OpenLabel, string OpenName, bool CanOpen = true)
{
    public override string ToString() => Text;
}

/// <summary>
/// Suivi, « Bilan après montage » (0.8.7.2) : une carte que l'on ouvre soi-même, à côté de « J'ai changé une pièce ». Elle ne lit
/// rien : elle reprend les constats de l'audit de cette fenêtre, sinon ceux du dernier audit gardé sur ce PC (0.8.8), daté (voir
/// <see cref="AfterBuildReview"/>).
/// </summary>
public sealed partial class MainViewModel
{
    private bool _showAfterBuild;
    private ICommand? _toggleAfterBuild;

    public static string AfterBuildTitle => T("Bilan après montage");

    public static string AfterBuildIntro => T("Après un montage ou un changement de pièce, certains réglages restent souvent à leur valeur de départ : écran resté à 60 Hz alors qu'il peut aller plus haut, mémoire sans son profil XMP ou EXPO, écran branché sur la carte mère… Ce bilan réunit ce que l'audit en a déjà relevé. Il ne mesure rien de nouveau.");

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

    /// <summary>Le dernier audit gardé sur ce PC, quand aucun audit n'a été lancé dans cette fenêtre.</summary>
    private AuditSnapshot? AfterBuildKept => HasAudit ? null : _snapshots.LastOrDefault();

    /// <summary>
    /// Les lignes, recalculées à chaque audit de cette fenêtre ; sans audit dans la fenêtre, celles du dernier audit gardé (sans le bouton,
    /// le constat ne s'ouvre qu'après un audit) ; vide tant que la carte est fermée.
    /// </summary>
    public IReadOnlyList<AfterBuildRow> AfterBuildRows
    {
        get
        {
            if (!_showAfterBuild)
            {
                return [];
            }

            if (HasAudit)
            {
                return [.. AfterBuildReview.Build(PartCheck.From(_results)).Select(line => new AfterBuildRow(
                    line.Text,
                    line.ToCheck,
                    new ParameterCommand(_ => ShowModuleFindings(line.ModuleId, conformingToo: !line.ToCheck)),
                    T("Voir le constat"),
                    T("Voir le constat : {0}", line.Text)))];
            }

            return AfterBuildKept is { } kept
                ? [.. AfterBuildReview.Build(PartCheck.From(kept)).Select(line => new AfterBuildRow(
                    line.Text, line.ToCheck, new ParameterCommand(_ => { }), string.Empty, string.Empty, CanOpen: false))]
                : [];
        }
    }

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
                if (AfterBuildKept is { } kept)
                {
                    return AfterBuildRows.Count == 0
                        ? T("Le dernier audit gardé, celui du {0:g}, ne contient aucun de ces réglages. Lancez l'audit pour voir l'état actuel : il ne modifie rien.", kept.At.LocalDateTime)
                        : T("D'après le dernier audit gardé, celui du {0:g}. Lancez l'audit pour voir l'état actuel et ouvrir chaque constat : il ne modifie rien.", kept.At.LocalDateTime);
                }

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
