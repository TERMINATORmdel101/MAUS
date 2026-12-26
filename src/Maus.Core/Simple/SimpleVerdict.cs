using Maus.Core.Fixes;
using Maus.Core.Modules.M14Display;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Simple;

/// <summary>Famille d'un constat dans l'accueil simple : une seule par constat.</summary>
public enum SimpleFamily
{
    /// <summary>Ce qui ne va pas (Problème ou À surveiller) et que MAUS sait corriger seul.</summary>
    Repair,

    /// <summary>Ce qui marche mais peut aller mieux (Optimisation) et que MAUS sait corriger seul.</summary>
    Optimize,

    /// <summary>Problème, À surveiller ou Optimisation sans correction que MAUS appliquerait seul : l'utilisateur agit lui-même.</summary>
    DoItYourself,

    /// <summary>Conforme : seulement compté.</summary>
    Fine,
}

/// <summary>
/// Une ligne de l'accueil simple : le titre court du constat et le « pourquoi » (<see cref="SimpleVerdict.WhyOf"/>).
/// </summary>
/// <param name="Finding">Le constat d'origine, pour « Voir tout le détail ».</param>
/// <param name="ModuleId">Module qui a produit le constat.</param>
/// <param name="Family">Famille du constat (jamais <see cref="SimpleFamily.Fine"/> : les conformes ne sont que comptés).</param>
/// <param name="Why">Pourquoi cela compte, en une phrase.</param>
/// <param name="Changes">
/// Corrections recommandées (pré-cochées, non avancées) qui répondent à ce constat ; vide pour « À faire vous-même », et vide aussi
/// quand les corrections ne sont pas encore préparées (audit sans droits).
/// </param>
/// <param name="HasOtherFix">
/// Une correction existe, mais avancée ou non recommandée : MAUS ne l'applique pas seul, elle se choisit dans l'onglet Corrections.
/// Toujours faux quand les corrections ne sont pas préparées (audit sans droits) ou que MAUS n'en applique aucune sur ce PC.
/// </param>
public sealed record SimpleLine(
    Finding Finding,
    string ModuleId,
    SimpleFamily Family,
    string Why,
    IReadOnlyList<PlannedChange> Changes,
    bool HasOtherFix = false)
{
    public string FindingId => Finding.Id;

    public string Title => Finding.Title;

    public FindingStatus Status => Finding.Status;

    /// <summary>
    /// Une seule correction répond au constat et son titre dit une action. Une règle de catalogue sans titre de correction reprend
    /// le conseil du constat (« Couper … dans Paramètres > … ») : affiché en titre, il se lirait « à faire vous-même ».
    /// </summary>
    private bool HasActionTitle => Changes.Count == 1 && !string.Equals(Changes[0].Title, Finding.Advice, StringComparison.Ordinal);

    /// <summary>
    /// Le titre affiché dans les cartes « À réparer » et « À optimiser » : ce que MAUS va faire (le titre de la correction, « Couper… »)
    /// quand une seule correction répond au constat, sinon le titre du constat. Les titres des constats disent le but visé
    /// (« … désactivé ») : seuls sous « À optimiser », ils se lisent comme l'état actuel, donc à l'envers.
    /// </summary>
    public string Heading => HasActionTitle ? Changes[0].Title : Finding.Title;

    /// <summary>
    /// L'état constaté et l'état visé, quand le titre affiché reste celui du constat (avant l'autorisation, aucune correction n'est
    /// préparée) et que le constat donne les deux, une valeur par ligne (<see cref="Labels.FoundAndExpected"/>). Sinon <c>null</c>.
    /// </summary>
    public string? State => !HasActionTitle && Finding is { Current: not null, Expected: not null }
        ? Labels.FoundAndExpected(Finding)
        : null;
}

/// <summary>
/// Le constat de l'accueil simple, calculé à partir d'un audit et des corrections proposées : chaque constat jugé va dans une seule
/// famille (<see cref="SimpleFamily"/>). Un constat est relié à sa correction par l'identifiant (<c>FindingId ?? Id</c> de la
/// correction), comme partout dans MAUS. Les constats marqués « voulus » ne comptent nulle part. Une simple information n'est pas un
/// point vérifié ; un constat « indéterminé » (ou un module en panne) est compté à part, jamais comme conforme. Deux constats de même
/// identifiant comptent chacun, comme dans le compte d'un module : aucun n'est caché. Un même sujet signalé par plusieurs contrôles
/// (<see cref="HealthScore.PerSubject{T}"/>) ne fait qu'une ligne, comme dans l'onglet Constats et dans le score, sauf si l'un d'eux a vu une cause que les autres ne
/// signalent pas (<see cref="Finding.HasOwnCause"/>). Rien n'est appliqué ici.
/// </summary>
public sealed class SimpleVerdict
{
    private const int MinimumSentence = 12;
    private const int MaximumWhy = 240;

    private readonly IReadOnlyList<PlannedChange> _following;

    private SimpleVerdict(IReadOnlyList<PlannedChange> following, IReadOnlyList<SimpleLine> repair, IReadOnlyList<SimpleLine> optimize, IReadOnlyList<SimpleLine> doItYourself, int fineCount, int notCheckedCount, bool hasNotChosen, bool isEstimate, bool hasProblem)
    {
        _following = following;
        Repair = repair;
        Optimize = optimize;
        DoItYourself = doItYourself;
        FineCount = fineCount;
        NotCheckedCount = notCheckedCount;
        HasNotChosen = hasNotChosen;
        IsEstimate = isEstimate;
        HasProblem = hasProblem;
    }

    /// <summary>À réparer : Problème ou À surveiller, avec une correction automatique (problèmes d'abord, puis par gravité).</summary>
    public IReadOnlyList<SimpleLine> Repair { get; }

    /// <summary>À optimiser : Optimisation, avec une correction automatique.</summary>
    public IReadOnlyList<SimpleLine> Optimize { get; }

    /// <summary>À faire vous-même : tout constat à signaler qui n'a pas de correction automatique.</summary>
    public IReadOnlyList<SimpleLine> DoItYourself { get; }

    /// <summary>Constats conformes.</summary>
    public int FineCount { get; }

    /// <summary>Constats indéterminés (droits, matériel absent, lecture impossible) et modules en panne : ni problème ni conforme.</summary>
    public int NotCheckedCount { get; }

    /// <summary>
    /// Au moins une partie du test n'a pas été choisie par l'utilisateur : ses points ne comptent nulle part, mais MAUS ne dit pas pour
    /// autant que tout le PC va bien.
    /// </summary>
    public bool HasNotChosen { get; }

    /// <summary>Les corrections ne sont pas encore préparées : ce que MAUS sait réparer n'est qu'une estimation, le titre ne l'affirme pas.</summary>
    public bool IsEstimate { get; }

    /// <summary>
    /// Au moins un problème (rouge), même si une autre ligne du même sujet le remplace ici : la page Constats le montre en rouge. Sinon, ce
    /// qui ne va pas est seulement « à surveiller ».
    /// </summary>
    public bool HasProblem { get; }

    /// <summary>Tout ce qui ne va pas (Problème et À surveiller), que MAUS le corrige seul ou non.</summary>
    public int ToRepairCount => Repair.Count + DoItYourself.Count(l => IsWrong(l.Status));

    /// <summary>
    /// Corrections recommandées pour la famille « Réparer », sans doublon, dans l'ordre des lignes, puis celles qui les accompagnent
    /// (<see cref="PlannedChange.Follows"/>), qui ne répondent à aucune ligne.
    /// </summary>
    public IReadOnlyList<PlannedChange> RepairChanges => ChangesOf(Repair);

    /// <summary>Corrections recommandées pour la famille « Optimiser », dans le même ordre que <see cref="RepairChanges"/>.</summary>
    public IReadOnlyList<PlannedChange> OptimizeChanges => ChangesOf(Optimize);

    /// <summary>
    /// Titre du constat : le nombre de points à voir (y compris ceux à faire soi-même) et combien MAUS peut en réparer, ou « rien à
    /// réparer » seulement si aucun Problème ni À surveiller n'a été vu. Les optimisations n'y comptent pas : leur carte et la bande « À
    /// faire vous-même » les disent. « Votre PC va bien » seulement si tout a été vérifié : sinon, le titre se limite à ce qui a pu l'être.
    /// </summary>
    public string Headline => HasSomethingWrong
        ? ToSeeHeadline
        : NotCheckedCount > 0
            ? T("Rien à réparer dans ce que MAUS a pu vérifier.")
            : HasNotChosen
                ? T("Rien à réparer dans ce que MAUS a vérifié.")
                : T("Votre PC va bien : rien à réparer.");

    /// <summary>Le titre quand quelque chose ne va pas. Avant l'autorisation, MAUS « devrait pouvoir » : la liste exacte n'est pas encore connue.</summary>
    private string ToSeeHeadline => Repair.Count == 0
        ? Plural(ToRepairCount, T("{0} point à voir par vous-même"), T("{0} points à voir par vous-même"))
        : Repair.Count < ToRepairCount
            ? IsEstimate
                ? T("{0} points à voir, MAUS devrait pouvoir en réparer {1}", ToRepairCount, Repair.Count)
                : T("{0} points à voir, MAUS peut en réparer {1}", ToRepairCount, Repair.Count)
            : IsEstimate
                ? Plural(ToRepairCount, T("{0} point à voir, MAUS devrait pouvoir le réparer"), T("{0} points à voir, MAUS devrait pouvoir les réparer"))
                : Plural(ToRepairCount, T("{0} point à voir, MAUS peut le réparer"), T("{0} points à voir, MAUS peut les réparer"));

    /// <summary>« 6 points à voir » : ce qui ne va pas, dit avec les mêmes mots partout (accueil, page Constats).</summary>
    public static string ToSeeText(int count) => Plural(count, T("{0} point à voir"), T("{0} points à voir"));

    /// <summary>« 2 à optimiser » : ce qui marche mais peut aller mieux, compté à part des points à voir.</summary>
    public static string ToOptimizeText(int count) => T("{0} à optimiser", count);

    /// <summary>
    /// Le compte des points conformes ; <c>null</c> s'il n'y en a aucun. « Le reste va bien » seulement si aucun point n'est resté non
    /// vérifié, par choix ou non : lui aussi fait partie du reste ; et seulement si une autre ligne est montrée, sinon il n'y a pas de reste.
    /// </summary>
    public string? FineText => FineCount == 0 ? null
        : NotCheckedCount > 0 || HasNotChosen || Repair.Count + Optimize.Count + DoItYourself.Count == 0
            ? Plural(FineCount, T("{0} point vérifié va bien."), T("{0} points vérifiés vont bien."))
            : Plural(FineCount, T("Le reste va bien : {0} point vérifié."), T("Le reste va bien : {0} points vérifiés."));

    /// <summary>Le compte des points qui n'ont pas pu être vérifiés ; <c>null</c> s'il n'y en a aucun.</summary>
    public string? NotCheckedText => NotCheckedCount > 0
        ? Plural(NotCheckedCount, T("{0} point n'a pas pu être vérifié."), T("{0} points n'ont pas pu être vérifiés."))
        : null;

    /// <summary>
    /// Le renvoi vers « À faire vous-même » ; <c>null</c> s'il n'y a rien à faire soi-même. Pas de promesse « pas à pas » : beaucoup
    /// de constats n'ont qu'un conseil d'une phrase.
    /// </summary>
    public string? DoItYourselfText => DoItYourself.Count > 0
        ? Plural(DoItYourself.Count, T("{0} chose à faire vous-même"), T("{0} choses à faire vous-même"))
        : null;

    /// <summary>
    /// Ce que les points à faire soi-même pèsent dans le titre, qui compte tout ce qui ne va pas mais pas les optimisations : sans cette
    /// ligne, les nombres des cartes ne redonnent pas celui du titre. <c>null</c> sans point à faire soi-même, ou quand le titre ne donne
    /// aucun nombre (rien à réparer).
    /// </summary>
    public string? DoItYourselfShareText
    {
        get
        {
            if (!HasSomethingWrong || DoItYourself.Count == 0)
            {
                return null;
            }

            var wrong = DoItYourself.Count(l => IsWrong(l.Status));
            var better = DoItYourself.Count - wrong;
            return better == 0 ? T("Déjà dans le total du haut : {0}.", ToSeeText(wrong))
                : wrong == 0 ? T("En plus du total du haut : {0}.", ToOptimizeText(better))
                : T("Déjà dans le total du haut : {0}. En plus : {1}.", ToSeeText(wrong), ToOptimizeText(better));
        }
    }

    /// <summary>Quelque chose ne va pas (Problème ou À surveiller), que MAUS le répare seul ou non.</summary>
    public bool HasSomethingWrong => ToRepairCount > 0;

    /// <summary>
    /// Range les constats d'un audit. <paramref name="changes"/> : les corrections proposées (étape Plan) ; <c>null</c> si elles ne
    /// sont pas encore préparées (audit sans droits) : l'indication « corrigeable » du constat (<see cref="Finding.Fixable"/>) sert
    /// alors d'estimation, et les lignes n'ont pas encore de correction. <paramref name="fixesBlocked"/> : MAUS n'applique aucune
    /// correction sur ce PC, avec ou sans droits (PC géré par une organisation, ou gestion illisible) : rien n'est alors promis, tout
    /// ce qui ne va pas passe dans « à faire vous-même ».
    /// </summary>
    public static SimpleVerdict From(IReadOnlyList<ModuleResult> results, IReadOnlyList<PlannedChange>? changes, bool fixesBlocked = false)
    {
        ArgumentNullException.ThrowIfNull(results);

        var byFinding = changes?.GroupBy(c => c.FindingId ?? c.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var lines = new List<SimpleLine>();
        var fine = 0;
        var notChecked = 0;
        var notChosen = false;
        foreach (var result in results)
        {
            if (result.NotChosen)
            {
                notChosen = true;
                continue;
            }

            if (result.Error is not null)
            {
                notChecked++;
            }

            foreach (var finding in result.Findings)
            {
                if (finding.AcknowledgedFrom is not null)
                {
                    continue;
                }

                switch (finding.Status)
                {
                    case FindingStatus.Ok:
                        fine++;
                        continue;
                    case FindingStatus.Unknown:
                        notChecked++;
                        continue;
                    case FindingStatus.Info:
                        continue;
                }

                List<PlannedChange> all = byFinding?.GetValueOrDefault(finding.Id) ?? [];
                var recommended = all.Where(FixProfile.Recommended.Selects).ToList();
                // Sans droits, « corrigeable » sert d'estimation, sauf pour la fréquence d'écran : là, il ne sert qu'à l'essai de
                // fréquence de l'Atelier, et le Plan ne propose aucune correction.
                var automatic = !fixesBlocked
                    && (byFinding is null ? finding.Fixable && !RefreshRateTargets.IsRefreshFinding(finding.Id) : recommended.Count > 0);
                var family = !automatic ? SimpleFamily.DoItYourself : IsWrong(finding.Status) ? SimpleFamily.Repair : SimpleFamily.Optimize;
                lines.Add(new SimpleLine(finding, result.ModuleId, family, WhyOf(finding), family == SimpleFamily.DoItYourself ? [] : recommended, HasOtherFix: !fixesBlocked && all.Count > recommended.Count));
            }
        }

        var following = changes?.Where(c => c.Follows.Count > 0 && FixProfile.Recommended.Selects(c)).ToList() ?? [];
        var shown = OnePerSubject(lines);
        return new SimpleVerdict(following, Of(SimpleFamily.Repair), Of(SimpleFamily.Optimize), Of(SimpleFamily.DoItYourself), fine, notChecked, notChosen,
            isEstimate: changes is null, hasProblem: lines.Exists(l => l.Status == FindingStatus.Problem));

        List<SimpleLine> Of(SimpleFamily family) => Ordered(shown.Where(l => l.Family == family));
    }

    /// <summary>Les lignes d'une carte.</summary>
    public IReadOnlyList<SimpleLine> LinesOf(SimpleFamily family) => family switch
    {
        SimpleFamily.Repair => Repair,
        SimpleFamily.Optimize => Optimize,
        SimpleFamily.DoItYourself => DoItYourself,
        _ => [],
    };

    /// <summary>
    /// Le test sans droits annonçait des points (<paramref name="announced"/>), et le test fait avec l'autorisation ne laisse rien à faire à
    /// MAUS : ce qu'il dit de chacun, une ligne par point. Sans cela, la personne croit que MAUS n'arrive pas à réparer. Un point passé dans
    /// l'autre carte n'y est pas : elle le montre. <c>null</c> si rien n'est à dire.
    /// </summary>
    public string? WhyNothingIsLeft(IReadOnlyList<SimpleLine> announced, IReadOnlyList<ModuleResult> results)
    {
        ArgumentNullException.ThrowIfNull(announced);
        ArgumentNullException.ThrowIfNull(results);

        var elsewhere = Repair.Concat(Optimize).Select(l => l.FindingId).ToHashSet(StringComparer.Ordinal);
        List<string> lines = [.. announced.Where(l => !elsewhere.Contains(l.FindingId)).Select(l => "• " + Now(l, results.FirstOrDefault(r => r.ModuleId == l.ModuleId)))];
        return lines.Count == 0 ? null
            : string.Join(Environment.NewLine, [T("La première liste était une estimation. Voici ce que dit le test fait avec votre autorisation :"), .. lines]);

        static string Now(SimpleLine line, ModuleResult? result)
        {
            if (result is { NotChosen: true })
            {
                return T("{0} : dans une partie que vous avez choisi de ne pas tester.", line.Title);
            }

            // Un module qui a fini sans parler de ce point n'y voit rien à dire ; en panne, il n'a pas pu le lire.
            return result?.Findings.FirstOrDefault(f => f.Id == line.FindingId) switch
            {
                { AcknowledgedFrom: not null } => T("{0} : marqué « voulu » par vous.", line.Title),
                { Status: FindingStatus.Unknown } => T("{0} : MAUS n'a pas pu le vérifier.", line.Title),
                null when result is not { Error: null } => T("{0} : MAUS n'a pas pu le vérifier.", line.Title),
                null or { Status: FindingStatus.Ok or FindingStatus.Info } => T("{0} : rien à changer.", line.Title),
                _ => T("{0} : à voir par vous-même.", line.Title),
            };
        }
    }

    /// <summary>La raison donnée par le constat (<see cref="Finding.Reason"/>), sinon la première phrase de son explication ; bornée.</summary>
    public static string WhyOf(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);

        return FirstSentence(finding.Reason ?? finding.Explanation);
    }

    /// <summary>La première phrase d'un texte, bornée : ce qui tient sous le titre d'une ligne. Trop longue, elle s'arrête après un mot entier.</summary>
    public static string FirstSentence(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        text = text.Trim();
        var sentence = text[..EndOfSentence(text, 0)];
        if (sentence.Length <= MaximumWhy)
        {
            return sentence;
        }

        // Un mot plus long que la borne se coupe quand même. Une espace insécable tient ses deux mots ensemble : on ne coupe pas là.
        var lastSpace = sentence.LastIndexOfAny([' ', '\t', '\r', '\n'], MaximumWhy - 1);
        return WithoutHangingSign(sentence[..(lastSpace > 0 ? lastSpace : MaximumWhy - 1)]) + "…";
    }

    /// <summary>Le début d'une phrase coupée, sans l'espace, la ponctuation, le tiret ou le signe ouvrant qui resterait juste avant « … ».</summary>
    private static string WithoutHangingSign(string start)
    {
        var end = start.Length;
        while (end > 0 && (char.IsWhiteSpace(start[end - 1]) || ".,;:!?…-–—/([{«„".Contains(start[end - 1])))
        {
            end--;
        }

        return start[..end];
    }

    /// <summary>
    /// Le début d'un texte, en phrases entières : toutes celles qui tiennent dans la même borne que <see cref="FirstSentence"/>, au
    /// moins la première. Un conseil court reste ainsi entier, avec la phrase qui dit comment faire.
    /// </summary>
    public static string FirstSentences(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        text = text.Trim();
        var kept = 0;
        while (kept < text.Length && EndOfSentence(text, kept) is var end && end <= MaximumWhy)
        {
            kept = end;
        }

        return kept == 0 ? FirstSentence(text) : text[..kept];
    }

    /// <summary>
    /// Où finit la phrase qui commence à <paramref name="start"/>, ponctuation comprise ; la fin du texte s'il n'y en a pas d'autre. Une
    /// espace insécable après un point ne finit pas une phrase : l'allemand écrit ainsi ses dates (« am 19. Oktober »).
    /// </summary>
    private static int EndOfSentence(string text, int start)
    {
        for (var i = start + MinimumSentence; i < text.Length - 1; i++)
        {
            if (text[i] is '.' or '!' or '?' && char.IsWhiteSpace(text[i + 1]) && text[i + 1] != '\u00A0')
            {
                return i + 1;
            }
        }

        return text.Length;
    }

    private static bool IsWrong(FindingStatus status) => status is FindingStatus.Problem or FindingStatus.Warning;

    /// <summary>
    /// Une seule ligne par sujet. Ce qui ne va pas passe avant une optimisation : il n'est jamais remplacé par elle. Puis la ligne que
    /// MAUS corrige seul (services de Windows Update : réparés d'après le Module 1, seulement signalés par le Module 3), puis la plus grave.
    /// Un constat qui a sa propre cause garde sa ligne : la réparation d'un autre ne la lèverait pas.
    /// </summary>
    private static List<SimpleLine> OnePerSubject(List<SimpleLine> lines) =>
    [
        .. HealthScore.PerSubject(lines, l => (l.FindingId, l.Status, l.Finding.HasOwnCause))
            .Select(subject => subject
                .OrderByDescending(l => IsWrong(l.Status))
                .ThenByDescending(l => l.Family != SimpleFamily.DoItYourself)
                .ThenByDescending(l => l.Status.Rank())
                .ThenByDescending(l => l.Finding.Severity)
                .First()),
    ];

    private static List<SimpleLine> Ordered(IEnumerable<SimpleLine> lines) =>
        [.. lines.OrderByDescending(l => l.Status.Rank()).ThenByDescending(l => l.Finding.Severity)];

    private List<PlannedChange> ChangesOf(IEnumerable<SimpleLine> lines)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<PlannedChange> answering = [.. lines.SelectMany(l => l.Changes).Where(c => seen.Add(c.Id))];
        return [.. answering, .. _following.Where(c => c.Follows.Any(seen.Contains) && seen.Add(c.Id))];
    }
}
