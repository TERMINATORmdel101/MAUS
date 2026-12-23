using Maus.Core.Modules.M11Health;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Follow;

/// <summary>Une mesure suivie : sa valeur actuelle, sa première valeur et sa courbe, comparées à ce PC seulement.</summary>
/// <param name="Range">Médiane et plage, pour une valeur qui varie d'un jour à l'autre.</param>
/// <param name="Unread">Le dernier audit n'a pas lu cette valeur : celle qui est montrée est plus ancienne.</param>
public sealed record HealthLogRow(string Label, string Current, string? First, string? Range, string Variation, string? Unread, IReadOnlyList<double> Values)
{
    public override string ToString() => Label;

    public bool HasFirst => First is not null;

    public bool HasRange => Range is not null;

    public bool HasUnread => Unread is not null;

    /// <summary>Date de chaque point de la courbe, dans le même ordre que <see cref="Values"/>.</summary>
    public IReadOnlyList<DateTimeOffset> Dates { get; init; } = [];

    /// <summary>Chaque point porte sa propre date (démarrage, test), pas celle de l'audit qui l'a noté.</summary>
    public bool HasOwnDates { get; init; }

    /// <summary>Repères de la courbe : l'indice de chaque point précédé d'un événement (<see cref="HealthLogMarks.Place"/>).</summary>
    public IReadOnlyList<int> Marks { get; init; } = [];

    /// <summary>Ce que disent les repères, daté ; <c>null</c> s'il n'y en a pas (pas de bulle).</summary>
    public string? MarksText { get; init; }

    /// <summary>Les phrases de ces repères, sans la note sur les plus anciens : la carte les réunit une fois pour toutes les courbes.</summary>
    public IReadOnlyList<string> MarkTexts { get; init; } = [];

    /// <summary>La place libre a nettement baissé : la carte propose d'ouvrir l'analyse du disque.</summary>
    public bool LessSpace { get; init; }

    /// <summary>Une courbe demande deux points.</summary>
    public bool HasCurve => Values.Count >= 2;
}

/// <summary>Ce que montre le carnet : les mesures, ce qui reste vide et pourquoi, et sa dernière ligne.</summary>
public sealed record HealthLogSummary(IReadOnlyList<HealthLogRow> Rows, IReadOnlyList<string> Notes, string LastLine)
{
    private const int BootsInRange = 30;
    private const int PointsOnCurve = 60;

    /// <summary>Plus petit écart de ces valeurs, données en nombres entiers : en dessous, la mesure ne sait rien dire.</summary>
    private const double SmallestStep = 1;

    private const double Gigabyte = 1024d * 1024 * 1024;

    /// <summary>
    /// Écart de place libre à partir duquel la carte le dit : les deux à la fois. Choix de MAUS, sans source publiée : la place libre bouge
    /// tous les jours (mises à jour, fichiers temporaires), et 10 Go comptent peu sur un grand disque. Le texte le dit aussi.
    /// </summary>
    internal const int SmallestSpaceGapGigabytes = 10;

    /// <inheritdoc cref="SmallestSpaceGapGigabytes" />
    internal const int SmallestSpaceGapPercent = 5;

    /// <summary>Relevés demandés avant de comparer la place libre, et jours entre le premier et le dernier. Choix de MAUS aussi.</summary>
    internal const int SpaceReadings = 3;

    /// <inheritdoc cref="SpaceReadings" />
    internal const int SpaceDays = 14;

    private readonly record struct Point(DateTimeOffset At, double Value);

    /// <param name="hasBattery">Ce PC a une batterie : sans cela, ou tant que MAUS ne le sait pas, rien n'est dit de ce qui ne le concerne pas.</param>
    public static HealthLogSummary Build(IReadOnlyList<HealthLogEntry> entries, bool hasBattery = false)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var audits = entries.Where(e => e.Cooling is null).OrderBy(e => e.At).ToList();
        var coolings = entries.Where(e => e.Cooling is not null).OrderBy(e => e.At).ToList();
        var last = audits.LastOrDefault();
        var rows = new List<HealthLogRow>();
        var notes = new List<string>();
        var unread = new List<string>();

        AddDisks(audits, last, rows, notes, unread);
        AddBatteries(audits, last, rows, notes, unread, hasBattery);
        AddBoots(audits, last, rows, notes, unread);

        // Une seule phrase pour tout ce que l'audit sans droits n'a pas pu lire : le conseil est le même.
        if (unread.Count > 0)
        {
            notes.Add(T("Non lu sans droits administrateur : {0}. Lancez un audit avec « Toutes les fonctionnalités » pour les noter.", string.Join(", ", unread)));
        }

        AddCooling(coolings, rows, notes);
        AddSpace(audits, last, rows);

        var lastLine = entries.Count == 0 ? string.Empty : LastLineText(entries.Count, entries.Max(e => e.At));
        return new HealthLogSummary(rows, notes, lastLine);
    }

    private static string LastLineText(int count, DateTimeOffset at) => T("{0}, la dernière le {1}.", Plural(count, T("{0} ligne dans le carnet"), T("{0} lignes dans le carnet")), Day(at));

    private static void AddDisks(List<HealthLogEntry> audits, HealthLogEntry? last, List<HealthLogRow> rows, List<string> notes, List<string> unread)
    {
        // Deux disques du même modèle lus ensemble : seul le numéro que Windows leur donne les sépare, et il peut s'échanger d'un démarrage à l'autre.
        var twins = audits
            .SelectMany(e => (e.Disks ?? []).GroupBy(d => d.Name, StringComparer.Ordinal).Where(g => g.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count() > 1).Select(g => g.Key))
            .ToHashSet(StringComparer.Ordinal);

        // Seul de son modèle, un disque se suit par son nom : Windows a pu lui donner un autre numéro, quand un disque a été ajouté ou retiré.
        // Limite : remplacé par un disque du même modèle, il continue la même courbe, car le carnet ne garde aucun numéro de série.
        var groups = audits
            .SelectMany(e => (e.Disks ?? []).Select(d => (e.At, Disk: d)))
            .GroupBy(x => (Id: twins.Contains(x.Disk.Name) ? x.Disk.Id : null, x.Disk.Name, x.Disk.Source))
            .OrderBy(g => g.Last().Disk.Id, StringComparer.Ordinal)
            .ToList();
        foreach (var group in groups)
        {
            var (id, name, source) = group.Key;
            var twin = id is not null;
            var shown = twin ? T("{0} (disque {1} de Windows)", name, id!) : name;
            var inLast = last?.Disks?.FirstOrDefault(d => (!twin || d.Id == id) && d.Name == name && d.Source == source);
            var wear = group.Where(x => x.Disk.WearPercent is not null).Select(x => new Point(x.At, x.Disk.WearPercent!.Value)).ToList();
            if (wear.Count > 0)
            {
                // Les compteurs de Windows, eux, gardent la réserve écrite partout ailleurs : certains SSD y comptent à l'envers.
                var label = source == HealthLog.SourceNvme ? T("Usure du disque {0}", shown) : T("Usure du disque {0} selon Windows (certains SSD comptent à l'envers)", shown);
                rows.Add(Twin(MeasureRow(label, wear, Percent, Points, inLast?.WearPercent is not null, last), twin && wear.Count > 1));
            }

            var errors = group.Where(x => x.Disk.Errors is not null).Select(x => new Point(x.At, x.Disk.Errors!.Value)).ToList();
            if (errors.Count > 0)
            {
                var label = source == HealthLog.SourceNvme ? T("Erreurs de données non corrigées du disque {0}", shown) : T("Erreurs de lecture non corrigées du disque {0}", shown);
                rows.Add(Twin(ErrorsRow(label, errors, inLast?.Errors is not null, last), twin && errors.Count > 1));
            }
        }

        if (groups.Count == 0 && last is not null)
        {
            if (last.Elevated)
            {
                notes.Add(T("Usure et erreurs des disques : non lues. Cela ne dit rien de leur état."));
            }
            else
            {
                unread.Add(T("usure et erreurs des disques"));
            }
        }
    }

    private static void AddBatteries(List<HealthLogEntry> audits, HealthLogEntry? last, List<HealthLogRow> rows, List<string> notes, List<string> unread, bool hasBattery)
    {
        var groups = audits
            .SelectMany(e => (e.Batteries ?? []).Select(b => (e.At, Battery: b)))
            .GroupBy(x => x.Battery.Id)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        foreach (var group in groups)
        {
            var label = groups.Count == 1 ? T("Capacité de la batterie") : T("Capacité de la batterie {0}", group.Key);
            var read = last?.Batteries?.Any(b => b.Id == group.Key) == true;
            rows.Add(MeasureRow(label, [.. group.Select(x => new Point(x.At, x.Battery.CapacityPercent))], Percent, Points, read, last));
        }

        if (groups.Count == 0 && last is not null && hasBattery)
        {
            if (last.Elevated)
            {
                notes.Add(T("Batterie : aucune capacité lue. Windows ne donne pas sa capacité."));
            }
            else
            {
                unread.Add(T("capacité de la batterie"));
            }
        }
    }

    private static void AddBoots(List<HealthLogEntry> audits, HealthLogEntry? last, List<HealthLogRow> rows, List<string> notes, List<string> unread)
    {
        var boots = HealthLog.BootTimes(audits);
        if (boots.Count > 0)
        {
            rows.Add(BootRow(boots, last));
        }
        else if (last is not null)
        {
            if (last.Elevated)
            {
                notes.Add(T("Temps de démarrage : aucune mesure de Windows ces 60 derniers jours. Avec le démarrage rapide actif, Windows en enregistre rarement."));
            }
            else
            {
                unread.Add(T("temps de démarrage"));
            }
        }
    }

    private static void AddCooling(List<HealthLogEntry> coolings, List<HealthLogRow> rows, List<string> notes)
    {
        if (coolings.Count == 0)
        {
            notes.Add(T("Chauffe : pas encore de test. Le test de refroidissement est dans l'Atelier, onglet Tests."));
            return;
        }

        var latest = coolings[^1];
        var measure = latest.Cooling!;
        var comparable = measure.IsComparable ? coolings.Where(e => e.Cooling!.IsComparable).ToList() : [latest];
        var points = comparable.Select(e => new Point(e.At, e.Cooling!.RiseC)).ToList();
        var current = measure switch
        {
            { IdleC: { } idle, PeakC: { } peak } => T("Actuel : {0} °C au-dessus du repos ({1} °C, pic à {2} °C), le {3}", Number(measure.RiseC), Number(idle), Number(peak), Day(latest.At)),
            { DatedByFile: true } => T("Actuel : {0} °C au-dessus du repos, le {1} (date du fichier, ancien test)", Number(measure.RiseC), Day(latest.At)),
            _ => T("Actuel : {0} °C au-dessus du repos, le {1}", Number(measure.RiseC), Day(latest.At)),
        };
        var first = points.Count < 2 ? null : T("Première valeur : {0} °C, le {1}", Number(points[0].Value), Day(points[0].At));
        rows.Add(new HealthLogRow(T("Chauffe au test de refroidissement"), current, first, null, CoolingVariation(measure, comparable, coolings.Count), null, Curve(points)) { Dates = CurveDates(points), HasOwnDates = true });
    }

    /// <summary>Place libre du disque de Windows. Lecteur agrandi ou remplacé : seule la taille d'aujourd'hui se compare.</summary>
    private static void AddSpace(List<HealthLogEntry> audits, HealthLogEntry? last, List<HealthLogRow> rows)
    {
        var read = audits.Where(e => e.FreeSpace is { FreeBytes: not null, TotalBytes: not null }).ToList();
        if (read.Count == 0)
        {
            return;
        }

        var space = read[^1].FreeSpace!;
        var points = read.Where(e => e.FreeSpace!.Drive == space.Drive && e.FreeSpace.TotalBytes == space.TotalBytes)
            .Select(e => new Point(e.At, e.FreeSpace!.FreeBytes!.Value / Gigabyte))
            .ToList();
        var total = space.TotalBytes!.Value / Gigabyte;
        var (first, latest) = (points[0], points[^1]);
        var gap = latest.Value - first.Value;
        var compared = points.Count >= SpaceReadings && latest.At - first.At >= TimeSpan.FromDays(SpaceDays);
        var clear = compared && Math.Abs(gap) >= SmallestSpaceGapGigabytes && Math.Abs(gap) * 100 >= total * SmallestSpaceGapPercent;
        var variation = !compared
            ? T("Encore peu de relevés pour comparer : MAUS en attend au moins {0}, sur au moins {1} jours.", SpaceReadings, SpaceDays)
            : (!clear ? T("Pas d'écart net depuis le {0}.", Day(first.At))
                : gap < 0 ? T("{0} libres de moins qu'au {1}.", Gigabytes(-gap), Day(first.At))
                : T("{0} libres de plus qu'au {1}.", Gigabytes(gap), Day(first.At)))
                + " " + T("MAUS signale un écart quand il atteint à la fois {0} Go et {1} % du disque : c'est un choix de MAUS, pas une norme.", SmallestSpaceGapGigabytes, SmallestSpaceGapPercent);
        rows.Add(new HealthLogRow(
            T("Place libre sur {0}", space.Drive),
            T("Actuel : {0} libres sur {1}, le {2}", Gigabytes(latest.Value), Gigabytes(total), Day(latest.At)),
            points.Count < 2 ? null : T("Première valeur : {0}, le {1}", Gigabytes(first.Value), Day(first.At)),
            null,
            variation,
            last?.FreeSpace is null ? T("Non lu au dernier audit, le {0} : cette valeur date du {1}.", Day(last!.At), Day(latest.At)) : null,
            Curve(points))
        {
            Dates = CurveDates(points),
            LessSpace = clear && gap < 0,
        });
    }

    private static string Gigabytes(double value) => HealthParsers.FormatGigabytes((long)(value * Gigabyte));

    /// <summary>Seuls les tests comparables entre eux donnent une variation (<see cref="HealthLogCooling.IsComparable"/>) ; les autres sont dits.</summary>
    private static string CoolingVariation(HealthLogCooling latest, List<HealthLogEntry> compared, int tests)
    {
        if (latest.AtLimit == true)
        {
            return T("Ce test a atteint la limite de température du processeur : l'écart ne dit plus si le refroidissement change. MAUS ne le compare pas aux autres.");
        }

        var parts = new List<string>();
        if (compared.Count > 1 || tests == 1)
        {
            parts.Add(Variation([.. compared.Select(e => new Point(e.At, e.Cooling!.RiseC))], Degrees));
            parts.Add(T("La température de la pièce compte aussi."));
        }

        if (compared.Count > 1 && latest.AtLimit is null)
        {
            parts.Add(UnknownLimitNote);
        }
        else if (compared.Count > 1 && compared.Exists(e => e.Cooling!.AtLimit is null))
        {
            parts.Add(T("Pour au moins un des tests comparés, MAUS ne connaissait pas encore la limite de température du processeur : si ce test l'a atteinte, la comparaison ne dit pas si le refroidissement change."));
        }

        if (compared.Count < tests)
        {
            parts.Add(T("MAUS ne compare pas les tests qui ont atteint la limite de température, ni ceux d'une version de MAUS qui ne notait pas encore ce détail."));
        }

        return string.Join(" ", parts);
    }

    /// <summary>Sans la limite du processeur, MAUS ne sait pas si l'écart mesuré a été plafonné.</summary>
    public static string UnknownLimitNote => T("MAUS ne connaît pas la limite de température de ce processeur : s'il l'a atteinte pendant le test, l'écart ne dit pas si le refroidissement est bon.");

    private static HealthLogRow MeasureRow(string label, List<Point> points, Func<double, string> value, Func<double, string> gap, bool readAtLast, HealthLogEntry? last) => new(
        label,
        T("Actuel : {0}, le {1}", value(points[^1].Value), Day(points[^1].At)),
        points.Count < 2 ? null : T("Première valeur : {0}, le {1}", value(points[0].Value), Day(points[0].At)),
        null,
        Variation(points, gap),
        readAtLast ? null : UnreadText(last, points[^1].At),
        Curve(points))
    {
        Dates = CurveDates(points),
    };

    /// <summary>Courbe d'un disque qui a un jumeau : elle peut mêler les deux, MAUS n'en conclut rien.</summary>
    private static HealthLogRow Twin(HealthLogRow row, bool twin) => twin
        ? row with { Variation = T("Deux disques de ce modèle : Windows peut échanger leurs numéros d'un démarrage à l'autre, et leurs courbes se mélanger. MAUS ne conclut rien de cette variation.") }
        : row;

    /// <summary>Le constat du disque dit « surveillez si ce nombre augmente » : ici on le surveille. Toute erreur compte, il n'y a pas de petite variation.</summary>
    private static HealthLogRow ErrorsRow(string label, List<Point> points, bool readAtLast, HealthLogEntry? last)
    {
        var (first, latest) = (points[0], points[^1]);

        // Compteur reparti de plus bas (disque remplacé par un neuf du même modèle, par exemple) : une hausse se compte depuis ce nouveau départ.
        var restart = points.Count - 1;
        while (restart > 0 && points[restart].Value >= points[restart - 1].Value)
        {
            restart--;
        }

        var start = latest.Value > points[restart].Value ? points[restart] : first;
        var gap = latest.Value - start.Value;
        string variation;
        if (points.Count < 2)
        {
            variation = OnePoint();
        }
        else if (gap > 0)
        {
            variation = T("{0} de plus depuis le {1}. Ce nombre a augmenté : gardez une sauvegarde à jour.", Number(gap), Day(start.At));
        }
        else if (gap < 0)
        {
            variation = T("{0} de moins depuis le {1} : compteur remis à zéro, probablement.", Number(-gap), Day(start.At));
        }
        else
        {
            variation = Unchanged(points);
        }

        return new HealthLogRow(
            label,
            T("Actuel : {0}, le {1}", Number(latest.Value), Day(latest.At)),
            points.Count < 2 ? null : T("Première valeur : {0}, le {1}", Number(first.Value), Day(first.At)),
            null,
            variation,
            readAtLast ? null : UnreadText(last, latest.At),
            Curve(points))
        {
            Dates = CurveDates(points),
        };
    }

    /// <summary>
    /// Le temps de démarrage varie d'un jour à l'autre : la médiane et la plage plutôt qu'un chiffre seul. Les premiers démarrages du
    /// carnet servent de référence : ce PC n'est comparé qu'à lui-même (<see cref="BootComparison"/>).
    /// </summary>
    private static HealthLogRow BootRow(IReadOnlyList<DatedBootTime> boots, HealthLogEntry? last)
    {
        var latest = boots[^1];
        var recent = boots.TakeLast(BootsInRange).Select(b => b.Seconds).ToList();
        return new HealthLogRow(
            T("Temps de démarrage"),
            T("Dernier démarrage : {0} s, le {1}", Number(latest.Seconds), Day(latest.At)),
            boots.Count < 2 ? null : T("Premier mesuré : {0} s, le {1}", Number(boots[0].Seconds), Day(boots[0].At)),
            recent.Count < 2 ? null : T("En général {0} s, de {1} à {2} s, sur les {3} derniers démarrages", Number(Median(recent)), Number(recent.Min()), Number(recent.Max()), recent.Count),
            BootVariation(boots),
            last?.Boots is { Count: > 0 } || last is null ? null : UnreadText(last, null),
            [.. boots.TakeLast(PointsOnCurve).Select(b => b.Seconds)])
        {
            Dates = [.. boots.TakeLast(PointsOnCurve).Select(b => b.At)],
            HasOwnDates = true,
        };
    }

    private static string BootVariation(IReadOnlyList<DatedBootTime> boots)
    {
        if (boots.Count < 4)
        {
            return Plural(boots.Count, T("{0} démarrage mesuré : c'est encore peu pour comparer, cette durée varie d'un jour à l'autre."), T("{0} démarrages mesurés : c'est encore peu pour comparer, cette durée varie d'un jour à l'autre."));
        }

        // Les premiers et les derniers démarrages, sans mélange : la moitié de tout le carnet finirait par vouloir dire une année entière.
        var before = boots.Take(Math.Min(boots.Count / 2, BootsInRange)).ToList();
        var after = boots.TakeLast(Math.Min(boots.Count - (boots.Count / 2), BootsInRange)).ToList();
        var compared = BootComparison.Compare([.. before.Select(b => b.Seconds)], [.. after.Select(b => b.Seconds)]);
        object[] figures =
        [
            Number(compared.After), Day(after[0].At), Day(after[^1].At),
            Number(compared.Before), Day(before[0].At), Day(before[^1].At),
            Number(compared.Low), Number(compared.High), BootComparison.SmallestPercent,
        ];
        return compared.Gap switch
        {
            BootGap.Shorter => T("Démarrages plus courts qu'au début : en général {0} s du {1} au {2}, contre {3} s du {4} au {5}. C'est hors de l'écart du début ({6} à {7} s pour la plupart) et au moins {8} % de moins : ces repères sont un choix de MAUS, pas une norme. MAUS constate ce changement, sans en connaître la cause.", figures),
            BootGap.Longer => T("Démarrages plus longs qu'au début : en général {0} s du {1} au {2}, contre {3} s du {4} au {5}. C'est hors de l'écart du début ({6} à {7} s pour la plupart) et au moins {8} % de plus : ces repères sont un choix de MAUS, pas une norme. MAUS constate ce changement, sans en connaître la cause.", figures),
            _ => T("Pas d'écart net : en général {0} s du {1} au {2}, contre {3} s du {4} au {5}. MAUS n'annonce un changement que si le temps habituel sort de l'écart du début ({6} à {7} s pour la plupart) et bouge d'au moins {8} % : ces repères sont un choix de MAUS, pas une norme.", figures),
        };
    }

    /// <summary>
    /// Une variation est petite si elle ne dépasse pas le plus petit écart mesurable, ou si la valeur reste dans ce que ce PC a déjà
    /// montré : aucun seuil de santé là-dedans.
    /// </summary>
    private static string Variation(List<Point> points, Func<double, string> gap)
    {
        if (points.Count < 2)
        {
            return OnePoint();
        }

        var (first, latest) = (points[0], points[^1]);
        var change = latest.Value - first.Value;
        if (change == 0)
        {
            return Unchanged(points);
        }

        var earlier = points.SkipLast(1).Select(p => p.Value).ToList();
        var seenBefore = earlier.Count >= 2 && latest.Value >= earlier.Min() && latest.Value <= earlier.Max();
        return Math.Abs(change) <= SmallestStep || seenBefore
            ? T("Petite variation : {0} depuis le {1}, à ne pas surinterpréter.", gap(change), Day(first.At))
            : T("{0} depuis le {1}.", gap(change), Day(first.At));
    }

    /// <summary>La dernière valeur est la première : entre les deux, elle a pu monter puis redescendre. « Aucun changement » demande que toutes soient égales.</summary>
    private static string Unchanged(List<Point> points) => points.TrueForAll(p => Math.Round(p.Value - points[0].Value, 1) == 0)
        ? T("Aucun changement depuis le {0}.", Day(points[0].At))
        : T("Même valeur que le {0}, mais elle a varié entre-temps.", Day(points[0].At));

    private static string OnePoint() => T("Une seule mesure pour l'instant : la comparaison viendra avec les suivantes.");

    private static string UnreadText(HealthLogEntry? last, DateTimeOffset? seenAt)
    {
        var at = last is null ? string.Empty : Day(last.At);
        return (seenAt, last?.Elevated == true) switch
        {
            ({ } seen, true) => T("Non lu au dernier audit, le {0} : cette valeur date du {1}.", at, Day(seen)),
            ({ } seen, false) => T("Non lu sans droits administrateur au dernier audit, le {0} : cette valeur date du {1}.", at, Day(seen)),
            (null, true) => T("Non lu au dernier audit, le {0}.", at),
            (null, false) => T("Non lu sans droits administrateur au dernier audit, le {0}.", at),
        };
    }

    private static List<double> Curve(List<Point> points) => [.. points.TakeLast(PointsOnCurve).Select(p => p.Value)];

    private static List<DateTimeOffset> CurveDates(List<Point> points) => [.. points.TakeLast(PointsOnCurve).Select(p => p.At)];

    /// <summary>Médiane ; pas un nombre pour une liste vide, que personne n'affiche : chaque appelant vérifie d'abord qu'il a assez de valeurs.</summary>
    internal static double Median(List<double> values)
    {
        if (values.Count == 0)
        {
            return double.NaN;
        }

        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private static string Percent(double value) => T("{0} %", Number(value));

    internal static string Points(double change) => Math.Abs(change) <= 1 ? T("{0} point", Signed(change)) : T("{0} points", Signed(change));

    internal static string Degrees(double change) => T("{0} °C", Signed(change));

    private static string Signed(double change) => (change > 0 ? "+" : string.Empty) + Number(change);

    private static string Number(double value) => value.ToString("0.#", Culture);

    private static string Day(DateTimeOffset at) => at.LocalDateTime.ToString("d", Culture);
}
