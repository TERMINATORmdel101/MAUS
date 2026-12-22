using System.Text.RegularExpressions;
using Maus.Core.Rules;

namespace Maus.Core.Workshop;

/// <summary>Repères de tension d'une génération de RAM ; <see cref="DangerAboveMv"/> est absent quand aucune source n'en publie.</summary>
public sealed record MemoryVoltageLimit(int Generation, int NominalMv, int ElevatedAboveMv, int? DangerAboveMv, string Source);

/// <param name="Verified">Faux quand la fiche du fabricant n'a pas pu être relue : la valeur s'affiche alors comme non vérifiée.</param>
/// <param name="HeldAtLimit">
/// En pleine charge, le modèle ralentit pour ne pas dépasser sa limite (d'après la source citée) : sa température lue ne la
/// dépasse pas (<see cref="CpuTemperatureWatch.HeldAtLimit"/>).
/// </param>
/// <param name="HeldByDesign">
/// En plus, le fabricant dit le modèle conçu pour monter jusqu'à cette limite en forte charge (Ryzen 7000 sans 3D V-Cache et
/// certains Ryzen 5000, <see cref="CpuTemperatureWatch.HeldByDesign"/>) : l'écran le dit, sans rien affirmer de tel pour les autres modèles.
/// </param>
public sealed record CpuTemperatureLimit(string Pattern, int MaxC, string Source, bool Verified = true, bool HeldAtLimit = false, bool HeldByDesign = false);

/// <summary>Seuils de sécurité par famille de composant (catalogue <c>hw-safety-limits.json</c>).</summary>
public sealed record SafetyLimits
{
    public IReadOnlyList<MemoryVoltageLimit> MemoryVoltage { get; init; } = [];

    public IReadOnlyList<CpuTemperatureLimit> CpuMaxTemperature { get; init; } = [];

    /// <summary>Au repos, une carte à moins de ce nombre de degrés de son seuil de ralentissement refroidit mal.</summary>
    public int GpuIdleHotMarginC { get; init; } = 15;

    private static readonly Lazy<SafetyLimits> Cached = new(() => EmbeddedCatalog.Load<SafetyLimits>("hw-safety-limits.json"));

    public static SafetyLimits Load() => Cached.Value;

    public MemoryVoltageLimit? ForMemory(int? generation) => MemoryVoltage.FirstOrDefault(l => l.Generation == generation);

    public CpuTemperatureLimit? ForCpu(string cpuName) =>
        CpuMaxTemperature.FirstOrDefault(l => Regex.IsMatch(cpuName, l.Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)));
}

public enum SafetyLevel
{
    Normal,
    Elevated,
    Dangerous,
}

public static class SafetyRules
{
    public static SafetyLevel MemoryVoltage(int millivolts, MemoryVoltageLimit limit)
    {
        ArgumentNullException.ThrowIfNull(limit);
        return millivolts > limit.DangerAboveMv ? SafetyLevel.Dangerous
        : millivolts > limit.ElevatedAboveMv ? SafetyLevel.Elevated
        : SafetyLevel.Normal;
    }
}
