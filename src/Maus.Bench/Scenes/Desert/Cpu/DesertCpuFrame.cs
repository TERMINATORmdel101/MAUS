using System.Numerics;
using System.Runtime.InteropServices;

namespace Maus.Bench.Scenes.Desert;

/// <summary>Un grain en l'air près de l'objectif, tel que la carte le dessine (même ordre que Grain de desert_grains.hlsl).</summary>
[StructLayout(LayoutKind.Sequential)]
internal record struct DesertGrain(Vector3 Position, float Radius, Vector3 Velocity, float Seed);

/// <summary>
/// Résultat publié par le fil du processeur : les voiles au sol (grains en saltation et grains en suspension par case, dans une fenêtre qui
/// suit la caméra) et les grains en l'air devant l'objectif. Trois exemplaires tournent entre le fil et le rendu (VilleCpuExchange).
/// </summary>
internal sealed class DesertCpuFrame
{
    /// <summary>Fenêtre des voiles : 96 m en travers, 128 m de long, cases de 50 cm, de 16 m derrière la caméra à 112 m devant.</summary>
    public const int VeilWidth = 192;

    public const int VeilLength = 256;

    public const int VeilCells = VeilWidth * VeilLength;

    public const float VeilCell = 0.5f;

    public const float VeilBehind = 16f;

    /// <summary>Grains devant l'objectif, au plus.</summary>
    public const int MaxGrains = 65536;

    public DesertCpuFrame()
        : this(VeilCells, MaxGrains)
    {
    }

    private DesertCpuFrame(int cells, int grains)
    {
        Veil = new uint[cells];
        Grains = new DesertGrain[grains];
    }

    /// <summary>Aucun résultat : la carte garde ses voiles calculés, sans le processeur.</summary>
    public static DesertCpuFrame Empty { get; } = new(0, 0);

    /// <summary>Case par case, rangée par rangée (x d'abord) : bas = grains en saltation, haut = grains fins en suspension.</summary>
    public uint[] Veil { get; }

    public DesertGrain[] Grains { get; }

    public int GrainCount { get; set; }

    /// <summary>Coin de la fenêtre des voiles (x, z), en mètres.</summary>
    public Vector2 VeilOrigin { get; set; }

    /// <summary>Grains par case qui font un voile de densité 1.</summary>
    public float VeilReference { get; set; } = 1f;

    public bool HasFields { get; set; }

    public long SimulationTick { get; set; }

    public double SimulationTime { get; set; }

    public long Sequence { get; set; }
}
