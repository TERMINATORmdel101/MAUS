using System.Globalization;
using System.Windows.Input;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Memory;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

public sealed record InfoLine(string Label, string Value)
{
    public override string ToString() => Label;
}

/// <summary>Pourquoi les puces SPD des barrettes ne sont pas lues ; ne sert que dans ce cas.</summary>
public enum SpdAccess
{
    /// <summary>Le pilote PawnIO n'est pas installé ; il demande aussi les droits administrateur.</summary>
    NeedsDriver,

    /// <summary>Le pilote est installé : il ne manque que les droits administrateur.</summary>
    NeedsRights,

    /// <summary>Le pilote et les droits sont là, mais aucune puce n'a répondu.</summary>
    Blocked,

    /// <summary>La lecture a échoué (bus occupé par un autre programme, par exemple) : la phrase au-dessus de la fiche dit pourquoi.</summary>
    Failed,
}

/// <summary>Jauge de sécurité d'une fiche (valeur actuelle et zones normale, élevée, dangereuse).</summary>
public sealed record GaugeInfo(string Caption, double Minimum, double Maximum, double Elevated, double Danger, double Value, string Legend)
{
    /// <summary>
    /// La légende à l'écran : un nombre ne se sépare jamais de son unité en fin de ligne, ni « ° » de « C », où Windows coupe aussi. Le signe
    /// invisible qui l'en empêche est U+2060.
    /// </summary>
    public string ShownLegend => Legend.Replace(" °C", "\u00A0°\u2060C", StringComparison.Ordinal);

    /// <summary>La légende pour le lecteur d'écran, sans signe invisible au milieu de « °C ».</summary>
    public string SpokenLegend => Legend;
}

/// <summary>
/// Capacité passée de la batterie sur la carte « Batterie » : rien n'est lu avant le clic. Le relevé s'affiche sur la carte, avec
/// une courbe sans couleur de seuil, ou « non lu » au moindre écart dans le rapport de Windows.
/// </summary>
public sealed class BatteryHistoryViewModel(Func<Task<BatteryHistoryResult>> read, bool severalBatteries) : ObservableObject
{
    private IReadOnlyList<string> _lines = [];
    private IReadOnlyList<int> _curve = [];
    private IReadOnlyList<int> _marks = [];

    public override string ToString() => T("Capacité passée de la batterie");

    public ICommand ReadCommand => field ??= new AsyncCommand(ReadAsync);

    /// <summary>Le relevé, ou la raison pour laquelle il n'y en a pas ; vide avant le clic.</summary>
    public IReadOnlyList<string> Lines
    {
        get => _lines;
        private set
        {
            if (SetProperty(ref _lines, value))
            {
                OnPropertyChanged(nameof(HasLines));
            }
        }
    }

    public bool HasLines => Lines.Count > 0;

    /// <summary>Courbe en % de la capacité d'origine ; vide s'il y a moins de deux relevés.</summary>
    public IReadOnlyList<int> Curve
    {
        get => _curve;
        private set
        {
            if (SetProperty(ref _curve, value))
            {
                OnPropertyChanged(nameof(HasCurve));
            }
        }
    }

    public bool HasCurve => Curve.Count > 1;

    /// <summary>Repères de la courbe : les changements de batterie signalés par Windows.</summary>
    public IReadOnlyList<int> Marks
    {
        get => _marks;
        private set => SetProperty(ref _marks, value);
    }

    internal async Task ReadAsync()
    {
        var result = await read();
        if (result.History is not { } history)
        {
            Curve = [];
            Marks = [];
            Lines = [result.Refusal ?? T("Non lu : le rapport de Windows n'a pas pu être lu, ou son contenu n'est pas celui que MAUS connaît.")];
            return;
        }

        Marks = history.CurveChanges;
        Curve = history.Curve;
        Lines = severalBatteries && history.Points.Count > 0
            ? [.. history.Describe(), T("Ce PC a plusieurs batteries : cet historique de Windows ne les distingue pas.")]
            : history.Describe();
    }
}

/// <summary>Fiche d'un composant dans « Mon PC ».</summary>
public sealed class ComponentCardViewModel
{
    public override string ToString() => Title;

    public ComponentCardViewModel(string letter, string title, string subtitle, IReadOnlyList<InfoLine> lines, string? searchReference, Action<string> search, GaugeInfo? gauge = null, (string Label, Func<Task> Run)? action = null, BatteryHistoryViewModel? history = null, IReadOnlyList<string>? guide = null, GpuTuningViewModel? tuning = null)
    {
        Guide = guide ?? [];
        Tuning = tuning;
        History = history;
        ActionLabel = action?.Label;
        ActionCommand = new AsyncCommand(action?.Run ?? (() => Task.CompletedTask));
        Letter = letter;
        Title = title;
        Subtitle = subtitle;
        Lines = lines;
        Gauge = gauge;
        HasSearch = searchReference is not null;
        SearchCommand = new AsyncCommand(() =>
        {
            if (searchReference is not null)
            {
                search(searchReference);
            }
        });
    }

    public string Letter { get; }

    /// <summary>
    /// Ce que montre la tuile : la lettre, ou une icône quand la lettre ne se devine pas dans toutes les langues (carte mère, écran,
    /// réseau). La lettre continue de choisir la couleur. Icônes de « Segoe Fluent Icons » (Microsoft Learn) : Component, TVMonitor et Wifi.
    /// </summary>
    public string Tile => Letter switch
    {
        "C" => "\uE950",
        "E" => "\uE7F4",
        "N" => "\uE701",
        _ => Letter,
    };

    public string Title { get; }

    public string Subtitle { get; }

    public IReadOnlyList<InfoLine> Lines { get; }

    public GaugeInfo? Gauge { get; }

    public bool HasGauge => Gauge is not null;

    public bool HasSearch { get; }

    public ICommand SearchCommand { get; }

    /// <summary>Bouton propre à cette carte (rapport de batterie de Windows), ou <c>null</c>.</summary>
    public string? ActionLabel { get; }

    public bool HasAction => ActionLabel is not null;

    public ICommand ActionCommand { get; }

    /// <summary>Capacité passée (carte « Batterie » seulement), ou <c>null</c>.</summary>
    public BatteryHistoryViewModel? History { get; }

    public bool HasHistory => History is not null;

    public string HistoryLabel { get; } = T("Capacité passée de la batterie");

    /// <summary>Guide du mode technicien (carte graphique), un paragraphe par ligne ; vide ailleurs.</summary>
    public IReadOnlyList<string> Guide { get; }

    public bool HasGuide => Guide.Count > 0;

    /// <summary>Guide de réglage (première carte graphique NVIDIA ou AMD, 1.0.2), ou <c>null</c>.</summary>
    public GpuTuningViewModel? Tuning { get; }

    public bool HasTuning => Tuning is not null;

    /// <summary>Lettre des cartes de barrettes de mémoire.</summary>
    internal const string MemoryLetter = "R";

    /// <summary>Lettre des cartes de batterie.</summary>
    internal const string BatteryLetter = "B";

    /// <summary>Valeur absente : dite telle quelle, jamais devinée (0.8.8).</summary>
    private static string NotRead => T("non lu");

    /// <param name="spd">Puces SPD lues par PawnIO, ou <c>null</c> si elles ne sont pas lisibles (la raison est dans <paramref name="access"/>).</param>
    /// <param name="details">Windows, écrans, réseau, son et emplacements mémoire, ou <c>null</c> s'ils n'ont pas été lus.</param>
    /// <param name="batteryReport">Ouvre le rapport de batterie de Windows (bouton de la carte « Batterie »).</param>
    /// <param name="batteryHistory">Lit la capacité passée dans le rapport de Windows (bouton de la première carte « Batterie » : l'historique vaut pour tout le PC).</param>
    /// <param name="technician">
    /// Mode technicien (0.8.8) : puces des barrettes et profils XMP / EXPO, limites de puissance de la carte graphique comparées à
    /// la référence publiée, et le guide sur la limite de puissance.
    /// </param>
    /// <param name="access">Ce qui manque pour lire les puces SPD, quand <paramref name="spd"/> est <c>null</c>.</param>
    /// <param name="hasBattery">Windows annonce une batterie, qui n'est pas un onduleur : sans fiche dans <paramref name="inventory"/>, la carte le dit.</param>
    public static IReadOnlyList<ComponentCardViewModel> From(HardwareInventory inventory, SafetyLimits limits, Action<string> search, IReadOnlyList<SpdModule>? spd = null, MachineDetails? details = null, DateTime? now = null, Func<Task>? batteryReport = null, Func<Task<BatteryHistoryResult>>? batteryHistory = null, bool technician = false, SpdAccess access = SpdAccess.NeedsDriver, bool hasBattery = false)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(limits);

        var cards = new List<ComponentCardViewModel>();
        if (details is not null)
        {
            cards.Add(SystemCard(details.System, now ?? DateTime.Now));
        }

        cards.Add(CpuCard(inventory.Cpu, limits, details, search));
        cards.Add(BoardCard(inventory, details, search));
        var partNumbers = inventory.Memory.Select(m => m.PartNumber).ToList();
        for (var index = 0; index < inventory.Memory.Count; index++)
        {
            var chip = spd is null ? null : MemoryDetails.MatchModule(spd, partNumbers, index);
            cards.Add(MemoryCard(inventory.Memory[index], chip, spd is null ? access : null, limits, search, technician));
        }

        // Les guides une seule fois, sur la première carte NVIDIA ou AMD : ils valent pour toutes. Celui du réglage, pour tous (1.0.2),
        // cherche une vraie carte : une puce graphique intégrée au processeur ne se règle pas ainsi.
        var tunable = inventory.Gpus.Where(g => g.Info.Vendor is Maus.Core.Hardware.HardwareVendor.Nvidia or Maus.Core.Hardware.HardwareVendor.Amd).ToList();
        var guideCard = technician ? tunable.FirstOrDefault() : null;
        var tuningCard = tunable.FirstOrDefault(g => !g.Info.IsIntegrated);
        cards.AddRange(inventory.Gpus.Select(gpu => GpuCard(gpu, search, technician, ReferenceEquals(gpu, guideCard), ReferenceEquals(gpu, tuningCard))));

        foreach (var display in details?.Displays ?? [])
        {
            cards.Add(DisplayCard(display, search));
        }

        cards.AddRange(inventory.Disks.Select(disk => DiskCard(disk, search)));
        var historyRead = batteryHistory is null ? null : new BatteryHistoryViewModel(batteryHistory, inventory.Batteries.Count > 1);
        cards.AddRange(inventory.Batteries.Select((battery, index) => BatteryCard(battery, search, batteryReport, index == 0 ? historyRead : null)));
        if (inventory.Batteries.Count == 0 && hasBattery)
        {
            cards.Add(new ComponentCardViewModel(BatteryLetter, T("Batterie"), T("Windows annonce une batterie, mais sa capacité n'a pas pu être lue."), [], null, search, action: ReportAction(batteryReport), history: historyRead));
        }

        if (details is { Network.Count: > 0 })
        {
            var connected = details.Network.FirstOrDefault(a => a.Connected);
            cards.Add(new ComponentCardViewModel("N", T("Réseau"), connected?.Description ?? T("Aucune carte réseau connectée"),
                details.Network.Select(a => new InfoLine(a.Description, NetworkState(a))).ToList(), null, search));
        }

        if (details is { Audio.Count: > 0 })
        {
            cards.Add(new ComponentCardViewModel("S", T("Son"), Plural(details.Audio.Count, T("{0} périphérique audio"), T("{0} périphériques audio")),
                details.Audio.Select(d => new InfoLine(d.Name, d.Manufacturer ?? "—")).ToList(), null, search));
        }

        return cards;
    }

    private static ComponentCardViewModel CpuCard(CpuIdentity cpu, SafetyLimits limits, MachineDetails? details, Action<string> search)
    {
        var cpuLimit = limits.ForCpu(cpu.Name);
        return new ComponentCardViewModel("P", T("Processeur"), cpu.Name,
        [
            new(T("Cœurs / threads"), $"{cpu.Cores} / {cpu.Threads}"),
            new(T("Fréquence de base"), cpu.BaseClockMhz > 0 ? $"{cpu.BaseClockMhz} MHz" : "—"),
            new(T("Cache L2 / L3"), $"{Kb(cpu.L2CacheKb)} / {Kb(cpu.L3CacheKb)}"),
            new(T("Signature"), cpu.Signature ?? "—"),
            new(T("Microcode"), details?.Microcode ?? "—"),
            new(T("Instructions"), cpu.InstructionSets.Count == 0 ? "—" : string.Join(", ", cpu.InstructionSets)),
            new(T("Architecture hybride"), cpu.Hybrid ? T("oui") : T("non")),
            new(T("Température maximale prévue"), cpuLimit is null ? T("non répertoriée") : $"{cpuLimit.MaxC} °C"),
        ], cpu.Name, search);
    }

    private static ComponentCardViewModel BoardCard(HardwareInventory inventory, MachineDetails? details, Action<string> search)
    {
        return new ComponentCardViewModel("C", T("Carte mère et BIOS"), $"{inventory.Board.Manufacturer} {inventory.Board.Product}".Trim(),
        [
            new(T("Fabricant du BIOS"), inventory.Board.BiosVendor ?? "—"),
            new(T("Version du BIOS"), inventory.Board.BiosVersion ?? "—"),
            new(T("Date du BIOS"), inventory.Board.BiosDate?.ToString("d", Culture) ?? "—"),
            new(T("Barrettes de mémoire"), inventory.Memory.Count == 0
                ? NotRead
                : T("{0} · {1} au total", inventory.Memory.Count, Gb(inventory.Memory.Sum(m => m.CapacityBytes)))),
            .. SlotLines(details?.Slots, inventory.Memory.Count),
        ], inventory.Board.Product is { } board ? $"{inventory.Board.Manufacturer} {board}" : null, search);
    }

    /// <summary>
    /// Barrette de mémoire (0.8.8). Pour tous : marque, référence, type de barrette, rangs, vitesses et tensions, lus par Windows
    /// sans droits et dits « selon le BIOS » (ou « puce SPD » quand PawnIO l'a lue). En mode technicien : fabricant et révision
    /// des puces (code brut de la puce SPD, jamais un nom commercial sans source du fabricant) et profils XMP / EXPO.
    /// </summary>
    private static ComponentCardViewModel MemoryCard(MemoryModuleInfo module, SpdModule? chip, SpdAccess? missing, SafetyLimits limits, Action<string> search, bool technician)
    {
        var limit = limits.ForMemory(module.Generation);
        var gauge = module.ConfiguredMillivolts is { } mv && limit is not null
            ? limit.DangerAboveMv is { } danger
                ? new GaugeInfo(T("Tension déclarée par le BIOS"), limit.NominalMv - 200, danger + 150, limit.ElevatedAboveMv, danger, mv,
                    T("{0} · élevée au-delà de {1} · maximum absolu {2}", V(mv), V(limit.ElevatedAboveMv), V(danger)))
                : new GaugeInfo(T("Tension déclarée par le BIOS"), limit.NominalMv - 200, limit.ElevatedAboveMv + 150, limit.ElevatedAboveMv, limit.ElevatedAboveMv + 150, mv,
                    T("{0} · élevée au-delà de {1}", V(mv), V(limit.ElevatedAboveMv)))
            : null;
        var lines = new List<InfoLine>
        {
            new(T("Marque et référence (selon le BIOS)"), string.Join(" · ", new[] { module.Manufacturer, module.PartNumber }.Where(s => s is not null)) is { Length: > 0 } brand ? brand : NotRead),
            new(T("Type de barrette"), ModuleKind(module, chip)),
            new(T("Rangs"), RankText(module, chip)),
            new(T("Vitesse (selon le BIOS)"), module.RatedSpeedMts is { } rated && rated == module.ConfiguredSpeedMts
                ? T("{0}, annoncée et appliquée", Mts(rated))
                : T("annoncée {0} · appliquée {1}", Mts(module.RatedSpeedMts), Mts(module.ConfiguredSpeedMts))),
            new(T("Tension déclarée (min / max)"), module.MinMillivolts is null ? NotRead : $"{V(module.MinMillivolts.Value)} / {(module.MaxMillivolts is { } max ? V(max) : NotRead)}"),
        };
        if (technician)
        {
            lines.Add(new(T("Fabricant des puces (puce SPD)"), chip?.DramManufacturer ?? missing switch
            {
                SpdAccess.NeedsDriver => T("non lu : il faut le pilote PawnIO et les droits administrateur"),
                SpdAccess.NeedsRights => T("non lu : il faut les droits administrateur"),
                SpdAccess.Blocked => T("non lu : la carte mère bloque peut-être l'accès"),
                SpdAccess.Failed => T("non lu : la lecture des puces a échoué"),
                _ => NotRead,
            }));
            lines.Add(new(T("Révision des puces (code SPD)"), chip?.DramStepping is { } stepping ? T("0x{0:X2} (code brut, sans nom commercial)", stepping) : NotRead));
            lines.AddRange(ProfileLines(chip, missing));
        }

        return new ComponentCardViewModel(MemoryLetter, T("Mémoire vive · {0}", module.SlotText),
            $"{Gb(module.CapacityBytes)} {module.TypeText ?? T("type non lu")} · {module.Manufacturer ?? T("marque non lue")}",
            lines, module.PartNumber, search, gauge);
    }

    /// <summary>Type de barrette : celui de la puce SPD s'il est lu (UDIMM, CUDIMM, RDIMM…), sinon le format déclaré par le BIOS.</summary>
    private static string ModuleKind(MemoryModuleInfo module, SpdModule? chip) =>
        chip is { ModuleType.Length: > 0 } ? T("{0} (puce SPD)", chip.ModuleType)
        : module.FormFactor is { } form ? T("{0} (selon le BIOS)", form)
        : NotRead;

    /// <summary>Rangs : ceux de la puce SPD s'ils sont lus, sinon ceux que déclare le BIOS.</summary>
    private static string RankText(MemoryModuleInfo module, SpdModule? chip) =>
        chip is { FirstPageOnly: false, Ranks: > 0 } ? T("{0} (puce SPD)", Ranks(chip.Ranks))
        : module.Ranks is { } ranks ? T("{0} (selon le BIOS)", Ranks(ranks))
        : NotRead;

    private static string Ranks(int count) => count switch
    {
        1 => T("1 rang, souvent dit « simple face »"),
        2 => T("2 rangs, souvent dit « double face »"),
        _ => T("{0} rangs", count),
    };

    private static string Mts(int? speed) => speed is { } value ? value.ToString(CultureInfo.InvariantCulture) + "\u00A0MT/s" : NotRead;

    private static string Watts(double? watts) => watts is { } value ? value.ToString("0", Culture) + " W" : NotRead;

    /// <summary>
    /// Carte graphique (0.8.8). Pour tous : mémoire vidéo, pilote, version du BIOS de la carte (NVML, sinon la valeur que le pilote
    /// inscrit dans le registre) et limite de puissance appliquée (NVIDIA seulement : pas de lecture sûre et sans droits ailleurs).
    /// En mode technicien, à la place de cette limite : limites par défaut, appliquée et maximale, et la maximale comparée à la puissance de référence publiée
    /// par NVIDIA (catalogue <c>gpu-reference-power.json</c>). Rien n'est réglé : lecture seule.
    /// </summary>
    private static ComponentCardViewModel GpuCard(GpuIdentity gpu, Action<string> search, bool technician, bool guide, bool tuning)
    {
        var nvidia = gpu.Nvidia;
        var lines = new List<InfoLine>
        {
            new(T("Mémoire vidéo"), gpu.MemoryBytes is { } vram ? Gb(vram) : NotRead),
            new(T("Pilote"), gpu.Info.DriverVersion ?? NotRead),
            new(T("Date du pilote"), gpu.Info.DriverDate?.ToString("d", Culture) ?? NotRead),
            new(T("Version du BIOS de la carte"), nvidia?.VbiosVersion is { Length: > 0 } vbios ? vbios
                : gpu.BiosString is { } bios ? T("{0} (selon le pilote)", bios)
                : NotRead),
        };
        if (technician)
        {
            lines.AddRange(PowerLines(gpu));
        }
        else
        {
            lines.Add(new(T("Limite de puissance appliquée"), nvidia is null
                ? T("non lue : MAUS ne sait la lire que sur une carte NVIDIA")
                : Watts(nvidia.PowerLimitWatts)));
        }

        GaugeInfo? gauge = null;
        if (nvidia is not null)
        {
            lines.Add(new(T("Fréquence max (GPU / mémoire)"), $"{nvidia.MaxGraphicsClockMhz?.ToString(CultureInfo.InvariantCulture) ?? "—"} / {nvidia.MaxMemoryClockMhz?.ToString(CultureInfo.InvariantCulture) ?? "—"} MHz"));
            var link = nvidia is { PcieGeneration: null, PcieWidth: null }
                ? NotRead
                : T("Gen {0} sur {1} · {2} lignes sur {3}", OrUnknown(nvidia.PcieGeneration), OrUnknown(nvidia.PcieMaxGeneration), OrUnknown(nvidia.PcieWidth), OrUnknown(nvidia.PcieMaxWidth));
            lines.Add(new(T("Lien PCIe"), nvidia.PcieGeneration < nvidia.PcieMaxGeneration
                ? T("{0} (« Gen » sous son maximum : peut être normal au repos, pour économiser l'énergie)", link)
                : link));
            if (nvidia.TemperatureC is { } t && nvidia.SlowdownTemperatureC is { } slow)
            {
                var shutdown = nvidia.ShutdownTemperatureC ?? slow + 5;
                gauge = new GaugeInfo(T("Température"), 20, shutdown + 5, slow - 10, slow, t,
                    (nvidia.ShutdownTemperatureC is null ? T("{0} °C · ralentit à {1} °C", t, slow) : T("{0} °C · ralentit à {1} °C · s'éteint à {2} °C", t, slow, shutdown)) + " · " + Ui.GaugeOrangeZone(slow - 10));
            }
        }

        // Œuf de Pâques (demande du porteur, 27/10/2026) : la Radeon VII (Vega 20, 2019) est sa carte préférée.
        if (IsRadeonVii(gpu.Info.Name))
        {
            lines.Add(new(T("Le saviez-vous ?"), T("La Radeon VII est la carte graphique préférée du créateur de MAUS. Bon choix !")));
        }

        return new ComponentCardViewModel("G", T("Carte graphique"), gpu.Info.Name, lines, gpu.Info.Name, search, gauge, guide: guide ? PowerGuide : null,
            tuning: tuning ? new GpuTuningViewModel(gpu.Info.Vendor) : null);
    }

    /// <summary>
    /// Mode technicien : limites de puissance, puis la maximale comparée à la puissance de référence publiée par NVIDIA. Au-delà du
    /// seuil choisi par MAUS (+50 %, décision du porteur du 25/11/2026), une phrase neutre : MAUS ne dit jamais que le BIOS est
    /// modifié, car certaines cartes d'usine haut de gamme dépassent elles aussi ce seuil.
    /// </summary>
    internal static IEnumerable<InfoLine> PowerLines(GpuIdentity gpu)
    {
        if (gpu.Nvidia is not { } nvidia)
        {
            yield return new(T("Limites de puissance (par défaut / appliquée / maximale)"), T("non lues : MAUS ne sait les lire que sur une carte NVIDIA"));
            yield break;
        }

        yield return new(T("Limites de puissance (par défaut / appliquée / maximale)"),
            $"{Watts(nvidia.DefaultPowerLimitWatts)} / {Watts(nvidia.PowerLimitWatts)} / {Watts(nvidia.MaxPowerLimitWatts)}");
        var name = nvidia.Name is { Length: > 0 } nvml ? nvml : gpu.Info.Name;
        if ((GpuPowerReference.Find(name) ?? GpuPowerReference.Find(gpu.Info.Name)) is not { } reference)
        {
            yield return new(T("Puissance de référence (NVIDIA)"), T("puce absente du catalogue de MAUS : pas de comparaison"));
            yield break;
        }

        yield return new(T("Puissance de référence (NVIDIA)"), T("{0} W, d'après la page officielle de NVIDIA lue le {1}", reference.Watts, Date(reference.CheckedOn)));
        if (GpuPowerReference.Compare(reference.Model, nvidia.MaxPowerLimitWatts) is not { } comparison)
        {
            yield return new(T("Limite maximale comparée à la référence"), T("non comparée : limite maximale non lue"));
            yield break;
        }

        yield return new(T("Limite maximale comparée à la référence"), comparison.Marked
            ? T("{0} : nettement au-dessus de la référence. C'est le cas de certaines cartes d'usine haut de gamme comme d'un BIOS modifié ; MAUS ne peut pas savoir lequel.", Percent(comparison.Percent))
            : T("{0} par rapport à la référence", Percent(comparison.Percent)));
        yield return new(T("Seuil"), T("au-delà de +{0} %, MAUS le signale : seuil choisi par MAUS, pas une norme", comparison.ThresholdPercent));
        yield return new(T("Source"), reference.Source);
    }

    private static string Percent(int percent) => T("{0} %", (percent > 0 ? "+" : string.Empty) + percent.ToString(Culture));

    /// <summary>Un nombre au milieu d'une mesure : « ? » s'il n'est pas lu.</summary>
    private static string OrUnknown(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "?";

    private static string Date(string isoDate) =>
        DateTime.TryParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date.ToString("d", Culture) : isoDate;

    /// <summary>
    /// Guide du mode technicien (décisions du porteur du 25/11/2026) : sans lien ni nom d'outil, sans chiffre sans source. Ce que
    /// relever la limite apporte et n'apporte pas, les températures d'abord, de petits paliers, les tests, la mémoire vidéo (EDC :
    /// Micron, guide de conception GDDR6 TN-ED-04, somme de contrôle de 8 bits par lecture ou écriture, toujours envoyée de la
    /// mémoire au contrôleur), la tension abaissée, et l'usure sans alarmisme.
    /// </summary>
    internal static IReadOnlyList<string> PowerGuide =>
    [
        T("Pour les personnes averties. MAUS lit la limite de puissance et la version du BIOS de la carte : il ne les modifie jamais, ne lit ni ne réécrit le BIOS, et ne propose aucun outil pour le faire. Un réglage se fait avec l'outil du fabricant de la carte, dans ce que son BIOS permet."),
        T("Ce que cela apporte : la limite plafonne ce que la carte peut consommer. La relever seule n'apporte souvent rien, car la carte reste bridée par sa température et sa tension. Quand il existe, le gain est en général faible : mesurez-le plutôt que de le supposer."),
        T("Les températures d'abord : regardez-les en pleine charge (page En direct ou fenêtre de surveillance). Une carte déjà chaude ralentit pour se protéger, et une limite plus haute la fait chauffer davantage. La chaleur est le vrai sujet."),
        T("Par petits paliers : relevez la limite d'un petit pas à la fois, et testez après chaque pas."),
        T("Tester : d'abord une charge maximale courte, en surveillant les températures (attention : une charge maximale continue fait chauffer la carte et son alimentation bien plus qu'un jeu ; arrêtez au moindre doute), puis la stabilité sur la durée, avec le benchmark de MAUS ou vos jeux habituels."),
        T("Mémoire vidéo : la mémoire GDDR6 accompagne chaque transfert d'une somme de contrôle (EDC) qu'elle renvoie à la carte (Micron, guide de conception GDDR6). Poussée trop loin, elle peut donc rester stable en apparence tout en refaisant des transferts, ce qui peut faire baisser les performances sans aucun message d'erreur. Comparez vos scores avant et après, pas seulement l'absence de plantage."),
        T("Abaisser la tension, à fréquence égale, peut apporter davantage : moins de chaleur, donc une carte qui garde mieux sa fréquence. Même méthode : petits pas, puis tests de stabilité."),
        T("Usure : sur les cartes récentes, le fabricant fixe la tension maximale, et relever la limite de puissance ne permet pas de la dépasser : peu de marge, mais aussi peu de risque. Aucune durée de vie chiffrée n'est publiée pour une carte réglée ainsi ; la chaleur reste ce qui compte le plus. Avec les années, un réglage stable peut ne plus l'être : refaites un test de stabilité de temps en temps."),
    ];

    /// <summary>AMD Radeon VII (« Radeon VII », « Radeon(TM) VII »), mais pas une Radeon Pro VII ni une autre carte.</summary>
    internal static bool IsRadeonVii(string? name) =>
        name is not null && System.Text.RegularExpressions.Regex.IsMatch(name, @"Radeon(\(TM\)|™)?\s+VII\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        && !name.Contains("Pro", StringComparison.OrdinalIgnoreCase);

    private static ComponentCardViewModel DiskCard(DiskIdentity disk, Action<string> search)
    {
        return new ComponentCardViewModel("D", T("Disque"), disk.Model,
        [
            new(T("Type"), $"{disk.Media ?? "?"} · {disk.Bus ?? "?"}"),
            new(T("Capacité"), disk.SizeBytes is { } size ? Gb(size) : "—"),
            new(T("Température"), disk.TemperatureC is { } c ? $"{c} °C" : "—"),
            new(T("Usure"), disk.Media == "HDD" ? T("sans objet pour un disque dur") : disk.WearText ?? "—"),
            new(T("Heures de fonctionnement"), disk.PowerOnHours?.ToString("N0", Culture) ?? "—"),
            new(T("Micrologiciel"), disk.Firmware ?? "—"),
        ], disk.Model, search);
    }

    /// <summary>
    /// Carte « Batterie » : capacité restante sans couleurs de seuil (aucun seuil d'usure général n'est publié pour les PC),
    /// cycles de charge, capacité passée lue sur un clic, et le rapport de batterie de Windows.
    /// </summary>
    private static ComponentCardViewModel BatteryCard(BatteryIdentity battery, Action<string> search, Func<Task>? batteryReport, BatteryHistoryViewModel? history)
    {
        return new ComponentCardViewModel(BatteryLetter, T("Batterie"), $"{battery.Manufacturer} {battery.Name}".Trim(),
        [
            new(T("Capacité restante"), battery.HealthPercent is { } health ? T("{0} % de la capacité d'origine", health) : "—"),
            new(T("Capacité d'origine / actuelle"), $"{battery.DesignCapacityMwh?.ToString("N0", Culture) ?? "—"} / {battery.FullChargeCapacityMwh?.ToString("N0", Culture) ?? "—"} mWh"),
            new(T("Cycles de charge"), battery.CycleCount?.ToString("N0", Culture) ?? T("non communiqué par la batterie")),
            new(T("Tension"), battery.VoltageMv is { } mv ? V(mv) : "—"),
        ], battery.Name, search, action: ReportAction(batteryReport), history: history);
    }

    private static (string Label, Func<Task> Run)? ReportAction(Func<Task>? batteryReport) =>
        batteryReport is null ? null : (T("Rapport de batterie de Windows"), batteryReport);

    /// <summary>Carte « Windows et ce PC » : modèle, version, installation, démarrage, UEFI, Secure Boot et TPM.</summary>
    private static ComponentCardViewModel SystemCard(SystemIdentity system, DateTime now)
    {
        var windows = system.Windows;
        var model = string.Join(' ', new[] { system.Manufacturer, system.Model }.Where(s => s is not null));
        return new ComponentCardViewModel("W", T("Windows et ce PC"), $"{windows.ProductName} {windows.DisplayVersion}".Trim(),
        [
            new(T("Modèle"), model.Length > 0 ? model : T("non renseigné par le fabricant")),
            new(T("Type"), system.FormFactor switch
            {
                Maus.Core.Hardware.FormFactor.Laptop => T("PC portable"),
                Maus.Core.Hardware.FormFactor.Desktop => T("PC fixe"),
                _ => "—",
            }),
            new(T("Version de Windows"), T("{0} · build {1}", windows.DisplayVersion, windows.FullBuild)),
            new(T("Architecture"), system.Architecture ?? "—"),

            // InstallDate peut changer lors d'une mise à niveau majeure de Windows (souvent constaté, non documenté par Microsoft) :
            // d'où le libellé prudent « installé ou mis à niveau ».
            new(T("Installé ou mis à niveau le"), system.InstalledOn?.ToString("d", Culture) ?? "—"),
            new(T("Dernier démarrage complet"), system.BootedAt is { } boot ? T("{0} (il y a {1})", boot.ToString("g", Culture), Duration(now - boot)) : "—"),

            // Démarrage rapide : l'arrêt met en veille prolongée la session du noyau, le compteur continue (Microsoft Learn,
            // « Distinguishing Fast Startup from Wake-from-Hibernation »).
            new(T("À savoir"), T("un arrêt avec le démarrage rapide de Windows n'est pas un redémarrage complet")),
            new(T("Mode de démarrage"), system.Firmware switch
            {
                FirmwareKind.Uefi => "UEFI",
                FirmwareKind.LegacyBios => T("BIOS hérité (CSM)"),
                _ => "—",
            }),
            new(T("Démarrage sécurisé (Secure Boot)"), system.SecureBoot switch
            {
                true => T("activé"),
                false => T("désactivé"),
                null => T("non publié par Windows"),
            }),
            new(T("Puce TPM"), Tpm(system)),
        ], null, _ => { });
    }

    private static string Tpm(SystemIdentity system)
    {
        if (system.Tpm is not { } tpm)
        {
            return system.TpmNeedsAdministrator ? T("lisible avec « Toutes les fonctionnalités », en haut de la fenêtre")
                : system.TpmUnread ? T("non lue")
                : T("Windows n'en montre aucune (absente, ou coupée dans le BIOS)");
        }

        var parts = new List<string> { tpm.SpecVersion is { } spec ? T("version {0}", spec) : T("version inconnue") };
        if (tpm.Manufacturer is { } maker)
        {
            parts.Add(maker);
        }

        parts.Add(tpm.Enabled == false ? T("désactivée") : tpm.Activated == false ? T("non activée") : T("active"));
        return string.Join(" · ", parts);
    }

    private static IEnumerable<InfoLine> SlotLines(MemorySlots? slots, int used)
    {
        if (slots?.Total is { } total)
        {
            yield return new(T("Emplacements mémoire"), T("{0} utilisés sur {1}", used, total));
        }

        if (slots?.MaxCapacityBytes is { } max)
        {
            yield return new(T("Mémoire maximale (déclarée par le BIOS)"), Gb(max));
        }
    }

    private static ComponentCardViewModel DisplayCard(DisplayIdentity display, Action<string> search)
    {
        var size = $"{display.Width} × {display.Height}";
        // Mode « préféré » affiché seulement s'il dépasse le mode actuel : plus petit, il est incohérent (pilote) ou virtuel (DSR).
        if (display.NativeWidth is { } nativeWidth && display.NativeHeight is { } nativeHeight && (long)nativeWidth * nativeHeight > (long)display.Width * display.Height)
        {
            size = T("{0} (native : {1} × {2})", size, nativeWidth, nativeHeight);
        }

        var lines = new List<InfoLine>
        {
            new(T("Définition"), size),
            new(T("Fréquence"), display.RefreshHz is { } hz ? hz.ToString("0.##", Culture) + " Hz" : "—"),
            new(T("Connecteur"), display.Connector),
            new(T("Carte graphique"), display.Adapter ?? "—"),
            new("HDR", display.HdrActive == true ? T("activé") : display.HdrSupported == true ? T("pris en charge, désactivé") : display.HdrSupported == false ? T("non pris en charge") : "—"),
        };
        if (display.BitsPerColor is { } bits)
        {
            lines.Add(new(T("Couleurs"), T("{0} bits par couleur", bits)));
        }

        return new ComponentCardViewModel("E", T("Écran"), display.Name, lines, display.Name, search);
    }

    private static string NetworkState(NetworkAdapterIdentity adapter)
    {
        var kind = adapter.Kind switch
        {
            NetworkKind.Ethernet => T("câble (Ethernet)"),
            NetworkKind.WiFi => "Wi-Fi",
            _ => T("autre"),
        };
        if (!adapter.Connected)
        {
            return T("{0} · non connecté", kind);
        }

        return adapter.LinkSpeedBitsPerSecond is { } bits
            ? T("{0} · connecté · {1}", kind, bits >= 1_000_000_000 ? (bits / 1e9).ToString("0.#", Culture) + " Gbit/s" : (bits / 1e6).ToString("0.#", Culture) + " Mbit/s")
            : T("{0} · connecté", kind);
    }

    /// <summary>Durée lisible : « 3 j 4 h », « 2 h 15 min » ou « 12 min ».</summary>
    private static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            return "—";
        }

        return span.TotalDays >= 1 ? T("{0} j {1} h", (int)span.TotalDays, span.Hours)
            : span.TotalHours >= 1 ? T("{0} h {1} min", (int)span.TotalHours, span.Minutes)
            : T("{0} min", span.Minutes);
    }

    /// <summary>La fiche entière en texte, pour la coller dans un message d'aide ou un signalement.</summary>
    public static string ToText(IEnumerable<ComponentCardViewModel> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);

        var text = new System.Text.StringBuilder();
        foreach (var card in cards)
        {
            text.Append(T("{0} : {1}", card.Title, card.Subtitle)).AppendLine();
            foreach (var line in card.Lines)
            {
                text.Append("  - ").Append(T("{0} : {1}", line.Label, line.Value)).AppendLine();
            }

            if (card.Gauge is { } gauge)
            {
                text.Append("  - ").Append(T("{0} : {1}", gauge.Caption, gauge.Legend)).AppendLine();
            }

            text.AppendLine();
        }

        return text.ToString().TrimEnd();
    }

    private static string Kb(int? kb) => kb is null or 0 ? "—" : kb >= 1024 ? T("{0:0.#} Mo", kb / 1024.0) : T("{0} Ko", kb);

    private static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.# ", Culture) + T("Go");

    private static string V(int millivolts) => (millivolts / 1000.0).ToString("0.00 V", Culture);

    /// <summary>Profils XMP / EXPO de la barrette (vitesse, timings principaux, tension), lus dans sa puce SPD.</summary>
    private static IEnumerable<InfoLine> ProfileLines(SpdModule? module, SpdAccess? missing)
    {
        if (missing is { } access)
        {
            return [new(T("Profils XMP / EXPO"), access switch
            {
                SpdAccess.NeedsRights => T("lisibles avec les droits administrateur, dans l'onglet Mémoire"),
                SpdAccess.Blocked => T("non lus : la carte mère bloque peut-être l'accès"),
                SpdAccess.Failed => T("non lus : la lecture des puces a échoué"),
                _ => T("lisibles avec le pilote PawnIO et les droits administrateur, dans l'onglet Mémoire"),
            })];
        }

        if (module is null)
        {
            return [new(T("Profils XMP / EXPO"), T("puce SPD non lue pour cette barrette"))];
        }

        var profiles = module.Profiles.Where(p => p.Kind != ProfileKind.Jedec).ToList();
        if (profiles.Count == 0)
        {
            var jedec = module.Profiles.Where(p => p.Kind == ProfileKind.Jedec).MaxBy(p => p.SpeedMts);

            // Ces profils sont plus loin dans la puce que ce que le BIOS laisse lire : ils peuvent exister.
            if (module.FirstPageOnly)
            {
                return [new(T("Profils XMP / EXPO"), jedec is null ? T("non lus : le BIOS protège la puce") : T("non lus : le BIOS protège la puce · standard JEDEC {0}", MemoryDetails.ProfileSummary(jedec)))];
            }

            return [new(T("Profils XMP / EXPO"), jedec is null ? T("aucun") : T("aucun · standard JEDEC {0}", MemoryDetails.ProfileSummary(jedec)))];
        }

        return profiles.Select(p => new InfoLine(MemoryDetails.ProfileName(p), MemoryDetails.ProfileSummary(p)));
    }
}
