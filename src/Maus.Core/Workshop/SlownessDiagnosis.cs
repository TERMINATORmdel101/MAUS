using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Une cause probable de lenteur, avec le module de MAUS qui aide à la corriger.</summary>
public sealed record SlownessCause(string Title, string Explanation, string? ModuleId, double Weight)
{
    /// <summary>Ce qui était surchargé pendant la minute ; <c>null</c> : rien, ou une mesure qui ne permet pas de conclure.</summary>
    public SlownessKind? Kind { get; init; }
}

/// <summary>Ce qu'une mesure a trouvé surchargé. L'ordre est celui de « Par quoi commencer » (<see cref="Simple.SlowPcAnswer"/>).</summary>
public enum SlownessKind
{
    Memory,
    Disk,
    Cpu,
    Heat,
    Gpu,
}

/// <summary>
/// « Pourquoi mon PC est lent ? » : à partir d'environ une minute de mesures, les causes principales, classées.
/// Chaque cause renvoie au module qui la corrige.
/// </summary>
public static class SlownessDiagnosis
{
    private const int CpuBusyPercent = 70;
    private const int MemoryFullPercent = 85;
    private const int DiskBusyPercent = 80;
    private const int GpuBusyPercent = 90;

    /// <summary>Part d'un seul cœur, et non du processeur entier : un programme qui boucle n'en prend souvent qu'un, soit 6 % du total sur 16.</summary>
    private const int CoreBusyPercent = 90;

    /// <summary>Relevés des processus à avoir pour nommer un programme : la moitié d'une minute, à un relevé toutes les 2 secondes.</summary>
    private const int EnoughProcessReadings = 15;

    /// <summary>Temps couvert au plus par une mesure : deux fois l'intervalle le plus lent proposé dans les paramètres (5 s).</summary>
    private static readonly TimeSpan MeasureReach = TimeSpan.FromSeconds(10);

    /// <summary>Part de la minute à avoir mesurée pour dire « aucune surcharge ». Choisie par MAUS, sans source publiée.</summary>
    private static readonly TimeSpan EnoughToConclude = TimeSpan.FromSeconds(45);

    /// <summary>Ces seuils n'ont pas de source publiée : la phrase est affichée avec le résultat (principe 7).</summary>
    public static string ThresholdNote => T("Seuils de ce diagnostic : processeur {0} %, mémoire {1} %, disque {2} %, carte graphique {3} %, un seul programme {4} % d'un cœur dans trois relevés sur quatre. Ils sont choisis par MAUS, sans source publiée.",
        CpuBusyPercent, MemoryFullPercent, DiskBusyPercent, GpuBusyPercent, CoreBusyPercent);

    /// <param name="samples">Mesures de la minute écoulée.</param>
    /// <param name="processes">Processus au moment de l'analyse.</param>
    /// <param name="catalog">Explication des processus connus.</param>
    /// <param name="cpuMaxC">Température maximale du processeur selon son fabricant (catalogue des seuils), si connue.</param>
    /// <param name="folders">Dossiers de Windows ; par défaut ceux de ce PC.</param>
    /// <param name="endedAt">Fin de la minute : dit si elle a été assez mesurée pour conclure (<see cref="IncompleteNote"/>). <c>null</c> : non jugé.</param>
    /// <param name="processReadings">Tous les relevés des processus de la minute ; <c>null</c> : aucun programme n'est jugé sur un seul cœur.</param>
    /// <param name="logicalProcessors">Processeurs logiques du PC : la charge de chaque processus est une part de leur total.</param>
    /// <param name="ownPid">MAUS lui-même, qui ne se cite pas ; son moteur, le même fichier, non plus.</param>
    /// <param name="services">Services des hôtes de services, une ligne chacun (<see cref="ServiceHosts.Lines"/>). <c>null</c> : rien n'en est dit.</param>
    public static IReadOnlyList<SlownessCause> Analyze(IReadOnlyCollection<SensorSnapshot> samples, IReadOnlyList<ProcessSample> processes, ProcessCatalog catalog, int? cpuMaxC = null, SystemFolders? folders = null, DateTimeOffset? endedAt = null,
        IReadOnlyCollection<IReadOnlyList<ProcessSample>>? processReadings = null, int logicalProcessors = 1, int ownPid = 0, IReadOnlyDictionary<(int Pid, DateTime? Start), string>? services = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(samples);

        var causes = new List<SlownessCause>();
        if (samples.Count == 0)
        {
            return [Unreadable()];
        }

        var cpu = Average(samples, s => s.CpuPercent);
        var memory = Average(samples, s => s.MemoryPercent);
        // La moyenne de la minute pour chaque disque, puis le plus chargé : le maximum à chaque seconde ferait passer deux disques à
        // moitié occupés pour un disque saturé. Un disque absent d'une mesure y compte comme au repos.
        var perDisk = samples.Where(s => s.Disks.Count > 0).ToList();
        var disks = perDisk.SelectMany(s => s.Disks).GroupBy(d => d.Name, StringComparer.Ordinal)
            .Select(g => new DiskActivity(g.Key, g.Sum(d => d.ActivePercent) / perDisk.Count)).ToList();
        var busiest = disks.MaxBy(d => d.ActivePercent);
        var disk = busiest?.ActivePercent ?? Average(samples, s => s.DiskActivePercent);
        // Même principe pour les cartes graphiques. Une charge non lue n'est pas une carte au repos : elle ne compte pas, et
        // UnreadGraphicsNote le dit.
        var cards = GraphicsCards(samples);
        var busiestCard = cards.Select(c => (c.Name, Load: c.Loads.Average())).OrderByDescending(c => c.Load).FirstOrDefault();
        var gpu = busiestCard.Load;

        // Par programme, pas par processus : un navigateur réparti en vingt processus serait sinon oublié, ou annoncé vingt fois trop petit.
        var programs = ProcessGroups.Of(processes.Where(p => p.Pid != 0));

        // « svchost.exe » ne dit pas lequel : le nom de ses services, s'il a pu être lu. Un hôte de services est toujours seul dans son groupe.
        string Services(ProcessGroup? top) => top is { Count: 1 } ? ServicesOf(top.Processes[0]) : string.Empty;
        string ServicesOf(ProcessSample process) => services?.GetValueOrDefault((process.Pid, process.StartTime)) is { } line ? " " + line + "." : string.Empty;
        var topCpu = programs.MaxBy(g => g.CpuPercent);
        if (cpu is >= CpuBusyPercent)
        {
            var who = string.Empty;
            if (topCpu is { CpuPercent: >= 20 })
            {
                var what = catalog.Explain(topCpu.Processes.MaxBy(p => p.CpuPercent)!, folders ?? SystemFolders.Current).What;
                who = topCpu.Count > 1
                    ? T(" Le plus gourmand : {0} ({1:0} % en {2} processus) — {3}", topCpu.Name, topCpu.CpuPercent, topCpu.Count, what)
                    : T(" Le plus gourmand : {0} ({1:0} %) — {2}", topCpu.Name, topCpu.CpuPercent, what) + Services(topCpu);
            }

            causes.Add(new(T("Le processeur est très occupé ({0:0} % en moyenne)", cpu), T("Un ou plusieurs programmes utilisent le processeur en continu.") + who, "M12", cpu.Value) { Kind = SlownessKind.Cpu });
        }

        var topMemory = programs.MaxBy(g => g.PrivateBytes);
        if (memory is >= MemoryFullPercent)
        {
            var who = topMemory switch
            {
                null => string.Empty,
                { Count: > 1 } => T(" Le plus gourmand : {0} ({1:0.0} Go en {2} processus).", topMemory.Name, topMemory.PrivateBytes / 1073741824.0, topMemory.Count),
                _ => T(" Le plus gourmand : {0} ({1:0.0} Go).", topMemory.Name, topMemory.PrivateBytes / 1073741824.0) + Services(topMemory),
            };
            causes.Add(new(T("La mémoire vive est presque pleine ({0:0} %)", memory), T("Windows peut alors devoir écrire sur le disque ce qui ne tient plus en mémoire, ce qui ralentit tout.") + who, "M10", memory.Value) { Kind = SlownessKind.Memory });
        }

        if (disk is >= DiskBusyPercent)
        {
            var who = programs.MaxBy(g => g.IoBytesPerSecond) switch
            {
                { IoBytesPerSecond: > 1_000_000, Count: > 1 } top => T(" Celui qui lit et écrit le plus (disque, réseau, cache) : {0} ({1:0.0} Mo/s en {2} processus).", top.Name, top.IoBytesPerSecond / 1_048_576, top.Count),
                { IoBytesPerSecond: > 1_000_000 } top => T(" Celui qui lit et écrit le plus (disque, réseau, cache) : {0} ({1:0.0} Mo/s).", top.Name, top.IoBytesPerSecond / 1_048_576) + Services(top),
                _ => string.Empty,
            };
            causes.Add((busiest is not null && disks.Count > 1
                ? new SlownessCause(T("Le disque {0} est saturé ({1:0} % d'activité)", busiest.Label(), disk), T("Un disque occupé en permanence fait attendre les programmes qui s'en servent ; c'est très sensible sur un disque dur.") + who, "M11", disk.Value)
                : new SlownessCause(T("Le disque est saturé ({0:0} % d'activité)", disk), T("Un disque occupé en permanence fait attendre tous les programmes ; c'est très sensible sur un disque dur.") + who, "M11", disk.Value)) with { Kind = SlownessKind.Disk });
        }

        // La limite du processeur ou de son fabricant, jamais la zone ACPI : approximative, et aucun seuil publié ne vaut pour toutes
        // les cartes mères (voir SensorAlarms). Limite inconnue : pas de cause inventée.
        var hottest = samples.Where(s => s.CpuTemperatureC is not null).MaxBy(s => s.CpuTemperatureC);
        if (hottest is { CpuTemperatureC: { } hot } && ThermalRules.CpuLimit(hottest.CpuTjMaxC, cpuMaxC) is { } limit && hot >= limit)
        {
            causes.Add(new(T("Le processeur atteint sa limite de température ({0:0} °C sur {1} °C)", hot, limit),
                T("À sa limite, le processeur baisse sa fréquence pour se protéger : tout ralentit. Certains modèles récents y montent volontairement en pleine charge ; au repos, vérifiez le refroidissement."), "M11", 90) { Kind = SlownessKind.Heat });
        }

        if (gpu is >= GpuBusyPercent)
        {
            var title = cards.Count > 1
                ? T("La carte graphique {0} est à pleine charge ({1:0} %)", busiestCard.Name, gpu)
                : T("La carte graphique est à pleine charge ({0:0} %)", gpu);
            causes.Add(new(title, T("Normal pendant un jeu ; sinon, un programme utilise la carte graphique en arrière-plan."), "M09", gpu.Value) { Kind = SlownessKind.Gpu });
        }

        if (causes.Count == 0 && (cpu is null || disk is null))
        {
            causes.Add(Unreadable());
        }

        // Rien de surchargé en tout, mais un programme qui occupe un cœur sans relâche : il est nommé, sans conseil de l'arrêter.
        if (causes.Count == 0 && BusyOnOneCore(processReadings ?? [], logicalProcessors, ownPid) is { } steady)
        {
            var places = folders ?? SystemFolders.Current;
            // Dit d'abord ce qu'est ce programme, s'il est connu. Un nom de Windows hors de sa place n'est jamais présenté comme normal.
            var misplaced = ProcessRules.IsMisplacedWindowsName(steady, places, catalog);
            var what = misplaced || catalog.Find(steady.Name) is not null ? catalog.Explain(steady, places).What + ServicesOf(steady) + " " : string.Empty;
            causes.Add(new(T("Un programme occupe le processeur presque sans arrêt : {0}", steady.Name),
                what + T("Dans au moins trois relevés sur quatre, il prenait l'équivalent d'un cœur du processeur, ou plus.")
                + (misplaced ? string.Empty : " " + T("C'est normal pour un jeu, une analyse antivirus ou un long calcul. S'il ne répond plus, il peut expliquer la lenteur.")), null, 1));
        }

        if (causes.Count == 0 && endedAt is { } end && IncompleteNote(samples, end) is { } incomplete)
        {
            causes.Add(new(T("Mesure trop incomplète pour conclure"),
                incomplete + " " + T("Il ne peut pas dire si le processeur, la mémoire ou le disque étaient surchargés le reste du temps. Relancez le diagnostic."), "M12", 0));
        }

        if (causes.Count == 0)
        {
            causes.Add(new(T("Aucune surcharge pendant la mesure"),
                T("Pendant cette minute, le processeur, la mémoire et le disque étaient disponibles. Si la lenteur arrive à d'autres moments (démarrage, jeux), relancez le diagnostic à ce moment-là, et regardez les applications au démarrage (Module 12)."),
                "M12", 0));
        }

        return causes.OrderByDescending(c => c.Weight).Take(3).ToList();
    }

    /// <summary>Le programme qui a occupé l'équivalent d'un cœur dans au moins trois relevés sur quatre, le plus constant d'abord ; <c>null</c> : aucun, ou trop peu de relevés.</summary>
    private static ProcessSample? BusyOnOneCore(IReadOnlyCollection<IReadOnlyList<ProcessSample>> readings, int logicalProcessors, int ownPid)
    {
        if (readings.Count < EnoughProcessReadings)
        {
            return null;
        }

        var ownPath = readings.SelectMany(r => r).FirstOrDefault(p => p.Pid == ownPid)?.Path;
        var busiest = readings.SelectMany(r => r)
            .Where(p => p.Pid != 0 && p.Pid != ownPid && p.CpuPercent * logicalProcessors >= CoreBusyPercent)
            .Where(p => ownPath is null || !string.Equals(p.Path, ownPath, StringComparison.OrdinalIgnoreCase))
            .GroupBy(p => (p.Pid, p.StartTime))
            .Where(g => g.Count() * 4 >= readings.Count * 3)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Average(p => p.CpuPercent))
            .FirstOrDefault();
        // Un emplacement manqué à un relevé se retrouve dans un autre.
        return busiest?.FirstOrDefault(p => p.Path is not null) ?? busiest?.First();
    }

    /// <summary>Dit que la minute n'a été mesurée qu'en partie ; <c>null</c> si elle l'a été assez pour conclure.</summary>
    public static string? IncompleteNote(IReadOnlyCollection<SensorSnapshot> samples, DateTimeOffset endedAt)
    {
        ArgumentNullException.ThrowIfNull(samples);

        // Chaque mesure vaut jusqu'à la suivante, dans la limite de MeasureReach : un moteur muet ne compte pas comme un PC au repos.
        var times = samples.Select(s => s.At).Order().Append(endedAt).ToList();
        var measured = TimeSpan.Zero;
        for (var i = 1; i < times.Count; i++)
        {
            var gap = times[i] - times[i - 1];
            measured += gap < MeasureReach ? gap : MeasureReach;
        }

        return measured >= EnoughToConclude ? null
            : T("MAUS n'a pu mesurer que {0:0} s de cette minute.", Math.Max(0, measured.TotalSeconds));
    }

    /// <summary>Dit quelles cartes graphiques n'ont donné leur charge à aucune mesure : le diagnostic ne les juge pas. <c>null</c> si toutes ont été lues.</summary>
    public static string? UnreadGraphicsNote(IReadOnlyCollection<SensorSnapshot> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var cards = GraphicsCards(samples);
        if (cards.Count == 0)
        {
            return T("La charge de la carte graphique n'a pas pu être lue : ce diagnostic ne la juge pas.");
        }

        var unread = cards.Where(c => c.Loads.All(l => l is null)).Select(c => c.Name).ToList();
        return unread.Count == 0 ? null : T("Charge non lue, donc pas jugée par ce diagnostic : {0}.", string.Join(", ", unread));
    }

    /// <summary>
    /// Les charges de chaque carte graphique pendant la minute (<c>null</c> : non lue). Le rang compte aussi, parmi les cartes du même
    /// nom : deux cartes identiques restent deux cartes, et une carte absente d'une mesure ne décale pas les autres.
    /// </summary>
    private static List<(string Name, IReadOnlyList<double?> Loads)> GraphicsCards(IReadOnlyCollection<SensorSnapshot> samples) =>
        [.. samples
            .SelectMany(s => s.Gpus.GroupBy(g => g.Name, StringComparer.Ordinal).SelectMany(same => same.Select((g, rank) => (g.Name, Rank: rank, Load: g.UtilizationPercent))))
            .GroupBy(g => (g.Name, g.Rank))
            .Select(c => (c.Key.Name, (IReadOnlyList<double?>)[.. c.Select(g => g.Load)]))];

    private static SlownessCause Unreadable() => new(T("Processeur ou disque illisibles"),
        T("Pendant cette minute, MAUS n'a pas pu lire le processeur ou le disque : il ne peut pas dire s'ils étaient surchargés."),
        "M12", 0);

    private static double? Average(IReadOnlyCollection<SensorSnapshot> samples, Func<SensorSnapshot, double?> selector)
    {
        var values = samples.Select(selector).OfType<double>().ToList();
        return values.Count == 0 ? null : values.Average();
    }
}
