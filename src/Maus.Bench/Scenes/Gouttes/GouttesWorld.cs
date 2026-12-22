using System.Numerics;

namespace Maus.Bench.Scenes.Gouttes;

/// <summary>
/// Le lieu des gouttes, en centimètres : l'eau calme d'un bassin peu profond (surface au repos y = 0), une vitre posée dedans et
/// penchée en arrière, la caméra à quelques centimètres de l'eau. Mêmes valeurs pour le processeur et pour les shaders.
/// </summary>
internal static class GouttesWorld
{
    /// <summary>Profondeur du bassin.</summary>
    public const float WaterDepth = 2.4f;

    /// <summary>Coin (x, z) et côté de la grille d'eau simulée ; au-delà, des rides de brise calculées par la carte.</summary>
    public static readonly Vector2 GridOrigin = new(-16f, 0f);

    public const float GridSize = 36f;

    /// <summary>La vitre : pied le long de z = <see cref="PanelFootZ"/>, à partir de x = <see cref="PanelEdgeX"/>, penchée en arrière.</summary>
    public const float PanelFootZ = 12f;

    public const float PanelEdgeX = 1.5f;

    public const float PanelWidth = 24f;

    /// <summary>Longueur de la vitre le long de sa pente, depuis l'eau.</summary>
    public const float PanelHeight = 14f;

    /// <summary>Inclinaison depuis la verticale, en radians.</summary>
    public static readonly float PanelTilt = 20f * MathF.PI / 180f;

    /// <summary>Soleil bas de fin de journée, un peu à droite de l'axe de la caméra, derrière la vitre.</summary>
    public static readonly Vector3 SunDirection = Vector3.Normalize(new Vector3(0.31f, 0.087f, 0.946f));

    public const float Gravity = 981f;

    // Ralenti : secondes physiques par seconde de la scène. ×20 sur l'eau, puis ×4 sur la vitre, raccordés sans à-coup.
    public const float SlowStart = 0.05f;
    public const float SlowEnd = 0.25f;
    public const double RampStart = 38;
    public const double RampEnd = 54;

    /// <summary>Ralenti à l'instant <paramref name="sceneTime"/>.</summary>
    public static float SlowAt(double sceneTime)
    {
        var x = Math.Clamp((sceneTime - RampStart) / (RampEnd - RampStart), 0.0, 1.0);
        return (float)(SlowStart + ((SlowEnd - SlowStart) * x * x * (3 - (2 * x))));
    }

    /// <summary>Temps physique (s) à l'instant <paramref name="sceneTime"/> de la scène : intégrale exacte du ralenti.</summary>
    public static double PhysicalTime(double sceneTime)
    {
        var span = RampEnd - RampStart;
        var x = Math.Clamp((sceneTime - RampStart) / span, 0.0, 1.0);
        var ramp = span * ((x * x * x) - (0.5 * x * x * x * x));
        var after = Math.Max(sceneTime - RampEnd, 0.0);
        return (SlowStart * sceneTime) + ((SlowEnd - SlowStart) * (ramp + after));
    }

    /// <summary>Le pied de la vitre et sa pente, sa normale tournée vers la caméra.</summary>
    public static Vector3 PanelSlope => new(0f, MathF.Cos(PanelTilt), MathF.Sin(PanelTilt));

    public static Vector3 PanelNormal => new(0f, MathF.Sin(PanelTilt), -MathF.Cos(PanelTilt));

    /// <summary>Point de la vitre aux coordonnées (u le long du pied, v le long de la pente).</summary>
    public static Vector3 PanelPoint(float u, float v) => new Vector3(PanelEdgeX + u, 0f, PanelFootZ) + (v * PanelSlope);

    /// <summary>Vrai si une goutte qui tombe droit en (x, z) touche la vitre ; <paramref name="v"/> dit où, le long de la pente.</summary>
    public static bool HitsPanel(float x, float z, out float v)
    {
        v = (z - PanelFootZ) / MathF.Sin(PanelTilt);
        return x >= PanelEdgeX && x <= PanelEdgeX + PanelWidth && v >= 0f && v <= PanelHeight;
    }
}

/// <summary>
/// Formes d'un impact sur l'eau, les mêmes qu'en HLSL (gouttes_water.hlsli) : le processeur en tire l'instant où l'onde part dans la
/// grille et celui où la goutte du jet retombe. Temps physiques depuis l'impact, rayon de goutte <c>a</c> en cm.
/// </summary>
internal static class GouttesImpact
{
    public const float JetStart = 0.028f;
    public const float JetEnd = 0.11f;
    public const float JetDetach = 0.062f;

    /// <summary>L'onde part quand le cratère se referme.</summary>
    public const float WaveStart = 0.03f;

    public static float Big(float a)
    {
        var t = Math.Clamp((a - 0.07f) / 0.08f, 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    /// <summary>Vitesse de chute d'une goutte (cm/s) : loi de Gunn et Kinzer approchée par Atlas (1973), diamètre en mm.</summary>
    public static float TerminalVelocity(float a) => 100f * MathF.Max(9.65f - (10.3f * MathF.Exp(-0.6f * 20f * a)), 1f);

    /// <summary>Temps depuis l'impact où la goutte du jet retombe dans l'eau ; négatif si le jet n'en lâche pas.</summary>
    public static float JetLanding(float a)
    {
        var big = Big(a);
        if (big < 0.3f)
        {
            return -1f;
        }

        var k = a / 0.15f;
        var s = (JetDetach - JetStart) / (JetEnd - JetStart);
        var hd = (0.25f + (1.1f * big)) * k * MathF.Pow(MathF.Sin(MathF.PI * s), 0.7f);
        var rd = ((0.05f + (0.06f * big)) * k) + 0.015f;
        var v0 = 12f + (28f * big * k);
        var y0 = hd + (0.6f * rd);
        return JetDetach + ((v0 + MathF.Sqrt((v0 * v0) + (2f * GouttesWorld.Gravity * y0))) / GouttesWorld.Gravity);
    }
}
