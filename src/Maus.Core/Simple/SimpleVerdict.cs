using Maus.Core.Fixes;
using Maus.Core.Modules.M14Display;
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
/// Une ligne de l'accueil simple : le titre court du constat et le « pourquoi » (première phrase de son explication).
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
/// Une correction existe, mais avancée ou non recommandée : MAUS ne l'applique pas seul, elle reste dans l'interface complète.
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
    /// préparée) et que le constat donne les deux. Même phrase que dans l'interface complète. Sinon <c>null</c>.
    /// </summary>
    public string? State => !HasActionTitle && Finding is { Current: not null, Expected: not null }
        ? T("Constaté : {0}   ·   Attendu : {1}", Finding.Current, Finding.Expected)
        : null;
}

/// <summary>
/// Le constat de l'accueil simple, calculé à partir d'un audit et des corrections proposées : chaque constat jugé va dans une seule
/// famille (<see cref="SimpleFamily"/>). Un constat est relié à sa correction par l'identifiant (<c>FindingId ?? Id</c> de la
/// correction), comme partout dans MAUS. Les constats marqués « voulus » ne comptent nulle part. Une simple information n'est pas un
/// point vérifié ; un constat « indéterminé » (ou un module en panne) est compté à part, jamais comme conforme. Deux constats de même
/// identifiant comptent chacun, comme dans le compte d'un module : aucun n'est caché. Seule exception : les services de Windows Update,
/// lus par deux modules, ne sont pas aussi « à faire vous-même » quand ils sont déjà dans « À réparer ». Rien n'est appliqué ici.
/// </summary>
public sealed class SimpleVerdict
{
    private const int MinimumSentence = 12;
    private const int MaximumWhy = 240;

    /// <summary>Services de Windows Update désactivés : la correction de ce constat (Module 1) remet aussi ceux que lit le Module 3.</summary>
    private const string RepairedServices = "M01.wu-services";

    /// <summary>Le même sujet, lu par le Module 3, qui ne corrige rien.</summary>
    private const string SameServices = "M03.update-services";

    private readonly IReadOnlyList<PlannedChange> _following;

    private SimpleVerdict(IReadOnlyList<PlannedChange> following, IReadOnlyList<SimpleLine> repair, IReadOnlyList<SimpleLine> optimize, IReadOnlyList<SimpleLine> doItYourself, int fineCount, int notCheckedCount)
    {
        _following = following;
        Repair = repair;
        Optimize = optimize;
        DoItYourself = doItYourself;
        FineCount = fineCount;
        NotCheckedCount = notCheckedCount;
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

    /// <summary>Tout ce qui ne va pas (Problème et À surveiller), que MAUS le corrige seul ou non.</summary>
    public int ToRepairCount => Repair.Count + DoItYourself.Count(l => IsWrong(l.Status));

    /// <summary>Toutes les optimisations, que MAUS les applique seul ou non.</summary>
    public int ToOptimizeCount => Optimize.Count + DoItYourself.Count(l => l.Status == FindingStatus.Improvable);

    /// <summary>
    /// Corrections recommandées pour la famille « Réparer », sans doublon, dans l'ordre des lignes, puis celles qui les accompagnent
    /// (<see cref="PlannedChange.Follows"/>), qui ne répondent à aucune ligne.
    /// </summary>
    public IReadOnlyList<PlannedChange> RepairChanges => ChangesOf(Repair);

    /// <summary>Corrections recommandées pour la famille « Optimiser », dans le même ordre que <see cref="RepairChanges"/>.</summary>
    public IReadOnlyList<PlannedChange> OptimizeChanges => ChangesOf(Optimize);

    /// <summary>
    /// Titre du constat : le nombre de choses à réparer (y compris celles à faire soi-même), ou « rien à réparer » seulement si
    /// aucun Problème ni À surveiller n'a été vu.
    /// </summary>
    public string Headline => ToRepairCount > 0
        ? Plural(ToRepairCount, T("{0} chose à réparer"), T("{0} choses à réparer"))
        : T("Votre PC va bien : rien à réparer.");

    /// <summary>Le nombre de choses à optimiser ; <c>null</c> s'il n'y en a pas.</summary>
    public string? OptimizeHeadline => ToOptimizeCount > 0 ? T("{0} à optimiser", ToOptimizeCount) : null;

    /// <summary>Le compte des points conformes ; <c>null</c> s'il n'y en a aucun.</summary>
    public string? FineText => FineCount > 0
        ? Plural(FineCount, T("Le reste va bien : {0} point vérifié."), T("Le reste va bien : {0} points vérifiés."))
        : null;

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
    /// Le titre du constat en une phrase : « 3 choses à réparer, 5 à optimiser » ; sans rien à réparer, <see cref="Headline"/> seul (la
    /// carte « À optimiser » dit le reste).
    /// </summary>
    public string Verdict => OptimizeHeadline is { } optimize && ToRepairCount > 0 ? T("{0}, {1}", Headline, optimize) : Headline;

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
        var repair = new List<SimpleLine>();
        var optimize = new List<SimpleLine>();
        var doItYourself = new List<SimpleLine>();
        var fine = 0;
        var notChecked = 0;
        foreach (var result in results)
        {
            if (result.NotChosen)
            {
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
                var line = new SimpleLine(finding, result.ModuleId, family, WhyOf(finding), family == SimpleFamily.DoItYourself ? [] : recommended, HasOtherFix: all.Count > recommended.Count);
                (family switch
                {
                    SimpleFamily.Repair => repair,
                    SimpleFamily.Optimize => optimize,
                    _ => doItYourself,
                }).Add(line);
            }
        }

        if (repair.Exists(l => l.FindingId == RepairedServices))
        {
            doItYourself.RemoveAll(l => l.FindingId == SameServices);
        }

        var following = changes?.Where(c => c.Follows.Count > 0 && FixProfile.Recommended.Selects(c)).ToList() ?? [];
        return new SimpleVerdict(following, Ordered(repair), Ordered(optimize), Ordered(doItYourself), fine, notChecked);
    }

    /// <summary>La première phrase de l'explication, bornée ; l'explication entière si elle n'a qu'une phrase.</summary>
    public static string WhyOf(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);

        var text = finding.Explanation.Trim();
        var end = -1;
        for (var i = MinimumSentence; i < text.Length - 1; i++)
        {
            if (text[i] is '.' or '!' or '?' && char.IsWhiteSpace(text[i + 1]))
            {
                end = i;
                break;
            }
        }

        var sentence = end < 0 ? text : text[..(end + 1)];
        return sentence.Length <= MaximumWhy ? sentence : sentence[..(MaximumWhy - 1)].TrimEnd() + "…";
    }

    private static bool IsWrong(FindingStatus status) => status is FindingStatus.Problem or FindingStatus.Warning;

    private static List<SimpleLine> Ordered(List<SimpleLine> lines) =>
        [.. lines.OrderByDescending(l => l.Status.Rank()).ThenByDescending(l => l.Finding.Severity)];

    private List<PlannedChange> ChangesOf(IEnumerable<SimpleLine> lines)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<PlannedChange> answering = [.. lines.SelectMany(l => l.Changes).Where(c => seen.Add(c.Id))];
        return [.. answering, .. _following.Where(c => c.Follows.Any(seen.Contains) && seen.Add(c.Id))];
    }
}
