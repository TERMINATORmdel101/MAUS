using System.Globalization;
using System.Text;
using Maus.Core.Fixes;
using Maus.Core.Localization;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>Contenu du rapport : un audit, et facultativement l'audit d'avant et la séance de corrections.</summary>
public sealed record HtmlReportInput
{
    public required AuditReport After { get; init; }

    /// <summary>Audit d'avant les corrections ; <c>null</c> pour un simple rapport d'audit.</summary>
    public AuditReport? Before { get; init; }

    /// <summary>
    /// Le même audit d'avant, quand MAUS a été fermé depuis : le résumé gardé sur le PC, sans les valeurs lues. Sans effet si
    /// <see cref="Before"/> est donné.
    /// </summary>
    public AuditSnapshot? BeforeSnapshot { get; init; }

    /// <summary>
    /// L'audit de vérification a échoué : <see cref="After"/> date d'avant les dernières corrections ou annulations. Le rapport le dit en
    /// tête et ne compare rien, même si <see cref="Before"/> est donné.
    /// </summary>
    public bool NotReadAgain { get; init; }

    public JournalSession? Session { get; init; }

    public IReadOnlyList<VerifiedOutcome> Outcomes { get; init; } = [];

    /// <summary>Séances faites entre <see cref="Before"/> et <see cref="Session"/>, dans l'ordre ; chacune a sa partie dans le rapport.</summary>
    public IReadOnlyList<ReportedSession> EarlierSessions { get; init; } = [];

    /// <summary>Ce que MAUS a lancé en plus des corrections (réparation de Windows, mises à jour de logiciels) ; vide : pas de partie dans le rapport.</summary>
    public IReadOnlyList<VisitAction> VisitActions { get; init; } = [];

    /// <summary>Résultats des tests : le rapport devient le « contrôle technique » du PC.</summary>
    public IReadOnlyList<string> TestLines { get; init; } = [];

    /// <summary>Fin de ces tests : l'audit du même document peut dater d'une autre heure ; <c>null</c> si elle n'est pas connue.</summary>
    public DateTimeOffset? TestsAt { get; init; }

    /// <summary>
    /// Masque nom d'utilisateur, dossier du profil, nom du PC et e-mails dans tous les textes du rapport (exclusions Defender,
    /// chemins…). L'application et <c>maus --html</c> passent <see cref="PrivacyFilter.ForCurrentUser"/>.
    /// </summary>
    public required PrivacyFilter Privacy { get; init; }

    /// <summary>Rapport écrit par l'outil en ligne de commande : lui seul dit la commande qui annule, l'outil n'est pas livré avec MAUS.</summary>
    public bool FromCommandLine { get; init; }
}

/// <summary>Une séance de corrections et ce que le nouvel audit en a dit.</summary>
public sealed record ReportedSession(JournalSession Session, IReadOnlyList<VerifiedOutcome> Outcomes);

/// <summary>Une action lancée avec MAUS, hors du journal des corrections.</summary>
/// <param name="Result">Ce que l'outil a écrit, une ligne par outil, ou que MAUS ne le sait pas ; jamais un verdict de MAUS.</param>
public sealed record VisitAction(DateTimeOffset At, string What, string Result);

/// <summary>Une ligne d'une page simple : ce qui a été lu et sa valeur.</summary>
public sealed record HtmlPageLine(string Label, string Value);

/// <summary>Une partie d'une page simple.</summary>
public sealed record HtmlPageSection(string Title, IReadOnlyList<HtmlPageLine> Lines, string? Note = null);

/// <summary>Une page simple, sans audit : titre, mention visible en tête, parties, pied de page. Le masquage y est obligatoire.</summary>
public sealed record HtmlPageInput(string Title, string Notice, IReadOnlyList<string> Header, IReadOnlyList<HtmlPageSection> Sections, string Footer, PrivacyFilter Privacy);

/// <summary>
/// Rapport avant/après en une page HTML autonome (sans script ni ressource externe), à enregistrer ou à imprimer.
/// Les noms du compte et du PC sont masqués ; un nom donné à un appareil peut rester, le pied de page le dit.
/// </summary>
public static class HtmlReport
{
    private static readonly FindingStatus[] Order =
        [FindingStatus.Problem, FindingStatus.Warning, FindingStatus.Improvable, FindingStatus.Unknown, FindingStatus.Info, FindingStatus.Ok];

    /// <summary>Bannière du logo en base64, ou <c>null</c> si la ressource manque (le rapport s'en passe).</summary>
    private static readonly Lazy<string?> Logo = new(() =>
    {
        using var stream = typeof(HtmlReport).Assembly.GetManifestResourceStream("Maus.Core.Reporting.maus-report-logo.jpg");
        if (stream is null)
        {
            return null;
        }

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return Convert.ToBase64String(memory.ToArray());
    });

    /// <summary>Filtre de la construction en cours (le rapport se construit d'un seul tenant, sur un seul fil).</summary>
    [ThreadStatic]
    private static PrivacyFilter? t_privacy;

    public static string Build(HtmlReportInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        t_privacy = input.Privacy;
        try
        {
            return BuildCore(input);
        }
        finally
        {
            t_privacy = null;
        }
    }

    private static string BuildCore(HtmlReportInput input)
    {
        input = input.NotReadAgain ? input with { Before = null, BeforeSnapshot = null } : input;
        if (input.TestLines.Count > 0)
        {
            // Des deux côtés : retiré d'un seul, ce constat passerait pour un changement du PC.
            input = input with
            {
                After = WithoutTestsNotice(input.After),
                Before = input.Before is { } earlierAudit ? WithoutTestsNotice(earlierAudit) : null,
                BeforeSnapshot = input.BeforeSnapshot is { } kept ? kept with { Findings = [.. kept.Findings.Where(f => f.Id != Modules.M11Health.HardwareHealthModule.TestsNoticeId)] } : null,
            };
        }

        var after = input.After;
        var before = input.Before is { } report ? Summary(report) : input.BeforeSnapshot;
        var html = new StringBuilder();
        var title = input.TestLines.Count > 0 ? T("Contrôle technique du PC") : before is null ? T("Rapport d'audit MAUS") : T("Rapport avant/après MAUS");
        html.Append(CultureInfo.InvariantCulture, $"<!DOCTYPE html><html lang=\"{Language}\"><head><meta charset=\"utf-8\">")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">")
            .Append(CultureInfo.InvariantCulture, $"<title>{E(title)}</title><style>{StyleSheet}</style></head><body><main>");

        html.Append("<header class=\"hero\">");
        if (Logo.Value is { } logo)
        {
            // Logo embarqué dans la page (base64) : le rapport reste un seul fichier, lisible hors connexion.
            html.Append(CultureInfo.InvariantCulture, $"<img class=\"logo\" alt=\"MAUS\" src=\"data:image/jpeg;base64,{logo}\">");
        }

        html.Append(CultureInfo.InvariantCulture, $"<div class=\"who\"><h1>{E(title)}</h1><p class=\"sub\">{E(after.CreatedAt.ToLocalTime().ToString("f", Culture))}</p>")
            .Append(CultureInfo.InvariantCulture, $"<p>{E(T("{0} {1} (build {2})", after.Windows.ProductName, after.Windows.DisplayVersion, after.Windows.FullBuild))}</p>")
            .Append(CultureInfo.InvariantCulture, $"<p>{E($"{Labels.Of(after.Hardware.FormFactor)} · {after.Hardware.Cpu.DisplayName}")}")
            .Append(after.Hardware.Gpus.Count > 0 ? E(" · " + string.Join(", ", after.Hardware.Gpus.Select(g => g.Name))) : string.Empty)
            .Append("</p>");

        // Le modèle du PC ne monte pas en tête : il reste avec les constats du BIOS, plus bas.
        if (after.Modules.SelectMany(m => m.Findings).FirstOrDefault(f => f.Id == "M10.capacity")?.Current is { Length: > 0 } memory)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p>{E(T("{0} : {1}", T("Mémoire"), memory))}</p>");
        }

        html.Append("</div></header>");

        var breakdown = HealthScore.Explain(after.Modules);
        var score = breakdown.Score;
        html.Append(CultureInfo.InvariantCulture, $"<section><h2>{E(T("En résumé"))}</h2><div class=\"overview\">")
            .Append(before is not null && ScoresCompare(input, before) ? Ring(score, T("avant : {0}", before.Score.ToString(CultureInfo.InvariantCulture) + "/100")) : Ring(score, null))
            .Append("<div class=\"verdict\">")
            .Append(input.NotReadAgain ? $"<p class=\"err\">{E(AuditReport.NotReadAgainNote)}</p>" : string.Empty)
            .Append(CultureInfo.InvariantCulture, $"<p class=\"score\">{E(T("santé du PC : {0}", HealthScore.Describe(score)))}</p>");
        if (HealthScore.PartialNote(breakdown) is { } partial)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p class=\"err\">{E(partial)}</p>");
        }

        if (!after.IsElevated)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p class=\"err\">{E(HealthScore.LimitedNote(after.Modules))}</p>");
        }
        else if (HealthScore.UnknownNote(after.Modules) is { } unknown)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p class=\"was\">{E(unknown)}</p>");
        }

        if (HealthScore.WantedNote(after.Modules) is { } wanted)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p class=\"was\">{E(wanted)}</p>");
        }

        AppendScoreDetail(html, breakdown);
        html.Append("</div></div><div class=\"cards\">");

        // Un module que l'un des deux audits n'a pas vérifié manque à son compte : un nombre plus petit ne dirait pas que le PC va mieux. Les
        // mêmes modules lus des deux côtés (un module toujours décoché, par exemple) se comparent.
        var countsCompare = before is not null && before.IsPartial == breakdown.IsPartial && (!before.IsPartial || ModulesRead(before).SetEquals(ModulesRead(Summary(after))));
        foreach (var status in Order.Take(4))
        {
            var now = Count(after, status);
            var was = !countsCompare ? (int?)null : input.Before is { } audit ? Count(audit, status) : Count(before!, status);
            html.Append(CultureInfo.InvariantCulture, $"<div class=\"card s-{Css(status)}\"><div class=\"n\">{now}</div><div>{E(Labels.Of(status))}</div>");
            if (was is not null)
            {
                html.Append(CultureInfo.InvariantCulture, $"<div class=\"was\">{E(T("avant : {0}", was))}</div>");
            }

            html.Append("</div>");
        }

        html.Append("</div></section>");
        AppendToDo(html, after);

        if (input.TestLines.Count > 0)
        {
            html.Append(CultureInfo.InvariantCulture, $"<section><h2>{E(T("Résultats des tests"))}</h2>");
            if (input.TestsAt is { } testsAt)
            {
                html.Append(CultureInfo.InvariantCulture, $"<p class=\"was\">{E(T("Tests faits le {0:g}.", testsAt.LocalDateTime))}</p>");
            }

            html.Append("<ul>");
            foreach (var line in input.TestLines)
            {
                html.Append(CultureInfo.InvariantCulture, $"<li>{E(line)}</li>");
            }

            html.Append("</ul></section>");
        }

        foreach (var earlier in input.EarlierSessions)
        {
            AppendSession(html, earlier.Session, earlier.Outcomes, dated: true, input.FromCommandLine);
        }

        if (input.Session is { } session)
        {
            AppendSession(html, session, input.Outcomes, dated: input.EarlierSessions.Count > 0, input.FromCommandLine);
        }

        AppendVisitActions(html, input);

        if (before is not null)
        {
            AppendChanges(html, before, after);
        }

        html.Append(CultureInfo.InvariantCulture, $"<section><h2>{E(T("Constats détaillés"))}</h2>");
        foreach (var module in after.Modules)
        {
            html.Append(CultureInfo.InvariantCulture, $"<details{(module.WorstStatus.Rank() >= FindingStatus.Improvable.Rank() ? " open" : string.Empty)}><summary><span class=\"dot s-{Css(module.Verdict)}\"></span><span class=\"mt\">{E($"{module.ModuleId} · {module.Title}")}</span>");
            AppendCounts(html, module);
            html.Append("</summary>");
            if (module.Error is not null)
            {
                html.Append(CultureInfo.InvariantCulture, $"<p class=\"err\">{E(module.Error)}</p>");
            }

            foreach (var finding in module.Findings.OrderBy(f => Array.IndexOf(Order, f.Status)))
            {
                AppendTitle(html, finding);
                AppendValue(html, finding);
                html.Append(CultureInfo.InvariantCulture, $"<p>{E(finding.ExplanationHasPcData ? finding.Explanation : ModuleNames.Spell(finding.Explanation)!)}</p>");
                AppendAdvice(html, finding);

                if (finding.SideNote is { Length: > 0 } sideNote)
                {
                    html.Append(CultureInfo.InvariantCulture, $"<p>{E(ModuleNames.Spell(sideNote)!)}</p>");
                }

                html.Append("</div>");
            }

            html.Append("</details>");
        }

        html.Append("</section>")
            .Append(CultureInfo.InvariantCulture, $"<footer>MAUS {E(after.MausVersion)} · {E(T("Logiciel libre (GPL-3.0) conçu et codé avec Claude, une IA d'Anthropic, sous la direction de son auteur, technicien de maintenance en informatique."))} ")
            .Append(E(T("Noms du compte et du PC masqués ; un nom donné à un appareil peut rester : relisez avant d'envoyer.")))
            .Append("</footer></main></body></html>");
        return html.ToString();
    }

    /// <summary>Le document donne les résultats des tests : le constat « tests non lancés » de l'audit n'y a plus sa place.</summary>
    private static AuditReport WithoutTestsNotice(AuditReport report) => report with
    {
        Modules = [.. report.Modules.Select(m => m with { Findings = [.. m.Findings.Where(f => f.Id != Modules.M11Health.HardwareHealthModule.TestsNoticeId)] })],
    };

    /// <summary>
    /// « À traiter » : les rouges, puis les orange, avec valeur et conseil. Un sujet signalé par deux modules n'y est qu'une fois ;
    /// un constat marqué « voulu », passé en information, n'y est pas. Rien à traiter : pas de partie vide.
    /// </summary>
    private static void AppendToDo(StringBuilder html, AuditReport report)
    {
        var todo = HealthScore.OncePerSubject(report.Modules.SelectMany(m => m.Findings).Where(f => f.Status is FindingStatus.Problem or FindingStatus.Warning))
            .OrderBy(f => Array.IndexOf(Order, f.Status))
            .ThenByDescending(HealthScore.GravityOf)
            .ToList();
        if (todo.Count == 0)
        {
            return;
        }

        html.Append(CultureInfo.InvariantCulture, $"<section><h2>{E(T("À traiter"))}</h2>");
        foreach (var finding in todo)
        {
            AppendTitle(html, finding);
            AppendValue(html, finding);
            AppendAdvice(html, finding);
            html.Append("</div>");
        }

        html.Append("</section>");
    }

    /// <summary>Ouvre le bloc d'un constat, avec son titre et son état ; l'appelant le ferme.</summary>
    private static void AppendTitle(StringBuilder html, Finding finding) =>
        html.Append(CultureInfo.InvariantCulture, $"<div class=\"finding s-{Css(finding.Status)}\"><div class=\"ft\"><h3 class=\"t\">{E(finding.Title)}</h3><span class=\"tag\">{E(Labels.Of(finding))}</span></div>");

    private static void AppendValue(StringBuilder html, Finding finding)
    {
        if (finding.Current is not null)
        {
            html.Append(CultureInfo.InvariantCulture, $"<div class=\"val\">{E(Labels.FoundAndExpected(finding)).Replace("\n", "<br>", StringComparison.Ordinal)}</div>");
        }
    }

    /// <summary>Le conseil, puis l'encadré (à faire avant le BIOS) : jamais l'un sans l'autre. ScreenOnlyNote n'est jamais écrite ici.</summary>
    private static void AppendAdvice(StringBuilder html, Finding finding)
    {
        if (finding.Advice is not null)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p class=\"adv\">→ {E(ModuleNames.Spell(finding.Advice)!)}</p>");
        }

        if (finding.Callout is { Length: > 0 } callout)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p class=\"adv\">{E(ModuleNames.Spell(callout)!).Replace("\n", "<br>", StringComparison.Ordinal)}</p>");
        }
    }

    /// <summary>
    /// Page autonome à lignes « libellé, valeur », avec le même style, le même encodage et le même masquage que le rapport d'audit.
    /// </summary>
    public static string BuildPage(HtmlPageInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        t_privacy = input.Privacy;
        try
        {
            var html = new StringBuilder();
            html.Append(CultureInfo.InvariantCulture, $"<!DOCTYPE html><html lang=\"{Language}\"><head><meta charset=\"utf-8\">")
                .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">")
                .Append(CultureInfo.InvariantCulture, $"<title>{E(input.Title)}</title><style>{StyleSheet}</style></head><body><main><header class=\"hero\">");
            if (Logo.Value is { } logo)
            {
                html.Append(CultureInfo.InvariantCulture, $"<img class=\"logo\" alt=\"MAUS\" src=\"data:image/jpeg;base64,{logo}\">");
            }

            html.Append(CultureInfo.InvariantCulture, $"<div class=\"who\"><h1>{E(input.Title)}</h1><p class=\"sub\">{E(input.Notice)}</p>");
            foreach (var line in input.Header)
            {
                html.Append(CultureInfo.InvariantCulture, $"<p>{E(line)}</p>");
            }

            html.Append("</div></header>");
            foreach (var section in input.Sections)
            {
                html.Append(CultureInfo.InvariantCulture, $"<section><h2>{E(section.Title)}</h2>");
                if (section.Note is not null)
                {
                    html.Append(CultureInfo.InvariantCulture, $"<p class=\"val\">{E(section.Note)}</p>");
                }

                html.Append("<table><tbody>");
                foreach (var line in section.Lines)
                {
                    html.Append(CultureInfo.InvariantCulture, $"<tr><td>{E(line.Label)}</td><td>{E(line.Value)}</td></tr>");
                }

                html.Append("</tbody></table></section>");
            }

            return html.Append(CultureInfo.InvariantCulture, $"<footer>{E(input.Footer)}</footer></main></body></html>").ToString();
        }
        finally
        {
            t_privacy = null;
        }
    }

    /// <summary>
    /// Les actions lancées hors du journal des corrections. Une action finie après l'audit : ses constats, plus haut, peuvent encore la
    /// conseiller, et cette partie le dit. Sans effet sur la comparaison avec l'audit d'avant, qui ne parle que des corrections.
    /// </summary>
    private static void AppendVisitActions(StringBuilder html, HtmlReportInput input)
    {
        if (input.VisitActions.Count == 0)
        {
            return;
        }

        var actions = input.VisitActions.OrderBy(a => a.At).ToList();
        html.Append(CultureInfo.InvariantCulture, $"<section><h2>{E(T("Actions lancées avec MAUS, hors corrections"))}</h2><p class=\"val\">{E(T("Réparations de Windows faites et mises à jour de logiciels lancées depuis le jour de l'audit. MAUS ne garde pas la liste de ces mises à jour après sa fermeture."))}</p>");

        // Rien n'a été relu depuis les corrections : la tête du document dit déjà que ses constats sont anciens.
        if (actions[^1].At > input.After.CreatedAt && !input.NotReadAgain)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p class=\"warn\">{E(T("Les constats de ce document datent d'avant la dernière action de cette liste. Relancez l'audit pour voir l'état actuel."))}</p>");
        }

        html.Append(CultureInfo.InvariantCulture, $"<table><thead><tr><th>{E(T("Date"))}</th><th>{E(T("Action"))}</th><th>{E(T("Résultat"))}</th></tr></thead><tbody>");
        foreach (var action in actions)
        {
            html.Append(CultureInfo.InvariantCulture, $"<tr><td>{E(action.At.ToLocalTime().ToString("g", Culture))}</td><td>{E(action.What)}</td><td>{E(action.Result).Replace("\n", "<br>", StringComparison.Ordinal)}</td></tr>");
        }

        html.Append("</tbody></table></section>");
    }

    /// <param name="dated">Plusieurs séances dans le rapport : l'heure de chacune la distingue des autres.</param>
    private static void AppendSession(StringBuilder html, JournalSession session, IReadOnlyList<VerifiedOutcome> outcomes, bool dated, bool fromCommandLine)
    {
        if (session.Entries.Count == 0 && outcomes.Count == 0)
        {
            return;
        }

        var when = dated ? " · " + session.CreatedAt.ToLocalTime().ToString("g", Culture) : string.Empty;
        html.Append(CultureInfo.InvariantCulture, $"<section><h2>{E((session.Entries.Count > 0 ? T("Corrections faites") : T("Corrections non faites")) + when)}</h2>");
        html.Append(session.RestorePoint is { } point
            ? $"<p class=\"ok\">{E(T("Point de restauration n° {0} créé et vérifié avant toute modification.", point.SequenceNumber))}</p>"
            : $"<p class=\"warn\">{E(session.RestorePointNote ?? T("Aucun point de restauration."))}</p>");

        html.Append(CultureInfo.InvariantCulture, $"<table><thead><tr><th>{E(T("Correction"))}</th><th>{E(T("Résultat"))}</th><th>{E(T("Valeur avant → après"))}</th></tr></thead><tbody>");
        var verified = outcomes.ToDictionary(o => o.Outcome.ChangeId, StringComparer.Ordinal);
        foreach (var change in session.Entries.GroupBy(e => e.ChangeId))
        {
            // La moins bonne des écritures de cette correction ; la vérification ne vaut que tant que tout est encore en place.
            var first = change.FirstOrDefault(e => e.State != EntryState.Applied) ?? change.First();
            var result = first.State == EntryState.Applied && verified.TryGetValue(change.Key, out var v)
                ? v.Message
                : first.State switch
                {
                    EntryState.Applied => T("Appliqué"),
                    EntryState.Reverted => T("Annulé depuis"),
                    EntryState.Failed => T("Échec : valeur d'origine remise"),
                    EntryState.RevertSkipped => T("Modifiée depuis, laissée telle quelle"),
                    EntryState.Pending => T("Interrompue : peut-être appliquée"),
                    EntryState.RollbackFailed => T("Retour arrière raté : peut-être encore en place"),
                    _ => first.State.ToString(),
                };
            var values = string.Join("<br>", change.Select(e => $"<code>{Verbatim(e.Key.Describe())}</code> : {E(SettingValue.Display(e.Before))} → {E(SettingValue.Display(e.After))}"));
            html.Append(CultureInfo.InvariantCulture, $"<tr><td>{E(KeptTitles.InTodaysLanguage(first, session))}</td><td>{E(result)}</td><td>{values}</td></tr>");
        }

        // Ce qui n'a pas pu être fait n'a rien écrit dans le journal : dit quand même, avec sa raison.
        foreach (var undone in outcomes.Where(o => !session.Entries.Any(e => e.ChangeId == o.Outcome.ChangeId)))
        {
            html.Append(CultureInfo.InvariantCulture, $"<tr><td>{E(undone.Outcome.Title)}</td><td>{E(undone.Message)}</td><td>—</td></tr>");
        }

        html.Append("</tbody></table>");
        if (session.Entries.Count == 0)
        {
            // Une séance qui n'a rien écrit n'est pas dans le journal : il n'y a rien à annuler.
            html.Append("</section>");
            return;
        }

        html.Append(CultureInfo.InvariantCulture, $"<h3>{E(T("Comment annuler"))}</h3><ul>")
            .Append(CultureInfo.InvariantCulture, $"<li>{E(T("Dans MAUS : « Plus d'outils » > « Historique » > « Toutes les fonctionnalités », puis « Annuler cette séance » ou, pour une seule correction, ouvrez « Corrections de cette séance », puis « Annuler cette correction ». Si l'un des premiers boutons n'est pas affiché, passez au suivant. L'accord d'un administrateur de ce PC sera demandé."))}</li>")
            .Append(CultureInfo.InvariantCulture, $"<li>{E(T("Si MAUS n'est plus installé : réinstallez-le (Microsoft Store, ou page de MAUS sur GitHub), puis suivez le même chemin. Il relit le journal de ses corrections, si le dossier {0} n'a pas été supprimé.", @"%ProgramData%\MAUS"))}</li>");
        if (fromCommandLine)
        {
            html.Append(CultureInfo.InvariantCulture, $"<li>{E(T("En ligne de commande (administrateur) :"))} <code>maus --revert {Verbatim(session.Id)}</code></li>");
        }

        if (session.RestorePoint is { } rp)
        {
            html.Append(CultureInfo.InvariantCulture, $"<li>{E(T("En dernier recours : Restauration du système (rstrui.exe), point n° {0}.", rp.SequenceNumber))}</li>");
        }

        html.Append("</ul></section>");
    }

    /// <summary>Le résumé d'un audit, comme MAUS les garde pour les comparer.</summary>
    private static AuditSnapshot Summary(AuditReport report) =>
        AuditSnapshot.From(report.Modules, string.Empty, report.CreatedAt, report.Choices) with { MausVersion = report.MausVersion };

    private static HashSet<string> ModulesRead(AuditSnapshot audit) => [.. audit.Findings.Select(f => f.ModuleId)];

    /// <summary>
    /// Le score d'avant ne s'écrit que si les deux chiffres disent la même chose : deux audits complets, avec les droits, de la même version de
    /// MAUS (le barème a pu changer), où les mêmes contrôles n'ont pas été lus, les mêmes constats sont marqués « voulus » et aucun verdict n'a changé à cause d'un choix fait
    /// dans MAUS.
    /// Avec plusieurs séances, l'audit d'avant est celui d'avant la première : ce chiffre peut différer de l'écran, qui ne compte que la dernière.
    /// </summary>
    private static bool ScoresCompare(HtmlReportInput input, AuditSnapshot before)
    {
        static HashSet<string> Apart(AuditSnapshot audit) =>
            [.. audit.Findings.Where(f => f.Acknowledged || f.Status == FindingStatus.Unknown).Select(f => (f.Acknowledged ? "voulu:" : "non lu:") + f.Id)];

        var after = Summary(input.After);
        return input.After.IsElevated && input.Before is null or { IsElevated: true } && before is { HasScore: true, IsPartial: false } && !after.IsPartial
            && AuditComparison.SameMausVersion(before, after) && Apart(before).SetEquals(Apart(after)) && !AuditComparison.HasVerdictChangedInMaus(before, after);
    }

    /// <summary>L'anneau du score et, s'il y en a un, le score d'avant dessous.</summary>
    private static string Ring(int score, string? was)
    {
        var ring = string.Create(CultureInfo.InvariantCulture, $"<div class=\"ring s-{Css(ScoreTone(score))}\" style=\"--p:{score}\"><span><b>{score}</b>/100</span></div>");
        return was is null ? ring : $"<div style=\"flex:none;text-align:center\">{ring}<div class=\"was\">{E(was)}</div></div>";
    }

    private static void AppendChanges(StringBuilder html, AuditSnapshot before, AuditReport after)
    {
        // La même comparaison que l'écran de MAUS : mêmes audits, même réponse, constats apparus ou disparus compris.
        var now = Summary(after);
        var changed = AuditComparison.Compare(before, now);
        html.Append(CultureInfo.InvariantCulture, $"<section><h2>{E(T("Ce qui a changé"))}</h2>");
        if (changed.Count == 0)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p>{E(AuditComparison.LeftAside(before, now) switch
            {
                { OneVerdictDid: true } aside => T("Aucun autre verdict n'a changé entre les deux audits.") + " " + aside.Text,
                not null => T("Aucun changement relevé sur le PC. Les nombres peuvent différer : un choix ou une règle a changé dans MAUS."),
                _ => T("Aucun verdict n'a changé entre les deux audits."),
            })}</p></section>");
            return;
        }

        html.Append(CultureInfo.InvariantCulture, $"<table><thead><tr><th>{E(T("Constat"))}</th><th>{E(T("Avant"))}</th><th>{E(T("Après"))}</th></tr></thead><tbody>");
        foreach (var change in changed)
        {
            var note = change.OtherDevice
                ? " " + E(T("(un autre appareil occupe cette place : pas de comparaison)"))
                : change.Kind == AuditChangeKind.NotComparable || change.MausVersionChanged ? " " + E(T("(pas forcément un changement du PC : MAUS a changé de version)")) : string.Empty;
            if (change.Acknowledged && change.Kind is AuditChangeKind.Worse or AuditChangeKind.New)
            {
                note += " " + E(T("Marqué « voulu » par vous."));
            }

            html.Append(CultureInfo.InvariantCulture, $"<tr><td>{E(change.Title)}{note}</td>{ChangeCell(change.Before, change.CurrentBefore)}{ChangeCell(change.After, change.CurrentAfter)}</tr>");
        }

        html.Append("</tbody></table></section>");
    }

    /// <summary>État et valeur lue d'un constat dans l'un des deux audits ; sans état, il n'y figurait pas.</summary>
    private static string ChangeCell(FindingStatus? status, string? current) => status is { } known
        ? $"<td><span class=\"tag s-{Css(known)}\">{E(Labels.Of(known))}</span> {E(current ?? string.Empty)}</td>"
        : $"<td>{E(T("Absent de cet audit"))}</td>";

    /// <summary>
    /// Nombre de constats par état, en tête du rapport. Un sujet signalé par deux modules compte une fois, comme dans « À traiter », le score
    /// et l'accueil ; chaque contrôle non lu compte, comme dans la phrase écrite sous le score.
    /// </summary>
    private static int Count(AuditReport report, FindingStatus status)
    {
        var findings = report.Modules.SelectMany(m => m.Findings);
        return (IsDeviation(status) ? HealthScore.OncePerSubject(findings.Where(f => IsDeviation(f.Status))) : findings).Count(f => f.Status == status);
    }

    private static bool IsDeviation(FindingStatus status) => status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable;

    /// <summary>Le même compte, d'après le résumé gardé d'un audit : un constat marqué « voulu » y a son état d'origine, il ne compte pas non plus.</summary>
    private static int Count(AuditSnapshot audit, FindingStatus status)
    {
        var findings = audit.Findings.Where(f => !f.Acknowledged).ToList();
        return status == FindingStatus.Unknown
            ? findings.Count(f => f.Status == status)
            : HealthScore.PerSubject(findings.Where(f => IsDeviation(f.Status)), f => (f.Id, f.Status, f.HasOwnCause)).Count(subject => subject.MaxBy(f => f.Status.Rank())!.Status == status);
    }

    /// <summary>Couleur de l'anneau du score, aux mêmes paliers que <see cref="HealthScore.Describe"/>.</summary>
    private static FindingStatus ScoreTone(int score) => score switch
    {
        >= 75 => FindingStatus.Ok,
        >= 50 => FindingStatus.Warning,
        _ => FindingStatus.Problem,
    };

    /// <summary>Nombre de constats par état sur la ligne d'un module : ce qui demande de l'attention, sinon ce qui va bien.</summary>
    private static void AppendCounts(StringBuilder html, ModuleResult module)
    {
        var present = Order.Take(4).Append(FindingStatus.Ok).Where(s => module.Count(s) > 0).ToList();
        html.Append("<span class=\"counts\">");
        foreach (var status in present.Count > 1 ? present.Where(s => s != FindingStatus.Ok) : present)
        {
            html.Append(CultureInfo.InvariantCulture, $"<span class=\"tag s-{Css(status)}\">{E(T("{0} : {1}", Labels.Of(status), module.Count(status)))}</span>");
        }

        html.Append("</span>");
    }

    /// <summary>« Pourquoi ce score ? » repliable : points retirés par constat, optimisations, plafond, barème.</summary>
    private static void AppendScoreDetail(StringBuilder html, ScoreBreakdown breakdown)
    {
        if (breakdown.Points <= 0)
        {
            return;
        }

        html.Append(CultureInfo.InvariantCulture, $"<details class=\"why\"><summary>{E(T("Pourquoi ce score ?"))}</summary><ul>");
        foreach (var line in breakdown.Lines)
        {
            html.Append(CultureInfo.InvariantCulture,
                $"<li><b>−{line.Points.ToString("0.#", Culture)}</b> {E(line.Title)} <span class=\"val\">({E(T("gravité {0}", HealthScore.GravityName(line.Gravity)))})</span></li>");
        }

        if (breakdown.OptimisationCount > 0)
        {
            html.Append(CultureInfo.InvariantCulture,
                $"<li><b>−{breakdown.OptimisationPoints.ToString("0.#", Culture)}</b> {E(T("{0} optimisations possibles", breakdown.OptimisationCount))} <span class=\"val\">({E(T("gravité faible, {0} points au plus pour l'ensemble", HealthScore.OptimisationCap.ToString("0.#", Culture)))})</span></li>");
        }

        html.Append("</ul>");
        if (breakdown.Cap is { } cap)
        {
            html.Append(CultureInfo.InvariantCulture, $"<p>{E(T("Plafond : un constat de gravité {0} limite le score à {1}, même si peu de points ont été retirés.", HealthScore.GravityName(cap == HealthScore.CriticalCap ? Severity.Critical : Severity.High), cap))}</p>");
        }

        html.Append(CultureInfo.InvariantCulture, $"<p class=\"val\">{E(T("Barème de MAUS : critique 20 points, importante 10, moyenne 4, faible 1 ; le score baisse de moins en moins vite (100 × e^(−points/100)). C'est un repère, pas une mesure officielle."))}</p></details>");
    }

    /// <summary>Un texte à lire : un guillemet ou un deux-points ne se retrouve jamais seul au bord d'une ligne, comme à l'écran.</summary>
    private static string E(string text) => Escape(ShownText.WithSignsKept(t_privacy!.Mask(text))!);

    /// <summary>Ce qui se recopie dans une console ou dans le registre : mot pour mot.</summary>
    private static string Verbatim(string text) => Escape(t_privacy!.Mask(text));

    /// <summary>Échappe seulement ce qui compte en HTML ; les accents restent lisibles (page en UTF-8).</summary>
    /// <remarks>Le masquage se fait avant, sur le texte brut : il ne peut jamais toucher une balise.</remarks>
    private static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&#39;", StringComparison.Ordinal);

    private static string Css(FindingStatus status) => status.ToString().ToLowerInvariant();

    // Texte des étiquettes sur leur fond teinté à 14 % : contraste d'au moins 4,5 (WCAG 1.4.3), en clair, en sombre et sur le papier.
    private const string LightColors =
        "--bg:#f4f6fb;--fg:#1b1d24;--muted:#5d6475;--card:#fff;--line:#e2e6ef;--accent:#2563c9;--ok:#1a7340;--info:#56607a;--improvable:#2563c9;--warning:#964d00;--problem:#b82517;--unknown:#626876;";

    private const string StyleSheet =
        ":root{" + LightColors + "}" +
        "@media(prefers-color-scheme:dark){:root{--bg:#14161c;--fg:#e8eaf0;--muted:#a3a9b8;--card:#1d2029;--line:#2c313d;--accent:#5b9bff;--ok:#3fbf73;--info:#9aa3ba;--improvable:#5b9bff;--warning:#f0a030;--problem:#ff6b5b;--unknown:#9aa0ae}}" +
        "*{box-sizing:border-box}html{-webkit-print-color-adjust:exact;print-color-adjust:exact}" +
        "body{margin:0;background:var(--bg);color:var(--fg);font:15px/1.55 'Segoe UI Variable','Segoe UI',system-ui,sans-serif}" +
        "main{max-width:980px;margin:0 auto;padding:24px 16px 48px}h1{font-size:30px;line-height:1.2;margin:0}h3{font-size:16px;margin:20px 0 8px}section{margin-top:8px}" +
        "h2{display:flex;align-items:center;gap:10px;font-size:20px;margin:36px 0 14px}h2::before{content:'';flex:none;width:4px;height:20px;border-radius:2px;background:var(--accent)}" +
        ".hero{display:flex;flex-wrap:wrap;align-items:center;gap:18px 24px;padding:24px;border-radius:18px;color:#fff;background:linear-gradient(135deg,#131a2e,#22366b 60%,#2563c9);box-shadow:0 10px 30px rgba(15,25,55,.28)}" +
        ".logo{display:block;width:190px;max-width:100%;height:auto;border-radius:12px;box-shadow:0 4px 18px rgba(0,0,0,.35)}.who{flex:1 1 320px;min-width:0}.who p{margin:4px 0;color:#d6ddf0;overflow-wrap:anywhere}.who .sub{color:#fff;font-weight:600}" +
        ".val,.was{color:var(--muted)}.val{font-size:14px}" +
        ".overview{display:flex;flex-wrap:wrap;align-items:center;gap:16px 24px;background:var(--card);border:1px solid var(--line);border-radius:14px;padding:18px 20px;margin-bottom:12px}" +
        ".ring{flex:none;display:grid;place-items:center;width:116px;height:116px;border-radius:50%;background:conic-gradient(var(--c) calc(var(--p)*1%),var(--line) 0)}" +
        ".ring span{display:grid;place-content:center;width:92px;height:92px;border-radius:50%;background:var(--card);color:var(--muted);font-size:13px;line-height:1.1;text-align:center}.ring b{color:var(--fg);font-size:32px}" +
        ".verdict{flex:1 1 300px;min-width:0}.score{font-size:19px;font-weight:600;margin:0 0 6px}.score::first-letter{text-transform:uppercase}" +
        ".cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:12px}" +
        ".card{background:var(--card);background:color-mix(in srgb,var(--c) 7%,var(--card));border:1px solid var(--line);border-top:3px solid var(--c);border-radius:12px;padding:14px}.card .n{font-size:34px;line-height:1.15;font-weight:650;color:var(--c)}" +
        ".s-ok{--c:var(--ok)}.s-info{--c:var(--info)}.s-improvable{--c:var(--improvable)}.s-warning{--c:var(--warning)}.s-problem{--c:var(--problem)}.s-unknown{--c:var(--unknown)}" +
        "details{background:var(--card);border:1px solid var(--line);border-radius:12px;margin:10px 0;padding:10px 16px}" +
        "summary{display:flex;flex-wrap:wrap;align-items:center;gap:8px;cursor:pointer;font-weight:600;list-style:none}summary::-webkit-details-marker{display:none}" +
        "summary::after{content:'›';color:var(--muted);font-size:20px;line-height:1;transition:transform .15s}details[open]>summary::after{transform:rotate(90deg)}" +
        "details.why{background:none;border:0;margin:4px 0 0;padding:0}details.why summary{color:var(--accent);font-weight:500}details.why li{margin:2px 0}" +
        ".mt{flex:1 1 auto;min-width:0}.counts{display:flex;flex-wrap:wrap;gap:6px}.dot{flex:none;width:10px;height:10px;border-radius:50%;background:var(--c)}" +
        ".tag{flex:none;color:var(--c);background:color-mix(in srgb,var(--c) 14%,transparent);border-radius:999px;padding:1px 10px;font-weight:600;font-size:12.5px;white-space:nowrap}" +
        ".finding{border-left:3px solid var(--c);padding:6px 0 6px 14px;margin:12px 0;overflow-wrap:anywhere}.ft{display:flex;justify-content:space-between;align-items:flex-start;gap:12px}.finding .t{font-size:inherit;margin:0}.finding p{margin:4px 0}" +
        ".adv{background:color-mix(in srgb,var(--accent) 9%,transparent);border-radius:8px;padding:6px 10px}" +
        "table{width:100%;border-collapse:separate;border-spacing:0;background:var(--card);border:1px solid var(--line);border-radius:12px;overflow:hidden}th,td{text-align:left;vertical-align:top;padding:9px 12px;border-bottom:1px solid var(--line)}tr:last-child td{border-bottom:0}td+td{min-width:6.5em;overflow-wrap:anywhere}@media(max-width:600px){th,td{padding:8px}td .tag{white-space:normal}}th{color:var(--muted);font-size:13px;font-weight:600}" +
        "code{font-family:Consolas,monospace;font-size:13px;overflow-wrap:anywhere}.ok{color:var(--ok)}.warn,.err{color:var(--warning)}footer{margin-top:40px;padding-top:16px;border-top:1px solid var(--line);color:var(--muted);font-size:13px}" +
        "@media(prefers-reduced-motion:no-preference){header,section{animation:rise .35s ease-out both}}@keyframes rise{from{opacity:0;transform:translateY(8px)}}" +
        "@media print{:root{" + LightColors + "--bg:#fff}header,section{animation:none}.hero{box-shadow:none}h2,summary{break-after:avoid}.overview,.finding,.card,tr{break-inside:avoid}details::details-content{content-visibility:visible;display:block}summary::after{content:none}details:not([open])>*:not(summary){display:block}details:not([open])::details-content{content-visibility:visible;display:block}}";
}
