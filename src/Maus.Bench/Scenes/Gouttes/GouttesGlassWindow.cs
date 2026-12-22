using System.Numerics;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Gouttes;

/// <summary>
/// La part de la vitre que la caméra peut voir (en cm, coordonnées u, v de la vitre) : la carte de l'eau posée sur le verre ne couvre
/// qu'elle, à 25 microns le texel. Tirée une fois des poses de la caméra sur toute la scène, cadre élargi d'une marge.
/// </summary>
internal sealed record GouttesGlassWindow(float U0, float V0, float U1, float V1)
{
    /// <summary>Cadre élargi de 15 % : le roulis, le flou de la vitre et l'arrondi des pas de temps restent dedans.</summary>
    private const float FrameMargin = 1.15f;

    public float Width => U1 - U0;

    public float Height => V1 - V0;

    /// <summary>Union de ce que voit la caméra, de 0 à 96 s, pour l'image au format <paramref name="aspect"/>.</summary>
    public static GouttesGlassWindow Compute(float aspect)
    {
        var u0 = float.MaxValue;
        var v0 = float.MaxValue;
        var u1 = float.MinValue;
        var v1 = float.MinValue;
        for (var t = 0.0; t <= 96.0; t += 0.25)
        {
            foreach (var (u, v) in Hits(t, aspect, 13, 9))
            {
                u0 = MathF.Min(u0, u);
                v0 = MathF.Min(v0, v);
                u1 = MathF.Max(u1, u);
                v1 = MathF.Max(v1, v);
            }
        }

        if (u0 > u1)
        {
            return new GouttesGlassWindow(0f, 0f, 1f, 1f);
        }

        // Marge de 3 mm, et jamais hors du verre.
        return new GouttesGlassWindow(
            MathF.Max(u0 - 0.3f, 0f),
            MathF.Max(v0 - 0.3f, 0f),
            MathF.Min(u1 + 0.3f, GouttesWorld.PanelWidth),
            MathF.Min(v1 + 0.3f, GouttesWorld.PanelHeight));
    }

    /// <summary>Vrai si la vitre est dans le cadre (élargi) à l'instant <paramref name="time"/>.</summary>
    public static bool VisibleAt(double time, float aspect) => Hits(time, aspect, 9, 7).Any();

    /// <summary>Points du verre touchés par une grille de rayons du cadre élargi, depuis le centre de la pupille.</summary>
    private static IEnumerable<(float U, float V)> Hits(double time, float aspect, int columns, int rows)
    {
        var pose = GouttesCamera.At(time);
        Matrix4x4.Invert(pose.ViewMatrix(), out var inverse);
        var tanY = MathF.Tan(pose.FovYDegrees * MathF.PI / 360f) * FrameMargin;
        var tanX = tanY * aspect;
        var foot = GouttesWorld.PanelPoint(0f, 0f);
        var normal = GouttesWorld.PanelNormal;
        var slope = GouttesWorld.PanelSlope;
        var height = Vector3.Dot(pose.Position - foot, normal);
        if (height <= 0f)
        {
            yield break;
        }

        for (var j = 0; j < rows; j++)
        {
            for (var i = 0; i < columns; i++)
            {
                var x = ((2f * i / (columns - 1)) - 1f) * tanX;
                var y = ((2f * j / (rows - 1)) - 1f) * tanY;
                var direction = Vector3.Normalize(Vector3.TransformNormal(new Vector3(x, y, -1f), inverse));
                var dn = Vector3.Dot(direction, normal);
                if (dn >= -1e-4f)
                {
                    continue;
                }

                var hit = pose.Position + (direction * (height / -dn)) - foot;
                var u = hit.X;
                var v = Vector3.Dot(hit, slope);
                if (u >= 0f && u <= GouttesWorld.PanelWidth && v >= 0f && v <= GouttesWorld.PanelHeight)
                {
                    yield return (u, v);
                }
            }
        }
    }
}
