using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Évolution des scores dans le temps : santé du PC après chaque audit, et résultats des tests de l'atelier.</summary>
public static class ScoreTrends
{
    /// <summary>
    /// Score de santé du barème de décembre 2026 (un disque défaillant est critique, les erreurs de données d'un SSD NVMe comptent, la
    /// place libre ne compte qu'une fois). Les scores des barèmes précédents restent dans l'historique mais ne sont pas mélangés à la
    /// courbe : la même situation n'y vaut pas les mêmes points, et une version de MAUS passerait pour un changement du PC.
    /// </summary>
    public const string HealthKind = "health-v4";

    /// <summary>Barème de la 0.8.6 à la 0.8.8.1 (un sujet vu par deux modules ne compte plus qu'une fois).</summary>
    public const string PreviousHealthKind = "health-v3";

    /// <summary>Barème selon la gravité, du 29/09/2026 à la 0.8.5.</summary>
    public const string OlderHealthKind = "health-v2";

    /// <summary>
    /// Score de l'audit de la semaine (0.8.6) : sans réseau, la liste des logiciels à mettre à jour lui manque. Sa courbe est à
    /// part, pour ne pas faire croire à une amélioration à côté de ceux des audits lancés à la main. Il porte le même numéro de
    /// barème que <see cref="HealthKind"/>.
    /// </summary>
    public const string WeeklyHealthKind = "health-weekly-v4";

    /// <summary>Score de l'audit de la semaine selon le barème de la 0.8.6 à la 0.8.8.1.</summary>
    public const string PreviousWeeklyHealthKind = "health-weekly";

    /// <summary>Ancien barème (un problème = 12 points, un point à surveiller = 5), avant le 29/09/2026.</summary>
    public const string LegacyHealthKind = "health";

    /// <summary>
    /// Score de santé d'un audit, avec le nombre de problèmes / points à surveiller / optimisations en détail ; <c>null</c>
    /// pour un score partiel (un module en erreur ou en délai dépassé) : ses constats manquent, le score serait meilleur que
    /// la réalité et la courbe montrerait une fausse amélioration. Il n'est donc pas enregistré (les fichiers d'historique
    /// existants restent lisibles tels quels).
    /// </summary>
    public static BenchmarkEntry? HealthEntry(IReadOnlyCollection<ModuleResult> results, DateTimeOffset at)
    {
        var breakdown = HealthScore.Explain(results);
        if (breakdown.IsPartial)
        {
            return null;
        }

        var findings = results.SelectMany(r => r.Findings).ToList();
        return new BenchmarkEntry(HealthKind, breakdown.Score, true, at,
            string.Join('/', findings.Count(f => f.Status == FindingStatus.Problem), findings.Count(f => f.Status == FindingStatus.Warning), findings.Count(f => f.Status == FindingStatus.Improvable)),
            Unread: findings.Count(f => f.Status == FindingStatus.Unknown), MausVersion: AppVersion.Display);
    }

    /// <summary>Vrai pour un score de l'audit de la semaine, quel que soit son barème (chaque barème a sa courbe).</summary>
    public static bool IsWeeklyHealth(string kind) => kind is WeeklyHealthKind or PreviousWeeklyHealthKind;

    /// <summary>
    /// Types de score qui ont une courbe, dans l'ordre de l'historique. Le premier s'affiche d'office : l'audit de la semaine selon le
    /// barème précédent, dont la courbe ne bouge plus, passe donc en dernier.
    /// </summary>
    public static IReadOnlyList<string> Kinds(IEnumerable<BenchmarkEntry> entries) =>
        entries.Where(e => e.Stable).Select(e => e.Kind).Distinct(StringComparer.Ordinal).OrderBy(kind => kind == PreviousWeeklyHealthKind).ToList();

    public static string Label(string kind) => kind switch
    {
        HealthKind => T("Score de santé"),
        WeeklyHealthKind => T("Score de santé (audit de la semaine, sans réseau)"),
        PreviousWeeklyHealthKind => T("Score de santé (audit de la semaine, barème précédent)"),
        PreviousHealthKind => T("Score de santé (barème précédent)"),
        OlderHealthKind or LegacyHealthKind => T("Score de santé (ancien barème)"),
        "cpu-multi" => T("Processeur (tous les cœurs)"),
        "cpu-int" => T("Processeur (tous les cœurs, calculs entiers)"),
        "cpu-sse" => T("Processeur (tous les cœurs, SSE2)"),
        "cpu-avx" => T("Processeur (tous les cœurs, AVX)"),
        "cpu-fma" => T("Processeur (tous les cœurs, AVX2 et FMA)"),
        "cpu-avx512" => T("Processeur (tous les cœurs, AVX-512)"),
        "cpu-memory" => T("Processeur (tous les cœurs, caches et mémoire)"),
        "cpu-single" => T("Processeur (un cœur)"),
        "ram" => T("Mémoire vive (débit de copie)"),
        "vram" => T("Mémoire vidéo (débit de relecture)"),
        "disk-read" => T("Disque (lecture)"),
        _ when kind.StartsWith(DiskKindPrefix, StringComparison.Ordinal) => T("Disque (lecture)") + " · " + kind[DiskKindPrefix.Length..],
        _ when kind.StartsWith(VramKindPrefix, StringComparison.Ordinal) => T("Mémoire vidéo (débit de relecture)") + " · " + kind[VramKindPrefix.Length..],
        _ => kind,
    };

    private const string DiskKindPrefix = "disk-read:";

    private const string VramKindPrefix = "vram:";

    /// <summary>Type de score d'un disque : chacun a sa courbe. Les anciennes entrées restent lisibles sous « disk-read ».</summary>
    public static string DiskKind(string root) => DiskKindPrefix + root;

    /// <summary>Type de score d'une carte graphique : chacune a sa courbe. Les anciennes entrées restent lisibles sous « vram ».</summary>
    public static string VramKind(string adapter) => VramKindPrefix + adapter;

    /// <summary>Type de score du test processeur : un par charge, car leurs tours n'ont pas la même durée.</summary>
    public static string CpuKind(CpuStressMode mode) => mode switch
    {
        CpuStressMode.Scalar => "cpu-int",
        CpuStressMode.Sse => "cpu-sse",
        CpuStressMode.Avx => "cpu-avx",
        CpuStressMode.Fma => "cpu-fma",
        CpuStressMode.Avx512 => "cpu-avx512",
        CpuStressMode.Memory => "cpu-memory",
        _ => "cpu-multi",
    };

    /// <summary>Score de santé, quel que soit son barème : une note sur 100.</summary>
    private static bool IsHealth(string kind) => kind is HealthKind or PreviousHealthKind or OlderHealthKind or LegacyHealthKind || IsWeeklyHealth(kind);

    public static string Unit(string kind) => kind switch
    {
        _ when MeasureHistory.IsMeasure(kind) => MeasureHistory.Unit(kind),
        _ when IsHealth(kind) => "/100",
        "ram" or "vram" => T("Go/s"),
        "disk-read" => T("Mo/s"),
        _ when kind.StartsWith(VramKindPrefix, StringComparison.Ordinal) => T("Go/s"),
        _ when kind.StartsWith(DiskKindPrefix, StringComparison.Ordinal) => T("Mo/s"),
        _ => T("points"),
    };

    /// <summary>Valeur que MAUS a pu noter pour ce type : un score de santé tient sur 100, une mesure en pourcentage ou en degrés reste à taille humaine.</summary>
    public static bool IsPossible(string kind, double score)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return kind switch
        {
            _ when IsHealth(kind) => Platform.StoredValues.IsWithin(score, 0, 100),
            _ when MeasureHistory.IsMeasure(kind) => Platform.StoredValues.IsWithin(score, -100, 1000),
            _ => Platform.StoredValues.IsWithin(score, 0, 1e12),
        };
    }

    /// <summary>
    /// Scores d'un type, du plus ancien au plus récent (les 50 derniers), pour la pièce mesurée en dernier : après un remplacement, la
    /// courbe ne passe pas d'un disque à l'autre.
    /// </summary>
    public static IReadOnlyList<BenchmarkEntry> Series(IEnumerable<BenchmarkEntry> entries, string kind)
    {
        var all = AllOf(entries, kind);
        return all.Where(e => BenchmarkHistory.IsSameItem(e, all[^1])).TakeLast(50).ToList();
    }

    private static List<BenchmarkEntry> AllOf(IEnumerable<BenchmarkEntry> entries, string kind) =>
        entries.Where(e => e.Kind == kind && e.Stable).OrderBy(e => e.At).ToList();

    /// <summary>Tendance de la courbe d'un type (<see cref="Describe"/>) ; dit aussi quand les mesures d'une autre pièce n'y sont pas.</summary>
    public static string DescribeCurve(IReadOnlyCollection<BenchmarkEntry> entries, string kind)
    {
        var text = Describe(Series(entries, kind));
        var all = AllOf(entries, kind);
        return all.Exists(e => !BenchmarkHistory.IsSameItem(e, all[^1]))
            ? (text.EndsWith('.') ? text : text + ".") + " " + T("D'autres mesures portent sur une autre pièce : elles ne sont ni montrées ni comparées.")
            : text;
    }

    /// <summary>
    /// Scores de santé à comparer au dernier de la série, lui compris : ceux de la même version de MAUS (elle peut ajouter un contrôle)
    /// avec autant de contrôles non lus (ils ne coûtent aucun point). S'il n'y a que lui, une phrase neutre dit pourquoi.
    /// </summary>
    private static (List<BenchmarkEntry> Scores, string? WhyNone) ComparableHealth(IReadOnlyList<BenchmarkEntry> series)
    {
        var last = series[^1];
        var sameVersion = series.Where(e => e.MausVersion == last.MausVersion).ToList();
        if (sameVersion.Count < 2)
        {
            return (sameVersion, T("MAUS a changé de version : la comparaison repart de cet audit."));
        }

        var comparable = sameVersion.Where(e => e.Unread == last.Unread).ToList();
        return (comparable, comparable.Count < 2 ? T("Pas de comparaison : le nombre de contrôles non lus a changé.") : null);
    }

    /// <summary>
    /// Tendance du score de santé en une phrase simple, en points (et non en pourcentage) : « Score stable depuis le
    /// 05/10/2026 », « En hausse de 6 points depuis le … », « En baisse de 4 points depuis le … ». Le dernier score ne se compare
    /// qu'à ceux de <see cref="ComparableHealth"/> ; les autres restent sur la courbe.
    /// </summary>
    public static string DescribeHealth(IReadOnlyList<BenchmarkEntry> series)
    {
        ArgumentNullException.ThrowIfNull(series);

        if (series.Count == 0)
        {
            return T("Pas encore de résultat.");
        }

        var last = series[^1];
        if (series.Count < 2)
        {
            return T("Premier score enregistré le {0:d}.", last.At.LocalDateTime);
        }

        var (comparable, whyNone) = ComparableHealth(series);
        if (whyNone is not null)
        {
            return whyNone;
        }

        var first = comparable[0];
        var points = (int)Math.Round(last.Score - first.Score);
        return points switch
        {
            0 => T("Score stable depuis le {0:d} ({1} audits).", first.At.LocalDateTime, comparable.Count),
            1 => T("En hausse d'1 point depuis le {0:d}.", first.At.LocalDateTime),
            > 1 => T("En hausse de {0} points depuis le {1:d}.", points, first.At.LocalDateTime),
            -1 => T("En baisse d'1 point depuis le {0:d}.", first.At.LocalDateTime),
            _ => T("En baisse de {0} points depuis le {1:d}.", -points, first.At.LocalDateTime),
        };
    }

    /// <summary>
    /// Tendance de la courbe d'après tout l'historique : tant qu'elle ne compte pas deux scores, dit pourquoi elle repart alors
    /// que des audits ont déjà été notés avec un barème précédent.
    /// </summary>
    public static string DescribeHealthHistory(IReadOnlyCollection<BenchmarkEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var series = Series(entries, HealthKind);
        var text = DescribeHealth(series);
        return series.Count < 2 && entries.Any(e => e.Kind is PreviousHealthKind or OlderHealthKind && e.Stable)
            ? text + " " + T("Le barème a changé en décembre 2026 : les scores d'avant ne se comparent pas.")
            : text;
    }

    /// <summary>Durée, taille et alimentation d'un test, quand elles sont notées : « 5 min · sur batterie » ; vide sinon.</summary>
    public static string Conditions(BenchmarkEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var parts = new List<string>();
        if (entry.Duration is { } duration)
        {
            parts.Add(T("{0:0.#} min", duration.TotalMinutes));
        }

        if (entry.TestBytes is { } bytes)
        {
            parts.Add(T("{0:0.#} Go", bytes / 1073741824.0));
        }

        if (entry.OnBattery == true)
        {
            parts.Add(T("sur batterie"));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Scores du test du processeur, quelle que soit la charge (<see cref="CpuKind"/>).</summary>
    private const string CpuKindPrefix = "cpu-";

    /// <summary>
    /// « 32 Go/s le 25/09/2026 · 30 → 32 depuis le 20/09/2026 (+7 %) », ou le seul score connu. Une note sur 100 et une mesure en
    /// pourcentage ou en degrés évoluent en points ou en degrés : « 85 /100 le 25/09/2026 · 72 → 85 depuis le 20/09/2026 (+13 points) ».
    /// </summary>
    public static string Describe(IReadOnlyList<BenchmarkEntry> series)
    {
        ArgumentNullException.ThrowIfNull(series);

        if (series.Count == 0)
        {
            return T("Pas encore de résultat.");
        }

        var last = series[^1];
        var unit = Unit(last.Kind);
        var text = T("{0:0.#} {1} le {2:d}", last.Score, unit, last.At.LocalDateTime);
        if (series.Count < 2)
        {
            return text;
        }

        if (IsHealth(last.Kind))
        {
            (series, var whyNone) = ComparableHealth(series);
            if (whyNone is not null)
            {
                return text + ". " + whyNone;
            }
        }

        // Le plus ancien test fait dans les mêmes conditions que le dernier : les autres restent sur la courbe, sans être comparés.
        // Un score du processeur noté sans sa durée ne se compare à aucun autre : un test de 5 minutes chauffe plus qu'un test d'une minute.
        var unknownDuration = last.Duration is null && last.Kind.StartsWith(CpuKindPrefix, StringComparison.Ordinal);
        if (unknownDuration || series.Take(series.Count - 1).FirstOrDefault(e => BenchmarkHistory.AreComparable(e, last)) is not { } first)
        {
            return text + ". " + BenchmarkHistory.NotComparedNote(last);
        }

        if (IsHealth(last.Kind) || MeasureHistory.IsMeasure(last.Kind))
        {
            // Un écart entre deux notes, deux pourcentages ou deux températures se dit en points ou en degrés : 2 % puis 3 % d'usure, c'est un point.
            var gap = Math.Round(last.Score - first.Score, 1);
            if (gap == 0 && MeasureHistory.IsMeasure(last.Kind))
            {
                // Entre les deux dates, la mesure a pu monter puis redescendre : « aucun changement » demande que toutes soient égales.
                var steady = series.Where(e => BenchmarkHistory.AreComparable(e, last)).All(e => Math.Round(last.Score - e.Score, 1) == 0);
                var since = first.At.LocalDateTime.ToString("d", Culture);
                return text + ". " + (steady ? T("Aucun changement depuis le {0}.", since) : T("Même valeur que le {0}, mais elle a varié entre-temps.", since));
            }

            return text + T(" · {0:0.#} → {1:0.#} depuis le {2:d} ({3})", first.Score, last.Score, first.At.LocalDateTime,
                unit == "°C" ? Follow.HealthLogSummary.Degrees(gap) : Follow.HealthLogSummary.Points(gap));
        }

        var change = first.Score > 0 ? (last.Score / first.Score - 1) * 100 : 0;
        return text + T(" · {0:0.#} → {1:0.#} depuis le {2:d} ({3:+0;-0;0} %)", first.Score, last.Score, first.At.LocalDateTime, change);
    }
}
