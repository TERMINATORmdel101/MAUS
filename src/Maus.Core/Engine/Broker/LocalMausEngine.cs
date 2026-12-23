using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Engine.Broker;

/// <summary>
/// Le moteur dans le processus courant : les tests, la fenêtre lancée en administrateur, et le processus « moteur » administrateur lui-même
/// (qui sert ces opérations à l'interface par <see cref="EngineServer"/>). Il garde son propre audit : les corrections sont
/// toujours préparées d'après lui, jamais d'après des constats venus de l'extérieur.
/// </summary>
public sealed partial class LocalMausEngine : IMausEngine
{
    private readonly AuditEngine _audit;
    private readonly Func<AuditContext> _createContext;
    private readonly Func<AuditContext, FixContext> _createFixContext;
    private readonly IPreferencesStore _preferences;
    private readonly IJournalStore _journal;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>MAUS se ferme (<see cref="FinishBeforeClosing"/>) : plus aucune correction ne commence.</summary>
    private readonly CancellationTokenSource _closing = new();

    /// <summary>Opérations en cours qui ne se coupent pas : corrections, annulation, création d'un point de restauration, retrait puis redétection d'une carte graphique.</summary>
    private readonly List<Task> _unfinished = [];
    private AuditContext? _context;
    private IReadOnlyList<ModuleResult> _results = [];

    /// <summary>
    /// Le moteur tourne sous un autre compte que la personne de la session (<see cref="FixContext.ElevatedAsAnotherUser"/>) :
    /// les constats de profil sont mis à part, et aucune correction de profil n'est proposée (elle serait sautée).
    /// </summary>
    private bool _anotherAccount;

    public LocalMausEngine(
        AuditEngine? audit = null,
        Func<AuditContext>? createContext = null,
        Func<AuditContext, FixContext>? createFixContext = null,
        IPreferencesStore? preferences = null,
        IJournalStore? journal = null)
    {
        _audit = audit ?? AuditEngine.CreateWithBuiltInModules();
        _createContext = createContext ?? AuditContext.CreateDefault;
        _createFixContext = createFixContext ?? FixContext.CreateDefault;
        _preferences = preferences ?? FilePreferencesStore.CreateDefault();
        _journal = journal ?? FileJournalStore.CreateDefault();
    }

    /// <summary>
    /// Confirmation affichée par le moteur lui-même avant une action sensible (<see cref="IEngineConfirmation"/>) ; posée
    /// seulement pour le moteur séparé (<c>MAUS.exe --engine</c>). <c>null</c> : MAUS administrateur dans un seul processus,
    /// où la confirmation de la fenêtre suffit (rien ne sépare alors la fenêtre du moteur).
    /// </summary>
    public IEngineConfirmation? Confirmation { get; init; }

    /// <summary>Après plusieurs « Non », ces questions s'arrêtent un moment (les tests lui donnent leur horloge).</summary>
    internal EngineQuestionPause QuestionPause { get; init; } = new(() => TimeSpan.FromMilliseconds(Environment.TickCount64));

    /// <summary>
    /// <c>null</c> si aucune confirmation n'est demandée ici, ou si l'utilisateur répond « Oui » dans celle du moteur ; sinon, ce que
    /// l'écran doit dire : <paramref name="afterNo"/>, ou que les questions sont en pause (<see cref="EngineQuestionPause"/>). Une seule
    /// question à la fois : celles qui attendaient leur tour suivent la pause elles aussi. Un « Oui » n'agit plus si la demande a été
    /// abandonnée pendant la question.
    /// </summary>
    /// <exception cref="OperationCanceledException">L'interface a abandonné la demande.</exception>
    private string? Refusal(string title, string message, string afterNo, CancellationToken cancellationToken)
    {
        if (Confirmation is { } confirmation)
        {
            lock (QuestionPause)
            {
                if (QuestionPause.Remaining is { } left)
                {
                    return T("MAUS a demandé {0} fois une confirmation sans recevoir de « Oui ». Par sécurité, il n'en demande plus pour le moment : cette action n'a pas été faite. Vous pourrez recommencer dans {1} min.",
                        EngineQuestionPause.MaxRefusals, (int)Math.Ceiling(left.TotalMinutes));
                }

                // Abandonnée pendant qu'elle attendait son tour : elle ne se pose plus.
                cancellationToken.ThrowIfCancellationRequested();
                var yes = confirmation.Confirm(title, message);
                QuestionPause.Answered(yes);
                if (!yes)
                {
                    return afterNo;
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    public async Task<AuditRun> RunAuditAsync(IProgress<ModuleResult>? progress, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var context = await Task.Run(_createContext, cancellationToken).ConfigureAwait(false);
            var snapshot = await SnapshotAsync(context).ConfigureAwait(false);
            var anotherAccount = snapshot.ElevatedAsAnotherUser;

            // Autre compte : chaque module arrive déjà avec ses constats de profil mis à part, jamais présentés comme ceux de l'utilisateur.
            var shown = anotherAccount && progress is not null ? new ChangedProgress(progress, r => SetAside(r, context)) : progress;
            var results = await _audit.RunAsync(context, shown, cancellationToken: cancellationToken, skip: context.Preferences.SkippedModules).ConfigureAwait(false);
            if (anotherAccount)
            {
                results = await Task.Run(() => (IReadOnlyList<ModuleResult>)[.. results.Select(r => SetAside(r, context))], cancellationToken).ConfigureAwait(false);
            }

            _context = context;
            _results = results;
            _anotherAccount = anotherAccount;
            return new AuditRun(snapshot, results);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ModuleResult?> RunModuleAsync(string moduleId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_context is null || _audit.Modules.FirstOrDefault(m => m.Id == moduleId) is not { } module)
            {
                return null;
            }

            // Les choix de l'utilisateur ont pu changer (c'est souvent la raison de la relance) : relus avant le module. Le matériel, Windows
            // et l'heure aussi : la photo prise au début de l'audit date d'avant le geste de la personne (un pilote installé, par exemple), et
            // le module relancé répondrait sur elle.
            var kept = _context.WithPreferences(_preferences.Load());
            _context = await Task.Run(() => kept with
            {
                Hardware = HardwareProfileBuilder.Build(kept.Cim, kept.Registry),
                Windows = WindowsInfo.Read(kept.Registry),
                Now = DateTimeOffset.Now,
            }, cancellationToken).ConfigureAwait(false);
            var result = await AuditEngine.RunModuleAsync(module, _context, cancellationToken).ConfigureAwait(false);
            if (_anotherAccount)
            {
                var context = _context;
                result = await Task.Run(() => SetAside(result, context), cancellationToken).ConfigureAwait(false);
            }

            // Une relecture en échec ne dit rien du PC : la dernière lecture réussie reste, sinon les corrections de ce module disparaîtraient de
            // la liste. Les marques « voulu », elles, suivent les préférences d'aujourd'hui.
            _results = result.Error is null
                ? [.. _results.Where(r => r.ModuleId != module.Id), result]
                : [.. _results.Select(r => r.ModuleId == module.Id ? Acknowledgements.Apply(r, _context.Preferences) : r)];

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<PlannedChange>> PlanAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_context is not { } audited)
            {
                return [];
            }

            // Hors du fil de l'appelant : le plan relit le système, et c'est le fil de la fenêtre pour MAUS lancé en administrateur.
            return await Task.Run(() =>
            {
                var context = audited.WithPreferences(_preferences.Load());
                _context = context;
                var plan = FixEngine.Plan(_audit, _results, context);
                return _anotherAccount ? [.. plan.Where(c => !c.IsUserScoped)] : plan;
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ApplyResult> ApplyAsync(IReadOnlyList<string> changeIds, ApplyOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changeIds);
        ArgumentNullException.ThrowIfNull(options);

        // Fermeture de MAUS ou demande abandonnée : la correction commencée va au bout, les suivantes ne sont pas faites.
        using var link = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
        var stop = link.Token;
        await _gate.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            if (_context is not { } audited)
            {
                return new ApplyResult(null, [], null, T("Aucun audit : lancez d'abord l'audit."));
            }

            // Les corrections sont reprises dans le plan du moteur : un identifiant inconnu est ignoré, jamais inventé.
            var wanted = new HashSet<string>(changeIds, StringComparer.Ordinal);
            return await ToTheEndAsync(() =>
            {
                var context = audited.WithPreferences(_preferences.Load());
                _context = context;
                var selected = FixEngine.Plan(_audit, _results, context).Where(c => wanted.Contains(c.Id)).ToList();

                // Questions écrites par le moteur d'après son propre plan, jamais d'après un texte reçu de l'interface.
                var questions = selected.Where(c => c.EngineQuestion is not null).Select(c => c.EngineQuestion!).ToList();
                if (questions.Count > 0 && Refusal(T("logiciel de sécurité au démarrage"), string.Join(Environment.NewLine, questions),
                        T("Réponse Non dans la fenêtre du moteur : aucune correction n'a été appliquée."), stop) is { } refusal)
                {
                    return ApplyResult.Block(refusal);
                }

                var fixes = new FixEngine(_createFixContext(context));
                return selected.Count == 0 && wanted.Count > 0 && fixes.GetBlockingReason() is null
                    ? ApplyResult.Block(T("Aucune correction n'a été appliquée : le nouveau contrôle ne propose plus celles que vous avez choisies. Relancez l'audit pour mettre la liste à jour."))
                    : fixes.Apply(selected, options, stop);
            }, stop).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RecordVerificationAsync(string sessionId, IReadOnlyList<VerifiedOutcome> verified, CancellationToken cancellationToken)
    {
        // Même verrou que l'application : le journal n'est jamais touché par deux demandes à la fois.
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => new FixEngine(_createFixContext(_context ?? _createContext())).RecordVerification(sessionId, verified), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RevertResult> RevertAsync(string sessionId, string? changeId, bool force, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Une valeur sensible n'est remise qu'après un « Oui » dans la fenêtre du moteur, qui la montre telle qu'elle est journalisée.
            // Aucun jeton pour l'annulation elle-même : arrêtée au milieu, elle laisserait une correction à moitié défaite.
            string? refusal = null;
            var result = await ToTheEndAsync(() => new FixEngine(_createFixContext(_context ?? _createContext())).Revert(
                sessionId, force, changeId, sensitive => (refusal = Refusal(T("annulation sensible"), SensitiveSettings.Question(sensitive), FixEngine.SensitiveUndoRefused, cancellationToken)) is null), cancellationToken).ConfigureAwait(false);
            return refusal is null ? result : result with { Error = refusal };
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<JournalListing> BrowseJournalAsync(CancellationToken cancellationToken) =>
        Task.Run(() => _journal.Browse(), cancellationToken);

    public Task<JournalSession?> LoadSessionAsync(string sessionId, CancellationToken cancellationToken) =>
        Task.Run(() => _journal.Load(sessionId), cancellationToken);

    public Task<PreferencesState> LoadPreferencesAsync(CancellationToken cancellationToken) =>
        Task.Run(() => State(_preferences.Load()), cancellationToken);

    /// <summary>
    /// Marque déjà accordée pour cette valeur, écrite dans cette langue. Tout le reste demande la confirmation du moteur, y
    /// compris une marque reprise après un changement de langue (0.8.7.1) : une marque ne vaut que pour la valeur que l'utilisateur
    /// a vue, et un texte d'une autre langue ne permet pas de dire que la situation est la même.
    /// </summary>
    internal static bool IsKnownAcknowledgement(Acknowledgement mark, IEnumerable<Acknowledgement> known) =>
        known.Any(old => old.FindingId == mark.FindingId && old.Current == mark.Current && old.Language == mark.Language && old.State == mark.State && old.Item == mark.Item);

    public Task<PreferencesState> SavePreferencesAsync(UserPreferences preferences, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            try
            {
                // Nouveau constat marqué « voulu » : l'audit de la semaine ne le signalera plus, confirmation du moteur.
                var current = _preferences.Load();
                var added = preferences.Acknowledged.Where(a => !IsKnownAcknowledgement(a, current.Acknowledged))
                    .Select(a => a.FindingId).Distinct(StringComparer.Ordinal).ToList();
                if (added.Count > 0 && Refusal(T("constat « voulu »"),
                        T("Marquer comme « voulu » : {0} ? MAUS ne le signalera plus, ni dans l'audit ni dans celui de la semaine, tant que la situation ne change pas.", FindingNames(added)),
                        T("Marquage « voulu » annulé : rien n'a changé."), cancellationToken) is { } markRefused)
                {
                    return State(current) with { NotSaved = markRefused };
                }

                // « Jamais » cache tout d'un coup, même un problème rouge : confirmation du moteur comme pour un constat « voulu ».
                if (preferences.WeeklyNotification == WeeklyNotification.Never && current.WeeklyNotification != WeeklyNotification.Never
                    && Refusal(T("audit de la semaine"), T("Ne plus rien signaler après l'audit de la semaine, même un problème rouge ?"),
                        T("Choix de notification annulé : rien n'a changé."), cancellationToken) is { } silenceRefused)
                {
                    return State(current) with { NotSaved = silenceRefused };
                }

                // Module décoché : l'audit ne le vérifiera plus, confirmation du moteur comme pour un constat « voulu ».
                var skipped = preferences.SkippedModules.Except(current.SkippedModules, StringComparer.Ordinal).ToList();
                if (skipped.Count > 0 && Refusal(T("module non audité"),
                        T("Ne plus auditer : {0} ? Ces modules ne seront plus vérifiés et le score sera partiel, jusqu'à ce que vous les recochiez. L'audit de la semaine reste complet.", ModuleNames(skipped)),
                        T("Choix des modules annulé : rien n'a changé."), cancellationToken) is { } modulesRefused)
                {
                    return State(current) with { NotSaved = modulesRefused };
                }

                // Réglages inconnus de cette version : seuls ceux du fichier protégé comptent, jamais ceux reçus par le canal.
                var kept = preferences with { UnknownSettings = current.UnknownSettings };
                _preferences.Save(kept);
                return State(kept);
            }
            catch (PreferencesNotSavedException ex)
            {
                return State(ex.Kept) with { NotSaved = ex.Message };
            }
        }, cancellationToken);

    /// <summary>
    /// Noms lus dans l'audit du moteur, jamais le texte reçu de l'interface : cette question existe pour résister à une interface
    /// compromise, qui ne doit pas pouvoir y écrire ce qu'elle veut.
    /// </summary>
    private string FindingNames(IEnumerable<string> ids)
    {
        var findings = _results.SelectMany(r => r.Findings).ToList();
        return string.Join(", ", ids.Select(id => findings.Find(f => f.Id == id)?.Title ?? T("constat inconnu")).Distinct(StringComparer.Ordinal));
    }

    /// <summary>Comme <see cref="FindingNames"/>, d'après la liste des modules du moteur.</summary>
    private string ModuleNames(IEnumerable<string> ids) =>
        string.Join(", ", ids.Select(id => _audit.Modules.FirstOrDefault(m => m.Id == id)?.Title ?? T("module inconnu")).Distinct(StringComparer.Ordinal));

    /// <summary>
    /// MAUS lancé en administrateur se ferme : son moteur vit dans le même processus, qui ne doit pas s'arrêter au milieu d'une
    /// écriture. La correction commencée va au bout et les suivantes ne sont pas faites ; une annulation, un point de restauration
    /// en cours de création ou une carte graphique retirée va au bout aussi. L'attente est bornée, comme pour le moteur séparé
    /// (<see cref="EngineServer.DrainTimeout"/>).
    /// </summary>
    /// <returns><c>false</c> si une opération est toujours en cours après <paramref name="limit"/>.</returns>
    public bool FinishBeforeClosing(TimeSpan limit)
    {
        _closing.Cancel();
        Task[] running;
        lock (_unfinished)
        {
            running = [.. _unfinished];
        }

        try
        {
            return Task.WaitAll(running, limit);
        }
        catch (AggregateException)
        {
            // Une opération en échec est finie : son erreur est allée à qui l'attendait.
            return running.All(task => task.IsCompleted);
        }
    }

    /// <summary>
    /// Commence une opération que la fermeture de MAUS doit laisser finir (<see cref="FinishBeforeClosing"/>). Sous un seul verrou :
    /// ou bien la fermeture la voit et l'attend, ou bien elle ne commence pas.
    /// </summary>
    /// <exception cref="OperationCanceledException">MAUS se ferme déjà : rien n'a commencé.</exception>
    private Task<TResult> ToTheEndAsync<TResult>(Func<TResult> operation, CancellationToken cancellationToken = default) =>
        ToTheEndAsync(() => Task.FromResult(operation()), cancellationToken);

    private Task<TResult> ToTheEndAsync<TResult>(Func<Task<TResult>> operation, CancellationToken cancellationToken = default)
    {
        lock (_unfinished)
        {
            if (_closing.IsCancellationRequested)
            {
                throw new OperationCanceledException();
            }

            var running = Task.Run(operation, cancellationToken);
            _unfinished.RemoveAll(task => task.IsCompleted);
            _unfinished.Add(running);
            return running;
        }
    }

    public void Dispose()
    {
        DisposeWorkshop();
        _gate.Dispose();
        _closing.Dispose();
    }

    private PreferencesState State(UserPreferences preferences) =>
        new(preferences, _preferences is FilePreferencesStore files ? files.State : PreferencesFileState.Read, _preferences.Notice);

    /// <summary>Résultat d'un module, constats de profil mis à part (voir <see cref="FixEngine.SetAsideProfileOfAnotherAccount"/>).</summary>
    private ModuleResult SetAside(ModuleResult result, AuditContext context) =>
        FixEngine.SetAsideProfileOfAnotherAccount([result], FixEngine.Plan(_audit, [result], context))[0];

    /// <summary>Transmet chaque résultat de module après l'avoir changé.</summary>
    private sealed class ChangedProgress(IProgress<ModuleResult> target, Func<ModuleResult, ModuleResult> change) : IProgress<ModuleResult>
    {
        public void Report(ModuleResult value) => target.Report(change(value));
    }

    private async Task<EngineSnapshot> SnapshotAsync(AuditContext context)
    {
        var fix = await Task.Run(() => _createFixContext(context)).ConfigureAwait(false);
        var blocking = new FixEngine(fix).GetBlockingReason();
        return new EngineSnapshot(context.Now, context.Windows, context.Hardware, context.IsElevated, fix.ElevatedAsAnotherUser, blocking, context.Preferences);
    }
}
