using Maus.Core.Modules.M09Gpu;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>Les quatre familles de MAUS, une par lettre du nom : Maintenance, Audit, Updates (mises à jour), Sécurité.</summary>
public enum ModuleFamily
{
    Maintenance,
    Audit,
    Updates,
    Security,
}

/// <summary>Résumé d'une famille pour le tableau de bord.</summary>
/// <param name="Unchecked">Modules de la famille qui n'ont pas pu être vérifiés (erreur ou délai dépassé).</param>
public sealed record FamilySummary(ModuleFamily Family, string Letter, string Name, string Description, int Problems, int Warnings, int Improvements, int Unknown, int Unchecked = 0)
{
    /// <summary>
    /// Tout a été lu et tout est conforme. Un module non vérifié n'a produit aucun constat : sans ce contrôle, la famille
    /// paraîtrait « en ordre » alors qu'une partie n'a pas été lue (donnée illisible = gris, jamais un faux vert).
    /// </summary>
    public bool AllClear => Problems == 0 && Warnings == 0 && Improvements == 0 && Unknown == 0 && Unchecked == 0;
}

/// <summary>Un constat qui coûte des points, avec sa gravité retenue.</summary>
public sealed record ScoreLine(string FindingId, string Title, Severity Gravity, double Points);

/// <summary>Module qui n'a pas pu être vérifié (erreur ou délai dépassé) : ses constats manquent au score.</summary>
/// <param name="Reason">Message d'erreur du moteur d'audit (déjà dans la langue de l'utilisateur).</param>
/// <param name="NotChosen">Pas une panne : l'utilisateur ne l'a pas choisi pour cet audit.</param>
public sealed record UncheckedModule(string ModuleId, string Title, string Reason, bool NotChosen = false);

/// <summary>Détail du score : ce qui a coûté des points, et pourquoi le score est ce qu'il est.</summary>
/// <param name="Lines">Constats de gravité critique, importante ou moyenne, du plus coûteux au moins coûteux.</param>
/// <param name="OptimisationCount">Nombre d'optimisations (gravité faible), comptées ensemble.</param>
/// <param name="OptimisationPoints">Points qu'elles retirent (au plus <see cref="HealthScore.OptimisationCap"/>).</param>
/// <param name="Cap">Plafond appliqué à cause du constat le plus grave, ou <c>null</c>.</param>
public sealed record ScoreBreakdown(int Score, double Points, IReadOnlyList<ScoreLine> Lines, int OptimisationCount, double OptimisationPoints, int? Cap)
{
    /// <summary>Modules non vérifiés : aucun point ne leur est retiré ni accordé, le score ne tient compte que du reste.</summary>
    public IReadOnlyList<UncheckedModule> Unchecked { get; init; } = [];

    /// <summary>Score partiel : au moins un module n'a pas pu être vérifié. Il n'est pas gardé dans l'historique.</summary>
    public bool IsPartial => Unchecked.Count > 0;
}

/// <summary>Une correction possible et les points qu'elle rapporterait au score.</summary>
public sealed record ScoreGain(Finding Finding, int Points);

/// <summary>
/// Score de santé du PC (0 à 100) et résumé par famille. Barème de MAUS (choix de conception, révisé le 29/09/2026 à la
/// demande du porteur : les points retirés dépendent de la gravité) :
/// <list type="bullet">
/// <item>gravité de chaque constat : celle qu'il déclare, sinon celle de sa couleur (rouge = importante, orange = moyenne, bleu = faible) ;</item>
/// <item>points retirés : critique 20, importante 10, moyenne 4, faible 1, les optimisations (faibles) comptant au plus 10 points en tout ;</item>
/// <item>un même sujet contrôlé deux fois (Secure Boot, modules 1 et 8 ; certificats Secure Boot 2023, trois lectures du module 8 ; place libre, modules 2 et 11) ne compte qu'une fois ;</item>
/// <item>le score baisse de moins en moins vite : 100 × e^(−points / 100), une longue liste de petits écarts ne mène pas à 0 ;</item>
/// <item>plafond selon le constat le plus grave : critique = 49 au plus (« à corriger en priorité »), importante = 74 au plus (« à améliorer ») ;</item>
/// <item>un indéterminé, une information ou un constat marqué « voulu » ne coûte rien ;</item>
/// <item>un module en erreur ou en délai dépassé n'a aucun constat : il ne coûte rien, mais le score est dit partiel
/// (<see cref="ScoreBreakdown.Unchecked"/>), n'est pas gardé dans l'historique, et sa famille est « non vérifiée ».</item>
/// </list>
/// </summary>
public static class HealthScore
{
    /// <summary>Nombre de corrections proposées sous le score.</summary>
    public const int BestGainCount = 3;

    /// <summary>Points retirés en tout par les optimisations, quel que soit leur nombre.</summary>
    public const double OptimisationCap = 10;

    /// <summary>Plafond du score quand un constat critique est présent (sous « à améliorer »).</summary>
    public const int CriticalCap = 49;

    /// <summary>Plafond du score quand un constat de gravité importante est présent (sous « bon »).</summary>
    public const int HighCap = 74;

    /// <summary>
    /// Constats qui décrivent le même sujet que le premier de la liste : seul le plus grave compte. Le déploiement des certificats
    /// Secure Boot 2023 est lu trois fois par le Module 8 (état, code d'erreur, journal) : une seule cause, que l'utilisateur ne lève
    /// que par Windows Update ou un BIOS du fabricant. Les clés par défaut du firmware (<c>M08.dbdefault</c>) restent à part : leur
    /// conseil (ne pas les restaurer) ne doit pas être caché derrière une autre carte.
    /// </summary>
    private static readonly string[][] SameSubject =
    [
        ["M01.secure-boot", "M08.secure-boot"],
        ["M01.wu-services", "M03.update-services"],
        ["M01.wu-pause", "M03.automatic-updates"],
        ["M01.wu-auto-update", "M03.automatic-updates"],
        ["M02.disk-space", "M11.free-space"],
        ["M08.ca2023-status", "M08.ca2023-error", "M08.secure-boot-events"],
    ];

    /// <summary>
    /// Sujet commun d'un constat signalé par plusieurs modules (le premier identifiant du groupe), ou <c>null</c>. Pour ranger des
    /// constats affichés, voir <see cref="PerSubject{T}"/>, qui tient compte de ceux qui sont là.
    /// </summary>
    public static string? SubjectOf(string findingId) =>
        SameSubject.FirstOrDefault(group => group.Contains(findingId, StringComparer.Ordinal))?[0];

    /// <summary>Ces deux constats peuvent décrire le même sujet.</summary>
    public static bool ShareSubject(string findingId, string otherId) =>
        Array.Exists(SameSubject, group => group.Contains(findingId, StringComparer.Ordinal) && group.Contains(otherId, StringComparer.Ordinal));

    /// <summary>
    /// Les constats rangés par sujet, dans l'ordre reçu. Règle commune à l'accueil, à l'onglet Constats, à la carte « Dernier audit », au
    /// rapport, à l'alerte de la semaine et au score : tous comptent la même chose. Un constat de plusieurs groupes rejoint celui dont un
    /// autre constat est là (le plus grave, s'il y en a plusieurs) : les autres groupes gardent leur ligne. Un constat qui a sa propre
    /// cause (<see cref="Finding.HasOwnCause"/>) reste seul.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<T>> PerSubject<T>(IEnumerable<T> items, Func<T, (string Id, FindingStatus Status, bool HasOwnCause)> read)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(read);

        var all = items.Select(item => (Item: item, Finding: read(item))).ToList();
        return [.. all.GroupBy(x => SubjectAmong(x.Finding) ?? new object()).Select(g => (IReadOnlyList<T>)[.. g.Select(x => x.Item)])];

        // Le groupe lui-même sert de clé ; null : ce constat reste seul.
        object? SubjectAmong((string Id, FindingStatus Status, bool HasOwnCause) finding) => finding.HasOwnCause
            ? null
            : SameSubject.Where(group => group.Contains(finding.Id, StringComparer.Ordinal))
                .MaxBy(group => all.Where(x => !x.Finding.HasOwnCause && x.Finding.Id != finding.Id && group.Contains(x.Finding.Id, StringComparer.Ordinal))
                    .Select(x => x.Finding.Status.Rank()).DefaultIfEmpty(-1).Max());
    }

    /// <inheritdoc cref="PerSubject{T}"/>
    public static IReadOnlyList<IReadOnlyList<Finding>> PerSubject(IEnumerable<Finding> findings) => PerSubject(findings, f => (f.Id, f.Status, f.HasOwnCause));

    /// <summary>Les constats, chaque sujet une seule fois (<see cref="PerSubject{T}"/>), dans l'ordre reçu : seul le plus grave de chaque sujet reste.</summary>
    public static IReadOnlyList<Finding> OncePerSubject(IEnumerable<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var all = findings.ToList();
        var kept = PerSubject(all).Select(subject => subject.MaxBy(GravityOf)!).ToHashSet<Finding>(ReferenceEqualityComparer.Instance);
        return [.. all.Where(kept.Contains)];
    }

    /// <summary>Points retirés par un constat selon sa gravité retenue.</summary>
    public static double PointsFor(Severity gravity) => gravity switch
    {
        Severity.Critical => 20,
        Severity.High => 10,
        Severity.Medium => 4,
        Severity.Low => 1,
        _ => 0,
    };

    /// <summary>
    /// Gravité retenue : celle du constat quand il en déclare une, sinon celle de sa couleur. Un constat conforme,
    /// informatif, indéterminé ou marqué « voulu » (passé en information) n'a pas de gravité.
    /// </summary>
    public static Severity GravityOf(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);

        if (finding.Status is not (FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable))
        {
            return Severity.Info;
        }

        if (finding.Severity > Severity.Info)
        {
            return finding.Severity;
        }

        return finding.Status switch
        {
            FindingStatus.Problem => Severity.High,
            FindingStatus.Warning => Severity.Medium,
            _ => Severity.Low,
        };
    }

    /// <summary>Nom de la gravité, pour le détail du score.</summary>
    public static string GravityName(Severity gravity) => gravity switch
    {
        Severity.Critical => T("critique"),
        Severity.High => T("importante"),
        Severity.Medium => T("moyenne"),
        Severity.Low => T("faible"),
        _ => T("aucune"),
    };

    /// <summary>Score avant plafond : 100 × e^(−points / 100), arrondi.</summary>
    public static int Uncapped(double points) => (int)Math.Round(100 * Math.Exp(-points / 100), MidpointRounding.AwayFromZero);

    /// <summary>Modules dont la détection a échoué (erreur ou délai dépassé) : rien n'y a été lu.</summary>
    public static IReadOnlyList<UncheckedModule> UncheckedModules(IEnumerable<ModuleResult> results) =>
        results.Where(r => r.Error is not null).Select(r => new UncheckedModule(r.ModuleId, r.Title, r.Error!, r.NotChosen)).ToList();

    /// <summary>Phrase qui signale un score partiel, ou <c>null</c> quand tous les modules ont été vérifiés.</summary>
    public static string? PartialNote(ScoreBreakdown breakdown)
    {
        ArgumentNullException.ThrowIfNull(breakdown);
        var failed = breakdown.Unchecked.Where(u => !u.NotChosen).ToList();
        var notChosen = breakdown.Unchecked.Where(u => u.NotChosen).ToList();
        string? failedNote = failed.Count switch
        {
            0 => null,
            1 => T("Score partiel : 1 module n'a pas pu être vérifié ({0}). Le score ne tient compte que du reste.", failed[0].Title),
            var count => T("Score partiel : {0} modules n'ont pas pu être vérifiés ({1}). Le score ne tient compte que du reste.", count, string.Join(", ", failed.Select(u => u.Title))),
        };
        string? notChosenNote = notChosen.Count switch
        {
            0 => null,
            1 => T("Score partiel : 1 module n'a pas été choisi pour cet audit ({0}). Le score ne tient compte que du reste.", notChosen[0].Title),
            var count => T("Score partiel : {0} modules n'ont pas été choisis pour cet audit ({1}). Le score ne tient compte que du reste.", count, string.Join(", ", notChosen.Select(u => u.Title))),
        };
        return failedNote is null ? notChosenNote : notChosenNote is null ? failedNote : failedNote + " " + notChosenNote;
    }

    /// <summary>Audit sans droits administrateur : le score est partiel, et cette phrase le dit en clair (écran et rapport).</summary>
    public static string LimitedNote(IEnumerable<ModuleResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        return Plural(
            results.SelectMany(r => r.Findings).Count(f => f.Status == FindingStatus.Unknown),
            T("Score partiel, audit sans droits administrateur : {0} contrôle non lu, et ce que vous avez marqué « voulu » compte comme le reste. Ce score n'est pas gardé dans l'historique."),
            T("Score partiel, audit sans droits administrateur : {0} contrôles non lus, et ce que vous avez marqué « voulu » compte comme le reste. Ce score n'est pas gardé dans l'historique."));
    }

    /// <summary>
    /// Audit avec droits où des contrôles sont restés indéterminés (WMI ou journal illisible…) : ils ne retirent aucun point, et un
    /// « excellent » ne doit pas le cacher. <c>null</c> s'il n'y en a aucun. L'audit sans droits a sa propre phrase (<see cref="LimitedNote"/>).
    /// </summary>
    public static string? UnknownNote(IEnumerable<ModuleResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var count = results.SelectMany(r => r.Findings).Count(f => f.Status == FindingStatus.Unknown);
        return count == 0
            ? null
            : Plural(count, T("{0} contrôle non lu ne compte pas dans ce score."), T("{0} contrôles non lus ne comptent pas dans ce score."));
    }

    /// <summary>Constats marqués « voulus » : ils ne retirent aucun point, et le rapport le dit près du score. <c>null</c> s'il n'y en a aucun.</summary>
    public static string? WantedNote(IEnumerable<ModuleResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var count = results.SelectMany(r => r.Findings).Count(f => f.AcknowledgedFrom is not null);
        return count == 0
            ? null
            : Plural(count, T("{0} constat marqué « voulu » ne compte pas dans ce score."), T("{0} constats marqués « voulus » ne comptent pas dans ce score."));
    }

    /// <summary>
    /// Détail d'un score partiel pour « Pourquoi ce score ? » : la phrase de <see cref="PartialNote"/>, chaque module non
    /// vérifié avec sa raison, puis ce que cela change ; <c>null</c> quand tous les modules ont été vérifiés.
    /// </summary>
    public static string? PartialDetail(ScoreBreakdown breakdown)
    {
        ArgumentNullException.ThrowIfNull(breakdown);

        if (PartialNote(breakdown) is not { } note)
        {
            return null;
        }

        var lines = new List<string> { note };
        lines.AddRange(breakdown.Unchecked.Select(u => "• " + T("{0} : {1}", u.Title, u.Reason)));
        // Relancer l'audit ne change rien pour un module décoché : il faut d'abord le recocher.
        lines.Add(breakdown.Unchecked.All(u => u.NotChosen)
            ? T("Un module non vérifié ne retire ni n'ajoute de points : ses constats manquent. Ce score partiel n'est pas gardé dans l'historique, pour ne pas faire croire à une amélioration. Pour obtenir un score complet, recochez les modules dans la liste de l'audit, puis relancez-le.")
            : T("Un module non vérifié ne retire ni n'ajoute de points : ses constats manquent. Ce score partiel n'est pas gardé dans l'historique, pour ne pas faire croire à une amélioration. Relancez l'audit pour obtenir un score complet."));
        return string.Join(Environment.NewLine, lines);
    }

    public static ScoreBreakdown Explain(IEnumerable<ModuleResult> results)
    {
        var all = results.ToList();
        // Même sujet vu par deux modules : on garde le constat le plus grave, une seule fois.
        var costly = OncePerSubject(all.SelectMany(r => r.Findings).Where(f => GravityOf(f) > Severity.Info))
            .Select(f => (Finding: f, Gravity: GravityOf(f)))
            .ToList();

        var lines = costly.Where(x => x.Gravity >= Severity.Medium)
            .Select(x => new ScoreLine(x.Finding.Id, x.Finding.Title, x.Gravity, PointsFor(x.Gravity)))
            .OrderByDescending(l => l.Points)
            .ThenBy(l => l.Title, StringComparer.CurrentCulture)
            .ToList();
        var optimisations = costly.Count(x => x.Gravity == Severity.Low);
        var optimisationPoints = Math.Min(OptimisationCap, optimisations * PointsFor(Severity.Low));
        var points = lines.Sum(l => l.Points) + optimisationPoints;

        var score = Uncapped(points);
        int? cap = lines.Any(l => l.Gravity == Severity.Critical) ? CriticalCap
            : lines.Any(l => l.Gravity == Severity.High) ? HighCap
            : null;
        if (cap is { } limit && score > limit)
        {
            score = limit;
        }
        else
        {
            cap = null;
        }

        // Un module non vérifié ne retire ni n'accorde de points (aucune donnée inventée) : il est seulement signalé.
        return new ScoreBreakdown(Math.Clamp(score, 0, 100), points, lines, optimisations, optimisationPoints, cap)
        {
            Unchecked = UncheckedModules(all),
        };
    }

    internal static readonly Dictionary<string, ModuleFamily> Families = new(StringComparer.Ordinal)
    {
        ["M01"] = ModuleFamily.Audit,
        ["M02"] = ModuleFamily.Maintenance,
        ["M03"] = ModuleFamily.Updates,
        ["M04"] = ModuleFamily.Security,
        ["M05"] = ModuleFamily.Maintenance,
        ["M06"] = ModuleFamily.Maintenance,
        ["M07"] = ModuleFamily.Maintenance,
        ["M08"] = ModuleFamily.Updates,
        ["M09"] = ModuleFamily.Updates,
        ["M10"] = ModuleFamily.Maintenance,
        ["M11"] = ModuleFamily.Maintenance,
        ["M12"] = ModuleFamily.Maintenance,
        ["M13"] = ModuleFamily.Security,
        ["M14"] = ModuleFamily.Maintenance,
        ["M15"] = ModuleFamily.Updates,
        ["M16"] = ModuleFamily.Maintenance,
        ["M17"] = ModuleFamily.Maintenance,
        ["M18"] = ModuleFamily.Maintenance,
        ["M19"] = ModuleFamily.Security,
        ["M20"] = ModuleFamily.Updates,
    };

    public static ModuleFamily FamilyOf(string moduleId) => Families.GetValueOrDefault(moduleId, ModuleFamily.Maintenance);

    public static int Compute(IEnumerable<ModuleResult> results) => Explain(results).Score;

    /// <summary>
    /// Les corrections qui rapportent le plus : le score est recalculé sans chaque constat que MAUS sait corriger (0 point :
    /// constat important dont la correction seule ne lève pas encore le plafond du score). Une estimation selon le barème.
    /// </summary>
    public static IReadOnlyList<ScoreGain> BestGains(IReadOnlyList<ModuleResult> results, Func<Finding, bool> canFix)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(canFix);

        var score = Explain(results).Score;
        return results.SelectMany(r => r.Findings)
            .Where(f => GravityOf(f) > Severity.Info && canFix(f))
            .DistinctBy(f => SubjectOf(f.Id) ?? f.Id, StringComparer.Ordinal)
            .Select(f => new ScoreGain(f, Explain(Without(results, f)).Score - score))
            .Where(g => g.Points > 0 || GravityOf(g.Finding) >= Severity.High)
            .OrderByDescending(g => g.Points)
            .ThenByDescending(g => GravityOf(g.Finding))
            .ThenBy(g => g.Finding.Title, StringComparer.CurrentCulture)
            .Take(BestGainCount)
            .ToList();
    }

    private static List<ModuleResult> Without(IReadOnlyList<ModuleResult> results, Finding finding)
    {
        // Un constat peut appartenir à plusieurs groupes : tous comptent. Celui qui a sa propre cause reste : cette correction ne la lève pas.
        return results.Select(r => r with
        {
            Findings = r.Findings.Where(f => f.Id != finding.Id && (f.HasOwnCause || !ShareSubject(f.Id, finding.Id))).ToList(),
        }).ToList();
    }

    /// <summary>État des pilotes graphiques en une ligne (constats M09.driver.*), ou <c>null</c> si l'audit n'en a lu aucun.</summary>
    public static string? DriverLine(IEnumerable<Finding> findings)
    {
        var drivers = findings.Where(f => f.Id.StartsWith("M09.driver.", StringComparison.Ordinal)).ToList();
        if (drivers.Count == 0)
        {
            return null;
        }

        var current = drivers.Count(f => f.Status == FindingStatus.Ok);
        var unknown = drivers.Count(f => f.Status == FindingStatus.Unknown);
        var parts = new List<string>();
        if (current > 0)
        {
            parts.Add(T("{0} à jour", current));
        }

        if (drivers.Count - current - unknown > 0)
        {
            parts.Add(T("{0} à vérifier", drivers.Count - current - unknown));
        }

        if (unknown > 0)
        {
            parts.Add(T("{0} inconnu(s)", unknown));
        }

        // « À jour » et « à vérifier » se lisent par rapport à la liste livrée avec MAUS : sa date est dite avec eux.
        var states = string.Join(" · ", parts);
        return drivers.Count > unknown
            ? T("Pilotes graphiques (liste de MAUS du {1}) : {0}", states, GpuDriverCatalog.Default.CheckedOn.ToString("d", Culture))
            : T("Pilotes graphiques : {0}", states);
    }

    /// <summary>Mot qui qualifie le score, pour l'afficher sous le chiffre.</summary>
    public static string Describe(int score) => score switch
    {
        >= 90 => T("excellent"),
        >= 75 => T("bon"),
        >= 50 => T("à améliorer"),
        _ => T("à corriger en priorité"),
    };

    public static IReadOnlyList<FamilySummary> Summaries(IEnumerable<ModuleResult> results)
    {
        var list = results.ToList();
        return Enum.GetValues<ModuleFamily>().Select(family =>
        {
            var modules = list.Where(r => FamilyOf(r.ModuleId) == family).ToList();
            var findings = modules.SelectMany(r => r.Findings).ToList();
            // Le nom commence par sa lettre dans chaque langue, comme sous le logo (« Maintenance · Audit · Updates · Sécurité ») :
            // « Updates » reste en anglais, décision du porteur du 25/11/2026 (« garder M·A·U·S »).
            var (letter, name, description) = family switch
            {
                ModuleFamily.Maintenance => ("M", T("Maintenance"), T("Démarrage, santé du matériel, périphériques, réseau, alimentation, mémoire")),
                ModuleFamily.Audit => ("A", T("Audit"), T("Modifications risquées faites par des scripts ou des logiciels")),
                ModuleFamily.Updates => ("U", T("Updates"), T("Windows Update, logiciels, pilote graphique, BIOS et microcode")),
                _ => ("S", T("Sécurité"), T("Protections du processeur, intégrité de la mémoire, confidentialité, sauvegardes")),
            };
            return new FamilySummary(family, letter, name, description,
                findings.Count(f => f.Status == FindingStatus.Problem),
                findings.Count(f => f.Status == FindingStatus.Warning),
                findings.Count(f => f.Status == FindingStatus.Improvable),
                findings.Count(f => f.Status == FindingStatus.Unknown),
                modules.Count(r => r.Error is not null));
        }).ToList();
    }
}
