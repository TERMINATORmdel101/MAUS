using System.Collections.ObjectModel;
using System.Windows.Input;
using Maus.App.Appearance;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une ligne de la comparaison entre deux audits.</summary>
public sealed record AuditChangeRow(string Icon, Tone Tone, string Title, string Detail)
{
    public override string ToString() => Title;
}

/// <summary>Une ligne de la carte « Dernier audit » : l'état en mot et en couleur, et le titre du constat tel qu'il a été gardé.</summary>
public sealed record LastAuditRow(Tone Tone, string State, string Title)
{
    public override string ToString() => Title;
}

/// <summary>Une ligne de la carte « Avant une mise à jour ».</summary>
public sealed record ReadinessRow(string Icon, Tone Tone, string Text, string? ActionLabel = null, int Target = 0)
{
    public override string ToString() => Text;

    public bool HasAction => ActionLabel is not null;
}

/// <summary>
/// Comparaison entre deux audits (0.8.6) : les constats de chaque audit sont gardés dans le profil de l'utilisateur, seuls les
/// changements d'état sont montrés. Un changement de build de Windows entre les deux est dit comme un fait, jamais comme la cause
/// (0.8.7.1). Carte « Avant une mise à jour » et choix des modules.
/// </summary>
public sealed partial class MainViewModel
{
    private List<AuditSnapshot> _snapshots = [];

    /// <summary>Date du fichier des audits gardés à sa dernière lecture.</summary>
    private DateTime? _snapshotsWrittenAt;
    private bool _refreshingWeekly;
    private AuditSnapshot? _currentSnapshot;
    private ChoiceOption<AuditSnapshot>? _comparisonChoice;
    private bool _isComparisonOpen;
    private bool _loadingComparison;

    public ObservableCollection<ChoiceOption<AuditSnapshot>> ComparisonOptions { get; } = [];

    public ObservableCollection<AuditChangeRow> AuditChanges { get; } = [];

    public bool HasComparison => _currentSnapshot is not null && ComparisonOptions.Count > 0;

    public string ComparisonTitle { get; private set; } = string.Empty;

    public bool IsComparisonOpen
    {
        get => _isComparisonOpen;
        set
        {
            if (SetProperty(ref _isComparisonOpen, value))
            {
                MarkComparisonSeen();
            }
        }
    }

    public ChoiceOption<AuditSnapshot>? ComparisonChoice
    {
        get => _comparisonChoice;
        set
        {
            if (SetProperty(ref _comparisonChoice, value) && !_loadingComparison)
            {
                RefreshComparison();
            }
        }
    }

    /// <summary>Windows a changé de version depuis le dernier audit : l'accueil propose d'en relancer un.</summary>
    public string BuildNotice { get; private set; } = string.Empty;

    public bool HasBuildNotice => BuildNotice.Length > 0;

    /// <summary>La comparaison annoncée est prête, et elle a quelque chose à montrer : l'avis porte le bouton qui l'ouvre.</summary>
    public bool CanSeeUpdateComparison { get; private set; }

    /// <summary>« Voir ce qui a changé » : les Constats, par importance, avec la comparaison ouverte.</summary>
    public ICommand SeeUpdateComparisonCommand => _seeUpdateComparison ??= new AsyncCommand(() =>
    {
        ShowByImportance = true;
        IsComparisonOpen = true;
        SelectedTab = TabFindings;
        MarkComparisonSeen();
    });

    private ICommand? _seeUpdateComparison;

    /// <summary>Le dernier audit lancé à la main avant la mise à jour de Windows : c'est avec lui que l'avis promet de comparer.</summary>
    private AuditSnapshot? _beforeUpdate;

    /// <summary>La version de Windows trouvée après cette mise à jour.</summary>
    private string _updatedBuild = string.Empty;

    /// <summary>La comparaison promise a été vue, ou n'avait rien à montrer : l'audit suivant reprend la comparaison habituelle.</summary>
    private bool _comparisonSeen;

    private void SetBuildNotice(string text, bool ready = false)
    {
        BuildNotice = text;
        CanSeeUpdateComparison = ready;
        OnPropertyChanged(nameof(BuildNotice));
        OnPropertyChanged(nameof(HasBuildNotice));
        OnPropertyChanged(nameof(CanSeeUpdateComparison));
    }

    private void AnnounceUpdate(AuditSnapshot before, string build)
    {
        (_beforeUpdate, _updatedBuild, _comparisonSeen) = (before, build, false);
        SetBuildNotice(T("Windows a été mis à jour depuis le dernier audit gardé (build {0} → {1}). Après un audit fait avec votre autorisation, MAUS montrera ce qui a changé.", before.Build, build));
    }

    /// <summary>La comparaison promise est sous les yeux : l'avis de l'accueil a fini son travail.</summary>
    private void MarkComparisonSeen()
    {
        if (CanSeeUpdateComparison && SelectedTab == TabFindings && ShowByImportance && IsComparisonOpen)
        {
            _comparisonSeen = true;
            SetBuildNotice(string.Empty);
        }
    }

    /// <summary>Après un audit gardé : l'avis de mise à jour laisse la place à la comparaison qu'il promettait.</summary>
    private void ShowUpdateComparison()
    {
        if (_beforeUpdate is not { } before || ComparisonChoice?.Value.At != before.At || (_comparisonSeen && !(_onlyVerifying && HasBuildNotice)))
        {
            SetBuildNotice(string.Empty);
            return;
        }

        var when = before.At.LocalDateTime;
        if (AuditChanges.Count > 0)
        {
            _comparisonSeen = false;
            SetBuildNotice(T("Windows a été mis à jour. MAUS a comparé votre PC avec l'audit du {0:g} : la comparaison est prête.", when), ready: true);
            MarkComparisonSeen();
            return;
        }

        _comparisonSeen = true;
        SetBuildNotice((_currentSnapshot is { } current ? AuditComparison.LeftAside(before, current) : null) switch
        {
            null => T("Windows a été mis à jour. MAUS a comparé votre PC avec l'audit du {0:g} : aucun changement d'état.", when),
            { OneVerdictDid: true } aside => T("Windows a été mis à jour. MAUS a comparé votre PC avec l'audit du {0:g} : aucun autre changement d'état.", when) + " " + aside.Text,
            { } aside => T("Windows a été mis à jour. MAUS a comparé votre PC avec l'audit du {0:g} : aucun changement relevé sur le PC.", when) + " " + aside.Text,
        });
    }

    private void LoadSnapshots()
    {
        _snapshotsWrittenAt = _histories.Snapshots.WrittenAt();
        _snapshots = [.. _histories.Snapshots.Load()];
        ShowLastAuditCard();
        RefreshWhatChangedChoices();

        // L'audit de la semaine ne se compare pas : la mise à jour se mesure depuis le dernier audit lancé à la main.
        if (_snapshots.LastOrDefault(s => !s.Weekly) is not { } last)
        {
            return;
        }

        try
        {
            var build = WindowsInfo.Read(new WindowsRegistryReader()).FullBuild;
            if (!string.Equals(build, last.Build, StringComparison.Ordinal))
            {
                AnnounceUpdate(last, build);
            }
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or System.IO.IOException or UnauthorizedAccessException or DataSourceUnavailableException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("version de Windows illisible à l'ouverture");
        }
    }

    /// <summary>
    /// La fenêtre revient devant : un audit de la semaine a pu se faire pendant qu'elle était ouverte. Le fichier n'est relu que s'il a
    /// changé, et rien ne bouge à l'écran si le dernier audit gardé n'est pas celui de la semaine. Aucune lecture de Windows. Ramenée par
    /// « Ouvrir MAUS » de l'alerte, la fenêtre passe à l'accueil, où est ce que l'alerte annonce, sauf si un travail est en cours.
    /// </summary>
    internal async Task RefreshWeeklyAuditAsync()
    {
        if (_refreshingWeekly)
        {
            return;
        }

        _refreshingWeekly = true;
        try
        {
            // Demande prise même pendant un travail : elle ne doit pas changer la page plus tard, sans que personne ne l'ait demandé.
            if (_histories.OpenHome is { } request && await Task.Run(() => request.Take(DateTimeOffset.Now)) && !IsBusyForOpenHome)
            {
                SelectedTab = TabHome;
            }

            if (IsRunning)
            {
                return;
            }

            var (store, known) = (_histories.Snapshots, _snapshotsWrittenAt);
            var (written, kept) = await Task.Run(() =>
            {
                var at = store.WrittenAt();
                return (at, at == known ? null : store.Load());
            });

            // Audit lancé entre-temps : la prochaine fois que la fenêtre revient devant.
            if (kept is null || IsRunning)
            {
                return;
            }

            _snapshotsWrittenAt = written;
            var last = _snapshots.LastOrDefault()?.At;
            var added = kept.Where(s => s.Weekly && (last is null || s.At > last)).ToList();
            if (added.Count == 0)
            {
                return;
            }

            _snapshots = [.. _snapshots, .. added];
            ShowLastAuditCard();
            RefreshWhatChangedChoices();
            NotifyLastAudit();
            foreach (var name in new[] { nameof(IsPastScore), nameof(DisplayedScore), nameof(ScoreText), nameof(ScoreWord), nameof(ScoreDetail), nameof(HomeAuditLabel), nameof(Symptoms) })
            {
                OnPropertyChanged(name);
            }

            NotifyJourney();
            RefreshShownFollowCards();
        }
        finally
        {
            _refreshingWeekly = false;
        }
    }

    /// <summary>La carte « Dernier audit » a été remplie de nouveau : les deux accueils la montrent telle qu'elle est.</summary>
    private void NotifyLastAudit()
    {
        foreach (var name in new[]
        {
            nameof(ShowLastAudit), nameof(LastAuditTitle), nameof(IsLastAuditOffline), nameof(LastAuditScore), nameof(LastAuditCounts), nameof(LastAuditRows), nameof(LastAuditMore), nameof(HasLastAuditMore),
        })
        {
            OnPropertyChanged(name);
        }

        if (_simpleHome is { } home)
        {
            ShowWeeklyProblems(home, HasAudit ? _auditAt : LastTestStarted());
        }
    }

    /// <summary>Un travail, une mesure (la balade Wi-Fi comprise) ou une question ouverte : la page affichée ne change pas toute seule.</summary>
    private bool IsBusyForOpenHome => IsBusyForLanguageChange || Workshop.IsWifiWalking || System.Windows.Interop.ComponentDispatcher.IsThreadModal;

    /// <summary>Après un audit : garde ses constats et ses mesures, puis montre ce qui a changé depuis le précédent.</summary>
    private async Task RecordSnapshotAsync(string build, bool otherAccount)
    {
        var now = DateTimeOffset.Now;
        var snapshot = AuditSnapshot.From(_results, build, now, _lastContext?.Preferences) with { OtherAccount = otherAccount };
        var results = _results;
        var kept = await Task.Run(() =>
        {
            try
            {
                var history = _histories.Measures;
                foreach (var entry in MeasureHistory.FromAudit(results, history.Load(), now))
                {
                    history.Add(entry);
                }
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                // Sans ces mesures, l'audit se garde quand même.
                Breadcrumbs.Add("mesures de l'audit non gardées (" + ex.GetType().Name + ")");
            }

            try
            {
                return _histories.Snapshots.Add(snapshot);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                // Rien de grave : la comparaison se fera sur ce qui est déjà gardé, sans gêner l'audit.
                Breadcrumbs.Add("résumé de l'audit non gardé (" + ex.GetType().Name + ")");
                return null;
            }
        });

        _snapshots = kept is null ? [.. _snapshots, snapshot] : [.. kept];
        _currentSnapshot = snapshot;
        RefreshWhatChangedChoices();

        // Version illisible à l'ouverture : la mise à jour se voit maintenant.
        if (_beforeUpdate is null && _snapshots.LastOrDefault(s => !s.Weekly && s.At < snapshot.At) is { } last && !string.Equals(last.Build, build, StringComparison.Ordinal))
        {
            AnnounceUpdate(last, build);
        }

        // L'audit de vérification qui suit des corrections garde la comparaison choisie ; la comparaison promise après une mise à jour
        // de Windows reste sur l'audit d'avant elle tant qu'elle n'a pas été vue.
        var chosen = _onlyVerifying ? ComparisonChoice?.Value : null;
        var wanted = chosen ?? (_comparisonSeen ? null : _beforeUpdate);
        _loadingComparison = true;
        ComparisonOptions.Clear();
        foreach (var older in _snapshots.Where(s => !s.Weekly && s.At < snapshot.At).OrderByDescending(s => s.At))
        {
            // Score d'une autre version de MAUS : le barème a pu changer, la date seule est montrée.
            var label = !AuditComparison.SameMausVersion(older, snapshot) ? AuditLabel(older)
                : older.IsPartial ? T("{0:g} · score {1} (audit partiel)", older.At.LocalDateTime, older.Score)
                : T("{0:g} · score {1}", older.At.LocalDateTime, older.Score);
            ComparisonOptions.Add(new(label, older));
        }

        ComparisonChoice = ComparisonOptions.FirstOrDefault(o => o.Value.At == wanted?.At) ?? ComparisonOptions.FirstOrDefault();
        _loadingComparison = false;
        RefreshComparison();
        ShowUpdateComparison();
        if (chosen is not null && AuditChanges.Count > 0)
        {
            // Même comparaison qu'avant les corrections : elle reste ouverte ou fermée, comme elle était.
            return;
        }

        // Windows a changé depuis l'audit précédent : la comparaison est ouverte d'office, c'est ce que l'utilisateur vient voir.
        IsComparisonOpen = ComparisonChoice?.Value.Build is { } previous && !string.Equals(previous, build, StringComparison.Ordinal) && AuditChanges.Count > 0;
    }

    /// <summary>
    /// Audit sans droits : il n'est pas gardé et ne se compare à rien ; la comparaison précédente ne vaut plus pour ce qui est affiché.
    /// L'avis d'une mise à jour de Windows reste : la comparaison qu'il annonce n'a pas encore été montrée.
    /// </summary>
    private void ForgetComparison()
    {
        _currentSnapshot = null;
        _loadingComparison = true;
        ComparisonOptions.Clear();
        ComparisonChoice = null;
        _loadingComparison = false;
        IsComparisonOpen = false;
        AuditChanges.Clear();
        RefreshComparison();
        RefreshWhatChanged();
        if (_beforeUpdate is { } before && !_comparisonSeen)
        {
            AnnounceUpdate(before, _updatedBuild);
        }
        else
        {
            SetBuildNotice(string.Empty);
        }
    }

    /// <summary>
    /// Une marque « voulu » posée ou retirée après l'audit : les deux comparaisons la suivent tout de suite, puis le résumé gardé, pour que
    /// la carte « Dernier audit » dise la même chose à la prochaine ouverture. L'état constaté à l'audit ne change pas. Si cette carte montre
    /// un audit de la semaine fait depuis, elle suit aussi (<see cref="AuditSnapshot.WithLaterMarksOf"/>).
    /// </summary>
    private async Task RefreshComparedMarksAsync()
    {
        if (_currentSnapshot is not { } current)
        {
            return;
        }

        var marks = _lastContext?.Preferences.Acknowledged ?? [];
        var marked = current.WithMarksOf(_results, marks);
        if (marked.Findings.SequenceEqual(current.Findings))
        {
            return;
        }

        _currentSnapshot = marked;
        _snapshots = [.. _snapshots.Select(s => !s.Weekly && s.At == current.At ? s.WithMarksOf(_results, marks) : s)];
        RefreshComparison();

        // Les listes et l'audit d'en face désignent les résumés d'avant : ils sont repris, et le choix de la personne reste.
        RefreshWhatChangedChoices();
        if (_snapshots.LastOrDefault() is { Weekly: true })
        {
            ShowLastAuditCard();
            NotifyLastAudit();
        }

        var (store, results) = (_histories.Snapshots, _results);
        await Task.Run(() =>
        {
            try
            {
                store.KeepMarks(marked, results, marks);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                // La marque elle-même est enregistrée : seule la carte du dernier audit ne la suivra pas.
                Breadcrumbs.Add("marque non écrite dans le résumé de l'audit (" + ex.GetType().Name + ")");
            }
        });
    }

    private void RefreshComparison()
    {
        AuditChanges.Clear();
        if (_currentSnapshot is { } current && ComparisonChoice?.Value is { } older)
        {
            foreach (var change in AuditComparison.Compare(older, current))
            {
                // Verdict changé en même temps que MAUS : en gris, ni aggravé ni amélioré (la règle a pu changer avec MAUS). En gris aussi, un
                // changement que la personne a marqué « voulu » : il reste visible, sans être compté comme aggravé.
                var bad = change.Kind is AuditChangeKind.Worse or AuditChangeKind.New;
                var wanted = bad && change.Acknowledged;
                AuditChanges.Add(change.Kind == AuditChangeKind.NotComparable || change.MausVersionChanged || wanted
                    ? new AuditChangeRow("\uE9CE", Tone.Grey, change.Title, wanted ? Describe(change) + ". " + T("Marqué « voulu » par vous.") : Describe(change))
                    : new AuditChangeRow(bad ? "\uE74B" : "\uE74A", bad ? Tone.Rose : Tone.Mint, change.Title, Describe(change)));
            }

            var worse = AuditChanges.Count(c => c.Tone == Tone.Rose);
            var better = AuditChanges.Count(c => c.Tone == Tone.Mint);
            var grey = AuditChanges.Count - worse - better;
            var rest = Plural(better, T("{0} amélioré"), T("{0} améliorés")) + (grey == 0 ? string.Empty : ", " + T("{0} à ne pas comparer", grey));
            var when = older.At.LocalDateTime;
            ComparisonTitle = !string.Equals(older.Build, current.Build, StringComparison.Ordinal)
                ? T("Ce qui a changé depuis l'audit du {0:g} (entre-temps, Windows est passé du build {1} au build {2}) : {3}, {4}", when, older.Build, current.Build, Plural(worse, T("{0} aggravé"), T("{0} aggravés")), rest)
                    + (AuditChanges.Count == 0 && AuditComparison.LeftAside(older, current) is { } aside ? ". " + aside.Text : string.Empty)
                : AuditChanges.Count == 0
                    ? NothingChangedSince(older, current, when)
                    : T("Depuis l'audit du {0:g} : {1}, {2}", when, Plural(worse, T("{0} aggravé"), T("{0} aggravés")), rest);
        }

        foreach (var name in new[] { nameof(HasComparison), nameof(ComparisonTitle) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>« Aucun changement », et ce que la comparaison a laissé de côté : sans cela, une carte partie semblerait n'avoir jamais existé.</summary>
    private static string NothingChangedSince(AuditSnapshot older, AuditSnapshot current, DateTime when)
    {
        var aside = AuditComparison.LeftAside(older, current);
        return aside switch
        {
            null => T("Aucun changement d'état depuis l'audit du {0:g}", when),
            { OneVerdictDid: true } => T("Aucun autre changement d'état depuis l'audit du {0:g}", when) + ". " + aside.Text,
            _ => T("Aucun changement relevé sur le PC depuis l'audit du {0:g}", when) + ". " + aside.Text,
        };
    }

    private static string Describe(AuditChange change) => change.Kind switch
    {
        AuditChangeKind.New => T("Nouveau : {0} · {1}", Labels.Of(change.After!.Value), ModuleNames.Plain(change.ModuleId)),
        AuditChangeKind.Gone => T("N'est plus signalé (était : {0}) · {1}", Labels.Of(change.Before!.Value), ModuleNames.Plain(change.ModuleId)),
        AuditChangeKind.NotComparable when change.OtherDevice => T("Ce n'est plus le même appareil à cette place qu'à l'audit précédent : son verdict ({0}) n'est pas comparé à celui d'avant · {1}", Labels.Of(change.After!.Value), ModuleNames.Plain(change.ModuleId)),
        AuditChangeKind.NotComparable when change.After is { } after => T("Seulement dans cet audit ({0}) : c'est peut-être un contrôle ajouté par une nouvelle version de MAUS, pas un changement du PC · {1}", Labels.Of(after), ModuleNames.Plain(change.ModuleId)),
        AuditChangeKind.NotComparable => T("N'est plus dans cet audit (était : {0}) : le contrôle a peut-être changé avec MAUS, pas forcément votre PC · {1}", Labels.Of(change.Before!.Value), ModuleNames.Plain(change.ModuleId)),
        _ when change.MausVersionChanged => T("{0} → {1} : MAUS a changé de version entre ces audits, ce verdict a pu changer avec lui, pas forcément votre PC · {2}", Labels.Of(change.Before!.Value), Labels.Of(change.After!.Value), ModuleNames.Plain(change.ModuleId)),
        _ => T("{0} → {1} · {2}", Labels.Of(change.Before!.Value), Labels.Of(change.After!.Value), ModuleNames.Plain(change.ModuleId)),
    };

    // ----- Dernier audit, retrouvé à l'ouverture -----

    private const int LastAuditRowsShown = 6;

    private AuditSnapshot? _lastAudit;

    /// <summary>Titres des constats rouges de ce dernier audit, sans ceux marqués « voulu ».</summary>
    private IReadOnlyList<string> _lastAuditProblems = [];
    private int _pastScore = AuditSnapshot.NoScore;

    /// <summary>
    /// Aucun audit depuis l'ouverture, mais un audit gardé : sa carte s'affiche, datée, jamais comme l'état actuel. De même pour un audit de
    /// la semaine plus récent que celui de cette fenêtre : c'est lui que l'alerte annonce.
    /// </summary>
    public bool ShowLastAudit => HasOnlyPastAudit || (_lastAudit is { Weekly: true } last && last.At > _auditAt);

    /// <summary>Aucun audit depuis l'ouverture, mais un audit gardé : le score affiché, s'il y en a un, est le sien.</summary>
    private bool HasOnlyPastAudit => !HasAudit && _lastAudit is not null;

    /// <summary>L'anneau montre le score d'un audit passé : en gris, et la date est écrite dessous.</summary>
    public bool IsPastScore => !HasScore && _pastScore >= 0;

    public string LastAuditTitle { get; private set; } = string.Empty;

    /// <summary>Audit de la semaine : fait sans Internet, il répète la dernière recherche de Windows Update.</summary>
    public bool IsLastAuditOffline => _lastAudit is { Weekly: true };

    public string LastAuditScore { get; private set; } = string.Empty;

    public string LastAuditCounts { get; private set; } = string.Empty;

    /// <summary>Titres des constats rouges puis orange ; les explications ne sont pas gardées, le détail demande un nouvel audit.</summary>
    public IReadOnlyList<LastAuditRow> LastAuditRows { get; private set; } = [];

    public string LastAuditMore { get; private set; } = string.Empty;

    public bool HasLastAuditMore => LastAuditMore.Length > 0;

    /// <summary>
    /// Score de santé proposé (case à cocher) pour l'image à partager : celui du dernier audit gardé qui en a un, avec sa date ; un
    /// audit sans droits n'en garde pas, son chiffre paraîtrait meilleur que la réalité.
    /// </summary>
    internal static ShareCardHealth? HealthForShareCardOf(IReadOnlyList<AuditSnapshot> snapshots) =>
        snapshots.LastOrDefault(s => s.HasScore) is { } scored ? new ShareCardHealth(scored.Score, scored.At, scored.IsPartial) : null;

    /// <summary>Remplit la carte depuis le résumé gardé : aucune lecture de Windows, aucun moteur, aucune autorisation.</summary>
    private void ShowLastAuditCard()
    {
        if (_snapshots.LastOrDefault()?.WithLaterMarksOf(_snapshots) is not { } last)
        {
            return;
        }

        _lastAudit = last;
        var at = last.At.LocalDateTime;
        LastAuditTitle = last.Weekly ? T("Dernier audit : audit de la semaine du {0:g}", at) : T("Dernier audit : le {0:g}", at);
        LastAuditScore = last is { HasScore: false, IsPartial: true } ? T("Pas de score : cet audit s'est fait sans droits administrateur, et des modules n'ont pas pu être vérifiés.")
            : !last.HasScore ? T("Pas de score : cet audit s'est fait sans droits administrateur, certains contrôles n'ont pas été lus.")
            : last.IsPartial ? T("Score : {0} sur 100 (audit partiel).", last.Score)
            : T("Score : {0} sur 100.", last.Score);

        // Même sujet vu par deux modules : une seule ligne, comme dans l'onglet Constats. Un constat « voulu » n'est plus signalé.
        var kept = HealthScore.PerSubject(last.Findings.Where(f => !f.Acknowledged).OrderByDescending(f => f.Status.Rank()), f => (f.Id, f.Status, f.HasOwnCause))
            .Select(subject => subject[0])
            .ToList();
        LastAuditCounts = CountsText([.. kept.Select(f => f.Status)]);

        // Chaque contrôle non lu compte, comme sur l'accueil et dans le rapport : deux lectures manquées du même sujet en font deux.
        if (last.Findings.Count(f => f.Status == FindingStatus.Unknown) is > 0 and var unread)
        {
            LastAuditCounts += " · " + Plural(unread, T("{0} indéterminé"), T("{0} indéterminés")).Replace(' ', '\u00A0');
        }

        var important = kept.Where(f => f.Status is FindingStatus.Problem or FindingStatus.Warning).ToList();
        _lastAuditProblems = [.. important.Where(f => f.Status == FindingStatus.Problem).Select(f => f.Title)];
        LastAuditRows = [.. important.Take(LastAuditRowsShown).Select(f => new LastAuditRow(f.Status == FindingStatus.Problem ? Tone.Rose : Tone.Sand, Labels.Of(f.Status), f.Title))];
        LastAuditMore = important.Count > LastAuditRowsShown ? Plural(important.Count - LastAuditRowsShown, T("… et {0} autre."), T("… et {0} autres.")) : string.Empty;

        // Un audit s'est fait dans cette fenêtre : l'anneau montre le sien.
        if (HasAudit)
        {
            return;
        }

        // L'anneau garde le dernier score connu, avec sa date : l'audit de la semaine sans droits n'en a pas.
        if (_snapshots.LastOrDefault(s => s.HasScore) is not { } scored)
        {
            ScoreDetail = T("Pas encore de score : relancez l'audit pour voir l'état actuel. L'audit ne modifie rien.");
            return;
        }

        _pastScore = Math.Clamp(scored.Score, 0, 100);
        ScoreDetail = scored.IsPartial
            ? T("Score partiel de l'audit du {0:g}. Ce n'est pas l'état actuel : relancez l'audit pour le voir.", scored.At.LocalDateTime)
            : T("Score de l'audit du {0:g}. Ce n'est pas l'état actuel : relancez l'audit pour le voir.", scored.At.LocalDateTime);
    }

    // ----- Avant une mise à jour -----

    public ObservableCollection<ReadinessRow> ReadinessRows { get; } = [];

    public bool ShowReadiness => ReadinessRows.Count > 0;

    private void RefreshReadiness()
    {
        ReadinessRows.Clear();
        var findings = _results.SelectMany(r => r.Findings).ToList();
        if (UpdateReadiness.IsDue(findings))
        {
            ReadinessRows.Add(Row(findings, "M19.restore-points", value => T("Point de restauration : {0}", value), T("Historique"), TabHistory));
            ReadinessRows.Add(Row(findings, "M19.personal-files", value => T("Sauvegarde : {0}", value)));
            ReadinessRows.Add(new("\uE823", Tone.Grey, T("Prévoyez 30 minutes, PC branché, travail enregistré.")));
            ReadinessRows.Add(new("\uE896", Tone.Grey, T("Gardez le pilote du fabricant à portée de main, au cas où l'affichage en aurait besoin après la mise à jour."),
                T("Page des pilotes"), 30 + Maus.App.ViewModels.Workshop.WorkshopViewModel.SectionDrivers));
        }

        OnPropertyChanged(nameof(ShowReadiness));
    }

    /// <summary>La coche verte est réservée à ce qui a été vérifié ; une information (sauvegarde présente, date non lue) reste neutre.</summary>
    private static ReadinessRow Row(List<Finding> findings, string id, Func<string, string> text, string? action = null, int target = 0)
    {
        var finding = findings.FirstOrDefault(f => f.Id == id);
        var (icon, tone) = finding?.Status switch
        {
            FindingStatus.Ok => ("\uE73E", Tone.Mint),
            FindingStatus.Info => ("\uE946", Tone.Grey),
            null => ("\uE7BA", Tone.Grey),
            _ => ("\uE7BA", Tone.Sand),
        };
        return new(icon, tone, text(finding?.Current ?? Labels.Of(FindingStatus.Unknown)), action, target);
    }

    // ----- Choix des modules -----

    public string ModulesChoiceLabel => T("Modules de l'audit ({0} sur {1})", Modules.Count(m => m.IsAudited), Modules.Count);

    /// <summary>Affiche le choix enregistré, sans déclencher d'écriture.</summary>
    private void ShowSkippedModules(IReadOnlyList<string> skipped)
    {
        foreach (var module in Modules)
        {
            module.ShowAudited(!skipped.Contains(module.Id, StringComparer.Ordinal));
        }

        OnPropertyChanged(nameof(ModulesChoiceLabel));
    }

    void IFindingActions.SetModuleAudited(string moduleId, bool audited) =>
        SetModuleAuditedAsync(moduleId, audited).Forget("choix des modules", ReportChoiceError);

    private async Task SetModuleAuditedAsync(string moduleId, bool audited)
    {
        var saved = false;
        try
        {
            saved = await UpdatePreferencesAsync(p => p with
            {
                SkippedModules = audited
                    ? [.. p.SkippedModules.Where(id => !string.Equals(id, moduleId, StringComparison.Ordinal))]
                    : [.. p.SkippedModules.Where(id => !string.Equals(id, moduleId, StringComparison.Ordinal)), moduleId],
            });
        }
        finally
        {
            // Relu : si le moteur a refusé (confirmation déclinée) ou si l'écriture a échoué, la case revient à son état.
            var kept = await Task.Run(() => PreferencesStore.Load().SkippedModules);
            ShowSkippedModules(kept);
            if (saved)
            {
                StatusText = kept.Contains(moduleId, StringComparer.Ordinal) != audited
                    ? T("Choix des modules enregistré : il compte à partir du prochain audit.")
                    : T("Choix des modules annulé : rien n'a changé.");
            }
        }
    }

    /// <summary>« Mon PC est lent » : ouvre les constats du module concerné par une cause.</summary>
    private void ShowModuleFindings(string moduleId) => ShowModuleFindings(moduleId, conformingToo: false);

    /// <param name="conformingToo">
    /// Le bouton annonce ce que MAUS a lu, et pas seulement un écart : la case « Afficher aussi ce qui est conforme » se coche, sans quoi la
    /// page ouverte ne montrerait pas ce qu'il promet.
    /// </param>
    private void ShowModuleFindings(string moduleId, bool conformingToo)
    {
        ShowConforming |= conformingToo;
        ShowByModule = true;
        SelectedModule = Modules.FirstOrDefault(m => m.Id == moduleId) ?? SelectedModule;
        SelectedTab = TabFindings;
    }

    // ----- Ligne du temps des corrections -----

    private int _applyStep;

    public bool ShowApplySteps => _applyStep > 0;

    public IReadOnlyList<JourneyStepRow> ApplySteps =>
    [
        new(1, T("Audit"), _applyStep),
        new(2, CreateRestorePoint ? T("Point de restauration et corrections") : T("Corrections"), _applyStep),
        new(3, T("Vérification par un nouvel audit"), _applyStep),
        new(4, T("Terminé"), _applyStep),
    ];

    private void SetApplyStep(int step)
    {
        _applyStep = step;
        OnPropertyChanged(nameof(ShowApplySteps));
        OnPropertyChanged(nameof(ApplySteps));
    }
}
