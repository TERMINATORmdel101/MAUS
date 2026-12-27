using Maus.App.Appearance;
using Maus.Core.Workshop.Memory;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Une colonne du tableau de la fiche Mémoire : un ou plusieurs blocs, l'un sous l'autre.</summary>
public sealed record MemoryColumnViewModel(IReadOnlyList<TimingBlockViewModel> Blocks)
{
    public override string ToString() => string.Join(", ", Blocks.Select(b => b.Title));
}

/// <summary>
/// Tableau de la fiche Mémoire (1.0.1) : le PC, l'essentiel sur une ligne, puis les horloges, les réglages, les tensions et tous les timings
/// en colonnes, pour tout voir d'un coup d'œil comme dans ZenTimings. Une valeur que MAUS n'a pas lue n'a pas de ligne.
/// </summary>
public sealed class MemoryPanelViewModel
{
    private MemoryPanelViewModel(string pc, string headline, string remarks, IReadOnlyList<MemoryColumnViewModel> columns)
    {
        Pc = pc;
        Headline = headline;
        Remarks = remarks;
        Columns = columns;
    }

    public string Pc { get; }

    public bool HasPc => Pc.Length > 0;

    public string Headline { get; }

    public string Remarks { get; }

    public bool HasRemarks => Remarks.Length > 0;

    public IReadOnlyList<MemoryColumnViewModel> Columns { get; }

    public override string ToString() => Headline;

    /// <summary><c>null</c> quand ni les horloges ni les timings n'ont pu être lus.</summary>
    public static MemoryPanelViewModel? From(MemoryDetailReport report, MemoryPcIdentity? pc)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.Intel is { } intel)
        {
            return new MemoryPanelViewModel(PcLine(pc), MemoryDetails.IntelClocks(intel),
                MemoryDetails.IntelSettings(intel)
                    + (intel.ChannelsDiffer ? Environment.NewLine + T("Attention : les canaux n'ont pas tous les mêmes timings ; ceux du premier canal sont affichés.") : string.Empty),
                Arrange(null, group => SharedRcdRp(intel, intel.Timings.Where(t => t.Group == group)), report.Modules));
        }

        if (report.Live is null && report.Clocks is null)
        {
            return null;
        }

        var live = report.Live;
        var first = new MemoryColumnViewModel([
            new TimingBlockViewModel(T("Horloges et réglages"), Settings(report).ToList()) { Tone = Tone.Blue },
            .. Voltages(report.Clocks).ToList() is { Count: > 0 } voltages ? [new TimingBlockViewModel(T("Tensions du processeur"), voltages) { Tone = Tone.Rose }] : Array.Empty<TimingBlockViewModel>(),
        ]);
        return new MemoryPanelViewModel(PcLine(pc), live is null ? T("Horloges du processeur") : Summary(live),
            live is null ? string.Empty : MemoryDetails.ChannelDifferences(live) ?? string.Empty,
            Arrange(first, group => live?.Timings.Where(t => t.Group == group) ?? [], report.Modules));
    }

    /// <summary>Primaires et secondaires dans une colonne ; les tertiaires, bien plus nombreux, dans deux, sous les barrettes.</summary>
    private static List<MemoryColumnViewModel> Arrange(MemoryColumnViewModel? first, Func<TimingGroup, IEnumerable<MemoryTiming>> timingsOf, IReadOnlyList<SpdModule> modules)
    {
        static TimingBlockViewModel Block(string title, IEnumerable<MemoryTiming> timings, Tone tone) => new(title, null, timings) { Tone = tone };

        var columns = new List<MemoryColumnViewModel>();
        if (first is not null)
        {
            columns.Add(first);
        }

        var main = new[] { TimingGroup.Primary, TimingGroup.Secondary }
            .Select(group => Block(MemoryDetails.GroupName(group), timingsOf(group), group == TimingGroup.Primary ? Tone.Mint : Tone.Sand))
            .Where(block => block.Rows.Count > 0)
            .ToList();
        if (main.Count > 0)
        {
            columns.Add(new MemoryColumnViewModel(main));
        }

        var tertiary = timingsOf(TimingGroup.Tertiary).ToList();
        var half = (tertiary.Count + 1) / 2;
        var sides = new[]
        {
            (Title: MemoryDetails.GroupName(TimingGroup.Tertiary), Timings: tertiary.Take(half)),
            (Title: T("Tertiaires (suite)"), Timings: tertiary.Skip(half)),
        };
        for (var side = 0; side < sides.Length; side++)
        {
            List<TimingBlockViewModel> blocks =
            [
                .. modules.Where((_, i) => i % 2 == side).Select(m => new TimingBlockViewModel(T("Barrette {0}", m.Slot + 1), Module(m).ToList()) { Tone = Tone.Aqua }),
                Block(sides[side].Title, sides[side].Timings, Tone.Lilac),
            ];
            blocks.RemoveAll(b => b.Rows.Count == 0);
            if (blocks.Count > 0)
            {
                columns.Add(new MemoryColumnViewModel(blocks));
            }
        }

        return columns;
    }

    private static string PcLine(MemoryPcIdentity? pc) => pc is null ? string.Empty : string.Join(" · ", new[]
    {
        pc.Processor,
        pc.Board,
        pc.BiosVersion is { } bios ? T("BIOS {0}", bios) : null,
        pc.AgesaVersion is { } agesa ? "AGESA " + agesa : null,
    }.OfType<string>());

    /// <summary>« DDR5-6400 · 28-37-33-49 · 1T ».</summary>
    private static string Summary(LiveMemoryTimings live)
    {
        string Clocks(string key) => live.Timings.FirstOrDefault(t => t.Key == key)?.Clocks?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?";
        return $"{live.TypeName}-{live.SpeedMts} · {Clocks("tCL")}-{Clocks("tRCDRD")}-{Clocks("tRP")}-{Clocks("tRAS")} · {(live.Settings.Command2T ? "2T" : "1T")}";
    }

    private static IEnumerable<TimingRowViewModel> Settings(MemoryDetailReport report)
    {
        var (live, clocks) = (report.Live, report.Clocks);
        if (report.Modules.Count > 0 && report.Modules.All(m => !m.FirstPageOnly && m.CapacityBytes > 0))
        {
            yield return new(T("Capacité"), T("{0:0.#} Go", report.Modules.Sum(m => m.CapacityBytes) / (1024.0 * 1024 * 1024)));
        }

        if (clocks?.MclkMhz is { } mclk)
        {
            yield return new("MCLK", MemoryDetails.Mhz(mclk), T("Horloge de la mémoire : la moitié de la vitesse en MT/s."));
        }
        else if (live is not null)
        {
            yield return new("MCLK", MemoryDetails.Mhz(live.MclkMhz), T("MCLK {0:0} MHz (d'après le coefficient du contrôleur, BCLK de 100 MHz supposée)", live.MclkMhz));
        }

        if (clocks?.UclkMhz is { } uclk)
        {
            yield return new("UCLK", MemoryDetails.Mhz(uclk), T("Horloge du contrôleur mémoire, dans le processeur."));
        }

        if (clocks?.FclkMhz is { } fclk)
        {
            yield return new("FCLK", MemoryDetails.Mhz(fclk), T("Horloge de l'Infinity Fabric, qui relie les parties du processeur entre elles."));
        }

        if (clocks?.UclkMode is { } mode)
        {
            yield return new("UCLK:MCLK", mode, T("Rapport entre l'horloge du contrôleur et celle de la mémoire. En 1:2, le contrôleur tourne à la moitié de la vitesse de la mémoire."));
        }

        if (live is null)
        {
            yield break;
        }

        var settings = live.Settings;
        yield return new(T("Canaux"), string.Join(", ", live.Channels.Select(c => (char)('A' + c))));
        yield return new("GDM", MemoryDetails.OnOff(settings.GearDownMode), T("Gear Down Mode : la mémoire reçoit ses commandes à un rythme deux fois plus lent, pour plus de stabilité."));
        yield return new(T("Commande"), settings.Command2T ? "2T" : "1T", T("Command Rate : nombre de cycles laissés à une commande pour arriver (1T ou 2T)."));
        yield return new("Power Down", MemoryDetails.OnOff(settings.PowerDown), T("Mise en veille de la mémoire entre deux accès : elle consomme moins, mais met un peu de temps à se réveiller."));
        if (settings.BankGroupSwap is { } swap)
        {
            yield return new("BGS", MemoryDetails.OnOff(swap), T("Bank Group Swap : répartit les accès entre les groupes de banques."));
        }

        if (settings.BankGroupSwapAlt is { } alternate)
        {
            yield return new("BGS Alt", MemoryDetails.OnOff(alternate));
        }

        if (live.BankHashing is { } hashing)
        {
            yield return new("Bank hashing", MemoryDetails.OnOff(hashing), T("Mélange des adresses de banques de la DDR5, pour répartir les accès. ZenTimings l'appelle « BGS »."));
        }

        if (live.Nitro is { } nitro)
        {
            yield return new("Nitro", nitro, T("Mode Nitro de la DDR5 : réglages RxData / TxData / CtrlLine entre le contrôleur et ses circuits d'entrée et de sortie."));
        }

        yield return new(T("Rafraîchissement"), settings.RefreshMode);
    }

    /// <summary>Une barrette : sa marque, ses puces et ce qu'elles valent, sa température et ses tensions.</summary>
    private static IEnumerable<TimingRowViewModel> Module(SpdModule module)
    {
        if (module.ModuleManufacturer is { } brand)
        {
            yield return new(T("Marque"), brand, module.PartNumber.Length > 0 ? module.PartNumber : null);
        }

        if (!module.FirstPageOnly && module.CapacityBytes > 0)
        {
            yield return new(T("Capacité"), module.CapacityText, module.Organization);
        }

        if (module.DramManufacturer is { } maker)
        {
            yield return new(T("Puces"), maker, T("Fabricant des puces soudées sur la barrette : souvent différent de la marque de la barrette."));
            yield return new(T("Type de puce"), (DramChip.Die(module) is { } die ? $"{die}-die · " : string.Empty) + T("{0} Gbit", module.DieDensityGbit),
                T("Révision et taille des puces, telles que le fabricant de la barrette les a écrites dans sa puce SPD."));
            var known = DramChip.Known(module);
            yield return new(T("Qualité"), DramChipCatalog.GradeName(known?.Grade ?? DramGrade.Unrated),
                (known is { Grade: not DramGrade.Unrated } ? KnownChipRow.Origin(known) : T("MAUS n'a pas d'essai publié de cette puce : il ne la note pas au jugé."))
                    + " " + T("Deux barrettes du même modèle peuvent se comporter différemment."));
        }

        if (module.TemperatureC is { } celsius)
        {
            yield return new(T("Température"), celsius.ToString("0.0#", Culture) + " °C", T("Donnée par le capteur de la barrette au moment de la lecture."));
        }

        if (module.Supply is { } supply)
        {
            yield return Rail("VDD", supply.Vdd, T("Tension des puces de mémoire : celle qui est réglée dans la barrette. La tension mesurée peut différer un peu."));
            yield return Rail("VDDQ", supply.Vddq, T("Tension des entrées et sorties des puces, réglée dans la barrette."));
            yield return Rail("VPP", supply.Vpp, T("Tension qui ouvre les lignes de la mémoire, réglée dans la barrette."));
        }
    }

    private static TimingRowViewModel Rail(string key, SupplyRail rail, string hint) => new(key, MemoryDetails.RailText(rail, Culture),
        rail.OrVolts is null ? hint : hint + " " + T("Le code lu a deux sens selon la barrette, et rien ne permet à MAUS de trancher."));

    private static IEnumerable<TimingRowViewModel> Voltages(MemoryClocks? clocks)
    {
        string Volts(double value) => MemoryDetails.VoltsIn(value, Culture);
        if (clocks?.SocVolts is { } soc)
        {
            yield return new("VSOC", Volts(soc), T("Tension de la partie du processeur qui contient le contrôleur mémoire."));
        }

        if (clocks?.VddpVolts is { } vddp)
        {
            yield return new("CLDO VDDP", Volts(vddp), T("Tension des circuits d'entrée et de sortie de la mémoire, dans le processeur."));
        }

        if (clocks?.VddgIodVolts is { } iod)
        {
            yield return new("VDDG IOD", Volts(iod), T("Tension de l'Infinity Fabric, côté puce d'entrées-sorties."));
        }

        if (clocks?.VddgCcdVolts is { } ccd)
        {
            yield return new("VDDG CCD", Volts(ccd), T("Tension de l'Infinity Fabric, côté cœurs du processeur."));
        }

        if (clocks?.VddMiscVolts is { } misc)
        {
            yield return new("VDD MISC", Volts(misc), T("Tension des circuits annexes du processeur, fournie par la carte mère."));
        }
    }

    /// <summary>Contrôleur qui n'a qu'une valeur pour tRCD et tRP : une seule ligne « tRCD / tRP » plutôt que deux.</summary>
    private static IEnumerable<MemoryTiming> SharedRcdRp(IntelMemoryReport report, IEnumerable<MemoryTiming> timings)
    {
        foreach (var timing in timings)
        {
            if (!report.RcdRpShared)
            {
                yield return timing;
            }
            else if (timing.Key == "tRCD")
            {
                yield return timing with { Key = "tRCD / tRP" };
            }
            else if (timing.Key != "tRP")
            {
                yield return timing;
            }
        }
    }
}
