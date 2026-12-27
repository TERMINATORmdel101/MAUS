using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop.Memory;

/// <summary>Ce que vaut une puce de mémoire réglée à la main, de la meilleure à la moins bonne.</summary>
public enum DramGrade
{
    Excellent,
    VeryGood,
    Good,
    Average,
    Modest,
    Poor,

    /// <summary>Aucun essai publié assez solide : MAUS le dit au lieu de noter au jugé.</summary>
    Unrated,
}

/// <summary>Une puce connue. <paramref name="Result"/> : vitesse, timings et tension relevés par la source ; vide quand elle ne les donne pas.</summary>
public sealed record DramChipEntry(string MemoryType, string Maker, int Gbit, string Die, DramGrade Grade, string Result, string Source)
{
    public string Name => string.Join(' ', new[] { Maker, T("{0} Gbit", Gbit), Die }.Where(part => part.Length > 0));
}

/// <summary>
/// Les puces DDR3, DDR4 et DDR5 dont des essais ont été publiés (demande du porteur, 27/12/2026). Une ligne = une puce, sa note et ce que la
/// source a mesuré ; aucun chiffre ne vient de MAUS. Les résultats dépendent aussi du processeur, de la carte mère et de l'exemplaire.
/// <list type="bullet">
/// <item>DDR4 : les notes reprennent les six rangs (S, A, B, C, D, F) du guide MemTestHelper ; hors de ce guide, l'avis du wiki de r/overclocking.</item>
/// <item>DDR5 : ces sources ne donnent pas de rangs, MAUS les déduit. Excellente : 7400 MT/s et plus. Très bonne : 7000, ou des timings aussi
/// serrés que les meilleures. Bonne : 7000 et plus, timings larges. Moyenne : 6400 à 6800. Modeste : moins, ou nettement derrière les autres.</item>
/// <item>DDR3 : déduites aussi. Excellente : retenue pour les records sur plusieurs plateformes. Très bonne : sur une seule, ou 2800 MT/s à
/// CL11 ou moins. Bonne : 2400 à CL10 ou moins, des timings très serrés plus bas, ou 3000 et plus. Moyenne : 2133 à 2400 plus larges, ou 2000 à
/// CL8 ou CL9. Modeste : en dessous. Mauvaise : pas plus de 1600, à CL9 ou plus, ou même pas 1600. La Hynix 4 Gbit MFR monte plus haut que
/// toutes, avec de moins bons timings : « bonne ».</item>
/// <item>Un avis nettement négatif du testeur fait descendre d'un rang. Quand deux sources se contredisent, MAUS garde la moins bonne note.</item>
/// </list>
/// Relevé le 27/12/2026 : Igor's Lab (essais DDR5), TechPowerUp et Tom's Hardware (Hynix 24 Gbit), MemTestHelper « DDR4 OC Guide », wiki
/// « ram » de r/overclocking (pages ddr3 et ddr4) « DDR3 IC thread » de TaPaKaH sur XtremeSystems,
/// « Ultimate DDR3 Guide » 4.0.0 d'Eden, catalogue « KITS 5.01 » (révisions DDR5 en vente), fiches de Micron et de
/// Nanya, codes de puces Micron (copie publiée par cturvey sur GitHub, « micronbgacodes ») et liste DDR3 d'i4memory (existence).
/// Rien n'y est recopié mot à mot.
/// La lettre « H » de la Hynix 8 Gbit est celle que les barrettes écrivent ; Igor's Lab doute que ce soit le vrai nom de la puce.
/// </summary>
public static class DramChipCatalog
{
    private const string IgorsLab = "Igor's Lab";
    private const string Press = "TechPowerUp, Tom's Hardware";
    private const string MemTestHelper = "MemTestHelper";
    private const string OverclockingWiki = "r/overclocking";
    private const string XtremeSystems = "XtremeSystems";
    private const string EdenGuide = "Ultimate DDR3 Guide (Eden)";
    private const string TomsHardware = "Tom's Hardware";
    private const string KitsCatalogue = "KITS 5.01";
    private const string I4Memory = "i4memory";
    private const string MicronSheet = "Micron";
    private const string NanyaSheet = "Nanya";

    /// <summary>De la DDR5 à la DDR3 ; dans chaque génération, de la meilleure à la moins bonne.</summary>
    public static IReadOnlyList<DramChipEntry> All { get; } =
    [
        // DDR5
        new("DDR5", "SK Hynix", 16, "A-die", DramGrade.Excellent, "DDR5-7466 34-44-37 (1.4 V), 7800 (1.6 V)", IgorsLab),
        new("DDR5", "SK Hynix", 24, "M-die", DramGrade.Excellent, "DDR5-7200 … 9600", Press),
        new("DDR5", "SK Hynix", 16, "M-die", DramGrade.VeryGood, "DDR5-7000", IgorsLab),
        new("DDR5", "SK Hynix", 8, "H-die", DramGrade.VeryGood, "DDR5-6400 26-37-31 (1.7 V)", IgorsLab),
        new("DDR5", "Nanya", 16, "A-die", DramGrade.VeryGood, "DDR5-6400 32-29-27 (1.43 V), 6800", IgorsLab),
        new("DDR5", "Micron", 16, "D-die", DramGrade.Good, "DDR5-7000 38-45-44 (1.2 V)", IgorsLab),
        new("DDR5", "Micron", 16, "H-die", DramGrade.Good, "DDR5-7400", IgorsLab),
        new("DDR5", "Micron", 24, "B-die", DramGrade.Good, "DDR5-7200 42-51-32 (1.35 V)", IgorsLab),
        new("DDR5", "Samsung", 16, "B-die", DramGrade.Average, "DDR5-6600 (1.435 V)", IgorsLab),
        new("DDR5", "Samsung", 16, "S-die", DramGrade.Average, "DDR5-6800 42-45-44", IgorsLab),
        new("DDR5", "Samsung", 32, "M-die", DramGrade.Average, "DDR5-6400 32-42-36 (1.55 V)", IgorsLab),
        new("DDR5", "CXMT", 24, "", DramGrade.Average, "DDR5-8600 CL44 (1.25 V)", TomsHardware),
        new("DDR5", "Micron", 32, "B-die", DramGrade.Modest, "DDR5-6400 40-46 (1.25 V)", IgorsLab),
        new("DDR5", "Micron", 16, "A-die", DramGrade.Modest, "DDR5-5600", IgorsLab),
        new("DDR5", "Samsung", 24, "B-die", DramGrade.Modest, "DDR5-5600 36-37-34 (1.3 V)", IgorsLab),
        new("DDR5", "Micron", 16, "G-die", DramGrade.Unrated, "", IgorsLab),
        new("DDR5", "CXMT", 16, "A-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "SK Hynix", 32, "A-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "SK Hynix", 32, "M-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "SK Hynix", 16, "C-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "SK Hynix", 8, "A-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "Micron", 24, "C-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "Micron", 32, "E-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "Micron", 32, "F-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "Samsung", 16, "P-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "Samsung", 16, "D-die", DramGrade.Unrated, "", KitsCatalogue),
        new("DDR5", "Samsung", 16, "E-die", DramGrade.Unrated, "", KitsCatalogue),

        // DDR4
        new("DDR4", "Samsung", 8, "B-die", DramGrade.Excellent, "DDR4-5000+", MemTestHelper),
        new("DDR4", "SK Hynix", 8, "D-die", DramGrade.VeryGood, "DDR4-5000+", MemTestHelper),
        new("DDR4", "Micron", 8, "E-die", DramGrade.VeryGood, "DDR4-5000+", MemTestHelper),
        new("DDR4", "Micron", 16, "B-die", DramGrade.VeryGood, "DDR4-5000+", MemTestHelper),
        new("DDR4", "SK Hynix", 8, "C-die", DramGrade.Good, "DDR4-4133", MemTestHelper),
        new("DDR4", "Nanya", 8, "B-die", DramGrade.Good, "DDR4-4000+", MemTestHelper),
        new("DDR4", "Samsung", 4, "E-die", DramGrade.Good, "DDR4-4000+", MemTestHelper),
        new("DDR4", "SK Hynix", 4, "A-die", DramGrade.Good, "DDR4-3600 12-17-17 (1.65 V)", OverclockingWiki),
        new("DDR4", "Samsung", 8, "D-die", DramGrade.Average, "DDR4-5000+", MemTestHelper),
        new("DDR4", "SK Hynix", 8, "J-die", DramGrade.Average, "DDR4-3600 18-19-19 (1.2 V)", MemTestHelper),
        new("DDR4", "SK Hynix", 16, "M-die", DramGrade.Average, "DDR4-3600 18-20-20 (1.25 V)", MemTestHelper),
        new("DDR4", "SK Hynix", 16, "C-die", DramGrade.Average, "", MemTestHelper),
        new("DDR4", "Micron", 16, "E-die", DramGrade.Average, "", MemTestHelper),
        new("DDR4", "SK Hynix", 8, "A-die", DramGrade.Modest, "DDR4-3600", MemTestHelper),
        new("DDR4", "Micron", 8, "B-die", DramGrade.Modest, "DDR4-3600", MemTestHelper),
        new("DDR4", "Samsung", 8, "C-die", DramGrade.Modest, "DDR4-3600 18-20-20 (1.35 V)", MemTestHelper),
        new("DDR4", "Samsung", 4, "D-die", DramGrade.Modest, "DDR4-3733", MemTestHelper),
        new("DDR4", "Micron", 4, "B-die", DramGrade.Modest, "DDR4-3466 16-19-19", OverclockingWiki),
        new("DDR4", "SK Hynix", 8, "M-die", DramGrade.Poor, "", MemTestHelper),
        new("DDR4", "SK Hynix", 4, "M-die", DramGrade.Poor, "DDR4-3000 … 3333", OverclockingWiki),
        new("DDR4", "Micron", 4, "A-die", DramGrade.Poor, "DDR4-2666 … 3000", MemTestHelper),
        new("DDR4", "Micron", 8, "A-die", DramGrade.Poor, "DDR4-2733", OverclockingWiki),
        new("DDR4", "Nanya", 8, "C-die", DramGrade.Poor, "DDR4-3200 16-17-18", MemTestHelper),
        new("DDR4", "Nanya", 4, "B-die", DramGrade.Poor, "DDR4-3100", OverclockingWiki),
        new("DDR4", "Samsung", 4, "S-die", DramGrade.Poor, "", MemTestHelper),
        new("DDR4", "SK Hynix", 4, "B-die", DramGrade.Unrated, "DDR4-3466 16-18-18", OverclockingWiki),
        new("DDR4", "SK Hynix", 16, "A-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "Micron", 4, "F-die", DramGrade.Unrated, "DDR4-3733 12-22-15 (1.7 V)", OverclockingWiki),
        new("DDR4", "Micron", 8, "D-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "Nanya", 8, "A-die", DramGrade.Unrated, "DDR4-3200 16-18-18 (1.35 V)", OverclockingWiki),
        new("DDR4", "Nanya", 4, "D-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "Samsung", 4, "T-die", DramGrade.Unrated, "DDR4-3866 18-20-20 (1.45 V)", OverclockingWiki),
        new("DDR4", "Samsung", 4, "F-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "Samsung", 8, "E-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "Samsung", 16, "M-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "Samsung", 16, "A-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "CXMT", 8, "A-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "SK Hynix", 8, "B-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "Micron", 4, "E-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "Micron", 4, "G-die", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR4", "Micron", 8, "G-die", DramGrade.Unrated, "", MicronSheet),
        new("DDR4", "Micron", 8, "H-die", DramGrade.Unrated, "", MicronSheet),
        new("DDR4", "Micron", 16, "F-die", DramGrade.Unrated, "", MicronSheet),
        new("DDR4", "Nanya", 8, "H-die", DramGrade.Unrated, "", NanyaSheet),
        new("DDR4", "JHICC", 4, "A-die", DramGrade.Unrated, "DDR4-3066 16-18-18 (1.35 V)", OverclockingWiki),
        new("DDR4", "Powerchip", 4, "PSC", DramGrade.Unrated, "DDR4-3333 16-18-18 (1.4 V)", OverclockingWiki),
        new("DDR4", "Micron", 8, "J-die", DramGrade.Unrated, "", MicronSheet),

        // DDR3
        new("DDR3", "Samsung", 2, "D-die", DramGrade.Excellent, "DDR3-2400 9-11-11, 2600 10-12-12 (1.65 V)", XtremeSystems),
        new("DDR3", "Powerchip", 1, "PSC-X", DramGrade.Excellent, "DDR3-2600 7-11-7 (1.75 V)", XtremeSystems),
        new("DDR3", "Elpida", 1, "Hyper (BASE)", DramGrade.Excellent, "DDR3-2000 6-6-6, 2200 7-7-7 (1.65 … 1.85 V)", XtremeSystems),
        new("DDR3", "SK Hynix", 2, "CFR", DramGrade.VeryGood, "DDR3-2600 10-12-11, 2800 11-13-12 (1.65 V)", XtremeSystems),
        new("DDR3", "Elpida", 1, "BBSE, BBBG", DramGrade.VeryGood, "DDR3-2200 CL6 (1.85 V), 2400 CL7 (1.75 V)", XtremeSystems),
        new("DDR3", "Micron", 1, "B-die (D9GTN, GTR, GTS)", DramGrade.VeryGood, "DDR3-1800 6-6-5, 2000 7-6-6 (2.2 V)", XtremeSystems),
        new("DDR3", "Samsung", 1, "G-die", DramGrade.VeryGood, "DDR3-2800 9-12-13", EdenGuide),
        new("DDR3", "SK Hynix", 2, "GFR", DramGrade.VeryGood, "DDR3-2400 9-11-11 (1.74 V), 2800", EdenGuide),
        new("DDR3", "SK Hynix", 2, "FFR", DramGrade.VeryGood, "DDR3-2400 CL9 (1.7 V), 2800 CL9 (2.2 V)", EdenGuide),
        new("DDR3", "SK Hynix", 4, "MFR", DramGrade.Good, "DDR3-2400 10-12-11, 2600 11-13-12 (1.65 V)", XtremeSystems),
        new("DDR3", "SK Hynix", 4, "BFR", DramGrade.Good, "DDR3-2400 10-12-13, 2800 12-14-16", XtremeSystems),
        new("DDR3", "SK Hynix", 2, "BFR", DramGrade.Good, "DDR3-2133 9-11-10, 2400 9-11-10 (1.65 V)", XtremeSystems),
        new("DDR3", "Samsung", 4, "B-die", DramGrade.Good, "DDR3-2133 9-9-11, 2400 10-10-12 (1.65 V)", XtremeSystems),
        new("DDR3", "Samsung", 4, "Q-die", DramGrade.Good, "DDR3-2133 9-11-10, 2400 10-12-11 (1.65 V)", XtremeSystems),
        new("DDR3", "Samsung", 2, "C-die", DramGrade.Good, "DDR3-2133 9-10-10, 2400 10-11-11 (1.65 V)", XtremeSystems),
        new("DDR3", "Samsung", 2, "E-die", DramGrade.Good, "DDR3-2400 10-12-12 (1.6 V)", XtremeSystems),
        new("DDR3", "Samsung", 2, "Q-die, P-die", DramGrade.Good, "DDR3-2400 … 2600 10-12-12", XtremeSystems),
        new("DDR3", "Micron", 4, "E-die (D9QBJ)", DramGrade.Good, "DDR3-2133 7-8-10, 2400 8-9-11 (1.8 V)", XtremeSystems),
        new("DDR3", "Micron", 2, "M-die (D9PFJ)", DramGrade.Good, "DDR3-1800 7-7-7, 2000 8-8-8 (1.75 V)", XtremeSystems),
        new("DDR3", "Elpida", 1, "BDBG, BDSE", DramGrade.Good, "DDR3-2200 6-9-6, 2600 8-11-7 (1.9 V)", XtremeSystems),
        new("DDR3", "Powerchip", 1, "PSC-T, PSC-R", DramGrade.Good, "DDR3-2000 CL8 (1.6 V), 2200 CL8 (1.76 V)", XtremeSystems),
        new("DDR3", "SK Hynix", 2, "DFR", DramGrade.Good, "DDR3-2400 10-12-12 (1.65 V)", EdenGuide),
        new("DDR3", "SK Hynix", 4, "DFR", DramGrade.Good, "DDR3-2400 CL10 (1.5 … 1.7 V)", EdenGuide),
        new("DDR3", "Samsung", 4, "E-die", DramGrade.Good, "DDR3-2400 10-13-12 (1.48 … 1.75 V)", EdenGuide),
        new("DDR3", "Samsung", 2, "B-die", DramGrade.Good, "DDR3-2400 10-13-12 (1.6 V)", EdenGuide),
        new("DDR3", "Samsung", 2, "F-die", DramGrade.Good, "DDR3-2400 11-12-11 (1.51 V), 3000 (1.42 V)", EdenGuide),
        new("DDR3", "SK Hynix", 1, "DFR", DramGrade.Good, "DDR3-2400 10-12-11 (1.7 V), 2666", EdenGuide),
        new("DDR3", "Micron", 2, "K-die (D9PSH, D9QMS)", DramGrade.Good, "", EdenGuide),
        new("DDR3", "Nanya", 2, "F-die", DramGrade.Good, "DDR3-2400 10-12-10 (1.65 V)", EdenGuide),
        new("DDR3", "Nanya", 4, "B-die", DramGrade.Good, "DDR3-2400 11-13-11 (1.65 V), 3000", EdenGuide),
        new("DDR3", "Nanya", 2, "G-die", DramGrade.Average, "DDR3-2200 10-11-9 (1.5 V)", EdenGuide),
        new("DDR3", "SK Hynix", 4, "AFR", DramGrade.Average, "DDR3-2200 10-11-10, 2400 11-13-12", XtremeSystems),
        new("DDR3", "Samsung", 4, "D-die", DramGrade.Average, "DDR3-2200 11-12-11 (1.65 V)", XtremeSystems),
        new("DDR3", "Micron", 1, "D-die (D9JNL, D9JNM)", DramGrade.Average, "DDR3-1800 7-7-7, 2000 8-8-8 (1.8 V)", XtremeSystems),
        new("DDR3", "Micron", 1, "F-die (D9KPT, D9KPV)", DramGrade.Average, "DDR3-2000 9-9-9 (1.7 V)", XtremeSystems),
        new("DDR3", "Elpida", 1, "BFBG, BFSE", DramGrade.Average, "DDR3-1600 7-8-7, 2200 9-12-10 (1.65 V)", XtremeSystems),
        new("DDR3", "Nanya", 1, "C-die", DramGrade.Average, "DDR3-1600 7-7-7 (1.65 V), 2400", OverclockingWiki),
        new("DDR3", "SK Hynix", 2, "EFR", DramGrade.Average, "DDR3-2000 9-10-10 (1.5 V), 2400 11-12-11", EdenGuide),
        new("DDR3", "Samsung", 2, "S-die", DramGrade.Average, "DDR3-2400 11-13-12 (1.65 V), 2800", EdenGuide),
        new("DDR3", "Micron", 4, "N-die (D9RVX)", DramGrade.Average, "DDR3-2400 12-14-11, 2666 … 2933", EdenGuide),
        new("DDR3", "Micron", 2, "A-die (D9KLV)", DramGrade.Average, "DDR3-2000 8-8-8 (1.9 V)", EdenGuide),
        new("DDR3", "Nanya", 4, "D-die", DramGrade.Average, "DDR3-2400 11-13-12 (1.5 … 1.7 V)", EdenGuide),
        new("DDR3", "Nanya", 2, "I-die", DramGrade.Average, "DDR3-2400 11-12-9 (1.65 V)", EdenGuide),
        new("DDR3", "Nanya", 2, "E-die", DramGrade.Average, "DDR3-2200 11-11-8", EdenGuide),
        new("DDR3", "Powerchip", 1, "PSC 2nd gen", DramGrade.Average, "", EdenGuide),
        new("DDR3", "Samsung", 1, "D-die", DramGrade.Modest, "", EdenGuide),
        new("DDR3", "SK Hynix", 2, "AFR", DramGrade.Modest, "DDR3-2000", XtremeSystems),
        new("DDR3", "SK Hynix", 1, "TFR", DramGrade.Modest, "DDR3-1600 8-9-7 (1.65 V)", OverclockingWiki),
        new("DDR3", "SK Hynix", 1, "BFR", DramGrade.Modest, "DDR3-1600 8-8-8", XtremeSystems),
        new("DDR3", "Samsung", 1, "E-die, F-die", DramGrade.Modest, "DDR3-1866 9-9-9", XtremeSystems),
        new("DDR3", "Elpida", 2, "BCBG, BCSE", DramGrade.Modest, "DDR3-1600 7-7-7, 2000 9-9-9", XtremeSystems),
        new("DDR3", "Elpida", 1, "BASE", DramGrade.Modest, "DDR3-1600 7-8-7 (1.65 V), 1800", XtremeSystems),
        new("DDR3", "Elpida", 1, "BABG", DramGrade.Modest, "DDR3-1600 8-9-8 (1.65 V), 1700", XtremeSystems),
        new("DDR3", "Powerchip", 2, "PSC", DramGrade.Modest, "DDR3-1600 9-8-7, 1866 10-9-8", XtremeSystems),
        new("DDR3", "Nanya", 2, "B-die", DramGrade.Modest, "DDR3-1600 10-8-8, 1800 11-9-9 (1.65 V)", OverclockingWiki),
        new("DDR3", "Qimonda", 1, "", DramGrade.Modest, "DDR3-1600 8-8-6 (1.7 … 1.8 V)", OverclockingWiki),
        new("DDR3", "Elpida", 4, "BFBG, EFBG", DramGrade.Modest, "DDR3-1866 … 2000", EdenGuide),
        new("DDR3", "Samsung", 1, "C-die", DramGrade.Modest, "DDR3-1600 8-8-7 (1.5 V), 2000 (1.7 V)", EdenGuide),
        new("DDR3", "SK Hynix", 1, "AFP", DramGrade.Modest, "DDR3-1866 10-10-9, 2000 11-11-10", EdenGuide),
        new("DDR3", "Micron", 4, "J-die", DramGrade.Modest, "DDR3-2200 11-13-13 (1.5 V)", EdenGuide),
        new("DDR3", "Micron", 4, "P-die (D9SGQ, D9SHB)", DramGrade.Modest, "DDR3-2200 12-12-9, 2400 14-14-10", EdenGuide),
        new("DDR3", "Micron", 2, "H-die", DramGrade.Modest, "DDR3-2000 12-12-10", EdenGuide),
        new("DDR3", "Micron", 4, "D-die (D9PCP)", DramGrade.Modest, "DDR3-2000 10-11-8 (1.6 V)", EdenGuide),
        new("DDR3", "Micron", 1, "G-die (D9MNL)", DramGrade.Modest, "DDR3-2000 CL10", EdenGuide),
        new("DDR3", "Nanya", 4, "C-die", DramGrade.Modest, "", EdenGuide),
        new("DDR3", "Nanya", 1, "A-die", DramGrade.Modest, "DDR3-2000 11-10-6", EdenGuide),
        new("DDR3", "Elpida", 2, "BASE", DramGrade.Modest, "", EdenGuide),
        new("DDR3", "Micron", 2, "D-die (D9LGK)", DramGrade.Poor, "DDR3-1600 9-9-9", XtremeSystems),
        new("DDR3", "Powerchip", 4, "PSC", DramGrade.Poor, "DDR3-1600 9-9-9", XtremeSystems),
        new("DDR3", "Winbond", 1, "A1", DramGrade.Poor, "DDR3-1600 9-8-5 (1.75 V)", OverclockingWiki),
        new("DDR3", "Elpida", 2, "BDBG", DramGrade.Poor, "DDR3-1600 10-10-10", XtremeSystems),
        new("DDR3", "Elpida", 4, "BBBG, EBBG", DramGrade.Poor, "DDR3-1600 11-10-9 (1.65 V)", XtremeSystems),
        new("DDR3", "Elpida", 4, "EASE, BASE, BABG", DramGrade.Poor, "DDR3-1333 8-7-6 (1.5 V)", XtremeSystems),
        new("DDR3", "Samsung", 4, "C-die", DramGrade.Unrated, "", XtremeSystems),
        new("DDR3", "ProMOS", 1, "", DramGrade.Unrated, "", OverclockingWiki),
        new("DDR3", "SK Hynix", 1, "EFR", DramGrade.Unrated, "", EdenGuide),
        new("DDR3", "SK Hynix", 4, "CFR", DramGrade.Unrated, "", EdenGuide),
        new("DDR3", "SK Hynix", 4, "EFR", DramGrade.Unrated, "", EdenGuide),
        new("DDR3", "Micron", 1, "C-die", DramGrade.Unrated, "", MicronSheet),
        new("DDR3", "Micron", 1, "E-die", DramGrade.Unrated, "", MicronSheet),
        new("DDR3", "Micron", 1, "J-die", DramGrade.Unrated, "", MicronSheet),
        new("DDR3", "Micron", 2, "J-die", DramGrade.Unrated, "", MicronSheet),
        new("DDR3", "Micron", 2, "N-die", DramGrade.Unrated, "", MicronSheet),
        new("DDR3", "Micron", 4, "R-die", DramGrade.Unrated, "", MicronSheet),
        new("DDR3", "Elpida", 2, "EDBG", DramGrade.Unrated, "", I4Memory),
    ];

    /// <summary>La puce de ce type, de ce fabricant, de cette taille et de cette révision ; <c>null</c> si elle n'est pas dans la liste.</summary>
    public static DramChipEntry? Find(string memoryType, string? maker, int gbit, char? die) =>
        die is { } letter && maker is not null
            ? All.FirstOrDefault(c => c.MemoryType == memoryType && c.Gbit == gbit && c.Die == $"{letter}-die" && SameMaker(maker, c.Maker))
            : null;

    public static string GradeName(DramGrade grade) => grade switch
    {
        DramGrade.Excellent => T("excellente"),
        DramGrade.VeryGood => T("très bonne"),
        DramGrade.Good => T("bonne"),
        DramGrade.Average => T("moyenne"),
        DramGrade.Modest => T("modeste"),
        DramGrade.Poor => T("mauvaise"),
        _ => T("non connue"),
    };

    /// <summary>« SK Hynix », « Hynix Semiconductor » et « SK hynix » sont le même fabricant : le dernier mot du nom de la liste suffit.</summary>
    private static bool SameMaker(string found, string listed) => found.Contains(listed.Split(' ')[^1], StringComparison.OrdinalIgnoreCase);
}
