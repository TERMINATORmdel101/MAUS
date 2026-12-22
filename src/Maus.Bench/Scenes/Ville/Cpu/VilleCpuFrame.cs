using System.Numerics;
using System.Runtime.InteropServices;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Un point d'impact de goutte : position (xyz), âge de 0 à 1 (w). Même forme que dans ville_rain.hlsl.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VilleImpact(Vector4 PositionAge);

/// <summary>Une case d'un champ d'eau : deux entiers de 16 bits, relus par ville_water.hlsl. Valeur d'une unité : voir <see cref="VilleWaterSpec"/>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VilleField2(short A, short B);

/// <summary>Taille et place des champs d'eau : le seul endroit où ces nombres sont écrits, les shaders les reçoivent par VilleShared.</summary>
internal static class VilleWaterSpec
{
    /// <summary>Grille d'eau : fixe dans le monde, de façade à façade, sur tout le trajet de la caméra et ce qu'elle voit au bout.</summary>
    public const int WaterWidth = 128;
    public const int WaterLength = 2048;
    public const int WaterCells = WaterWidth * WaterLength;
    public const float WaterCell = 0.125f;
    public const float WaterMinX = -VilleLayout.FacadeX;
    public const float WaterMinZ = -2f;

    /// <summary>Hauteur d'eau d'une unité de <see cref="VilleField2.A"/> : 10 cm au plus.</summary>
    public const float WaterUnit = 0.1f / short.MaxValue;

    /// <summary>Vitesse d'écoulement d'une unité de <see cref="VilleField2.B"/> : 2 m/s au plus.</summary>
    public const float FlowUnit = 2f / short.MaxValue;

    /// <summary>Ondulations : carte torique (la case d'un point est sa position modulo le côté) centrée devant la caméra.</summary>
    public const int RippleSize = 1024;
    public const int RippleCells = RippleSize * RippleSize;
    public const float RippleCell = 0.02f;
    public const float RippleWorldSize = RippleSize * RippleCell;

    /// <summary>Pente d'une unité (A = dh/dx, B = dh/dz) : ±1 au plus.</summary>
    public const float SlopeUnit = 1f / short.MaxValue;

    public static Vector4 WaterWindow => new(WaterMinX, WaterMinZ, 1f / (WaterWidth * WaterCell), 1f / (WaterLength * WaterCell));

    public static Vector4 RippleWindow(Vector2 center) => new(center.X, center.Y, RippleWorldSize / 2f, 1f / RippleWorldSize);
}

/// <summary>
/// Ce que le fil du processeur publie pour le rendu. Trois exemplaires existent en permanence (voir <see cref="VilleCpuExchange{T}"/>),
/// tous réservés au départ : le travail du processeur réécrit tout l'exemplaire à chaque pas et n'alloue rien.
/// </summary>
internal sealed class VilleCpuFrame
{
    /// <summary>Impacts publiés : ceux qui ont une couronne visible. Les ondulations, elles, viennent de tous les impacts.</summary>
    public const int SplashSteps = 42;
    public const int SplashesPerStep = 24;
    public const int MaxImpacts = SplashSteps * SplashesPerStep;

    /// <summary>Exemplaire vide, sans champs : quand le fil est enlevé. Le rendu doit s'en contenter (repli de ville_water.hlsli).</summary>
    public static readonly VilleCpuFrame Empty = new(reserve: false);

    public VilleCpuFrame()
        : this(reserve: true)
    {
    }

    private VilleCpuFrame(bool reserve)
    {
        Impacts = reserve ? new VilleImpact[MaxImpacts] : [];
        Water = reserve ? new VilleField2[VilleWaterSpec.WaterCells] : [];
        Ripples = reserve ? new VilleField2[VilleWaterSpec.RippleCells] : [];
    }

    public VilleImpact[] Impacts { get; }

    public int ImpactCount { get; set; }

    /// <summary>Grille d'eau, ligne par ligne le long de z : A = hauteur, B = vitesse d'écoulement.</summary>
    public VilleField2[] Water { get; }

    /// <summary>Ondulations, carte torique : A = dh/dx, B = dh/dz.</summary>
    public VilleField2[] Ripples { get; }

    /// <summary>Centre de la fenêtre des ondulations (x, z du monde).</summary>
    public Vector2 RippleCenter { get; set; }

    /// <summary>Temps de la scène que ce résultat représente.</summary>
    public double SimulationTime { get; set; }

    /// <summary>Numéro du pas de 1/120 s que ce résultat représente.</summary>
    public long SimulationTick { get; set; }

    /// <summary>Numéro de la publication.</summary>
    public long Sequence { get; set; }

    /// <summary>Vrai dès le premier résultat publié.</summary>
    public bool HasFields => Sequence > 0 && Water.Length > 0;
}

/// <summary>Ce que le rendu donne au fil du processeur, à chaque image, par un second échange.</summary>
internal sealed class VilleCpuInput
{
    public double Time { get; set; }

    public Vector3 Camera { get; set; }
}
