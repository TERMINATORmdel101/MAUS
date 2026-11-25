using System.Windows.Input;
using Maus.Core.Diagnostics;
using Maus.Core.Follow;
using Maus.Core.Preferences;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>
/// Carte « MAUS a 3 mois » de l'accueil (demande du porteur, 25/11/2026) : du 24/12/2026 au 31/01/2027, un merci et le bilan de
/// ce PC, tiré des audits gardés et du journal déjà lu. Aucune lecture de Windows, aucun appel au moteur, rien d'envoyé. Une petite
/// fête la première fois qu'elle se voit (si les animations sont permises) ; « Fermer » la retire pour de bon.
/// </summary>
public sealed partial class MainViewModel
{
    private bool _showThreeMonths;
    private bool _threeMonthsCelebrate;
    private bool _threeMonthsCelebrationDue;
    private List<string> _threeMonthsLines = [];
    private ICommand? _closeThreeMonths;

    /// <summary>Jour local ; remplaçable pour les tests, qui ne dépendent jamais de la date du PC qui les fait tourner.</summary>
    internal Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);

    public bool ShowThreeMonths => _showThreeMonths;

    /// <summary>Vrai à la première apparition de la carte, accueil affiché : la petite fête se joue une fois.</summary>
    public bool ThreeMonthsCelebrate => _threeMonthsCelebrate;

    /// <summary>Le bilan, ligne par ligne ; vide sans historique (la carte ne dit alors que merci).</summary>
    public IReadOnlyList<string> ThreeMonthsLines => _threeMonthsLines;

    public bool HasThreeMonthsLines => _threeMonthsLines.Count > 0;

    public ICommand CloseThreeMonthsCommand => _closeThreeMonths ??= new AsyncCommand(CloseThreeMonthsAsync);

    /// <summary>À l'ouverture : la carte s'affiche si c'est la période et qu'elle n'a pas été fermée.</summary>
    internal Task ShowThreeMonthsAsync(UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (_showThreeMonths || !ThreeMonths.IsDue(Today(), preferences.ThreeMonthsCardClosed))
        {
            return Task.CompletedTask;
        }

        _showThreeMonths = true;
        _threeMonthsCelebrationDue = !preferences.ThreeMonthsCardSeen;
        OnPropertyChanged(nameof(ShowThreeMonths));
        RefreshThreeMonths();
        return CelebrateThreeMonthsIfShownAsync();
    }

    /// <summary>« Fermer » : la carte part et ne revient pas (si l'enregistrement échoue, elle reviendra à la prochaine ouverture).</summary>
    internal Task CloseThreeMonthsAsync()
    {
        _showThreeMonths = false;
        _threeMonthsCelebrationDue = false;
        _threeMonthsCelebrate = false;
        OnPropertyChanged(nameof(ShowThreeMonths));
        OnPropertyChanged(nameof(ThreeMonthsCelebrate));
        return SaveThreeMonthsAsync(p => p with { ThreeMonthsCardSeen = true, ThreeMonthsCardClosed = true });
    }

    /// <summary>
    /// La fête attend que l'accueil soit affiché (MAUS peut rouvrir sur l'Atelier) : elle se joue alors une fois, et c'est noté.
    /// Animations coupées : rien ne bouge, mais la première apparition est passée, elle aussi notée.
    /// </summary>
    private Task CelebrateThreeMonthsIfShownAsync()
    {
        if (!_threeMonthsCelebrationDue || !_showThreeMonths || SelectedTab != TabHome)
        {
            return Task.CompletedTask;
        }

        _threeMonthsCelebrationDue = false;
        _threeMonthsCelebrate = true;
        OnPropertyChanged(nameof(ThreeMonthsCelebrate));
        return SaveThreeMonthsAsync(p => p with { ThreeMonthsCardSeen = true });
    }

    private Task SaveThreeMonthsAsync(Func<UserPreferences, UserPreferences> change) => Task.Run(() =>
    {
        try
        {
            PreferencesStore.Update(change);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Maus.Core.Fixes.JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
        {
            Breadcrumbs.Add("carte des 3 mois : choix non enregistré");
        }
    });

    /// <summary>Audits gardés ou journal relus : le bilan suit, avec ce qui est déjà en mémoire.</summary>
    private void RefreshThreeMonths()
    {
        if (!_showThreeMonths)
        {
            return;
        }

        // Journal lu en entier seulement : un journal en partie illisible pourrait faire dire moins que la vérité.
        var fixes = _journalRead && _journalNotice is null ? FixHolds(null) : null;
        _threeMonthsLines = ThreeMonthsLinesOf(ThreeMonths.Review(_snapshots, fixes));
        OnPropertyChanged(nameof(ThreeMonthsLines));
        OnPropertyChanged(nameof(HasThreeMonthsLines));
    }

    /// <summary>Seulement ce que l'historique permet de dire : ni score, ni constat apparu, ni coupable.</summary>
    internal static List<string> ThreeMonthsLinesOf(ThreeMonthsReview review)
    {
        ArgumentNullException.ThrowIfNull(review);
        var lines = new List<string>();
        if (review.FirstAudit is { } first)
        {
            lines.Add(review.AuditCount > 1
                ? T("{0} audits gardés sur ce PC depuis le premier, celui du {1:d}.", review.AuditCount, first.LocalDateTime)
                : T("Un audit gardé sur ce PC, celui du {0:d}.", first.LocalDateTime));
        }

        if (review.Resolved is { Count: > 0 } resolved)
        {
            lines.Add(resolved.Count > 1
                ? T("{0} constats réglés entre l'audit du {1:g} et le dernier, celui du {2:g} : ils demandaient une action et n'en demandent plus.", resolved.Count, resolved.From.LocalDateTime, resolved.To.LocalDateTime)
                : T("1 constat réglé entre l'audit du {0:g} et le dernier, celui du {1:g} : il demandait une action et n'en demande plus.", resolved.From.LocalDateTime, resolved.To.LocalDateTime));
        }
        else if (review.OtherMausVersion)
        {
            lines.Add(T("Constats réglés : pas comptés cette fois, les audits plus anciens viennent d'une autre version de MAUS, dont un contrôle a pu changer. Le prochain audit permettra de comparer."));
        }

        if (review.FixesInPlace > 0 && review.FixesCheckedAt is { } checkedAt)
        {
            lines.Add(review.FixesInPlace > 1
                ? T("{0} corrections faites par MAUS toujours en place au dernier audit, celui du {1:g}.", review.FixesInPlace, checkedAt.LocalDateTime)
                : T("1 correction faite par MAUS toujours en place au dernier audit, celui du {0:g}.", checkedAt.LocalDateTime));
        }

        return lines;
    }
}
