using Maus.Core.Diagnostics;
using Maus.Core.Engine.Broker;
using Maus.Core.Follow;
using Maus.Core.Preferences;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Suivi, carte « Les audits de la semaine » : le bilan depuis la dernière visite, sans fenêtre ni relance.</summary>
public sealed partial class MainViewModel
{
    private QuietWeekSummary? _quietWeek;

    /// <summary>Repère lu une fois par session : la carte ne change pas de discours quand on revient sur la page.</summary>
    private DateTimeOffset? _quietWeekSince;
    private bool _quietWeekSinceRead;
    private DateTimeOffset _quietWeekShownAt;
    private bool _quietWeekSeen;

    public static string QuietWeekTitle => T("Les audits de la semaine");

    public static string QuietWeekSettingLabel => T("Voir le réglage");

    public string QuietWeekHeadline => _quietWeek?.Headline ?? string.Empty;

    public IReadOnlyList<string> QuietWeekPoints => _quietWeek is { } summary ? [.. summary.Points.Select(p => p.Text)] : [];

    public IReadOnlyList<string> QuietWeekNotes => _quietWeek?.Notes ?? [];

    /// <summary>
    /// Dans « Corrections », le réglage n'apparaît qu'après un premier audit : le bouton ne mènerait nulle part avant, et la note dit
    /// où le trouver. Que l'audit de la semaine soit activé ou non : c'est aussi là qu'il s'arrête.
    /// </summary>
    public bool CanOpenQuietWeekSetting => _quietWeek is not null && HasAudit;

    public string QuietWeekSettingNote
    {
        get
        {
            if (_quietWeek is null)
            {
                return string.Empty;
            }

            if (!HasAudit)
            {
                return T("Ce réglage se trouve dans les Paramètres de MAUS, onglet « Comportement ».");
            }

            return _quietWeek.State != QuietWeekState.Off || ElevationState.Current.IsFull ? string.Empty : T("Ce réglage crée une tâche de Windows : il demande « Toutes les fonctionnalités ».");
        }
    }

    public bool HasQuietWeekSettingNote => QuietWeekSettingNote.Length > 0;

    private bool _isFixesMoreToolsOpen;

    /// <summary>Volet « Autres outils et réglages » de la page Corrections, où se trouve le réglage.</summary>
    public bool IsFixesMoreToolsOpen
    {
        get => _isFixesMoreToolsOpen;
        set => SetProperty(ref _isFixesMoreToolsOpen, value);
    }

    /// <summary>« Voir le réglage » : la page Corrections, son volet ouvert (fermé, il ne contient encore rien à montrer).</summary>
    internal void OpenQuietWeekSetting()
    {
        IsFixesMoreToolsOpen = true;
        SelectedTab = TabFixes;
    }

    /// <summary>Le bilan est affiché : la carte peut être considérée comme vue.</summary>
    internal bool IsQuietWeekReady => _quietWeek is not null;

    /// <summary>La carte s'affiche : relit l'état de la tâche (une lecture pure, qui ne demande jamais rien) et les résumés, hors du fil de la fenêtre. Rien n'est lancé, rien n'est écrit.</summary>
    internal async Task ShowQuietWeekAsync()
    {
        ScheduleState? schedule = null;
        try
        {
            schedule = await Engine.GetScheduleAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Security.SecurityException or EngineException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("suivi : état de l'audit de la semaine non lu");
        }

        var (known, since) = (_quietWeekSinceRead, _quietWeekSince);
        IReadOnlyList<Maus.Core.Reporting.WeeklyAttempt> attempts = [];
        var (kept, visit, read) = await Task.Run(() =>
        {
            var snapshots = _histories.Snapshots.Load();
            attempts = _histories.WeeklyAttempts?.Load() ?? [];
            if (known)
            {
                return (snapshots, since, true);
            }

            try
            {
                return (snapshots, PreferencesStore.Load().LastFollowVisit, true);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Maus.Core.Fixes.JournalUnsafeException or EngineException)
            {
                return (snapshots, null, false);
            }
        });
        _quietWeekSince = visit;
        _quietWeekSinceRead = read;
        _quietWeekShownAt = DateTimeOffset.Now;
        _quietWeek = QuietWeek.Build(kept, visit, schedule, _quietWeekShownAt, attempts);
        foreach (var name in new[] { nameof(QuietWeekHeadline), nameof(QuietWeekPoints), nameof(QuietWeekNotes), nameof(CanOpenQuietWeekSetting), nameof(QuietWeekSettingNote), nameof(HasQuietWeekSettingNote) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>
    /// Un audit vient d'être gardé : ce que la page « Suivi » montrait déjà se met à jour. Page affichée, « Avant et après » et « Les audits
    /// de la semaine » se relisent, sans demander d'autorisation ; ce n'est pas une visite de plus. Ailleurs, elles se relisent en s'affichant.
    /// </summary>
    private void RefreshShownFollowCards()
    {
        foreach (var name in new[] { nameof(CanOpenQuietWeekSetting), nameof(QuietWeekSettingNote), nameof(HasQuietWeekSettingNote) })
        {
            OnPropertyChanged(name);
        }

        if (SelectedTab == TabFollow)
        {
            RefreshBeforeAfterAsync().Forget("avant et après : lecture");
            ShowQuietWeekAsync().Forget("suivi : audits de la semaine");
        }
    }

    /// <summary>
    /// La carte a vraiment été vue (appelé par le panneau, pas à l'ouverture de MAUS) : la visite sert de repère à la suivante.
    /// Seulement si des audits ont été montrés, et une fois par session. Un échec est sans conséquence : la carte redira la même chose.
    /// </summary>
    internal async Task MarkQuietWeekSeenAsync()
    {
        if (_quietWeekSeen || _quietWeek is not { ShowsAudits: true })
        {
            return;
        }

        _quietWeekSeen = true;
        var shownAt = _quietWeekShownAt;
        try
        {
            await Task.Run(() => PreferencesStore.Update(p => p with { LastFollowVisit = shownAt }));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Maus.Core.Fixes.JournalUnsafeException or EngineException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("suivi : date de la visite non enregistrée");
        }
    }
}
