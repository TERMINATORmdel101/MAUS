using Maus.Core;
using Maus.Core.Engine;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.Cli;

/// <summary>Commandes de corrections (V0.2) : aperçu, application après confirmation, journal, annulation.</summary>
internal static class FixCommands
{
    /// <summary>
    /// Console ouverte avec un autre compte administrateur que celui de la session : les constats lus dans le profil de ce compte sont mis à
    /// part, comme dans la fenêtre (<see cref="FixEngine.SetAsideProfileOfAnotherAccount"/>).
    /// </summary>
    public static IReadOnlyList<ModuleResult> SetAside(AuditEngine engine, IReadOnlyList<ModuleResult> results, AuditContext context) =>
        FixEngine.SetAsideProfileOfAnotherAccount(results, FixEngine.Plan(engine, results, context));

    /// <summary>Corrections à proposer ; sous un autre compte, aucune n'écrit dans un profil.</summary>
    public static IReadOnlyList<PlannedChange> Plan(AuditEngine engine, IReadOnlyList<ModuleResult> results, AuditContext context, bool anotherAccount)
    {
        var plan = FixEngine.Plan(engine, results, context);
        return anotherAccount ? [.. plan.Where(c => !c.IsUserScoped)] : plan;
    }

    /// <summary>Corrections demandées que MAUS ne propose pas, avec la raison ; sous un autre compte, celles du profil sont mises de côté, pas « déjà conformes ».</summary>
    /// <param name="anotherAccount">
    /// Un identifiant peut alors venir du profil de la personne (un programme de son démarrage) et manquer dans celui qui a été lu : on ne
    /// le dit pas « déjà conforme ».
    /// </param>
    public static void PrintNotProposed(IEnumerable<string> wanted, IReadOnlyList<PlannedChange> plan, IReadOnlyList<ModuleResult> results, bool anotherAccount, TextWriter output)
    {
        var findings = results.SelectMany(r => r.Findings).ToList();
        var setAside = findings.Where(FixEngine.IsSetAside).Select(f => f.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = findings.Select(f => f.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (anotherAccount)
        {
            output.WriteLine(T("Réglages de votre profil mis de côté : Windows a donné les droits administrateur à MAUS sous un autre compte que le vôtre."));
        }

        foreach (var id in wanted.Except(plan.Select(c => c.Id), StringComparer.OrdinalIgnoreCase))
        {
            output.WriteLine(setAside.Contains(id)
                ? T("Mis de côté : {0} (réglage du profil).", id)
                : anotherAccount && !known.Contains(id)
                ? T("Non proposé : {0}. Si c'est un réglage de votre profil, MAUS ne peut pas le voir depuis un autre compte administrateur.", id)
                : T("Ignoré : {0} (déjà conforme, ou identifiant inconnu).", id));
        }
    }

    /// <param name="privacy">Masque les textes affichés, jamais l'identifiant : <c>--apply</c> l'attend tel quel.</param>
    public static void PrintPlan(IReadOnlyList<PlannedChange> plan, TextWriter output, PrivacyFilter privacy)
    {
        if (plan.Count == 0)
        {
            output.WriteLine(T("Aucune correction à proposer."));
            return;
        }

        string Shown(string text) => privacy.Mask(text);

        var titles = DistinctTitles(plan);
        foreach (var group in plan.GroupBy(c => c.ModuleId))
        {
            output.WriteLine();
            output.WriteLine($"== {group.Key} ==");
            foreach (var change in group)
            {
                var mark = change.Advanced ? T("[avancé]") : change.Recommended ? T("[recommandé]") : T("[au choix]");
                output.WriteLine($"  {change.Id,-34} {mark} {Shown(titles[change.Id])}");
                output.WriteLine($"      {Shown(change.Description).ReplaceLineEndings(Environment.NewLine + "      ")}");
                if (!string.IsNullOrEmpty(change.Gain))
                {
                    output.WriteLine("      " + T("Gain : {0}", Shown(change.Gain)));
                }

                if (change.Warning is not null)
                {
                    output.WriteLine(T("      ATTENTION : {0}", Shown(change.Warning)));
                }

                if (change.EngineQuestion is not null)
                {
                    output.WriteLine(T("      ATTENTION : {0}", Shown(change.EngineQuestion)));
                }

                if (change.Risk is not null)
                {
                    output.WriteLine(T("      Risque : {0}", Shown(change.Risk)));
                }

                foreach (var write in change.Writes)
                {
                    output.WriteLine(Shown($"      {write.Key} -> {SettingValue.Display(write.Value)}"));
                }

                if (change.Effect != ChangeEffect.Immediate)
                {
                    output.WriteLine($"      ({Labels.Of(change.Effect)})");
                }
            }
        }

        output.WriteLine();
        output.WriteLine(T("Pour appliquer : maus --apply <identifiant> [...]  ou  maus --apply-recommended"));
    }

    /// <summary>
    /// Le titre de chaque correction, par identifiant. Deux corrections peuvent porter le même titre (deux réglages d'un même conseil, deux
    /// entrées d'un même logiciel) : on y ajoute le nom du réglage écrit, ou à défaut l'identifiant, pour voir ce qui les sépare.
    /// </summary>
    private static Dictionary<string, string> DistinctTitles(IReadOnlyList<PlannedChange> plan)
    {
        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var same in plan.GroupBy(c => c.Title, StringComparer.OrdinalIgnoreCase))
        {
            var names = same.Select(c => c.Writes.Select(w => w.Key.Name).FirstOrDefault(n => !string.IsNullOrEmpty(n))).ToList();
            var namesDiffer = names.All(n => n is not null) && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Count;
            foreach (var (change, name) in same.Zip(names))
            {
                titles[change.Id] = names.Count == 1 ? change.Title : $"{change.Title} ({(namesDiffer ? name : change.Id)})";
            }
        }

        return titles;
    }

    /// <param name="stop">
    /// Ctrl+C : la correction commencée va au bout, les suivantes ne sont pas faites et sont nommées. Code 130 si aucune n'a été appliquée.
    /// </param>
    public static (int ExitCode, ApplyResult? Result) Apply(FixContext context, IReadOnlyList<PlannedChange> selected, ApplyOptions options, bool assumeYes, TextWriter output, CancellationToken stop = default)
    {
        var engine = new FixEngine(context);
        if (engine.GetBlockingReason() is { } blocked)
        {
            output.WriteLine(blocked);
            return (3, null);
        }

        if (selected.Count == 0)
        {
            output.WriteLine(T("Aucune correction à appliquer dans la sélection (voir maus --plan)."));
            return (1, null);
        }

        output.WriteLine(T("Corrections sélectionnées :"));
        foreach (var change in selected)
        {
            output.WriteLine($"  - {change.Title} ({change.Id})");
            if (change.Warning is not null)
            {
                output.WriteLine(T("      ATTENTION : {0}", change.Warning));
            }

            // Ici, pas de moteur séparé pour poser cette question : son texte est lu avant de répondre, et avec --yes il reste écrit dans la sortie.
            if (change.EngineQuestion is not null)
            {
                output.WriteLine(T("      ATTENTION : {0}", change.EngineQuestion));
            }
        }

        if (selected.Any(c => c.SetsPolicy))
        {
            output.WriteLine(PlannedChange.PolicyNotice);
        }

        output.WriteLine(options.CreateRestorePoint
            ? T("Un point de restauration sera créé et vérifié avant toute modification.")
            : T("Aucun point de restauration ne sera créé (le journal permettra quand même d'annuler)."));
        output.WriteLine(Maus.Core.Legal.Disclaimer.ChangeReminder);

        if (!assumeYes && !Confirm(T("Appliquer ces corrections ? (o/N) ")))
        {
            output.WriteLine(T("Annulé : rien n'a été modifié."));
            return (1, null);
        }

        var result = engine.Apply(selected, options, stop);
        if (result.RestorePoint is { } point)
        {
            output.WriteLine(point.Message);
        }

        if (result.Blocked)
        {
            output.WriteLine(result.BlockedReason);
            PrintChanges(result, output);
            if (result.RestorePoint?.Status == RestorePointStatus.ProtectionDisabled)
            {
                output.WriteLine(T("Relancez avec --enable-protection pour activer la protection du système, ou --without-restore-point pour continuer sans."));
            }
            else if (result.RestorePoint is { Succeeded: false })
            {
                output.WriteLine(T("Relancez avec --without-restore-point pour continuer sans point de restauration (déconseillé)."));
            }

            return (3, result);
        }

        PrintChanges(result, output);
        if (result.RequiredEffect != ChangeEffect.Immediate)
        {
            output.WriteLine(T("Certaines corrections ont un {0}.", Labels.Of(result.RequiredEffect)));
            if (result.RequiredEffect == ChangeEffect.Restart)
            {
                output.WriteLine(T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour que toutes les corrections prennent effet."));
            }
        }

        if (result.Session is { CanRevert: true } session)
        {
            output.WriteLine(T("Séance enregistrée : {0}. Pour tout annuler : maus --revert {0}", session.Id));
        }

        if (stop.IsCancellationRequested && result.Changes.Any(c => c.NotAllowed) && result.Changes.All(c => c.Status == ChangeStatus.Skipped))
        {
            return (CliHelp.StoppedExitCode, result);
        }

        // « Déjà en place » n'est pas une erreur pour un script ; une correction refusée ou qui a échoué, si.
        return (result.Changes.Any(c => c.Status == ChangeStatus.Failed || c.NotAllowed) ? 2 : 0, result);
    }

    /// <summary>
    /// Applique, relit par un nouvel audit, puis écrit le rapport avant/après s'il est demandé. Ctrl+C pendant ce nouvel audit n'enlève rien
    /// aux corrections déjà faites : elles restent « non vérifiées », et le code de sortie est le leur.
    /// </summary>
    /// <param name="before">Résultats de l'audit fait avant les corrections.</param>
    /// <param name="newContext">Contexte neuf pour relire le PC après les corrections.</param>
    /// <param name="audit">Audit de vérification ; il lève <see cref="OperationCanceledException"/> s'il est arrêté.</param>
    public static async Task<int> ApplyAndVerifyAsync(
        FixContext context,
        IReadOnlyList<PlannedChange> selected,
        ApplyOptions options,
        bool assumeYes,
        IReadOnlyList<ModuleResult> before,
        Func<AuditContext> newContext,
        Func<AuditContext, Task<IReadOnlyList<ModuleResult>>> audit,
        string? htmlPath,
        TextWriter output,
        TextWriter errors,
        CancellationToken stop)
    {
        var (exitCode, applied) = Apply(context, selected, options, assumeYes, output, stop);
        if (applied is not { Blocked: false, Session: { } session })
        {
            return exitCode;
        }

        // Verify, second niveau : un nouvel audit relit l'état effectif. Rien d'appliqué : rien à relire, le rapport reprend l'audit déjà fait.
        var (afterContext, after) = (context.Audit, before);
        IReadOnlyList<VerifiedOutcome> verified;
        var notReadAgain = false;
        if (applied.AppliedCount == 0)
        {
            verified = FixVerification.CompareWithAudit(selected, applied, after, afterContext.Windows);
        }
        else
        {
            try
            {
                var fresh = newContext();
                after = await audit(fresh).ConfigureAwait(false);
                afterContext = fresh;
                verified = FixVerification.CompareWithAudit(selected, applied, after, afterContext.Windows);
                PrintVerification(verified, output);
                new FixEngine(context).RecordVerification(session.Id, verified);
            }
            catch (OperationCanceledException)
            {
                // Les comparer à l'audit d'avant les ferait passer pour « sans effet », et le journal le garderait.
                verified = FixVerification.AuditFailed(applied);
                notReadAgain = true;
                errors.WriteLine(T("La vérification a été arrêtée : relancez maus --plan pour voir l'état actuel."));
            }
        }

        var saved = htmlPath is null || HtmlReportFile.Write(htmlPath, new HtmlReportInput
        {
            Before = AuditReport.Create(context.Audit, before),
            After = AuditReport.Create(afterContext, after),
            Session = context.Journal.Load(session.Id) ?? session,
            Outcomes = verified,
            NotReadAgain = notReadAgain,
            Privacy = PrivacyFilter.ForCurrentUser(),
        }, output, errors);

        // Une correction qui a échoué compte plus qu'un rapport manquant : son code reste.
        return exitCode == 0 && !saved ? 3 : exitCode;
    }

    private static void PrintChanges(ApplyResult result, TextWriter output)
    {
        foreach (var outcome in result.Changes)
        {
            output.WriteLine($"  [{Labels.Of(outcome.Status)}] {outcome.Title} : {outcome.Message}");
        }
    }

    public static void PrintVerification(IReadOnlyList<VerifiedOutcome> verified, TextWriter output)
    {
        output.WriteLine();
        output.WriteLine(T("Vérification par un nouvel audit :"));
        foreach (var item in verified.Where(v => v.Outcome.Status == ChangeStatus.Applied))
        {
            var mark = item.Check switch
            {
                EffectCheck.Confirmed => T("confirmé"),
                EffectCheck.PendingRestart => T("en attente"),
                EffectCheck.NoEffect => T("SANS EFFET"),
                _ => T("non vérifié"),
            };
            output.WriteLine($"  [{mark}] {item.Outcome.Title} : {item.Message}");
        }
    }

    /// <param name="accountSid">Compte de cette session Windows : le journal est commun à tout le PC.</param>
    /// <param name="lastBoot">Dernier démarrage de Windows : une note qui l'attendait n'est plus montrée, comme dans l'Historique.</param>
    /// <param name="sessionOpened">Ouverture de la session Windows en cours, pour la même raison.</param>
    public static int PrintJournal(IJournalStore journal, TextWriter output, string? accountSid = null, DateTimeOffset? lastBoot = null, DateTimeOffset? sessionOpened = null)
    {
        var listing = journal.Browse();
        var sessions = listing.Sessions;
        if (listing.Notice is { } notice)
        {
            output.WriteLine(notice);
        }

        if (sessions.Count == 0 && listing.UnreadableNotice is null)
        {
            output.WriteLine(T("Aucune séance dans le journal des corrections."));
            return 0;
        }

        foreach (var session in sessions)
        {
            var values = session.Entries.Count(e => e.State is EntryState.Applied or EntryState.Reverted or EntryState.RevertSkipped);
            var state = session.StateFor(accountSid);
            output.WriteLine(T("{0}  {1:g}  {2}  ({3} valeur(s))", session.Id, session.CreatedAt.ToLocalTime(), state ?? T("faite par un autre compte"), values));
            if (state is not null && session.IsFromAnotherAccount(accountSid))
            {
                output.WriteLine("    " + T("faite par un autre compte"));
            }

            foreach (var entry in session.Entries)
            {
                output.WriteLine($"    [{Labels.Of(entry.State)}] {entry.ChangeId} · {Maus.Core.Localization.KeptTitles.InTodaysLanguage(entry, session)} : {entry.Key} {SettingValue.Display(entry.Before)} -> {SettingValue.Display(entry.After)}");
                // Un réglage du profil d'un autre compte attend la session de ce compte-là, que celle-ci ne dit pas.
                var opened = session.IsInAnotherProfile(entry, accountSid) ? null : sessionOpened;
                if (FixVerification.NoteOf(entry, session.CreatedAt, lastBoot, opened) is { } note)
                {
                    output.WriteLine($"        {note}");
                }
            }
        }

        return 0;
    }

    public static int Revert(FixContext context, string sessionId, string? changeId, bool force, bool assumeYes, TextWriter output)
    {
        // Avant la question : répondre « oui » pour apprendre ensuite que c'est impossible ne sert à rien.
        if (!context.Audit.IsElevated)
        {
            output.WriteLine(T("L'annulation demande les droits administrateur. Relancez MAUS en tant qu'administrateur."));
            return 3;
        }

        JournalSession? session;
        try
        {
            session = context.Journal.Load(sessionId);
        }
        catch (JournalUnsafeException ex)
        {
            output.WriteLine(ex.Message);
            return 3;
        }

        // Dit aussi avec --yes : le journal est commun au PC, cette séance peut être celle d'un autre compte.
        if (session?.IsFromAnotherAccount(context.UserSid) == true)
        {
            output.WriteLine(JournalSession.AnotherAccountNotice);
        }

        // Dit aussi avec --yes : la valeur qui revient est écrite dans la sortie de l'outil.
        if (session is not null && SensitiveSettings.Pending(session, changeId) is { Count: > 0 } sensitive)
        {
            output.WriteLine(SensitiveSettings.Question(sensitive));
        }

        var what = changeId is null ? T("de la séance {0}", sessionId) : T("de la correction {0} (séance {1})", changeId, sessionId);
        if (!assumeYes && !Confirm(T("Remettre les valeurs d'origine {0} ? (o/N) ", what)))
        {
            output.WriteLine(T("Annulé : rien n'a été modifié."));
            return 1;
        }

        var result = new FixEngine(context).Revert(sessionId, force, changeId);
        if (result.Error is null && result.Entries.Count == 0)
        {
            output.WriteLine(T("Rien à annuler dans cette séance."));
        }

        foreach (var entry in result.Entries)
        {
            output.WriteLine($"  [{Labels.Of(entry.Status)}] {entry.Title} ({entry.Setting}) : {entry.Message}");
        }

        if (result.Entries.Any(e => e.Status == RevertStatus.ChangedSince))
        {
            output.WriteLine(T("Des valeurs ont changé depuis la correction et ont été laissées telles quelles. --force les remet quand même à leur valeur d'origine."));
        }

        if (RevertNeeds.Of(result.Entries, SessionUser.LastBoot()).Text is { } needs)
        {
            output.WriteLine(needs);
        }

        if (result.Error is not null)
        {
            output.WriteLine(result.Error);
            return 3;
        }

        return result.Completed ? 0 : 2;
    }

    private static readonly HashSet<string> YesAnswers = new(["o", "oui", "y", "yes", "s", "si", "sí", "j", "ja", "sim"], StringComparer.OrdinalIgnoreCase);

    public static bool Confirm(string question)
    {
        Console.Write(question);
        var answer = Console.ReadLine()?.Trim();
        // Oui en français, anglais, espagnol, allemand ou portugais, quelle que soit la langue affichée.
        return answer is not null && YesAnswers.Contains(answer);
    }
}
