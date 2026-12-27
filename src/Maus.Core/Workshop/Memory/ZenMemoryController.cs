using System.Buffers.Binary;
using System.Globalization;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop.Memory;

/// <summary>Lecture d'un registre du processeur AMD par le réseau interne SMN (pilote PawnIO requis).</summary>
public interface ISmnReader
{
    uint Read(uint address);
}

/// <summary>Table de télémétrie (« PM table ») du microcontrôleur de gestion d'énergie AMD (SMU).</summary>
public interface IPmTableReader
{
    /// <summary>Version de la table, ou <c>null</c> si elle est illisible.</summary>
    uint? Version();

    /// <summary>Les <paramref name="size"/> premiers octets de la table, fraîchement mise à jour.</summary>
    byte[] Read(int size);
}

/// <summary>Réglages du contrôleur mémoire qui ne sont pas des durées. BGS et BGS Alt n'existent qu'en DDR4 : <c>null</c> en DDR5.</summary>
public sealed record ControllerSettings(bool GearDownMode, bool Command2T, bool PowerDown, bool? BankGroupSwap, bool? BankGroupSwapAlt, string RefreshMode);

/// <summary>Un timing que les canaux n'ont pas tous pareil : ses valeurs, dans l'ordre de <see cref="LiveMemoryTimings.Channels"/>.</summary>
public sealed record ChannelDifference(string Key, IReadOnlyList<int?> Clocks)
{
    /// <summary>
    /// Vrai pour ce que la carte mère trouve elle-même en essayant la mémoire au démarrage : ce n'est pas un réglage, un écart n'y est donc
    /// pas une alerte (ZenTimings, SnapshotBuilder.cs, relevé le 23/12/2026, qui dit courant celui de tPHYRDL).
    /// </summary>
    public bool FoundAtStartup => Key is "tPHYRDL" or "tPHYWRL" or "tPHYWRD";
}

/// <summary>Timings réellement appliqués par le contrôleur mémoire (ceux choisis par le BIOS), lus dans ses registres.</summary>
/// <param name="ChannelsDiffer">
/// Un timing au moins n'est pas le même sur tous les canaux, sans compter tPHYRDL, tPHYWRL et tPHYWRD. Faux aussi quand les canaux n'ont pas
/// le même palier de vitesse : ils ne sont alors pas comparés.
/// </param>
/// <param name="MemoryType">Type de mémoire, s'il est connu (la LPDDR4 se lit comme la DDR4, mais ne porte pas son nom).</param>
/// <param name="SpeedLevel">Palier de vitesse lu, en DDR5 : 0 est le premier.</param>
/// <param name="SpeedLevelMixed">Le palier a changé pendant la lecture, qui a été refaite une fois, ou n'est pas le même sur tous les canaux.</param>
public sealed record LiveMemoryTimings(
    bool Ddr5,
    IReadOnlyList<int> Channels,
    double MclkMhz,
    int SpeedMts,
    IReadOnlyList<MemoryTiming> Timings,
    ControllerSettings Settings,
    bool ChannelsDiffer,
    string? MemoryType = null,
    int SpeedLevel = 0,
    bool SpeedLevelMixed = false)
{
    /// <summary>Nom affiché du type de mémoire.</summary>
    public string TypeName => MemoryType ?? (Ddr5 ? "DDR5" : "DDR4");

    /// <summary>Les timings que les canaux n'ont pas tous pareil. <see cref="Timings"/> donne ceux du premier canal.</summary>
    public IReadOnlyList<ChannelDifference> Differences { get; init; } = [];

    /// <summary>Mode Nitro de la DDR5, « RxData/TxData/CtrlLine » comme dans ZenTimings ; <c>null</c> en DDR4.</summary>
    public string? Nitro { get; init; }

    /// <summary>Mélange des adresses de banques de la DDR5, que ZenTimings appelle aussi « BGS » ; <c>null</c> en DDR4.</summary>
    public bool? BankHashing { get; init; }
}

/// <summary>Ce qu'a donné la lecture des timings : des valeurs, ou la raison de leur absence.</summary>
public enum LiveTimingsOutcome
{
    /// <summary>Timings lus.</summary>
    Read,

    /// <summary>Aucun canal reconnu.</summary>
    NoChannel,

    /// <summary>Canal reconnu, mais son horloge ou son tCL n'est pas une valeur possible.</summary>
    ImpossibleValue,
}

/// <summary>Lecture des timings. <paramref name="Live"/> n'est rempli que si <paramref name="Outcome"/> vaut <see cref="LiveTimingsOutcome.Read"/>.</summary>
public sealed record LiveTimingsReading(LiveTimingsOutcome Outcome, LiveMemoryTimings? Live);

/// <summary>Horloges et tensions du processeur liées à la mémoire, lues dans la table PM.</summary>
/// <param name="ToCheck">Disposition propre à cette version, mais que sa source publiée dit elle-même non vérifiée.</param>
public sealed record MemoryClocks(double? FclkMhz, double? UclkMhz, double? MclkMhz, double? SocVolts, double? VddpVolts, double? VddgIodVolts, double? VddgCcdVolts, uint TableVersion, bool GenericLayout, bool ToCheck = false)
{
    /// <summary>Tension VDD MISC, sur les processeurs dont la table la donne à une place connue.</summary>
    public double? VddMiscVolts { get; init; }

    /// <summary>Rapport UCLK:MCLK (« 1:1 » idéal, « 1:2 » au-delà de ce que tient le contrôleur).</summary>
    public string? UclkMode => UclkMhz is { } u && MclkMhz is { } m && m > 0
        ? Math.Abs(u - m) / m < 0.05 ? "1:1" : Math.Abs((u * 2) - m) / m < 0.05 ? "1:2" : null
        : null;

    /// <summary>UCLK nettement plus haute que MCLK : impossible en fonctionnement normal, signe d'une table PM mal interprétée.</summary>
    public bool UclkAboveMclk => UclkMhz is { } u && MclkMhz is { } m && m > 0 && u > m * 1.05;
}

/// <summary>Ce qu'a donné la table PM : des horloges, ou la raison de leur absence.</summary>
public enum PmTableOutcome
{
    /// <summary>Horloges lues.</summary>
    Read,

    /// <summary>Le processeur n'a pas donné la version de sa table.</summary>
    NoVersion,

    /// <summary>Version lue, mais MAUS n'en connaît pas la disposition.</summary>
    UnknownVersion,

    /// <summary>Version connue, mais aucune horloge valable dans la table.</summary>
    NoClock,
}

/// <summary>Lecture de la table PM. <paramref name="Clocks"/> n'est rempli que si <paramref name="Outcome"/> vaut <see cref="PmTableOutcome.Read"/>.</summary>
public sealed record PmTableReading(PmTableOutcome Outcome, uint? Version, MemoryClocks? Clocks);

/// <summary>
/// Contrôleur mémoire des processeurs AMD Ryzen (Zen 2 à Zen 5) : canaux actifs, timings primaires, secondaires et tertiaires,
/// réglages (GDM, 1T/2T, Power Down, BGS), horloges FCLK / UCLK / MCLK. Carte des registres UMC et des tables PM reprise de
/// ZenStates-Core (GPL-3.0, https://github.com/irusanov/ZenStates-Core), faits matériels vérifiés par ses utilisateurs ;
/// MAUS les relit ; la seule écriture est la commande SMU qui rafraîchit la table PM avant sa lecture
/// (<see cref="PawnIoPmTableReader"/>). Intel : voir <see cref="IntelMemoryController"/>.
/// </summary>
public static class ZenMemoryController
{
    private const int MaxChannels = 12;

    // En DDR5, le contrôleur garde un jeu de réglages par palier de vitesse de la mémoire : les registres 0x50200 à 0x502DF, répétés tous
    // les 0x100 pour les paliers 1 à 3. Le palier en cours est au registre 0x50D6C, bits 2 à 0 ; les processeurs avec graphique intégré en
    // changent avec la charge. Une seule source : ZenStates-Core, Ddr5Timings.cs (MapRegisterAddress, ReadCurrentMemPstate), relevé le
    // 22/12/2026.
    private const uint SpeedLevelRegister = 0x50D6C;
    private const uint LevelRegistersStart = 0x50200;
    private const uint LevelRegistersEnd = 0x502E0;
    private const uint LevelRegistersStride = 0x100;
    private const uint MaxSpeedLevel = 3;

    /// <param name="Ddr5High">Bit de poids fort en DDR5, s'il diffère de la DDR4.</param>
    /// <param name="Ddr4Only">Le champ n'existe pas en DDR5.</param>
    private readonly record struct Field(uint Register, string Key, TimingGroup Group, int High, int Low, int? Ddr5High = null, bool Ddr4Only = false);

    // Différences entre DDR4 et DDR5 : ZenStates-Core, DDR4Dictionary.cs, DDR5Dictionary.cs et Ddr5Timings.cs (relevé le 22/12/2026).
    // Largeurs en DDR4 recoupées le même jour avec CoreFreq (x86_64/amd_reg.h, https://github.com/cyring/CoreFreq), qui donne les mêmes.

    private static readonly Field[] Common =
    [
        new(0x50204, "tCL", TimingGroup.Primary, 5, 0),
        new(0x50204, "tRCDRD", TimingGroup.Primary, 21, 16),
        new(0x50204, "tRCDWR", TimingGroup.Primary, 29, 24),
        new(0x50208, "tRP", TimingGroup.Primary, 21, 16),
        new(0x50204, "tRAS", TimingGroup.Primary, 14, 8),
        new(0x50208, "tRC", TimingGroup.Primary, 7, 0),
        new(0x5020C, "tRRDS", TimingGroup.Secondary, 4, 0),
        new(0x5020C, "tRRDL", TimingGroup.Secondary, 12, 8),
        new(0x50210, "tFAW", TimingGroup.Secondary, 6, 0, Ddr5High: 7),
        new(0x50214, "tWTRS", TimingGroup.Secondary, 12, 8),
        new(0x50214, "tWTRL", TimingGroup.Secondary, 22, 16),
        new(0x50218, "tWR", TimingGroup.Secondary, 6, 0, Ddr5High: 7),
        new(0x5020C, "tRTP", TimingGroup.Secondary, 28, 24),
        new(0x50214, "tCWL", TimingGroup.Secondary, 5, 0),
        new(0x50220, "tRDRDSCL", TimingGroup.Tertiary, 27, 24, Ddr5High: 29),
        new(0x50224, "tWRWRSCL", TimingGroup.Tertiary, 29, 24),
        new(0x50220, "tRDRDSC", TimingGroup.Tertiary, 19, 16),
        new(0x50220, "tRDRDSD", TimingGroup.Tertiary, 11, 8),
        new(0x50220, "tRDRDDD", TimingGroup.Tertiary, 3, 0),
        new(0x50224, "tWRWRSC", TimingGroup.Tertiary, 19, 16),
        new(0x50224, "tWRWRSD", TimingGroup.Tertiary, 11, 8, Ddr5High: 13),
        new(0x50224, "tWRWRDD", TimingGroup.Tertiary, 3, 0),
        new(0x50228, "tRDWR", TimingGroup.Tertiary, 12, 8, Ddr5High: 13),
        new(0x50228, "tWRRD", TimingGroup.Tertiary, 3, 0),
        new(0x50254, "tCKE", TimingGroup.Tertiary, 28, 24),
        new(0x50254, "tXP", TimingGroup.Tertiary, 5, 0),
        new(0x50250, "tSTAG", TimingGroup.Tertiary, 23, 16, Ddr5High: 26),
        new(0x50234, "tMOD", TimingGroup.Tertiary, 13, 8),
        new(0x50234, "tMRD", TimingGroup.Tertiary, 5, 0),
        new(0x50234, "tMODPDA", TimingGroup.Tertiary, 29, 24),
        new(0x50234, "tMRDPDA", TimingGroup.Tertiary, 21, 16),
        new(0x50258, "tPHYWRD", TimingGroup.Tertiary, 26, 24),
        new(0x50258, "tPHYWRL", TimingGroup.Tertiary, 12, 8, Ddr5High: 15),
        new(0x50258, "tPHYRDL", TimingGroup.Tertiary, 21, 16, Ddr5High: 23),
        new(0x5021C, "tTRCPAGE", TimingGroup.Tertiary, 31, 20, Ddr4Only: true),
    ];

    /// <summary>Un timing que seule la DDR5 a : il reconnaît une fiche lue en DDR5.</summary>
    internal const string Ddr5OnlyKey = "tRPpb";

    private static readonly Field[] Ddr5Only =
    [
        new(0x50208, Ddr5OnlyKey, TimingGroup.Tertiary, 29, 24),
        new(0x50208, "tRCpb", TimingGroup.Tertiary, 15, 8),
        new(0x5021C, "tPPD", TimingGroup.Tertiary, 2, 0),
    ];

    /// <summary>
    /// Canaux mémoire actifs : numéro, décalage de leur bloc de registres, rangs utilisés (0 et 1 dans le premier emplacement, 2 et 3 dans le
    /// second). Un rang est utilisé si le bit 0 de son registre BaseAddr (0x50000 + 4 × rang) ou BaseAddrSec (0x50010 + 4 × rang) est à 1.
    /// ZenStates-Core (BaseDramTimings.cs), le noyau Linux (drivers/edac/amd64_edac.h et .c) et illumos (sys/amdzen/umc.h) concordent, relevé
    /// le 22/12/2026.
    /// </summary>
    public static IReadOnlyList<(int Index, uint Offset, IReadOnlyList<bool> Ranks)> Channels(ISmnReader smn)
    {
        ArgumentNullException.ThrowIfNull(smn);

        var channels = new List<(int, uint, IReadOnlyList<bool>)>();
        for (var i = 0; i < MaxChannels; i++)
        {
            var offset = (uint)i << 20;
            var disabled = ((smn.Read(offset | 0x50DF0) >> 19) & 1) != 0;
            bool[] ranks = [.. new uint[] { 0x50000, 0x50004, 0x50008, 0x5000C }.Select(r => ((smn.Read(offset | r) | smn.Read(offset | (r + 0x10))) & 1) != 0)];
            if (!disabled && ranks.Contains(true))
            {
                channels.Add((i, offset, ranks));
            }
        }

        return channels;
    }

    /// <summary>Palier de vitesse en cours d'un canal en DDR5. Un palier hors liste ou dont l'horloge est nulle n'est pas suivi : 0, le premier.</summary>
    private static uint SpeedLevelOf(ISmnReader smn, uint offset)
    {
        var level = Bits(smn.Read(offset | SpeedLevelRegister), 2, 0);
        return level is >= 1 and <= MaxSpeedLevel && Bits(smn.Read(offset | (LevelRegistersStart + (level * LevelRegistersStride))), 15, 0) != 0
            ? level
            : 0;
    }

    /// <summary>
    /// Timings du premier canal actif, au palier de vitesse en cours, ou la raison de leur absence. Si le palier change pendant la lecture,
    /// elle est refaite une fois.
    /// </summary>
    public static LiveTimingsReading ReadTimings(ISmnReader smn, bool ddr5)
    {
        ArgumentNullException.ThrowIfNull(smn);

        var channels = Channels(smn);
        if (channels.Count == 0)
        {
            return new LiveTimingsReading(LiveTimingsOutcome.NoChannel, null);
        }

        uint[] Levels() => [.. channels.Select(c => ddr5 ? SpeedLevelOf(smn, c.Offset) : 0)];
        var levels = Levels();
        var live = ReadTimings(smn, ddr5, channels, levels);
        var after = Levels();
        if (!after.SequenceEqual(levels))
        {
            live = ReadTimings(smn, ddr5, channels, after) is { } again ? again with { SpeedLevelMixed = true } : null;
        }

        return new LiveTimingsReading(live is null ? LiveTimingsOutcome.ImpossibleValue : LiveTimingsOutcome.Read, live);
    }

    /// <summary>Timings aux paliers demandés ; <c>null</c> si l'horloge ou le tCL n'est pas une valeur possible.</summary>
    private static LiveMemoryTimings? ReadTimings(ISmnReader smn, bool ddr5, IReadOnlyList<(int Index, uint Offset, IReadOnlyList<bool> Ranks)> channels, uint[] levels)
    {
        uint At(int channel, uint register) => smn.Read(channels[channel].Offset
            | (register is >= LevelRegistersStart and < LevelRegistersEnd ? register + (levels[channel] * LevelRegistersStride) : register));
        uint Reg(uint register) => At(0, register);
        var ratioRegister = Reg(0x50200);
        // Rapport × BCLK (100 MHz supposés) : DDR5 en centièmes, DDR4 en tiers.
        var mclk = ddr5 ? (double)Bits(ratioRegister, 15, 0) : Bits(ratioRegister, 6, 0) / 3.0 * 100;

        // Une latence CAS nulle n'existe pas : rien n'est affiché plutôt qu'un zéro.
        if (mclk is < 400 or > 6000 || Bits(Reg(0x50204), 5, 0) == 0)
        {
            return null;
        }

        var timings = TimingsOf(Reg, ddr5, mclk, channels[0].Ranks);

        var refresh = Reg(0x5012C);
        var fgr = Bits(refresh, 18, 16);

        // DDR4 : mêmes codes que le champ A8:A6 du registre MR3 des barrettes ; 5 et 6 passent d'un rythme à l'autre en cours de route, les
        // autres sont réservés. ZenStates-Core (Ddr4Timings.cs) et CoreFreq (x86_64/amd_reg.h, AutoRef_DDR4) concordent, relevé le 22/12/2026.
        // DDR5 : bit 1 = rafraîchissement par banque, bit 19 = rafraîchissement de toutes les banques gardé en plus (mode mixte).
        var refreshMode = ddr5
            ? (Bits(refresh, 1, 1), Bits(refresh, 19, 19)) switch
            {
                (0, _) => fgr == 0 ? "normal" : "FGR",
                (_, 0) => "per-bank",
                _ => "mixed",
            }
            : fgr switch
            {
                0 => "normal",
                1 => "FGR 2x",
                2 => "FGR 4x",
                5 => "FGR 1x/2x",
                6 => "FGR 1x/4x",
                _ => T("code {0} non reconnu", fgr),
            };

        var settings = new ControllerSettings(
            GearDownMode: Bits(ratioRegister, ddr5 ? 18 : 11, ddr5 ? 18 : 11) == 1,
            Command2T: Bits(ratioRegister, ddr5 ? 17 : 10, ddr5 ? 17 : 10) == 1,
            PowerDown: Bits(refresh, 28, 28) == 1,
            // En DDR5, ces quatre registres portent autre chose (choix des adresses, câblage des données) : rien à en dire.
            BankGroupSwap: ddr5 ? null : !(Reg(0x50050) == 0x87654321 && Reg(0x50058) == 0x87654321),
            BankGroupSwapAlt: ddr5 ? null : Bits(Reg(0x500D0), 10, 4) > 0 || Bits(Reg(0x500D4), 10, 4) > 0,
            RefreshMode: refreshMode);

        // Canaux réglés différemment : signalé plutôt que caché, timing par timing. À deux paliers de vitesse, l'écart ne dirait rien d'un réglage.
        // Un canal au tCL nul, qui n'existe pas, et un timing sans valeur ne comptent pas non plus.
        var mixed = levels.Any(l => l != levels[0]);
        var others = Enumerable.Range(1, mixed ? 0 : channels.Count - 1)
            .Select(c => Bits(At(c, 0x50204), 5, 0) == 0 ? [] : TimingsOf(register => At(c, register), ddr5, mclk, channels[c].Ranks).ToDictionary(t => t.Key, t => t.Clocks))
            .ToList();
        var differences = timings
            .Select(t => new ChannelDifference(t.Key, [t.Clocks, .. others.Select(o => o.GetValueOrDefault(t.Key))]))
            .Where(d => d.Clocks.OfType<int>().Distinct().Count() > 1)
            .ToList();
        return new LiveMemoryTimings(ddr5, channels.Select(c => c.Index).ToList(), mclk, (int)Math.Round(mclk * 2), timings, settings,
            ChannelsDiffer: differences.Any(d => !d.FoundAtStartup), SpeedLevel: (int)levels[0], SpeedLevelMixed: mixed)
        {
            Differences = differences,
            // Nitro : bits 10 à 8, 6 à 4 et 2 à 0 du registre 0x50284. Mélange des banques : bit 0 d'un des cinq registres à partir de 0x50098.
            // ZenStates-Core (Ddr5Timings.cs), relevé le 27/12/2026.
            Nitro = ddr5 && Reg(0x50284) is var nitro ? string.Create(CultureInfo.InvariantCulture, $"{Bits(nitro, 10, 8)}/{Bits(nitro, 6, 4)}/{Bits(nitro, 2, 0)}") : null,
            BankHashing = ddr5 ? Enumerable.Range(0, 5).Any(n => (Reg(0x50098 + (4 * (uint)n)) & 1) != 0) : null,
        };
    }

    /// <summary>Tous les timings d'un canal. Les nanosecondes viennent de <paramref name="mclk"/>, en MHz.</summary>
    private static List<MemoryTiming> TimingsOf(Func<uint, uint> read, bool ddr5, double mclk, IReadOnlyList<bool> usedRanks)
    {
        uint Reg(uint register) => read(register);
        var timings = new List<MemoryTiming>();
        foreach (var field in ddr5 ? Common.Where(f => !f.Ddr4Only).Concat(Ddr5Only) : Common)
        {
            var value = (int)Bits(Reg(field.Register), ddr5 ? field.Ddr5High ?? field.High : field.High, field.Low);
            timings.Add(new MemoryTiming(field.Key, field.Group, value));
        }

        // Préambules : codés à partir de zéro dans le registre.
        var preamble = Reg(0x502A4);
        var wrpre = (int)Bits(preamble, 10, 8) + 1;
        var rdpreRaw = (int)Bits(preamble, 2, 0);
        timings.Add(new MemoryTiming("tWRPRE", TimingGroup.Tertiary, wrpre));
        timings.Add(new MemoryTiming("tRDPRE", TimingGroup.Tertiary, rdpreRaw < 2 ? rdpreRaw + 1 : rdpreRaw));

        // Rafraîchissement : en DDR5, un registre par rang de barrette (rangs 0 et 1 dans le premier emplacement, 2 et 3 dans le second).
        // Celui d'un rang inutilisé peut contenir autre chose que sa valeur par défaut : le registre du premier rang utilisé fait foi,
        // et le premier registre rempli ne sert qu'à défaut (ZenStates-Core, Ddr5Timings.cs et BaseDramTimings.cs, relevé le 22/12/2026).
        uint OfFirstUsedRank(uint[] ranks, uint unset = 0) =>
            ranks.Where((v, rank) => v != 0 && usedRanks[rank]).FirstOrDefault(ranks.FirstOrDefault(v => v != 0 && v != unset));
        double Ns(int clocks) => Math.Round(clocks * 1000.0 / mclk, 1);
        if (ddr5)
        {
            var rfc = OfFirstUsedRank([Reg(0x50260), Reg(0x50264), Reg(0x50268), Reg(0x5026C)], unset: 0x00C00138);
            if (rfc != 0)
            {
                timings.Add(new MemoryTiming("tRFC", TimingGroup.Secondary, (int)Bits(rfc, 15, 0), Ns((int)Bits(rfc, 15, 0))));
                timings.Add(new MemoryTiming("tRFC2", TimingGroup.Secondary, (int)Bits(rfc, 31, 16), Ns((int)Bits(rfc, 31, 16))));
            }

            var rfcsb = (int)OfFirstUsedRank([.. new uint[] { Reg(0x502C0), Reg(0x502C4), Reg(0x502C8), Reg(0x502CC) }.Select(v => Bits(v, 10, 0))]);
            if (rfcsb != 0)
            {
                timings.Add(new MemoryTiming("tRFCsb", TimingGroup.Secondary, rfcsb, Ns(rfcsb)));
            }
        }
        else
        {
            // En DDR4, un registre par emplacement, donc pour deux rangs, choisi de la même façon (ZenStates-Core, Ddr4Timings.cs, relevé le
            // 22/12/2026).
            var (first, second) = (Reg(0x50260), Reg(0x50264));
            var rfc = OfFirstUsedRank([first, first, second, second], unset: 0x21060138);
            if (rfc != 0)
            {
                timings.Add(new MemoryTiming("tRFC", TimingGroup.Secondary, (int)Bits(rfc, 10, 0), Ns((int)Bits(rfc, 10, 0))));
                timings.Add(new MemoryTiming("tRFC2", TimingGroup.Secondary, (int)Bits(rfc, 21, 11), Ns((int)Bits(rfc, 21, 11))));
                timings.Add(new MemoryTiming("tRFC4", TimingGroup.Secondary, (int)Bits(rfc, 31, 22), Ns((int)Bits(rfc, 31, 22))));
            }
        }

        var refi = (int)Bits(Reg(0x50230), 15, 0);
        timings.Add(new MemoryTiming("tREFI", TimingGroup.Secondary, refi, Ns(refi)));
        return timings;
    }

    internal readonly record struct PmLayout(uint Version, int Size, int Fclk, int Uclk, int Mclk, int Soc, int Vddp, int VddgIod, int VddgCcd, bool ToCheck = false)
    {
        /// <summary>
        /// VDD MISC : 0x14 octets après la tension SoC, dans toutes les tables Zen 4 et Zen 5 de bureau et de Threadripper (ZenStates-Core,
        /// PowerTable.cs, relevé le 27/12/2026). -1 : absente ou inconnue.
        /// </summary>
        public int VddMisc => Soc >= 0 && ((Version >> 16) is 0x54 or 0x5C or 0x62 or 0x73 || Version is 0x000400 or 0x000620) ? Soc + 0x14 : -1;
    }

    // version, taille, FCLK, UCLK, MCLK, VDDCR_SOC, VDDP, VDDG IOD, VDDG CCD (-1 = absent). Source : ZenStates-Core, PowerTable.cs.
    internal static readonly PmLayout[] Layouts =
    [
        // Zen 2 (Matisse)
        new(0x240802, 0x7E0, 0xBC, 0xC4, 0xC8, 0xB0, 0x1F0, 0x1F4, -1),
        new(0x240902, 0x514, 0xBC, 0xC4, 0xC8, 0xB0, 0x1F0, 0x1F4, -1),
        new(0x240003, 0x18AC, 0xB0, 0xB8, 0xBC, 0xA4, 0x1E4, 0x1E8, -1),
        new(0x240503, 0xD7C, 0xC0, 0xC8, 0xCC, 0xB4, 0x1F4, 0x1F8, -1),
        new(0x240603, 0xAB0, 0xC0, 0xC8, 0xCC, 0xB4, 0x1F4, 0x1F8, -1),
        new(0x240703, 0x7E4, 0xC0, 0xC8, 0xCC, 0xB4, 0x1F4, 0x1F8, -1),
        new(0x240803, 0x7E4, 0xC0, 0xC8, 0xCC, 0xB4, 0x1F4, 0x1F8, -1),
        new(0x240903, 0x518, 0xC0, 0xC8, 0xCC, 0xB4, 0x1F4, 0x1F8, -1),
        new(0x000200, 0x7E4, 0xB0, 0xB8, 0xBC, 0xA4, 0x1E4, 0x1E8, -1),
        new(0x000202, 0x7E4, 0xBC, 0xC4, 0xC8, 0xB0, 0x1F0, 0x1F4, -1),
        new(0x000203, 0x7E4, 0xC0, 0xC8, 0xCC, 0xB4, 0x1F4, 0x1F8, -1),

        // Zen 2 Threadripper (Castle Peak)
        new(0x2D0008, 0x1AB0, 0xBC, 0xC4, 0xC8, 0xB0, 0x220, 0x224, -1),
        new(0x2D0803, 0x894, 0xBC, 0xC4, 0xC8, 0xB0, 0x220, 0x224, -1),
        new(0x2D0903, 0x7E4, 0xBC, 0xC4, 0xC8, 0xB0, 0x220, 0x224, -1),

        // Zen 3 (Vermeer)
        new(0x380005, 0x1BB0, 0xC0, 0xC8, 0xCC, 0xB4, 0x224, 0x228, 0x22C),
        new(0x380505, 0xF30, 0xC0, 0xC8, 0xCC, 0xB4, 0x224, 0x228, 0x22C),
        new(0x380605, 0xC10, 0xC0, 0xC8, 0xCC, 0xB4, 0x224, 0x228, 0x22C),
        new(0x380705, 0x8F0, 0xC0, 0xC8, 0xCC, 0xB4, 0x224, 0x228, 0x22C),
        new(0x380804, 0x8A4, 0xC0, 0xC8, 0xCC, 0xB4, 0x224, 0x228, 0x22C),
        new(0x380805, 0x8F0, 0xC0, 0xC8, 0xCC, 0xB4, 0x224, 0x228, 0x22C),
        new(0x380904, 0x5A4, 0xC0, 0xC8, 0xCC, 0xB4, 0x224, 0x228, 0x22C),
        new(0x380905, 0x5D0, 0xC0, 0xC8, 0xCC, 0xB4, 0x224, 0x228, 0x22C),
        new(0x000300, 0x948, 0xC0, 0xC8, 0xCC, 0xB4, 0x224, 0x228, 0x22C),

        // Zen 4 Threadripper (Storm Peak), relevées le 23/12/2026. La source dit la disposition « x03 » vérifiée avec 8 octets de plus, sur
        // un 7985WX (0x5C0203), mais garde l'ancienne pour 0x5C0003 et 0x5C0103 : ces deux-là sont affichées « à vérifier ».
        new(0x5C0002, 0x1E3C, 0x194, 0x1A8, 0x1BC, 0x120, -1, -1, -1),
        new(0x5C0003, 0x1E48, 0x194, 0x1A8, 0x1BC, 0x120, -1, -1, -1, ToCheck: true),
        new(0x5C0102, 0x1A14, 0x194, 0x1A8, 0x1BC, 0x120, -1, -1, -1),
        new(0x5C0103, 0x1A20, 0x194, 0x1A8, 0x1BC, 0x120, -1, -1, -1, ToCheck: true),
        new(0x5C0202, 0x15EC, 0x194, 0x1A8, 0x1BC, 0x120, -1, -1, -1),
        new(0x5C0203, 0x15F8, 0x19C, 0x1B0, 0x1C4, 0x128, -1, -1, -1),
        new(0x5C0302, 0xD9C, 0x194, 0x1A8, 0x1BC, 0x120, -1, -1, -1),
        new(0x5C0303, 0xDA8, 0x19C, 0x1B0, 0x1C4, 0x128, -1, -1, -1),
        new(0x5C0402, 0x974, 0x19C, 0x1B0, 0x1C4, 0x128, -1, -1, -1),
        new(0x5C0403, 0x980, 0x19C, 0x1B0, 0x1C4, 0x128, -1, -1, -1),

        // Zen 5 Threadripper (Shimada Peak), relevées le 23/12/2026.
        new(0x730204, 0xB1C, 0x20C, 0x21C, 0x22C, 0x1A4, 0x5CC, 0x714, 0x71C),
        new(0x730404, 0x1004, 0x20C, 0x21C, 0x22C, 0x1A4, 0x5CC, 0x714, 0x71C),
        new(0x730604, 0x14EC, 0x20C, 0x21C, 0x22C, 0x1A4, 0x5CC, 0x714, 0x71C),
        new(0x730804, 0x19D4, 0x20C, 0x21C, 0x22C, 0x1A4, 0x5CC, 0x714, 0x71C),
        new(0x730A04, 0x1EBC, 0x20C, 0x21C, 0x22C, 0x1A4, 0x5CC, 0x714, 0x71C),
        new(0x730C04, 0x23A4, 0x20C, 0x21C, 0x22C, 0x1A4, 0x5CC, 0x714, 0x71C),
        new(0x730E04, 0x288C, 0x20C, 0x21C, 0x22C, 0x1A4, 0x5CC, 0x714, 0x71C),
        new(0x731004, 0x2D74, 0x20C, 0x21C, 0x22C, 0x1A4, 0x5CC, 0x714, 0x71C),

        // APU Zen 1 et Zen+ (Raven Ridge, Picasso) : ZenStates-Core, ryzen_monitor_ng et TuxTimings concordent pour 0x1E0004. 0x1E0001 et
        // 0x1E0002 : ZenStates-Core seulement, relevé le 23/12/2026.
        new(0x1E0001, 0x570, 0x460, 0x464, 0x468, 0x10C, 0xF8, -1, -1),
        new(0x1E0002, 0x580, 0x474, 0x478, 0x47C, 0x10C, 0xF8, -1, -1),
        new(0x1E0004, 0x2A4, 0x298, 0x29C, 0x2A0, 0x104, 0xF0, -1, -1),

        // APU Zen 2 (Renoir) et Zen 3 (Cezanne). Versions 0x370000 à 0x370002 retirées : ZenStates-Core et RyzenAdj
        // placent FCLK et MCLK à des endroits différents ; la disposition générique (« à vérifier ») s'applique.
        new(0x370003, 0x8C8, 0x5CC, 0x5D0, 0x5D4, 0x198, 0x844, -1, -1),
        new(0x370004, 0x8C8, 0x5CC, 0x5D0, 0x5D4, 0x198, 0x844, -1, -1),
        new(0x370005, 0x8C0, 0x5E8, 0x5EC, 0x5F0, 0x198, 0x86C, -1, -1),
        new(0x400001, 0x8D0, 0x624, 0x628, 0x62C, 0x19C, 0x89C, -1, -1),
        new(0x400002, 0x8D0, 0x63C, 0x640, 0x644, 0x19C, 0x8B4, -1, -1),
        new(0x400003, 0x944, 0x660, 0x664, 0x668, 0x19C, 0x8D0, -1, -1),
        new(0x400004, 0x944, 0x664, 0x668, 0x66C, 0x19C, 0x8D4, -1, -1),
        new(0x400005, 0x944, 0x664, 0x668, 0x66C, 0x19C, 0x8D4, -1, -1),
        new(0x450004, 0xAA4, 0x664, 0x668, 0x66C, 0x19C, 0x8D4, -1, -1),
        new(0x450005, 0xAB0, 0x6B0, 0x6B4, 0x6B8, 0x1C8, 0x8D4, -1, -1),

        // Zen 4 (Raphael, AM5). 0x540000 à 0x540003 et 0x540100 à 0x540103 : relevées le 22/12/2026 dans ZenStates-Core, qui a changé
        // leurs positions et les dit non vérifiées ; elles sont donc affichées « à vérifier ».
        new(0x540100, 0x618, 0xCC, 0xDC, 0xEC, 0x84, 0x3C4, -1, -1, ToCheck: true),
        new(0x540101, 0x61C, 0xCC, 0xDC, 0xEC, 0x84, 0x3C4, -1, -1, ToCheck: true),
        new(0x540102, 0x66C, 0x100, 0x110, 0x120, 0xB8, 0x3F8, -1, -1, ToCheck: true),
        new(0x540103, 0x68C, 0x100, 0x110, 0x120, 0xB8, 0x3F8, -1, -1, ToCheck: true),
        new(0x540104, 0x6A8, 0x118, 0x128, 0x138, 0xD0, 0x430, -1, -1),
        new(0x540105, 0x6B4, 0x118, 0x128, 0x138, 0xD0, 0x430, -1, -1),
        new(0x540108, 0x6BC, 0x118, 0x128, 0x138, 0xD0, 0x430, -1, -1),
        new(0x540000, 0x828, 0xCC, 0xDC, 0xEC, 0x84, 0x3C4, -1, -1, ToCheck: true),
        new(0x540001, 0x82C, 0xCC, 0xDC, 0xEC, 0x84, 0x3C4, -1, -1, ToCheck: true),
        new(0x540002, 0x87C, 0x100, 0x110, 0x120, 0xB8, 0x3F8, -1, -1, ToCheck: true),
        new(0x540003, 0x89C, 0x100, 0x110, 0x120, 0xB8, 0x3F8, -1, -1, ToCheck: true),
        new(0x540004, 0x8BC, 0x118, 0x128, 0x138, 0xD0, 0x430, -1, -1),
        new(0x540005, 0x8C8, 0x118, 0x128, 0x138, 0xD0, 0x430, -1, -1),
        new(0x540208, 0x8D0, 0x11C, 0x12C, 0x13C, 0xD4, 0x434, -1, -1),
        new(0x000400, 0x948, 0x118, 0x128, 0x138, 0xD0, 0x430, -1, -1),

        // APU Zen 4 (Phoenix, Hawk Point) : horloges seulement. 0x4C0001 à 0x4C0007, relevées le 23/12/2026 : la source les dit non
        // vérifiées, et ne sait pas si sa position de la tension SoC est celle de la tension mesurée ou demandée ; « à vérifier ».
        new(0x4C0001, 0xB18, 0x174, 0x184, 0x194, -1, -1, -1, -1, ToCheck: true),
        new(0x4C0003, 0xB18, 0x174, 0x184, 0x194, -1, -1, -1, -1, ToCheck: true),
        new(0x4C0004, 0xB1C, 0x174, 0x184, 0x194, -1, -1, -1, -1, ToCheck: true),
        new(0x4C0005, 0xAF8, 0x174, 0x184, 0x194, -1, -1, -1, -1, ToCheck: true),
        new(0x4C0006, 0xAFC, 0x174, 0x184, 0x194, -1, -1, -1, -1, ToCheck: true),
        new(0x4C0007, 0xB00, 0x174, 0x184, 0x194, -1, -1, -1, -1, ToCheck: true),
        new(0x4C0008, 0xAF0, 0x164, 0x174, 0x184, -1, -1, -1, -1),
        new(0x4C0009, 0xB00, 0x164, 0x174, 0x184, -1, -1, -1, -1),

        // APU Zen 5 (Strix Point, Krackan Point), relevées le 23/12/2026. Les positions de Krackan Point viennent d'un seul relevé
        // (0x650005) et la source les dit candidates, recopiées pour les versions voisines ; elles sont donc affichées « à vérifier ».
        new(0x5D0008, 0xD54, 0x4E0, 0x4E4, 0x4EC, -1, -1, -1, -1),
        new(0x5D0009, 0xD58, 0x4E0, 0x4E4, 0x4EC, -1, -1, -1, -1),
        new(0x5D000A, 0xD60, 0x4E0, 0x4E4, 0x4EC, -1, -1, -1, -1),
        new(0x5D000B, 0xD60, 0x4E0, 0x4E4, 0x4EC, -1, -1, -1, -1),
        new(0x650004, 0xB74, 0x4C8, 0x4CC, 0x4D0, 0x74, -1, -1, -1, ToCheck: true),
        new(0x650005, 0xB78, 0x4C8, 0x4CC, 0x4D0, 0x74, -1, -1, -1, ToCheck: true),
        new(0x650006, 0xB80, 0x4C8, 0x4CC, 0x4D0, 0x74, -1, -1, -1, ToCheck: true),
        new(0x650007, 0xB80, 0x4C8, 0x4CC, 0x4D0, 0x74, -1, -1, -1, ToCheck: true),
        new(0x650008, 0xB80, 0x4C8, 0x4CC, 0x4D0, 0x74, -1, -1, -1, ToCheck: true),

        // Zen 5 (Granite Ridge, AM5). 0x621101 et 0x621201 : relevées le 23/12/2026 dans ZenStates-Core, qui recopie la disposition des
        // versions voisines et la dit non vérifiée ; elles sont donc affichées « à vérifier ».
        new(0x620105, 0x724, 0x11C, 0x12C, 0x13C, 0xD8, 0x434, 0x40C, 0x414),
        new(0x620205, 0x994, 0x11C, 0x12C, 0x13C, 0xD8, 0x434, 0x40C, 0x414),
        new(0x621101, 0x724, 0x11C, 0x12C, 0x13C, 0xD8, 0x434, 0x40C, 0x414, ToCheck: true),
        new(0x621102, 0x724, 0x11C, 0x12C, 0x13C, 0xD8, 0x434, 0x40C, 0x414),
        new(0x621201, 0x994, 0x11C, 0x12C, 0x13C, 0xD8, 0x434, 0x40C, 0x414, ToCheck: true),
        new(0x621202, 0x994, 0x11C, 0x12C, 0x13C, 0xD8, 0x434, 0x40C, 0x414),
        new(0x000620, 0x994, 0x11C, 0x12C, 0x13C, 0xD8, 0x434, -1, -1),
    ];

    /// <summary>Fin du dernier champ utile de toutes les dispositions connues, en octets.</summary>
    internal static int LastLayoutByte => Layouts.Max(l => new[] { l.Fclk, l.Uclk, l.Mclk, l.Soc, l.Vddp, l.VddgIod, l.VddgCcd }.Max()) + sizeof(float);

    /// <summary>Disposition de la table PM pour cette version : exacte, sinon celle de la famille (marquée « générique »).</summary>
    internal static (PmLayout Layout, bool Generic)? LayoutFor(uint version)
    {
        if (Layouts.FirstOrDefault(l => l.Version == version) is { Size: > 0 } exact)
        {
            return (exact, false);
        }

        uint? generic = (version >> 16) switch
        {
            0x24 => (version & 0x7) switch { 0 => 0x000200, 1 or 2 or 4 => 0x000202, _ => 0x000203 },
            0x38 => 0x000300,
            0x37 => 0x370005,
            0x1E => 0x1E0004,
            0x40 or 0x45 => 0x400005,
            0x54 => 0x000400,
            0x62 => 0x000620,
            _ => null,
        };
        return generic is { } g && Layouts.FirstOrDefault(l => l.Version == g) is { Size: > 0 } layout ? (layout, true) : null;
    }

    /// <summary>FCLK, UCLK, MCLK et tensions SoC / VDDP / VDDG, ou la raison de leur absence.</summary>
    public static PmTableReading ReadClocks(IPmTableReader pm)
    {
        ArgumentNullException.ThrowIfNull(pm);

        if (pm.Version() is not ({ } version and not 0))
        {
            return new PmTableReading(PmTableOutcome.NoVersion, null, null);
        }

        if (LayoutFor(version) is not { } found)
        {
            return new PmTableReading(PmTableOutcome.UnknownVersion, version, null);
        }

        var (layout, generic) = found;
        var table = pm.Read(layout.Size);
        double? Float(int offset, double min, double max)
        {
            if (offset < 0 || offset + 4 > table.Length)
            {
                return null;
            }

            var value = BinaryPrimitives.ReadSingleLittleEndian(table.AsSpan(offset, 4));
            return float.IsFinite(value) && value >= min && value <= max ? Math.Round(value, 3) : null;
        }

        var clocks = new MemoryClocks(
            Float(layout.Fclk, 300, 4000),
            Float(layout.Uclk, 300, 5000),
            Float(layout.Mclk, 300, 5000),
            Float(layout.Soc, 0.5, 1.6),
            Float(layout.Vddp, 0.5, 1.6),
            Float(layout.VddgIod, 0.5, 1.6),
            Float(layout.VddgCcd, 0.5, 1.6),
            version,
            generic,
            layout.ToCheck)
        {
            VddMiscVolts = Float(layout.VddMisc, 0.5, 1.6),
        };
        return clocks.FclkMhz is null && clocks.MclkMhz is null
            ? new PmTableReading(PmTableOutcome.NoClock, version, null)
            : new PmTableReading(PmTableOutcome.Read, version, clocks);
    }

    internal static uint Bits(uint value, int high, int low) => (value >> low) & (uint)((1L << (high - low + 1)) - 1);
}
