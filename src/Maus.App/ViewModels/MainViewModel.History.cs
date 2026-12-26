using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Maus.Core.Fixes;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une fréquence d'écran gardée, et le bouton pour y revenir.</summary>
public sealed record KeptRefreshRow(string Text, string UndoLabel, ICommand Undo)
{
    public override string ToString() => Text;

    /// <summary>Le nom du bouton pour un lecteur d'écran : le texte du bouton, puis la fréquence concernée.</summary>
    public string UndoName => T("{0} : {1}", UndoLabel, Text);
}

/// <summary>Onglet Historique : séances du journal, annulation d'une séance ou d'une seule correction.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<SessionViewModel> Sessions { get; } = [];

    /// <summary>Fréquences d'écran gardées après un essai : chacune peut revenir à l'ancienne valeur.</summary>
    public ObservableCollection<KeptRefreshRow> KeptRefreshRates { get; } = [];

    public bool HasKeptRefreshRates => KeptRefreshRates.Count > 0;

    public string KeptRefreshStatus { get; private set; } = string.Empty;

    private async Task LoadKeptRefreshRatesAsync()
    {
        var kept = await Task.Run(() => PreferencesStore.Load().KeptRefreshRates);
        KeptRefreshRates.Clear();
        foreach (var entry in kept)
        {
            KeptRefreshRates.Add(new KeptRefreshRow(
                T("{0} : {1} → {2} Hz, le {3:d}", entry.Label, entry.FromHz, entry.ToHz, entry.At.LocalDateTime),
                T("Revenir à {0} Hz", entry.FromHz),
                new AsyncCommand(() => UndoRefreshRateAsync(entry))));
        }

        OnPropertyChanged(nameof(HasKeptRefreshRates));
    }

    /// <summary>Retour à l'ancienne fréquence (Windows change le mode de l'écran) ; un essai le remplace, sans toucher au vrai écran.</summary>
    internal Func<Maus.Core.Preferences.KeptRefreshRate, Maus.Core.Modules.M14Display.RefreshRateUndo.Outcome> UndoRefreshRate { get; init; } =
        Maus.Core.Modules.M14Display.RefreshRateUndo.Run;

    /// <summary>Un retour de fréquence en cours : un second, sur un autre écran, attend qu'il soit fini.</summary>
    private bool _undoingRefreshRate;

    private async Task UndoRefreshRateAsync(Maus.Core.Preferences.KeptRefreshRate kept)
    {
        if (_undoingRefreshRate)
        {
            KeptRefreshStatus = T("Un retour de fréquence est en cours : attendez qu'il soit fini.");
            OnPropertyChanged(nameof(KeptRefreshStatus));
            return;
        }

        if (!Confirm(T("Revenir à {0} Hz ?", kept.FromHz), ConfirmationText.Build(T("MAUS va remettre {0} à {1} Hz au lieu de {2} Hz.", kept.Label, kept.FromHz, kept.ToHz), undo: T("« Essayer la fréquence maximale » reste proposé dans les constats."))))
        {
            return;
        }

        // Le changement de mode peut prendre une ou deux secondes : hors du fil de la fenêtre, qui reste vivante pendant ce temps.
        _undoingRefreshRate = true;
        try
        {
            var outcome = await Task.Run(() => UndoRefreshRate(kept));
            KeptRefreshStatus = outcome.Message;
            OnPropertyChanged(nameof(KeptRefreshStatus));
            if (outcome.Finished)
            {
                await Task.Run(() => PreferencesStore.Update(p => p with { KeptRefreshRates = [.. p.KeptRefreshRates.Where(k => k != kept)] }));
                await LoadKeptRefreshRatesAsync();
            }
        }
        finally
        {
            _undoingRefreshRate = false;
        }
    }

    public ICommand RefreshJournalCommand { get; }

    public string JournalSummary
    {
        get
        {
            var summary = !_journalRead
                ? CanReadJournalSilently()
                    ? _journalFailure is { } failure
                        ? T("Le journal des corrections n'a pas pu être lu : {0}", failure) + "\n" + T("Pour réessayer, cliquez sur « Actualiser ».")
                        : T("Le journal n'a pas encore été lu. S'il ne s'affiche pas tout seul, cliquez sur « Actualiser ».")
                    : T("Pour voir les corrections faites par MAUS et choisir celles à annuler, cliquez sur « Voir mes corrections ». Windows vous demandera votre accord. Rien ne change tant que vous n'avez pas choisi quoi annuler.")
                : Sessions.Count == 0
                ? _journalNotice is null ? T("Aucune séance dans le journal des corrections.") : null
                : T("Vous pouvez annuler une séance entière ou une seule correction, sauf mention contraire : MAUS remet les valeurs d'origine enregistrées avant d'écrire. Une valeur que vous (ou Windows) avez changée depuis est laissée telle quelle.");
            // La liste reste affichée quand les droits se referment, mais ses boutons d'annulation deviennent gris : dire comment les rallumer.
            var reopen = _journalRead && !CanReadJournalSilently() && Sessions.Any(s => s.CanRevert)
                ? T("Pour annuler, cliquez d'abord sur « Toutes les fonctionnalités », en haut de la fenêtre.")
                : null;
            return ShownText.WithSignsKept(string.Join("\n", new[] { summary, _journalRead ? _cutAnswer : null, reopen, _journalNotice, _journalListing?.SetAsideNotice, _journalRead ? ChangedSinceNote(day: null) : null }.Where(t => t is not null)))!;
        }
    }

    private static string RevertQuestion(List<SessionViewModel> sessions, bool today)
    {
        if (today)
        {
            return Plural(sessions.Count, T("MAUS va remettre les valeurs d'origine de la séance de corrections d'aujourd'hui."), T("MAUS va remettre les valeurs d'origine des {0} séances de corrections d'aujourd'hui, de la plus récente à la plus ancienne."));
        }

        var dates = string.Join(", ", sessions.Select(s => s.Session.CreatedAt.ToLocalTime().ToString("d", Culture)).Distinct());
        return sessions.Count > 1
            ? T("MAUS va remettre les valeurs d'origine des {0} séances de corrections, de la plus récente à la plus ancienne : {1}.", sessions.Count, dates)
            : T("MAUS va remettre les valeurs d'origine de la séance de corrections du {0}.", dates);
    }

    /// <summary>Audit en échec après une annulation : les constats affichés sont encore ceux d'avant, il faut le dire.</summary>
    private static string AuditFailedNote() =>
        Environment.NewLine + Environment.NewLine + T("L'audit de vérification a échoué : les constats affichés sont encore ceux d'avant l'annulation. Relancez l'audit pour voir l'état actuel.");

    /// <summary>Corrections ou annulation coupées en route, donc sans audit de vérification ; vide si rien n'a pu être écrit, ou si tout a été relu depuis.</summary>
    private string NoNewAuditNote() => _mayHaveWritten && _notReadAgain
        ? Environment.NewLine + Environment.NewLine + T("Aucun nouvel audit n'a eu lieu : les constats affichés sont encore ceux d'avant. Relancez l'audit pour voir l'état actuel.")
        : string.Empty;

    /// <summary>Séances du journal qui n'ont pas pu être lues (laissées intactes), ou journal illisible.</summary>
    private string? _journalNotice;

    /// <summary>
    /// La dernière lecture réussie du journal, pour ce que MAUS ne relira jamais (<see cref="JournalListing.SetAsideNotice"/>). À part de
    /// <see cref="_journalNotice"/>, qui vaut le temps d'une lecture : cet avis-là reste, et ne doit pas faire taire les autres cartes.
    /// </summary>
    private JournalListing? _journalListing;

    /// <summary>Raison de la dernière relecture automatique ratée, dite par la page Historique tant que le journal n'est pas lu ; <c>null</c> sinon.</summary>
    private string? _journalFailure;

    /// <summary>
    /// Une correction du journal a besoin d'être regardée (retour arrière raté, écriture interrompue) ; <c>null</c> sinon. Aussi dit
    /// dans <see cref="StatusText"/> après la lecture du journal, et dans le bandeau de l'accueil simple (<see cref="ShowJournalAlert"/>).
    /// </summary>
    public string? JournalAlert
    {
        get => _journalAlert;
        private set
        {
            if (SetProperty(ref _journalAlert, value))
            {
                OnPropertyChanged(nameof(HasJournalAlert));
            }
        }
    }

    private string? _journalAlert;

    /// <summary>La séance dont parle <see cref="JournalAlert"/> ; <c>null</c> pour l'avis d'une coupure.</summary>
    private string? _alertSession;

    public bool HasJournalAlert => JournalAlert is not null;

    /// <summary>
    /// Des corrections commencées avant cette ouverture, et dont le résultat n'est jamais revenu : MAUS a été fermé ou arrêté d'un coup, ou le
    /// PC s'est éteint. Le journal, qui dit lesquelles sont faites, ne se lit qu'avec les droits : cet avis y mène. Relu en entier, il le remplace.
    /// </summary>
    private void TellFixesCutShort()
    {
        if (!_journalRead && !IsApplying && JournalAlert is null && FixesCutShort() is { } at)
        {
            JournalAlert = _cutAlert = T("MAUS ou le PC s'est arrêté avant la fin des corrections du {0:d} : certaines sont peut-être faites. Dans l'Historique, la liste de vos corrections montre lesquelles, et ce qui s'annule.", at.LocalDateTime);

            // Un avis d'ouverture (fichier des choix abîmé, par exemple) y est peut-être déjà : les deux se lisent.
            StatusText = StatusText.Length == 0 ? _cutAlert : StatusText + Environment.NewLine + _cutAlert;
        }
    }

    /// <summary>Cet avis, tel que cette fenêtre l'a dit, puis la réponse qui l'a remplacé ; <c>null</c> sans coupure.</summary>
    private string? _cutAlert;

    /// <summary>L'avis en cours est celui d'une coupure : le seul qui se dise sans droits, donc sans lecture du journal pour le redire après un test.</summary>
    private bool TellsCut => _cutAlert is not null && JournalAlert == _cutAlert;

    /// <summary>Ce que le journal, une fois lu, y répond : en haut de l'Historique, jusqu'à la prochaine correction ou annulation.</summary>
    private string? _cutAnswer;

    /// <summary>Le début des corrections de cette réponse : sa note est effacée, et une relecture du journal peut donner une autre réponse.</summary>
    private DateTimeOffset? _cutAt;

    /// <summary>
    /// Le début de ces corrections ; <c>null</c> s'il n'y en a pas, ou si le fichier, modifiable, en donne une date à venir. Une note de cette
    /// fenêtre, ou pas encore effacée du disque, ne dit aucune coupure.
    /// </summary>
    private DateTimeOffset? FixesCutShort()
    {
        if (_fixStartNoted || !FixNotes.IsCompleted)
        {
            return null;
        }

        try
        {
            return PreferencesStore.Load().FixStartedAt is { } at && Maus.Core.Platform.StoredValues.IsPastDate(at) && !(at >= _fixesAskedAt) ? at : null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
        {
            return null;
        }
    }

    /// <summary>
    /// Un retour arrière raté ou une écriture interrompue ne doit jamais passer inaperçu : la modification est peut-être encore en
    /// place. Dans le profil d'un autre compte, ce compte-ci n'y peut rien : l'Historique le dit, sans alerte à chaque audit.
    /// </summary>
    private static (string Text, string SessionId)? AlertOf(IReadOnlyList<JournalSession> sessions, string? accountSid)
    {
        if (sessions.FirstOrDefault(s => s.HasFailedRollback && s.CanRevertAs(accountSid)) is { } failed)
        {
            return (T("Attention : une correction a échoué et son retour arrière aussi. La valeur modifiée est peut-être encore en place. Dans l'Historique, ouvrez les corrections de la séance et cliquez sur « Annuler cette correction » à côté d'elle pour réessayer."), failed.Id);
        }

        // La seule correction coupée, pas toute la séance : les autres ont réussi. Refaite depuis, il n'y a plus rien à en dire :
        // l'annuler maintenant déferait la nouvelle.
        var interrupted = sessions
            .SelectMany(s => s.Entries
                .Where(e => e.State == EntryState.Pending && !s.IsInAnotherProfile(e, accountSid) && !IsRedoneSince(sessions, s, e, accountSid))
                .Select(e => (s.Id, s.CreatedAt, ChangeTitle: SessionViewModel.TitleOf(s, e))))
            .FirstOrDefault();
        return interrupted.ChangeTitle is null
            ? null
            : (T("Une correction du {0:d} a été interrompue : « {1} ». Elle est peut-être en place. Dans l'Historique, ouvrez les corrections de cette séance et cliquez sur « Annuler cette correction » à côté d'elle : MAUS vérifie la valeur et remet celle d'origine si besoin. Vous pourrez ensuite la refaire.", interrupted.CreatedAt.LocalDateTime, interrupted.ChangeTitle), interrupted.Id);
    }

    /// <summary>
    /// Une séance plus récente a réécrit ce même réglage : la valeur y est notée en place, ou la même correction y a été annulée
    /// (la valeur d'origine est alors revenue). Un réglage de profil d'un autre compte n'est pas le même réglage.
    /// </summary>
    private static bool IsRedoneSince(IReadOnlyList<JournalSession> sessions, JournalSession session, JournalEntry entry, string? accountSid) => sessions
        .Where(later => later.CreatedAt > session.CreatedAt)
        .SelectMany(later => later.Entries.Where(e => e.Key.Identity == entry.Key.Identity && !later.IsInAnotherProfile(e, accountSid)))
        .Any(e => e.State == EntryState.Applied || (e.State == EntryState.Reverted && SettingValue.AreEquivalent(e.After, entry.After)));

    private bool _reverting;

    /// <summary>« Appliquer la sélection » attend la fin d'une annulation, puis redevient cliquable.</summary>
    private void SetReverting(bool value)
    {
        _reverting = value;
        if (value)
        {
            _mayHaveWritten = false;
        }

        OnPropertyChanged(nameof(CanApply));
        EndBusyAnswer();
    }

    private bool _journalRead;
    private string? _accountSid;

    /// <summary>Juste avant d'écrire ou d'annuler : la dernière lecture du journal ne vaut plus, jusqu'à la prochaine lecture réussie.</summary>
    private void ForgetJournalReading()
    {
        _untouchedReading = _journalRead;
        _journalRead = false;
        _journalFailure = _cutAnswer = null;
        _cutAt = null;
        OnPropertyChanged(nameof(JournalSummary));
    }

    /// <summary>Le journal était lu, et aucune demande n'a encore atteint le moteur depuis <see cref="ForgetJournalReading"/>.</summary>
    private bool _untouchedReading;

    /// <summary>Autorisation refusée avant la première demande : rien n'a été écrit, la dernière lecture du journal vaut toujours.</summary>
    private void KeepReadingIfUntouched()
    {
        if (_untouchedReading)
        {
            _journalRead = true;
            OnPropertyChanged(nameof(JournalSummary));
        }
    }

    /// <summary>Réponses données à une annulation demandée (faite, refusée, gardée ou à refaire plus tard) : l'Historique revient au compte rendu à chacune.</summary>
    public int RevertAnswers { get; private set; }

    private void AnswerRevert(string report)
    {
        FixReport = report;
        RevertAnswers++;
        OnPropertyChanged(nameof(RevertAnswers));
    }

    /// <summary>Écritures en cours : corrections ou annulation. Fermer MAUS à ce moment-là pose la question.</summary>
    public bool IsWriting => IsApplying || _reverting;

    /// <summary>Corrections ou annulation : tout est écrit, seul l'audit de vérification tourne encore.</summary>
    private bool _onlyVerifying;

    /// <param name="withoutAsking">Rien n'a été demandé par l'utilisateur : moteur arrêté, le journal reste tel qu'il était lu, sans aucune autorisation demandée.</param>
    internal async Task RefreshJournalAsync(bool withoutAsking = false)
    {
        IReadOnlyList<JournalSession> sessions;
        var complete = false;
        try
        {
            var listing = withoutAsking ? await BrowseJournalIfRunningAsync() : await Engine.BrowseJournalAsync(CancellationToken.None);
            if (listing is null)
            {
                return;
            }

            sessions = listing.Sessions;
            _journalNotice = listing.UnreadableNotice;
            _journalListing = listing;
            complete = listing.Unreadable == 0;
        }
        catch (Exception ex) when ((withoutAsking || CanReadJournalSilently())
            && (ex is System.IO.IOException or UnauthorizedAccessException or JournalUnsafeException
                || (ex is Maus.Core.Engine.Broker.EngineException and not Maus.Core.Engine.Broker.EngineDeclinedException and not Maus.Core.Engine.Broker.EngineUnavailableException)))
        {
            // Droits demandés et toujours fermés : le moteur n'a pas démarré, le journal n'est pas en cause. L'erreur remonte, et la liste déjà lue reste.
            sessions = [];
            _journalListing = null;
            _journalNotice = T("Le journal des corrections n'a pas pu être lu : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }

        // Le journal est commun au PC : chaque séance est lue par rapport au compte de cette session Windows.
        _accountSid ??= await Task.Run(Maus.Core.Platform.SessionUser.Sid);

        var opened = await _sessionOpening;

        var states = MarkComeBack(sessions);
        Sessions.Clear();
        foreach (var session in sessions)
        {
            HashSet<string> In(Maus.Core.Follow.FixHoldState state) =>
                states.Where(s => s.Key.SessionId == session.Id && s.Value == state).Select(s => s.Key.ChangeId).ToHashSet(StringComparer.Ordinal);
            Sessions.Add(new SessionViewModel(session, (undone, changeId) => RevertAsync(undone, changeId), _accountSid, In(Maus.Core.Follow.FixHoldState.NotInPlace), LastBoot, opened, In(Maus.Core.Follow.FixHoldState.NotChecked), IsConform));
        }

        // Seulement ici : un journal jamais lu (autorisation refusée, moteur tombé) ne doit pas passer pour un journal vide.
        _journalRead = true;
        _journalFailure = null;

        // L'accueil rappelle la date des corrections que le journal propose encore d'annuler. Lu en entier, c'est celle de la séance la
        // plus récente qui a quelque chose à annuler, ou plus aucune : une séance annulée ne donne plus sa date. Lu en partie, la date
        // gardée reste ; s'il n'y en a pas (corrections d'une version qui ne la notait pas, MAUS fermé pendant les corrections), celle d'une
        // séance annulable la remplace.
        var undoable = LastUndoableFixOf(sessions, _accountSid);
        if (complete)
        {
            await RememberFixAsync(undoable);
        }
        else if (undoable is not null)
        {
            await RememberFixAsync(undoable, onlyIfNone: true);
        }

        // Le journal lu répond à l'avis de coupure. Une séance illisible est peut-être la séance coupée : la réponse le dit, au lieu d'attendre
        // sans fin un vieux fichier abîmé pour de bon.
        var cut = _journalListing is null ? null : await Task.Run(FixesCutShort) ?? _cutAt;
        _cutAnswer = null;
        if (cut is { } start)
        {
            _cutAt = start;
            _cutAnswer = sessions.Any(s => s.CreatedAt >= start && !(s.CreatedAt >= _fixesAskedAt) && !s.IsFromAnotherAccount(_accountSid))
                ? T("Corrections du {0:g}, interrompues par l'arrêt de MAUS ou du PC : celles qui ont été faites sont dans la liste.", start.LocalDateTime)
                : complete
                    ? T("Corrections du {0:g}, interrompues par l'arrêt de MAUS ou du PC : le journal n'en a noté aucune.", start.LocalDateTime)
                    : T("Corrections du {0:g}, interrompues par l'arrêt de MAUS ou du PC : aucune n'est dans la liste, mais une partie du journal n'a pas pu être lue.", start.LocalDateTime);
        }

        // Une séance qui n'a pas pu être lue cette fois est peut-être celle de l'avis : il reste, au lieu de passer pour réglé, sauf si la
        // séance dont il parle vient d'être relue sans rien à signaler.
        var alert = AlertOf(sessions, _accountSid);
        var settled = complete || (_cutAnswer is not null && TellsCut) || sessions.Any(s => s.Id == _alertSession);
        if (settled && _cutAlert is { } told)
        {
            StatusText = StatusText.Replace(told, _cutAnswer, StringComparison.Ordinal);
            _cutAlert = _cutAnswer;
        }

        if (alert is not null || settled)
        {
            JournalAlert = alert?.Text;
            _alertSession = alert?.SessionId;
        }

        if (JournalAlert is { } shown)
        {
            StatusText = shown;
        }

        // Le journal a dit ce qui a été fait : la note de début, d'une coupure ou d'un moteur arrêté sans répondre, n'a plus rien à dire.
        if (_journalListing is not null && !_fixStartNoted)
        {
            _engineAsked = false;
            await NoteFixStartAsync(null);
            if (_simpleHome is { } home)
            {
                home.FixesCutAt = null;
            }
        }

        await LoadKeptRefreshRatesAsync();
        OnPropertyChanged(nameof(JournalSummary));
        OnPropertyChanged(nameof(HasRevertibleToday));
        OnPropertyChanged(nameof(RevertTodayLabel));
        OnPropertyChanged(nameof(HasRevertibleEarlier));
        OnPropertyChanged(nameof(RevertEverythingLabel));
        if (complete)
        {
            // Liste relue en entier : « cliquez sur « Actualiser » » ne vaut plus.
            EndBusyAnswer();
        }

        if (_windowsUndidShown)
        {
            await UpdateWindowsUndidAsync();
        }

        RefreshThreeMonths();
    }

    /// <summary>Le journal, seulement s'il se lit sans rien demander ; <c>null</c> : moteur arrêté. MAUS lancé en administrateur n'a pas de moteur à part.</summary>
    private async Task<Maus.Core.Fixes.JournalListing?> BrowseJournalIfRunningAsync() =>
        EngineHost.OnDemand is { } onDemand
            ? await onDemand.BrowseJournalIfRunningAsync(CancellationToken.None)
            : await Engine.BrowseJournalAsync(CancellationToken.None);

    /// <summary>
    /// Corrections écrites un jour et que le plan propose de nouveau : « en place » serait faux, et les cartes le disent.
    /// Comme dans la page Suivi (<see cref="Maus.Core.Follow.WindowsUndid"/>), une correction écrite après l'audit de ce plan n'a pas
    /// été relue, et celle du profil d'un autre compte ne se lit pas d'ici : rien n'en est dit.
    /// </summary>
    /// <remarks>
    /// L'identifiant ne suffit pas (deux tâches planifiées au nom très proche peuvent porter le même) : une valeur écrite ce jour-là doit être
    /// à récrire. Et une correction que la personne a elle-même annulée dans une autre séance n'est pas « revenue » : sa carte n'en dit rien.
    /// </remarks>
    /// <returns>
    /// L'état de chaque correction, séance par séance : celui de la page Suivi, d'après le dernier audit gardé, et « plus en place » pour celles
    /// que ce plan propose de nouveau.
    /// </returns>
    private Dictionary<(string SessionId, string ChangeId), Maus.Core.Follow.FixHoldState> MarkComeBack(IReadOnlyList<JournalSession> sessions)
    {
        var states = new Dictionary<(string SessionId, string ChangeId), Maus.Core.Follow.FixHoldState>(
            Maus.Core.Follow.WindowsUndid.BySession(sessions, Maus.Core.Follow.WindowsUndid.LastAudit(_snapshots), KnownPlan, _accountSid));
        var applied = sessions
            .SelectMany(s => s.Entries.GroupBy(e => e.ChangeId, StringComparer.Ordinal)
                .Where(g => !g.Any(e => s.IsInAnotherProfile(e, _accountSid)) && s.UndoneElsewhereAt(sessions, g.Key, _accountSid) is null)
                .SelectMany(g => g.Where(e => e.State == EntryState.Applied).Select(e => (SessionId: s.Id, Entry: e, At: e.AppliedAt ?? s.CreatedAt))))
            .ToList();

        // Remplacée plus tard par une autre valeur que MAUS a écrite (verrou posé, puis retiré) : la personne l'a demandé, rien n'est « revenu ».
        var notReplaced = applied
            .Where(v => !applied.Exists(w => w.At > v.At && w.Entry.Key.Identity == v.Entry.Key.Identity && !SettingValue.AreEquivalent(w.Entry.After, v.Entry.After)))
            .ToList();
        foreach (var change in Changes)
        {
            var written = notReplaced.Where(v => Maus.Core.Follow.WindowsUndid.WouldRewrite(change.Change, v.Entry)).ToList();
            var date = written.Max(v => (DateTimeOffset?)v.At);
            change.AppliedOn = date <= _planAuditAt ? date : null;
            if (change.AppliedOn is not null)
            {
                foreach (var (sessionId, entry, _) in written)
                {
                    states[(sessionId, entry.ChangeId)] = Maus.Core.Follow.FixHoldState.NotInPlace;
                }
            }
        }

        OnPropertyChanged(nameof(HasComeBackChanges));
        OnPropertyChanged(nameof(RecheckComeBackLabel));
        return states;
    }

    public bool HasComeBackChanges => Changes.Any(c => c.HasComeBack);

    public string RecheckComeBackLabel => T("Recocher les corrections qui ne sont plus en place ({0})", Changes.Count(c => c.HasComeBack));

    private ICommand? _recheckComeBack;

    public ICommand RecheckComeBackCommand => _recheckComeBack ??= new AsyncCommand(() =>
    {
        foreach (var change in Changes.Where(c => c.HasComeBack))
        {
            change.IsSelected = true;
            ShowMoreChanges |= MoreChanges.Contains(change);
        }
    });

    /// <summary>
    /// Séances qu'une annulation groupée peut défaire, la plus récente d'abord : on défait dans l'ordre inverse. Celles d'un
    /// autre compte n'en font pas partie : elles ne s'annulent qu'une par une, après l'avertissement. Il en va de même des
    /// valeurs sensibles (<see cref="SensitiveSettings"/>), dont chacune est montrée avant d'être remise, et des séances dont il ne
    /// reste que des valeurs changées depuis : elles seraient laissées telles quelles à chaque fois.
    /// </summary>
    /// <param name="day">Les seules séances de ce jour ; <c>null</c> pour toutes.</param>
    private List<SessionViewModel> RevertibleSessions(DateOnly? day) => SessionsInScope(day)
        .Where(s => SensitiveSettings.OrdinaryChanges(s.Session).Count > 0)
        .OrderByDescending(s => s.Session.CreatedAt)
        .ToList();

    private IEnumerable<SessionViewModel> SessionsInScope(DateOnly? day) => Sessions
        .Where(s => s.CanRevert && !s.IsFromAnotherAccount && (day is null || DateOnly.FromDateTime(s.Session.CreatedAt.LocalDateTime) == day));

    /// <summary>Ce qu'une annulation groupée laisse de côté, à dire avant et après ; <c>null</c> s'il n'y a rien.</summary>
    private string? SensitiveLeftOutNote(DateOnly? day)
    {
        var count = SessionsInScope(day).Sum(s => SensitiveSettings.Pending(s.Session).Count);
        return count == 0 ? null : Plural(count, T("{0} valeur sensible laissée de côté : elle s'annule à part sur la page Historique, où elle est montrée avant d'être remise."), T("{0} valeurs sensibles laissées de côté : elles s'annulent une par une sur la page Historique, où chacune est montrée avant d'être remise."));
    }

    /// <summary>Valeurs changées depuis leur correction, qu'une annulation groupée ne compte plus ; <c>null</c> s'il n'y en a pas.</summary>
    private string? ChangedSinceNote(DateOnly? day)
    {
        var count = SessionsInScope(day).Sum(s => s.Session.Entries.Count(e => e.State == EntryState.RevertSkipped && !SensitiveSettings.IsSensitive(e)));
        return count == 0 ? null : Plural(count, T("{0} valeur a changé depuis sa correction : MAUS la laisse telle quelle et « Tout annuler » ne la compte plus. Son bouton « Annuler cette correction » la vérifie de nouveau."), T("{0} valeurs ont changé depuis leur correction : MAUS les laisse telles quelles et « Tout annuler » ne les compte plus. Leur bouton « Annuler cette correction » les vérifie de nouveau."));
    }

    public bool HasRevertibleToday => RevertibleSessions(Today()).Count > 0;

    public string RevertTodayLabel => T("Tout annuler d'aujourd'hui ({0})", RevertibleSessions(Today()).Count);

    /// <summary>Il reste des séances d'avant aujourd'hui : « Tout annuler » va plus loin que « Tout annuler d'aujourd'hui ».</summary>
    public bool HasRevertibleEarlier => RevertibleSessions(day: null).Count > RevertibleSessions(Today()).Count;

    public string RevertEverythingLabel => Plural(RevertibleSessions(day: null).Count, T("Tout annuler ({0} séance)"), T("Tout annuler ({0} séances)"));

    private ICommand? _revertToday;

    private ICommand? _revertEverything;

    public ICommand RevertTodayCommand => _revertToday ??= new AsyncCommand(RevertTodayAsync);

    public ICommand RevertEverythingCommand => _revertEverything ??= new AsyncCommand(RevertEverythingAsync);

    internal Task RevertTodayAsync() => RevertManyAsync(Today());

    /// <summary>Toutes les séances, pour quitter MAUS proprement : leur nombre et leurs dates sont dans la question.</summary>
    internal Task RevertEverythingAsync() => RevertManyAsync(day: null);

    /// <summary>
    /// Annule plusieurs séances, chacune par la voie habituelle du moteur (une valeur changée entre-temps n'est pas écrasée).
    /// Au premier échec on s'arrête : les séances plus anciennes reposent sur celle qui n'a pas pu être défaite.
    /// </summary>
    private async Task RevertManyAsync(DateOnly? day)
    {
        if (SaysBusyBeforeRevert(null, null, day))
        {
            return;
        }

        var sessions = RevertibleSessions(day);
        var sensitiveNote = SensitiveLeftOutNote(day);
        var leftOut = string.Join(Environment.NewLine, new[] { sensitiveNote, ChangedSinceNote(day) }.Where(t => t is not null));
        if (sessions.Count == 0 || !ConfirmWriting(T("Annuler ?"), RevertQuestion(sessions, today: day == Today()) + Environment.NewLine + (leftOut.Length == 0 ? string.Empty : leftOut + Environment.NewLine) + T("Continuer ?")))
        {
            return;
        }

        // Regardé de nouveau après la question : un audit a pu commencer pendant qu'elle était ouverte.
        if (SaysBusyBeforeRevert(null, null, day))
        {
            ForgetRepairResultOnceShown();
            return;
        }

        var lines = new List<string> { T("Annulation :") };
        var undone = new List<RevertOutcome>();
        string? failure = null;
        var note = string.Empty;
        SetReverting(true);
        try
        {
            var stopped = false;
            foreach (var session in sessions.TakeWhile(_ => !stopped))
            {
                // Avec une valeur sensible ou une valeur « modifiée depuis » dans la séance, ses autres corrections sont annulées une à
                // une : la question vient de dire que celles-là restent telles quelles. Sinon, la séance d'un coup.
                var wholeSession = SensitiveSettings.Pending(session.Session).Count == 0 && session.Session.Entries.All(e => e.State != EntryState.RevertSkipped);
                var requests = wholeSession ? new string?[] { null } : SensitiveSettings.OrdinaryChanges(session.Session).ToArray<string?>();
                ForgetJournalReading();
                foreach (var changeId in requests)
                {
                    var result = await WriteAsync(() => Engine.RevertAsync(session.Session.Id, changeId, force: false, CancellationToken.None));
                    _untouchedReading = false;
                    NoteWritten(result);
                    undone.AddRange(result.Entries);
                    lines.AddRange(LinesOf(session, result));
                    if (result.Error is { } error)
                    {
                        failure = T("Arrêt à la séance du {0} : {1}", session.When, error);
                        lines.Add(failure);
                        stopped = true;
                        break;
                    }

                    // Les séances plus anciennes reposent sur celle qui n'a pas pu être défaite entièrement.
                    if (result.Entries.Any(e => e.Status == RevertStatus.Failed))
                    {
                        failure = T("Arrêt à la séance du {0} : une valeur n'a pas pu être remise, les séances plus anciennes restent en place.", session.When);
                        lines.Add(failure);
                        stopped = true;
                        break;
                    }
                }

                // Sans attendre la suite ni l'audit de vérification : la liste dit tout de suite ce qui vient d'être annulé.
                await TryRefreshJournalAsync();
            }

            // Recompté d'après le journal relu : une valeur a pu être trouvée modifiée pendant cette annulation.
            lines.AddRange(new[] { sensitiveNote, ChangedSinceNote(day) }.OfType<string>());

            AnswerRevert(AfterUndo(string.Join(Environment.NewLine, lines), undone));
            _onlyVerifying = true;
            if (!await RunAuditAsync())
            {
                note = AuditFailedNote();
                FixReport += note;
            }
        }
        catch (Maus.Core.Engine.Broker.EngineDeclinedException declined)
        {
            KeepReadingIfUntouched();
            failure = declined.Message;
            note = NoNewAuditNote();
            AnswerRevert(AfterUndo(string.Join(Environment.NewLine, lines) + Environment.NewLine + declined.Message, undone) + note);
        }
        catch (Exception ex)
        {
            Maus.Core.Diagnostics.CrashLog.Write(ex, "annulation");
            failure = T("L'annulation a échoué : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            note = NoNewAuditNote();
            AnswerRevert(AfterUndo(string.Join(Environment.NewLine, lines) + Environment.NewLine + failure, undone) + note);
        }
        finally
        {
            RestoreRepairResult();
            SetReverting(false);
            _onlyVerifying = false;
        }

        await TryRefreshJournalAsync();
        ForgetRestartIfUndone(undone);
        AnnounceUndone(undone, failure, note);
        ResumeKeptRevert();
    }

    /// <summary>Une réponse du moteur à une annulation : une valeur au moins a pu être remise, et les constats affichés datent d'avant.</summary>
    private void NoteWritten(RevertResult result)
    {
        _notReadAgain |= result.Entries.Count > 0;
        _mayHaveWritten |= result.Entries.Count > 0;
    }

    /// <summary>Une ligne de compte rendu par valeur ; son titre vient du journal, gardé dans la langue du jour de la correction.</summary>
    private static IEnumerable<string> LinesOf(SessionViewModel session, RevertResult result) =>
        result.Entries.Select(e => $"• [{Labels.Of(e.Status)}] " + T("{0} : {1}", SessionViewModel.TodaysTitle(session.Session, e.Title), e.Message));

    /// <summary>La fin d'une annulation pour le lecteur d'écran : combien de réglages, ce qui l'a arrêtée, ce qu'il reste à faire.</summary>
    /// <param name="note">Ce que l'écran dit des constats affichés, s'ils datent d'avant l'annulation ; vide sinon.</param>
    private void AnnounceUndone(IReadOnlyList<RevertOutcome> undone, string? failure, string note) =>
        AnnounceWorkEnd(RevertCounts(undone), failure, RevertNeeds.Of(undone, LastBoot).Text, note);

    /// <summary>
    /// Comme après des corrections : le compte rendu dit s'il faut redémarrer, le bouton de l'Explorateur apparaît et le rappel de
    /// redémarrage est posé, d'après les seules valeurs vraiment remises.
    /// </summary>
    private string AfterUndo(string report, IReadOnlyList<RevertOutcome> undone)
    {
        var needs = RevertNeeds.Of(undone, LastBoot);
        NeedsExplorerRestart |= needs.Explorer;
        if (needs.Effect == ChangeEffect.Restart)
        {
            RememberRestart(DateTimeOffset.Now);
        }

        return needs.Text is { } text ? report + Environment.NewLine + text : report;
    }

    /// <summary>
    /// Corrections, autre annulation ou audit en cours : une annulation lancée maintenant aurait un audit de vérification
    /// refusé (un audit tourne déjà), donc un compte rendu « échec » inexact. Le dit en tête du compte rendu affiché, sans
    /// l'effacer, et renvoie vrai. Demandée sur la page Historique, l'annulation est gardée (<see cref="_keptRevert"/>).
    /// </summary>
    /// <param name="sessionId">La séance demandée ; <c>null</c> pour « Tout annuler ».</param>
    /// <param name="changeId">Une seule de ses corrections ; <c>null</c> pour toute la séance.</param>
    /// <param name="day">Le jour du clic, pour « Tout annuler d'aujourd'hui » : le travail en cours peut finir après minuit.</param>
    private bool SaysBusyBeforeRevert(string? sessionId, string? changeId, DateOnly? day = null)
    {
        var busy = IsApplying ? T("Corrections en cours : attendez qu'elles soient finies avant d'annuler.")
            : _reverting ? T("Annulation en cours : attendez qu'elle soit finie avant d'en lancer une autre.")
            : IsRunning ? T("Audit en cours : attendez qu'il soit fini avant d'annuler.")
            : null;

        // La dernière demande gagne, même si elle part tout de suite : celle d'avant ne revient pas après elle.
        _keptRevert = busy is not null && SelectedTab == TabHistory ? (sessionId, changeId, day) : null;
        if (busy is not null)
        {
            SayAboveReport(_keptRevert is null ? busy : busy + " " + T("Votre dernière demande est gardée : MAUS vous posera la question dès la fin, si vous restez sur cette page."));
        }

        return busy is not null;
    }

    /// <summary>
    /// L'annulation demandée sur la page Historique pendant un travail, une seule : elle attend la fin de ce travail, puis repart par son
    /// bouton, donc avec sa question. Gardée par ses identifiants, jamais avec la séance affichée : la liste est refaite d'ici là.
    /// </summary>
    private (string? SessionId, string? ChangeId, DateOnly? Day)? _keptRevert;

    /// <summary>Page Historique quittée, ou MAUS fermé : la demande gardée tombe, avec la phrase qui l'annonçait.</summary>
    private void ForgetKeptRevert()
    {
        if (_keptRevert is not null)
        {
            _keptRevert = null;
            RemoveBusyAnswer();
        }
    }

    /// <summary>Début d'un audit de vérification : le compte rendu vient d'être récrit, et ce qui attend encore doit s'y lire.</summary>
    private void SayWaitingAnswersAgain()
    {
        if (_keptRevert is not null && _busyAnswer is { } kept)
        {
            FixReport = AboveFixReport(kept);
        }

        if (_restartRefusal is { } refusal)
        {
            FixReport = AboveFixReport(refusal);
        }
    }

    /// <summary>Tout à la fin d'un travail, sa liste relue et son résultat annoncé : la demande gardée repart. L'audit qui vérifie une écriture n'en est pas la fin.</summary>
    private void ResumeKeptRevert()
    {
        if (_keptRevert is not null && !IsWriting)
        {
            Maus.Core.Diagnostics.BackgroundTasks.Forget(ResumeKeptRevertAsync(), "annulation gardée : reprise");
        }
    }

    private async Task ResumeKeptRevertAsync()
    {
        // L'écran montre d'abord la fin de ce travail.
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (ComponentDispatcher.IsThreadModal)
        {
            // Une seule question à la fois : « Redémarrer l'Explorateur ? » ou « Fermer MAUS ? » peut déjà être ouverte.
            ComponentDispatcher.LeaveThreadModal += OnOtherWindowClosed;
            return;
        }

        if (_keptRevert is not { } kept)
        {
            return;
        }

        _keptRevert = null;
        if (!CanReadJournalSilently())
        {
            // Droits refermés entre-temps : les boutons de la page sont gris, et rien ne redemande l'accord de Windows sans un nouveau clic.
            SayAboveReport(T("Pour annuler, cliquez d'abord sur « Toutes les fonctionnalités », en haut de la fenêtre."));
        }
        else if (RevertButton(kept.SessionId, kept.ChangeId, kept.Day) is { } button)
        {
            // Un autre travail a pu commencer juste avant : le bouton garde alors la demande de nouveau.
            button.Execute(null);
        }
        else if (_journalNotice is not null && !Sessions.Any(s => s.Session.Id == kept.SessionId))
        {
            // Journal mal relu : ce qui manque à la liste (cette séance, ou tout) est peut-être toujours en place, « déjà annulé » serait faux.
            SayAboveReport(T("Votre dernière demande n'a rien annulé : le journal des corrections n'a pas pu être relu en entier. Cliquez sur « Actualiser », puis refaites votre demande."));
        }
        else
        {
            SayAboveReport(T("Rien de plus à annuler : ce que vous avez demandé est déjà annulé, ou n'est plus dans la liste."));
        }
    }

    private void OnOtherWindowClosed(object? sender, EventArgs e)
    {
        ComponentDispatcher.LeaveThreadModal -= OnOtherWindowClosed;
        ResumeKeptRevert();
    }

    /// <summary>Le bouton de cette demande dans la liste telle qu'elle est maintenant ; <c>null</c> s'il n'a plus rien à annuler.</summary>
    private ICommand? RevertButton(string? sessionId, string? changeId, DateOnly? day)
    {
        if (sessionId is null)
        {
            // Minuit passé depuis le clic : « Tout annuler d'aujourd'hui » de la page parle déjà d'un autre jour.
            return RevertibleSessions(day).Count == 0 ? null
                : day is null ? RevertEverythingCommand
                : day == Today() ? RevertTodayCommand
                : new AsyncCommand(() => RevertManyAsync(day));
        }

        var session = Sessions.FirstOrDefault(s => s.Session.Id == sessionId && s.CanRevert);
        return changeId is null ? session?.RevertCommand : session?.Changes.FirstOrDefault(c => c.ChangeId == changeId && c.CanRevert)?.RevertCommand;
    }

    /// <summary>« Attendez… », affiché au-dessus du compte rendu tant que le travail nommé n'est pas fini ; ou pourquoi la demande gardée est tombée, jusqu'à la fin du travail suivant ou à ce qui y répond (journal relu en entier, droits ouverts).</summary>
    private string? _busyAnswer;

    /// <summary>
    /// « Attendez… » pour « Redémarrer le PC », à côté de la phrase précédente et sans la remplacer : l'annulation gardée doit rester annoncée.
    /// Part avec la dernière opération en cours, mesure et réparation de Windows comprises.
    /// </summary>
    private string? _restartRefusal;

    /// <summary>Met cette phrase au-dessus du compte rendu, à la place de la précédente.</summary>
    private void SayAboveReport(string answer)
    {
        RemoveBusyAnswer();
        _busyAnswer = answer;
        AnswerRevert(AboveFixReport(answer));
    }

    /// <summary>Refuse « Redémarrer le PC » au-dessus du compte rendu, où la page Historique remonte : le bouton est tout en bas.</summary>
    private void SayRestartRefused(string busy)
    {
        var alreadyWaiting = _restartRefusal is not null;
        _restartRefusal = busy;
        AnswerRevert(AboveFixReport(busy));
        if (!alreadyWaiting)
        {
            Maus.Core.Diagnostics.BackgroundTasks.Forget(EndRestartRefusalWhenFreeAsync(), "redémarrage du PC refusé : compte rendu");
        }
    }

    /// <summary>
    /// Plus rien en cours : cette phrase s'en va, le compte rendu en dessous reste. La page ne bouge pas : ce n'est pas une nouvelle réponse.
    /// Un compte rendu écrit entre-temps l'a déjà remplacée : il n'y a alors rien à retirer.
    /// </summary>
    private void EndBusyAnswer()
    {
        if (!IsWriting && !IsRunning)
        {
            RemoveBusyAnswer();
        }

        EndRestartRefusal();
    }

    private void RemoveBusyAnswer()
    {
        if (_busyAnswer is { } answer)
        {
            _busyAnswer = null;
            FixReport = WithoutAnswer(answer);
        }
    }

    private void EndRestartRefusal()
    {
        if (_restartRefusal is not { } refusal)
        {
            return;
        }

        if (!IsBusyForLanguageChange)
        {
            _restartRefusal = null;
            FixReport = WithoutAnswer(refusal);
        }
        else if (!FixReport.Contains(refusal, StringComparison.Ordinal))
        {
            // Des corrections faites pendant une réparation de Windows ont récrit le compte rendu : la phrase est toujours vraie.
            FixReport = AboveFixReport(refusal);
        }
    }

    /// <summary>Le compte rendu à recopier sur l'accueil simple, sans le refus du redémarrage : il partirait du compte rendu, pas de la copie.</summary>
    private string FixReportForHome => _restartRefusal is { } refusal ? WithoutAnswer(refusal) : FixReport;

    /// <summary>Une mesure ou un outil de Windows peut finir sans audit ni correction : le refus du redémarrage part alors avec lui.</summary>
    private async Task EndRestartRefusalWhenFreeAsync()
    {
        while (_restartRefusal is not null && IsBusyForLanguageChange)
        {
            await Task.Delay(500);
        }

        EndRestartRefusal();
    }

    /// <summary>Une réponse passagère, au-dessus du compte rendu affiché, qui reste ; une seule fois si elle y est déjà.</summary>
    private string AboveFixReport(string answer) =>
        WithoutAnswer(answer) is { Length: > 0 } rest ? answer + Environment.NewLine + Environment.NewLine + rest : answer;

    /// <summary>Le compte rendu sans cette réponse passagère : seule, au-dessus du reste, ou tout en bas sous une autre.</summary>
    private string WithoutAnswer(string answer)
    {
        var gap = Environment.NewLine + Environment.NewLine;
        return FixReport == answer ? string.Empty
            : FixReport.EndsWith(gap + answer, StringComparison.Ordinal) ? FixReport[..^(gap.Length + answer.Length)]
            : FixReport.Replace(answer + gap, string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// Le compte rendu d'une annulation, en une phrase pour l'accueil simple : combien de réglages, puis ce qu'il faut encore savoir. Une
    /// ligne par réglage reste dans <see cref="FixReport"/>, affiché dans l'Historique. <c>null</c> si aucun réglage n'a été traité.
    /// </summary>
    private string? RevertSummary(IReadOnlyList<RevertOutcome> undone, string? error, string note)
    {
        if (RevertCounts(undone) is not { } counts)
        {
            return null;
        }

        var sentence = counts + " " + (_moreTools ? T("Le détail est dans « Historique ».") : T("Le détail est dans « Plus d'outils », puis « Historique »."));
        var needs = RevertNeeds.Of(undone, LastBoot).Text;
        return string.Join(Environment.NewLine, new[] { sentence, error, needs }.OfType<string>()) + note;
    }

    /// <summary>« 2 réglages remis, 1 réglage laissé tel quel. » ; <c>null</c> si aucun réglage n'a été traité.</summary>
    private static string? RevertCounts(IReadOnlyList<RevertOutcome> undone)
    {
        if (undone.Count == 0)
        {
            return null;
        }

        int Count(params RevertStatus[] statuses) => undone.Count(e => statuses.Contains(e.Status));
        var counts = new (int Count, string One, string Many)[]
        {
            (Count(RevertStatus.Reverted), T("{0} réglage remis"), T("{0} réglages remis")),
            (Count(RevertStatus.Skipped), T("{0} réglage déjà à sa valeur d'origine"), T("{0} réglages déjà à leur valeur d'origine")),
            (Count(RevertStatus.ChangedSince, RevertStatus.WrongAccount), T("{0} réglage laissé tel quel"), T("{0} réglages laissés tels quels")),
            (Count(RevertStatus.Failed), T("{0} réglage n'a pas pu être remis"), T("{0} réglages n'ont pas pu être remis")),
        };
        return string.Join(", ", counts.Where(c => c.Count > 0).Select(c => Plural(c.Count, c.One, c.Many))) + ".";
    }

    /// <param name="confirmed">Appelé quand la personne a répondu oui, juste avant de commencer.</param>
    /// <returns>Ce qui a été fait, en une phrase ; <c>null</c> si <see cref="FixReport"/> suffit (rien n'a été annulé).</returns>
    private async Task<string?> RevertAsync(SessionViewModel session, string? changeId, Action? confirmed = null)
    {
        if (SaysBusyBeforeRevert(session.Session.Id, changeId))
        {
            return null;
        }

        var what = changeId is null
            ? T("MAUS va remettre les valeurs d'origine de la séance du {0}.", session.When)
            : T("MAUS va remettre les valeurs d'origine de la correction « {0} ».", SessionViewModel.TitleOf(session.Session, session.Session.Entries.First(e => e.ChangeId == changeId)));
        if (session.IsFromAnotherAccount)
        {
            what += Environment.NewLine + JournalSession.AnotherAccountNotice;
        }

        // Ce que la correction avait retiré peut être justement ce qui va revenir : la valeur est montrée, pas seulement « d'origine ».
        if (SensitiveSettings.Pending(session.Session, changeId) is { Count: > 0 } sensitive)
        {
            what += Environment.NewLine + SensitiveSettings.Question(sensitive);
        }

        if (!session.CanRevert || !ConfirmWriting(T("Annuler ?"), what + Environment.NewLine + T("Continuer ?")))
        {
            return null;
        }

        // Regardé de nouveau après la question : un audit a pu commencer pendant qu'elle était ouverte.
        if (SaysBusyBeforeRevert(session.Session.Id, changeId))
        {
            ForgetRepairResultOnceShown();
            return null;
        }

        confirmed?.Invoke();
        IReadOnlyList<RevertOutcome> undone = [];
        string? summary = null;
        string? failure = null;
        var note = string.Empty;
        try
        {
            SetReverting(true);
            ForgetJournalReading();
            var result = await WriteAsync(() => Engine.RevertAsync(session.Session.Id, changeId, force: false, CancellationToken.None));
            _untouchedReading = false;
            NoteWritten(result);
            var report = LinesOf(session, result).ToList();
            if (result.Error is null || report.Count > 0)
            {
                report.Insert(0, T("Annulation :"));
            }

            if (result.Error is { } error)
            {
                report.Add(error);
            }

            undone = result.Entries;
            failure = result.Error;
            AnswerRevert(AfterUndo(string.Join(Environment.NewLine, report), undone));

            // Sans attendre l'audit de vérification : la liste dit tout de suite ce qui vient d'être annulé.
            await TryRefreshJournalAsync();

            _onlyVerifying = true;
            SayWorkStep(T("Vérification par un nouvel audit"));

            // Audit en échec : les constats affichés sont encore ceux d'avant l'annulation, il faut le dire.
            if (!await RunAuditAsync())
            {
                note = AuditFailedNote();
                FixReport += note;
            }

            summary = RevertSummary(undone, result.Error, note);
        }
        catch (Maus.Core.Engine.Broker.EngineDeclinedException declined)
        {
            KeepReadingIfUntouched();
            failure = declined.Message;
            note = NoNewAuditNote();
            AnswerRevert(failure + note);
        }
        catch (Exception ex)
        {
            Maus.Core.Diagnostics.CrashLog.Write(ex, "annulation");
            failure = T("L'annulation a échoué : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            note = NoNewAuditNote();
            AnswerRevert(failure + note);
        }
        finally
        {
            RestoreRepairResult();
            SetReverting(false);
            _onlyVerifying = false;
        }

        // Même si l'audit qui suit échoue, la liste des séances doit dire ce qui vient d'être annulé.
        await TryRefreshJournalAsync();
        ForgetRestartIfUndone(undone);
        AnnounceUndone(undone, failure, note);
        ResumeKeptRevert();
        return summary;
    }

    /// <summary>
    /// Page Historique affichée : la liste se charge d'elle-même dès que le journal se lit sans rien demander (moteur en marche, ou MAUS lancé
    /// en administrateur), et de nouveau si la dernière lecture a échoué. Aucun audit n'est lancé. « Voir mes corrections » ou « Actualiser »
    /// déjà en cours : cette lecture-là suffit.
    /// </summary>
    internal Task LoadShownJournalAsync() =>
        SelectedTab == TabHistory && (!_journalRead || _journalListing is null) && !IsWriting && RefreshJournalCommand.CanExecute(null) && CanReadJournalSilently()
            ? TryRefreshJournalAsync()
            : Task.CompletedTask;

    /// <summary>Après un audit ou une annulation : moteur arrêté entre-temps, relire le journal demanderait une autorisation que personne n'a voulue.</summary>
    private Task RefreshJournalUnlessEngineStoppedAsync() => RefreshJournalAsync(withoutAsking: true);

    /// <summary>La même relecture, après une écriture ou à l'ouverture de l'Historique : son échec ne change rien à ce qui a été fait, ni au compte rendu déjà affiché. La page Historique le dit.</summary>
    private async Task TryRefreshJournalAsync()
    {
        try
        {
            await RefreshJournalUnlessEngineStoppedAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Maus.Core.Diagnostics.CrashLog.Write(ex, "relecture du journal");
            _journalFailure = Maus.Core.Diagnostics.ErrorText.For(ex);
            OnPropertyChanged(nameof(JournalSummary));
        }
    }
}
