using System.Numerics;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Gouttes;

/// <summary>
/// Caméra macro des gouttes, en centimètres. De 0 à 38 s, au ras de l'eau, mise au point sur les impacts à 13 cm ; de 38 à 54 s, glissement
/// latéral : le bord de la vitre passe dans le cadre et la mise au point vient sur ses gouttes, à 9 cm ; de 80 à 87 s, la mise au point
/// traverse la vitre et va chercher l'eau derrière, les gouttes deviennent des disques flous. Ne dépend que du temps.
/// </summary>
internal static class GouttesCamera
{
    public const float NearPlane = 0.2f;
    public const float FarPlane = 2000f;

    /// <summary>Pose de 1/120 s de la scène (le ralenti la raccourcit en temps physique).</summary>
    public const float ShutterSeconds = 1f / 120f;

    public static CameraPose At(double time)
    {
        var (position, target, fov, roll) = Pose(time);
        return new CameraPose(position, target, fov, roll);
    }

    /// <summary>Distance de mise au point (le long de l'axe) et rayon de la pupille, en cm.</summary>
    public static (float Focus, float Aperture) LensAt(double time)
    {
        var (position, target, _, _) = Pose(time);
        var forward = Vector3.Normalize(target - position);
        var focusPoint = FocusPoint(time);
        var focus = MathF.Max(Vector3.Dot(focusPoint - position, forward), 1f);
        var aperture = Lerp(0.28f, 0.22f, Smooth(time, 38, 54));
        return (focus, aperture);
    }

    /// <summary>Point net : les impacts devant, puis les gouttes de la vitre, puis l'eau derrière la vitre.</summary>
    public static Vector3 FocusPoint(double time)
    {
        var water = TargetA(Math.Min(time, 38));
        var glass = TargetB(Math.Max(time, 54));
        var behind = new Vector3(7.2f, 0f, 17.5f);
        var point = Vector3.Lerp(water, glass, Smooth(time, 40, 53));
        return Vector3.Lerp(point, behind, Smooth(time, 80, 87));
    }

    /// <summary>Où la pluie tombe de préférence sur l'eau : devant l'objectif, là où se fait la mise au point.</summary>
    public static Vector2 RainFocusOnWater(double time)
    {
        var a = TargetA(Math.Min(time, 38));
        var behind = new Vector2(6.8f, 19.5f);
        var s = Smooth(time, 36, 52);
        return Vector2.Lerp(new Vector2(a.X, a.Z), behind, s);
    }

    /// <summary>Où la pluie tombe de préférence sur la vitre, en coordonnées (u, v) de la vitre.</summary>
    public static Vector2 RainFocusOnPanel(double time) => new(4.6f + (0.012f * (float)Math.Max(time - 54, 0)), 2.6f);

    private static (Vector3 Position, Vector3 Target, float Fov, float Roll) Pose(double time)
    {
        var s = Smooth(time, 38, 54);
        var a = (float)Math.Min(time, 38);
        var b = (float)Math.Max(time, 54) - 54f;
        var posA = new Vector3(-4.6f + (0.035f * a), 2.3f - (0.006f * a), 0.4f + (0.03f * a));
        // Sur la vitre, la caméra se tient un peu à droite et regarde vers la gauche : le soleil sort du cadre (il reste dans chaque
        // goutte, renversé), le fond est la rive et ses lumières.
        var posB = new Vector3(7.3f + (0.012f * b), 2.55f + (0.004f * b), 3.4f - (0.006f * b));
        var position = Vector3.Lerp(posA, posB, s) + new Vector3(0f, 0.45f * MathF.Sin(MathF.PI * s), -0.6f * MathF.Sin(MathF.PI * s));
        var target = Vector3.Lerp(TargetA(a), TargetB(54 + b), s);

        // Léger souffle de la main : quelques dixièmes de millimètre, lents.
        var t = (float)time;
        position += new Vector3(0.012f * MathF.Sin(t * 0.31f), 0.008f * MathF.Sin((t * 0.23f) + 1.3f), 0f);
        var fov = Lerp(22f, 25f, s);
        var roll = Lerp(0.6f, -1.2f, s);
        return (position, target, fov, roll);
    }

    private static Vector3 TargetA(double time)
    {
        var t = (float)time;
        return new Vector3(-3.4f + (0.03f * t), -0.15f, 13.6f - (0.02f * t));
    }

    private static Vector3 TargetB(double time)
    {
        var u = 4.6f + (0.012f * (float)(time - 54));
        return GouttesWorld.PanelPoint(u, 2.4f + (0.006f * (float)(time - 54)));
    }

    private static float Smooth(double time, double from, double to)
    {
        var x = (float)Math.Clamp((time - from) / (to - from), 0.0, 1.0);
        return x * x * (3f - (2f * x));
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);
}
