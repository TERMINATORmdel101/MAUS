using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop.Memory;

/// <summary>
/// Les puces de mémoire soudées sur une barrette DDR5 : leur fabricant et leur révision (« H-die »), que la marque de la barrette ne dit pas.
/// Tout vient de ce que le fabricant de la barrette a écrit dans la puce SPD ; il peut s'être trompé ou n'avoir rien écrit.
/// </summary>
public static class DramChip
{
    /// <summary>Lettre de la révision (octet 554) : une majuscule ASCII, comme la lit l'outil Linux decode-dimms ; <c>null</c> pour un autre code ou en DDR4.</summary>
    public static char? Die(SpdModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module is { MemoryType: "DDR5", DramStepping: >= 'A' and <= 'Z' } ? (char)module.DramStepping!.Value : null;
    }

    /// <summary>« SK Hynix H-die », ou le fabricant seul ; <c>null</c> s'il est inconnu.</summary>
    public static string? MakerAndDie(SpdModule module) =>
        module?.DramManufacturer is { } maker ? Die(module) is { } die ? $"{maker} {die}-die" : maker : null;

    /// <summary>
    /// Ce que valent ces puces une fois réglées à la main, d'après des essais publiés ; <c>null</c> sans essai connu : MAUS ne note pas au jugé.
    /// Relevé le 27/12/2026 : Igor's Lab (SK hynix 16 Gbit A et M, 8 Gbit H, Samsung 16 Gbit B, Micron 16 Gbit A), TechPowerUp et Tom's Hardware
    /// (M-die), PC Games Hardware (H-die). Ces essais datent surtout des débuts de la DDR5.
    /// </summary>
    public static (string Grade, string Why)? Reputation(SpdModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var maker = module.DramManufacturer ?? string.Empty;
        bool Is(string name) => maker.Contains(name, StringComparison.OrdinalIgnoreCase);
        return (Die(module), module.DieDensityGbit) switch
        {
            ('A', 16) when Is("hynix") => (T("excellente"), T("Dans les essais publiés, c'est la puce DDR5 qui monte le plus haut en vitesse.")),
            ('M', 16) when Is("hynix") => (T("très bonne"), T("Dans les essais publiés, elle accepte des timings très serrés, mais monte un peu moins haut que la 16 Gbit A-die.")),
            ('H', 8) when Is("hynix") => (T("très bonne"), T("Dans les essais publiés, elle se règle presque comme la 16 Gbit A-die, sans atteindre les meilleures.")),
            ('B', 16) when Is("samsung") => (T("moyenne"), T("Dans les essais publiés, elle se règle bien, mais reste derrière les puces SK hynix.")),
            ('A', 16) when Is("micron") => (T("modeste"), T("Dans les essais publiés, c'est la puce DDR5 qui a le moins de marge en vitesse.")),
            _ => null,
        };
    }
}
