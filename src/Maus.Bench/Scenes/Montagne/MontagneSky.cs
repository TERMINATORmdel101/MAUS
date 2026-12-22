using System.Numerics;

namespace Maus.Bench.Scenes.Montagne;

/// <summary>
/// Le déroulé de l'aube, d'après le temps seul (carte et processeur lisent les mêmes valeurs). Le soleil monte de 5,5° sous l'horizon à
/// 5° au-dessus en 96 s : le sommet le plus haut (8 750 m, abaissement de l'horizon de 3°) s'allume vers t = 23 s, les pentes
/// moyennes vers t = 50, les fonds de vallée restent à l'ombre des crêtes jusqu'à la fin.
/// </summary>
internal static class MontagneSky
{
    /// <summary>Azimut du lever (depuis le nord, vers l'est) : est-sud-est, comme en novembre sous cette latitude.</summary>
    public const float SunAzimuthDegrees = 112f;

    public static float SunElevationDegrees(double time) => -5.5f + (0.11f * (float)time);

    public static Vector3 SunDirection(double time)
    {
        var e = SunElevationDegrees(time) * MathF.PI / 180f;
        var a = SunAzimuthDegrees * MathF.PI / 180f;
        return new Vector3(MathF.Sin(a) * MathF.Cos(e), MathF.Sin(e), MathF.Cos(a) * MathF.Cos(e));
    }

    /// <summary>Chauffage des pentes par le soleil (0 avant le lever, 1 quand il est franchement levé).</summary>
    public static float Heating(double time)
    {
        var x = Math.Clamp((SunElevationDegrees(time) + 0.5f) / 4.5f, 0f, 1f);
        return x * x * (3f - (2f * x));
    }

    /// <summary>Vent général (m/s, x vers l'est, y vers le nord) : d'ouest-sud-ouest, lentement variable.</summary>
    public static Vector2 Wind(double time)
    {
        var t = (float)time;
        return new Vector2(7f + (2f * MathF.Sin(t * 0.05f)), 2.5f + MathF.Cos(t * 0.07f));
    }
}
