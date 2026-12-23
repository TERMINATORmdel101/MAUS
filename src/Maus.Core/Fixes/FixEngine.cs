using Maus.Core.Engine;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Fixes;

/// <summary>
/// Étapes Apply, Verify et Revert, communes à tous les modules. Déroulé d'une séance : garde-fous (PC géré, droits),
/// point de restauration vérifié, puis pour chaque correction : valeurs d'origine journalisées, écriture, relecture.
/// Une correction dont une écriture échoue ou n'est pas relue à l'identique est entièrement défaite.
/// </summary>
public sealed class FixEngine
{
    private readonly FixContext _context;

    public FixEngine(FixContext context)
    {
        _context = context;
    }

    /// <summary>Étape Plan de tous les modules corrigeables, à partir des résultats d'un audit.</summary>
    public static IReadOnlyList<PlannedChange> Plan(AuditEngine engine, IReadOnlyList<ModuleResult> results, AuditContext context)
    {
        ArgumentNullException.ThrowIfNull(engine);

        var changes = new List<PlannedChange>();
        foreach (var module in engine.Modules.OfType<IFixableModule>())
        {
            var result = results.FirstOrDefault(r => r.ModuleId == module.Id);
            if (result is not null && result.Error is null)
            {
                // Un constat marqué « voulu » ne produit jamais de correction.
                var wanted = result.Findings.Where(f => f.AcknowledgedFrom is not null).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
                try
                {
                    changes.AddRange(module.Plan(context, result.Findings).Where(c => !wanted.Contains(c.FindingId ?? c.Id)));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Comme à l'audit : un module en panne n'enlève pas les corrections des autres.
                    Maus.Core.Diagnostics.Breadcrumbs.Add("plan du module " + module.Id + " impossible (" + ex.GetType().Name + ")");
                }
            }
        }

        return changes;
    }

    /// <summary>
    /// MAUS tourne sous un autre compte que celui de la session (compte standard élevé avec le mot de passe d'un administrateur,
    /// « Exécuter en tant qu'autre utilisateur », ou Protection de l'administrateur de Windows 11, qui élève sous un compte à part :
    /// https://learn.microsoft.com/windows/security/application-security/application-control/administrator-protection/) : un constat dont la correction écrirait le profil (HKCU, paramètres système
    /// de l'utilisateur), ou qui dit lire le profil (<see cref="Finding.ReadInProfile"/>), a été lu dans le profil de ce compte-là, pas dans
    /// celui de la personne devant l'écran. Il n'est ni jugé ni corrigé : gris, avec la raison (les écritures de profil seraient de toute
    /// façon sautées, voir <see cref="FixContext.ElevatedAsAnotherUser"/>). Ce qu'il dit de tout le PC reste (<see cref="Finding.WithoutProfile"/>).
    /// </summary>
    public static IReadOnlyList<ModuleResult> SetAsideProfileOfAnotherAccount(IReadOnlyList<ModuleResult> results, IEnumerable<PlannedChange> plan)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(plan);

        var profile = plan.Where(c => c.IsUserScoped).Select(c => c.FindingId ?? c.Id).ToHashSet(StringComparer.Ordinal);
        return results.Select(r => r.Findings.Any(FromProfile)
            ? r with { Findings = [.. r.Findings.Select(f => !FromProfile(f) ? f
                : f.WithoutProfile is { } forWholePc ? forWholePc with { ProfileSetAside = true } : ReadInAnotherProfile(f))] }
            : r).ToList();

        bool FromProfile(Finding finding) => finding.ReadInProfile || profile.Contains(finding.Id);
    }

    /// <summary>Ce que la personne doit savoir quand MAUS tourne sous un autre compte que le sien (fenêtre et ligne de commande).</summary>
    public static string AnotherAccountNotice => T("Windows a donné les droits administrateur à MAUS sous un autre compte administrateur que le vôtre : c'est le cas avec le mot de passe d'un autre administrateur, ou quand la « Protection de l'administrateur » de Windows 11 est active. Avec ces droits, MAUS voit le profil de cet autre compte, pas le vôtre : les réglages de profil à corriger (effets visuels, confidentialité, Game Bar, programmes lancés à l'ouverture de session) sont marqués « Indéterminé » et ne sont pas proposés. Les autres corrections (sécurité, mises à jour, alimentation…) restent possibles. Pour votre profil, réglez ces points vous-même dans Paramètres.")
        + " " + ReopenNormally;

    /// <summary>
    /// Seul cas où rouvrir MAUS peut servir : ouvert sans droits, il lit le profil de la personne. Avec la Protection de l'administrateur,
    /// les droits viennent toujours d'un autre compte : rien n'est donc promis.
    /// </summary>
    private static string ReopenNormally => T("Si vous avez ouvert MAUS avec « Exécuter en tant qu'administrateur », vous pouvez aussi le rouvrir normalement, sans garantie que cela suffise.");

    /// <summary>Constat mis à part par <see cref="SetAsideProfileOfAnotherAccount"/> : lu dans le profil d'un autre compte.</summary>
    public static bool IsSetAside(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.Status == FindingStatus.Unknown && string.Equals(finding.Explanation, SetAsideExplanation, StringComparison.Ordinal);
    }

    private static string SetAsideExplanation => T("Lu dans le profil du compte sous lequel Windows a donné les droits administrateur à MAUS, pas dans le vôtre : MAUS ne le juge pas et ne le corrige pas ici.");

    private static Finding ReadInAnotherProfile(Finding finding) => finding with
    {
        Status = FindingStatus.Unknown,
        Severity = Severity.Info,
        Current = null,
        Expected = null,
        Fixable = false,
        IsChoice = false,
        Measures = null,
        Explanation = SetAsideExplanation,
        Reason = null,
        ExplanationHasPcData = false,
        Advice = T("Pour votre propre profil, vérifiez ce réglage dans Paramètres.") + " " + ReopenNormally,
    };

    /// <summary>Raison qui interdit toute correction sur ce PC, ou <c>null</c>.</summary>
    public string? GetBlockingReason()
    {
        if (_context.Audit.Hardware.IsManaged)
        {
            return T("Ce PC est géré par une organisation (domaine d'entreprise ou gestion à distance) : MAUS n'y applique aucune correction. Adressez-vous à votre service informatique.");
        }

        if (_context.Audit.Hardware.ManagementUnknown)
        {
            return T("MAUS n'a pas pu lire si ce PC est géré par une organisation (domaine d'entreprise ou gestion à distance) : par prudence, il n'y applique aucune correction. Relancez l'audit ; si ce message revient, redémarrez le PC et vérifiez que le service « Infrastructure de gestion Windows » est démarré.");
        }

        return _context.Audit.IsElevated
            ? null
            : T("Les corrections demandent les droits administrateur. Relancez MAUS en tant qu'administrateur.");
    }

    /// <param name="stop">
    /// Arrêt demandé (MAUS se ferme) : regardé après le point de restauration et entre deux corrections, jamais pendant l'une
    /// d'elles. Une correction commencée est toujours finie et relue ; les suivantes ne sont pas faites.
    /// </param>
    public ApplyResult Apply(IReadOnlyList<PlannedChange> changes, ApplyOptions options, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(options);

        if (GetBlockingReason() is { } blocked)
        {
            return ApplyResult.Block(blocked);
        }

        if (changes.Count == 0)
        {
            return ApplyResult.Block(T("Aucune correction sélectionnée."));
        }

        RestorePointOutcome? restorePoint = null;
        if (options.CreateRestorePoint)
        {
            restorePoint = new RestorePointCreator(_context.SystemRestore, _context.Settings, memo: _context.RestoreFrequencyMemo)
                .Create(options.RestorePointDescription, options.EnableProtectionIfNeeded);
            if (!restorePoint.Succeeded && !options.ProceedWithoutRestorePoint)
            {
                return ApplyResult.Block(T("Aucune correction n'a été appliquée."), restorePoint);
            }
        }

        var session = new JournalSession
        {
            Id = JournalSession.NewId(Now),
            CreatedAt = Now,
            WindowsBuild = _context.Audit.Windows.Build,
            UserSid = _context.UserSid,
            RestorePoint = restorePoint?.Point,
            RestorePointNote = restorePoint switch
            {
                null when options.ProceedWithoutRestorePoint => T("Aucun point de restauration : il n'a pas pu être créé, et l'utilisateur a choisi de continuer."),
                null => T("Point de restauration non demandé par l'utilisateur."),
                { Succeeded: false } failed => failed.Message,
                _ => null,
            },
        };

        var outcomes = new List<ChangeOutcome>();
        var written = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var change in changes)
            {
                outcomes.Add(stop.IsCancellationRequested
                    ? new ChangeOutcome(change.Id, change.Title, ChangeStatus.Skipped, T("Arrêt demandé avant cette correction : elle n'a pas été faite."), change.Effect, NotAllowed: true)
                    : ApplyOne(session, change, written));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Sans journal sûr, aucune écriture de plus : celles déjà faites sont défaites. Toute erreur compte, pas seulement
            // celles que le journal annonce : aucune ne doit sortir d'ici en laissant des valeurs modifiées.
            RollBackSession(session);
            var noted = SaveIfPossible(session);
            if (session.HasFailedRollback)
            {
                _context.Notifier.Broadcast();
            }

            // La correction en cours n'a pas encore de résultat : si elle a touché au PC, elle est nommée comme les autres.
            var running = session.Entries
                .Where(e => (e.AppliedAt is not null || e.State == EntryState.RollbackFailed) && outcomes.All(o => o.ChangeId != e.ChangeId))
                .DistinctBy(e => e.ChangeId)
                .Select(e => new ChangeOutcome(e.ChangeId, e.ChangeTitle, ChangeStatus.Applied, string.Empty));
            var undone = outcomes.Concat(running).Select(o => o.Status != ChangeStatus.Applied ? o : UndoneOutcome(session, o)).ToList();

            // Une phrase par ligne : le message de Windows ne finit pas toujours par un point.
            var reason = new List<string>
            {
                ex.Message,
                session.HasFailedRollback
                    ? T("Certaines valeurs n'ont pas pu être remises à leur état d'origine.")
                    : T("Aucune correction n'a été appliquée."),
            };
            if (!noted && StillShownInJournal(session))
            {
                reason.Add(T("Ce retour arrière n'a pas pu être noté : l'Historique peut encore montrer ces corrections comme en place ou interrompues. Le bouton « Annuler cette correction » y vérifie chaque valeur."));
            }

            return new ApplyResult(null, undone, restorePoint, string.Join(Environment.NewLine, reason));
        }

        if (outcomes.Any(o => o.Status == ChangeStatus.Applied))
        {
            _context.Notifier.Broadcast();
        }

        return new ApplyResult(session, outcomes, restorePoint);
    }

    /// <summary>Note dans le journal l'effet réel de chaque correction, vu par le nouvel audit.</summary>
    public void RecordVerification(string sessionId, IReadOnlyList<VerifiedOutcome> verified)
    {
        var session = _context.Journal.Load(sessionId);
        if (session is null)
        {
            return;
        }

        foreach (var item in verified.Where(v => v.Check is EffectCheck.NoEffect or EffectCheck.PendingRestart))
        {
            foreach (var entry in session.Entries.Where(e => e.ChangeId == item.Outcome.ChangeId && e.State == EntryState.Applied))
            {
                entry.EffectNote = item.Message;
            }
        }

        _context.Journal.Save(session);
    }

    /// <summary>« Non » à la question posée avant de remettre une valeur sensible.</summary>
    internal static string SensitiveUndoRefused => T("Vous avez répondu Non dans la fenêtre de confirmation : aucune valeur n'a été remise.");

    /// <summary>
    /// Remet les valeurs d'origine d'une séance entière, ou d'une seule de ses corrections (<paramref name="changeId"/>).
    /// </summary>
    /// <param name="confirmSensitive">
    /// Si elle est donnée, question posée avant d'écrire quand une valeur sensible (<see cref="SensitiveSettings"/>) serait
    /// vraiment remise ; « non » : rien n'est écrit.
    /// </param>
    public RevertResult Revert(string sessionId, bool force = false, string? changeId = null, Func<IReadOnlyList<JournalEntry>, bool>? confirmSensitive = null)
    {
        if (!_context.Audit.IsElevated)
        {
            return new RevertResult(null, [], T("L'annulation demande les droits administrateur. Relancez MAUS en tant qu'administrateur."));
        }

        JournalSession? session;
        try
        {
            session = _context.Journal.Load(sessionId);
        }
        catch (JournalUnsafeException ex)
        {
            // Rien n'est lu ni remis d'un journal dont le dossier n'est pas sûr.
            return new RevertResult(null, [], ex.Message);
        }

        if (session is null)
        {
            return new RevertResult(null, [], T("Séance {0} introuvable dans le journal (ou fichier non fiable, ignoré).", sessionId));
        }

        var outcomes = new List<RevertOutcome>();
        var targets = Enumerable.Reverse(session.Entries)
            // Une valeur laissée telle quelle parce qu'elle avait changé : --force la reprend, comme le message le conseille.
            .Where(e => (e.State.IsOutstanding() || (force && e.State == EntryState.RevertSkipped)) && (changeId is null || e.ChangeId == changeId))
            .ToList();
        if (changeId is not null && targets.Count == 0)
        {
            return new RevertResult(session, [], T("La correction {0} n'a rien à annuler dans cette séance.", changeId));
        }

        if (confirmSensitive is not null)
        {
            var sensitive = targets.Where(e => SensitiveSettings.IsSensitive(e) && WouldRestore(session, e, force)).ToList();
            if (sensitive.Count > 0 && !confirmSensitive(sensitive))
            {
                return new RevertResult(session, [], SensitiveUndoRefused);
            }
        }

        // Journal enregistré après chaque valeur remise. Sans journal sûr, aucune écriture de plus (comme pour Apply) ;
        // ce qui a déjà été remis reste remis : Windows est prévenu et le résultat le dit.
        string? journalError = null;
        try
        {
            foreach (var entry in targets)
            {
                outcomes.Add(RevertOne(session, entry, force));
                _context.Journal.Save(session);
            }

            if (!session.CanRevert)
            {
                session.RevertedAt = Now;
                _context.Journal.Save(session);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            journalError = T("L'annulation n'a pas pu être enregistrée dans le journal : {0}", ex.Message);
        }

        if (outcomes.Any(o => o.Status == RevertStatus.Reverted))
        {
            _context.Notifier.Broadcast();
        }

        return new RevertResult(session, outcomes, journalError);
    }

    /// <summary>Une correction réussie, défaite ensuite parce que le journal a lâché : elle ne compte plus comme appliquée.</summary>
    private static ChangeOutcome UndoneOutcome(JournalSession session, ChangeOutcome outcome) => outcome with
    {
        Status = ChangeStatus.Failed,
        Message = session.Entries.Any(e => e.ChangeId == outcome.ChangeId && e.State == EntryState.RollbackFailed)
            ? T("Le journal ne peut plus être écrit, et le retour arrière a échoué : la valeur modifiée est peut-être encore en place.")
            : T("Le journal ne peut plus être écrit : valeurs d'origine remises."),
    };

    private ChangeOutcome ApplyOne(JournalSession session, PlannedChange change, HashSet<string> written)
    {
        ChangeOutcome Outcome(ChangeStatus status, string message, bool notAllowed = false) => new(change.Id, change.Title, status, message, change.Effect, notAllowed);

        if (change.IsUserScoped && _context.ElevatedAsAnotherUser)
        {
            return Outcome(ChangeStatus.Skipped,
                T("Windows a donné les droits administrateur à MAUS sous un autre compte que le vôtre : ce réglage irait dans le profil de ce compte, pas dans le vôtre. Changez-le vous-même dans Paramètres, s'il s'y trouve."), notAllowed: true);
        }

        if (change.Writes.Any(w => written.Contains(w.Key.Identity)))
        {
            return Outcome(ChangeStatus.Skipped, T("Ce réglage est déjà modifié par une autre correction de cette séance."));
        }

        // Valeurs d'origine, lues juste avant d'écrire.
        var entries = new List<JournalEntry>();
        foreach (var write in change.Writes)
        {
            SettingValue? before;
            bool containerExisted;
            try
            {
                before = _context.Settings.Read(write.Key);
                containerExisted = _context.Settings.ContainerExists(write.Key);
            }
            catch (Exception ex) when (IsSettingFailure(ex))
            {
                return Outcome(ChangeStatus.Skipped, T("Valeur d'origine illisible ({0}) : rien n'a été modifié.", write.Key), notAllowed: true);
            }

            if (!SettingValue.AreEquivalent(before, write.Value))
            {
                entries.Add(new JournalEntry
                {
                    ChangeId = change.Id,
                    ModuleId = change.ModuleId,
                    ChangeTitle = change.Title,
                    Key = write.Key,
                    Before = before,
                    ContainerExisted = containerExisted && !CreatedBySession(session, write.Key),
                    After = write.Value,
                    Effect = change.Effect,
                });
            }
        }

        if (entries.Count == 0)
        {
            return Outcome(ChangeStatus.Skipped, T("Déjà en place : rien à modifier."));
        }

        session.Entries.AddRange(entries);
        _context.Journal.Save(session);

        ChangeOutcome Fail(JournalEntry failed, string error, string restored, string notRestored)
        {
            failed.Error = error;
            RollBack(entries);
            _context.Journal.Save(session);
            return Outcome(ChangeStatus.Failed, RolledBack(entries) ? restored : notRestored);
        }

        foreach (var entry in entries)
        {
            try
            {
                _context.Settings.Write(entry.Key, entry.After);
                entry.State = EntryState.Applied;
                entry.AppliedAt = Now;
            }
            catch (Exception ex) when (IsSettingFailure(ex))
            {
                return Fail(entry, ex.Message,
                    T("Écriture refusée ({0}) : valeurs d'origine remises.", entry.Key),
                    T("Écriture refusée ({0}), et le retour arrière a échoué : la valeur modifiée est peut-être encore en place. Dans l'Historique, le bouton « Annuler cette correction » permet de réessayer.", entry.Key));
            }
        }

        // Verify : relecture de l'état effectif.
        foreach (var entry in entries)
        {
            var actual = TryRead(entry.Key, out var readable);
            if (!readable || !SettingValue.AreEquivalent(actual, entry.After))
            {
                return Fail(entry, T("Relu : {0}, attendu : {1}", SettingValue.Display(actual), SettingValue.Display(entry.After)),
                    T("Windows n'a pas gardé la valeur ({0}) : valeurs d'origine remises.", entry.Key),
                    T("Windows n'a pas gardé la valeur ({0}), et le retour arrière a échoué. Dans l'Historique, le bouton « Annuler cette correction » permet de réessayer.", entry.Key));
            }
        }

        foreach (var entry in entries)
        {
            written.Add(entry.Key.Identity);
        }

        _context.Journal.Save(session);
        return Outcome(ChangeStatus.Applied, T("Appliqué et vérifié."));
    }

    /// <summary>Mêmes conditions que <see cref="RevertOne"/> : cette valeur serait-elle vraiment écrite ?</summary>
    private bool WouldRestore(JournalSession session, JournalEntry entry, bool force)
    {
        if ((entry.Key.IsUserScoped && _context.ElevatedAsAnotherUser) || session.IsInAnotherProfile(entry, _context.UserSid))
        {
            return false;
        }

        var current = TryRead(entry.Key, out var readable);
        if (!readable || (!SettingValue.AreEquivalent(current, entry.After) && SettingValue.AreEquivalent(current, entry.Before)))
        {
            return false;
        }

        return force || entry.State == EntryState.RollbackFailed || SettingValue.AreEquivalent(current, entry.After);
    }

    private RevertOutcome RevertOne(JournalSession session, JournalEntry entry, bool force)
    {
        RevertOutcome Outcome(RevertStatus status, string message) =>
            new(entry.ChangeId, entry.ChangeTitle, entry.Key.Describe(), status, message, entry.Effect, entry.AppliedAt ?? session.CreatedAt);

        // Le journal est commun au PC : ici, HKCU serait le profil de ce compte, pas celui de la séance. Même --force ne passe pas.
        if (session.IsInAnotherProfile(entry, _context.UserSid))
        {
            return Outcome(RevertStatus.WrongAccount, JournalSession.InAnotherProfileNotice);
        }

        // Rouvrir MAUS peut redonner le même compte (Protection de l'administrateur) : la marche à suivre est à la main.
        if (entry.Key.IsUserScoped && _context.ElevatedAsAnotherUser)
        {
            return Outcome(RevertStatus.WrongAccount, ByHand(entry));
        }

        var current = TryRead(entry.Key, out var readable);
        if (!readable)
        {
            return Outcome(RevertStatus.Failed, T("Valeur actuelle illisible : rien n'a été modifié."));
        }

        // La valeur d'origine est déjà là, quel que soit l'état noté : il n'y a rien à remettre. Une écriture interrompue
        // (MAUS fermé, plantage, coupure) ou un retour arrière raté n'a finalement rien changé ; une correction appliquée
        // a été défaite par quelqu'un d'autre et compte comme annulée.
        if (!SettingValue.AreEquivalent(current, entry.After) && SettingValue.AreEquivalent(current, entry.Before))
        {
            switch (entry.State)
            {
                case EntryState.Pending:
                    entry.State = EntryState.Failed;
                    entry.Error = T("Correction interrompue avant l'écriture : la valeur d'origine était encore en place.");
                    return Outcome(RevertStatus.Skipped, T("Correction interrompue avant l'écriture : rien à annuler."));
                case EntryState.RollbackFailed:
                    entry.State = EntryState.Failed;
                    break;
                default:
                    entry.State = EntryState.Reverted;
                    entry.RevertedAt = Now;
                    break;
            }

            return Outcome(RevertStatus.Skipped, T("La valeur d'origine est déjà en place."));
        }

        // Après un retour arrière raté, la valeur peut être l'ancienne, la nouvelle ou entre les deux : on remet l'origine.
        if (!force && entry.State != EntryState.RollbackFailed && !SettingValue.AreEquivalent(current, entry.After))
        {
            entry.State = EntryState.RevertSkipped;
            return Outcome(RevertStatus.ChangedSince,
                T("La valeur a changé depuis la correction ({0}) : laissée telle quelle.", SettingValue.Display(current)));
        }

        if (!TryRestore(entry, out var refusal, out var reread))
        {
            if (refusal is not null)
            {
                entry.Error = refusal;
                return Outcome(RevertStatus.Failed, T("Restauration refusée : {0}", refusal));
            }

            entry.Error = T("Relu après restauration : {0}", SettingValue.Display(reread));
            return Outcome(RevertStatus.Failed, T("La valeur d'origine n'a pas pu être relue après restauration."));
        }

        entry.State = EntryState.Reverted;
        entry.RevertedAt = Now;
        return Outcome(RevertStatus.Reverted, T("Valeur d'origine remise ({0}).", SettingValue.Display(entry.Before)));
    }

    /// <summary>
    /// Comment défaire à la main une correction du profil que MAUS ne peut pas défaire. La valeur d'avant est rappelée avec son nom, mais
    /// pas comme une position à remettre : selon le réglage, 0 peut vouloir dire « activé », et une valeur absente ne se choisit pas.
    /// </summary>
    private static string ByHand(JournalEntry entry)
    {
        var name = SensitiveSettings.Shown(entry.Key.Describe());
        var before = entry.Before is null
            ? T("Avant la correction, aucune valeur n'était enregistrée ({0}) : Windows suivait son réglage par défaut.", name)
            : T("Avant la correction, la valeur enregistrée était {0} ({1}) : elle ne dit pas toujours si l'interrupteur de Paramètres était activé.", SensitiveSettings.Shown(SettingValue.Display(entry.Before)), name);
        return T("Windows a donné les droits administrateur à MAUS sous un autre compte que le vôtre : MAUS ne peut pas remettre ce réglage dans votre profil.")
            + " " + before + " " + T("Pour revenir en arrière, faites dans Paramètres le contraire de cette correction, si ce réglage s'y trouve.");
    }

    /// <summary>Heure réelle de l'opération (horloge du contexte), sinon celle de l'audit (tests).</summary>
    private DateTimeOffset Now => _context.Clock?.Invoke() ?? _context.Audit.Now;

    /// <summary>
    /// Défait les écritures d'une correction, dans l'ordre inverse, et relit chaque valeur remise. Une écriture dont le
    /// retour arrière échoue (ou ne se relit pas) passe en <see cref="EntryState.RollbackFailed"/> : elle reste visible et
    /// « Annuler » la reprendra, au lieu de devenir une modification invisible.
    /// </summary>
    private void RollBack(IEnumerable<JournalEntry> entries)
    {
        foreach (var entry in entries.Reverse())
        {
            if (entry.State != EntryState.Applied && entry.Error is null)
            {
                // Jamais écrite : la valeur d'origine n'a pas bougé.
                entry.State = EntryState.Failed;
                continue;
            }

            var current = TryRead(entry.Key, out var readable);
            if (entry.State != EntryState.Applied && readable && SettingValue.AreEquivalent(current, entry.Before))
            {
                // Écriture refusée d'emblée : la valeur d'origine est encore là, rien à remettre.
                entry.State = EntryState.Failed;
                continue;
            }

            if (TryRestore(entry, out var refusal, out var reread))
            {
                entry.State = EntryState.Failed;
                continue;
            }

            var problem = refusal is not null ? T("retour arrière refusé : ") + refusal : T("retour arrière non vérifié (relu : {0})", SettingValue.Display(reread));
            entry.Error = (entry.Error is null ? string.Empty : entry.Error + ListSeparator) + problem;
            entry.State = EntryState.RollbackFailed;
        }
    }

    /// <summary>Toutes les valeurs d'origine sont revenues (aucun retour arrière raté).</summary>
    private static bool RolledBack(IEnumerable<JournalEntry> entries) => entries.All(e => e.State != EntryState.RollbackFailed);

    /// <summary>Les valeurs écrites sont remises ; celles qui attendaient encore leur écriture sont notées comme jamais écrites.</summary>
    private void RollBackSession(JournalSession session) =>
        RollBack(session.Entries.Where(e => e.State is EntryState.Applied or EntryState.Pending).ToList());

    /// <summary>
    /// Une séance défaite parce que le journal a lâché : un dernier essai pour y noter ce retour arrière, sinon l'Historique la
    /// dirait encore en place. S'il échoue aussi, rien n'est perdu : « Annuler » relit chaque valeur et la trouve déjà remise.
    /// </summary>
    /// <returns><c>false</c> si le retour arrière n'a pas pu être noté.</returns>
    private bool SaveIfPossible(JournalSession session)
    {
        try
        {
            _context.Journal.Save(session);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("journal : retour arrière non noté (" + ex.GetType().Name + ")");
            return false;
        }
    }

    /// <summary>Le journal enregistré montre encore cette séance comme à annuler. Illisible : oui dès qu'une valeur a été écrite.</summary>
    private bool StillShownInJournal(JournalSession session)
    {
        try
        {
            return _context.Journal.Load(session.Id)?.CanRevert == true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return session.Entries.Any(e => e.AppliedAt is not null);
        }
    }

    /// <summary>
    /// Remet la valeur d'origine, retire la clé si MAUS l'a créée et qu'elle est vide, puis relit. Rend faux si Windows refuse
    /// (<paramref name="refusal"/>) ou si la relecture ne donne pas la valeur d'origine (<paramref name="reread"/>).
    /// </summary>
    private bool TryRestore(JournalEntry entry, out string? refusal, out SettingValue? reread)
    {
        refusal = null;
        reread = null;
        try
        {
            _context.Settings.Write(entry.Key, entry.Before);
            if (!entry.ContainerExisted)
            {
                _context.Settings.RemoveContainerIfEmpty(entry.Key);
            }
        }
        catch (Exception ex) when (IsSettingFailure(ex))
        {
            refusal = ex.Message;
            return false;
        }

        reread = TryRead(entry.Key, out var readable);
        return readable && SettingValue.AreEquivalent(reread, entry.Before);
    }

    /// <summary>
    /// Une correction déjà appliquée de la séance a créé cette clé de registre : la correction suivante la voit existante, mais
    /// la clé n'existait pas avant MAUS. La dernière annulée la retire, quel que soit l'ordre des annulations.
    /// </summary>
    private static bool CreatedBySession(JournalSession session, SettingKey key) =>
        key.Kind == SettingKind.Registry && session.Entries.Any(e => e.State == EntryState.Applied && !e.ContainerExisted
            && e.Key.Kind == SettingKind.Registry
            && string.Equals(e.Key.Hive, key.Hive, StringComparison.OrdinalIgnoreCase)
            && string.Equals(e.Key.Path, key.Path, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Échec d'une lecture ou d'une écriture de réglage. Toute erreur compte (droits, clé en cours de suppression, valeur
    /// refusée…), sauf le manque de mémoire : aucune ne doit sortir d'une correction sans que ses écritures soient défaites.
    /// </summary>
    private static bool IsSettingFailure(Exception ex) => ex is not OutOfMemoryException;

    private SettingValue? TryRead(SettingKey key, out bool readable)
    {
        try
        {
            readable = true;
            return _context.Settings.Read(key);
        }
        catch (Exception ex) when (IsSettingFailure(ex))
        {
            readable = false;
            return null;
        }
    }
}
