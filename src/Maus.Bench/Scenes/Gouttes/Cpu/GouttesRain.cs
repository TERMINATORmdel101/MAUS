using System.Numerics;

namespace Maus.Bench.Scenes.Gouttes;

/// <summary>Un impact de pluie : sur l'eau, ou sur la vitre (coordonnées u, v de la vitre). Temps physique en secondes.</summary>
internal readonly record struct RainImpact(Vector3 Point, double Time, float Radius, bool OnPanel, float U, float V, float Seed)
{
    public float FallSpeed => GouttesImpact.TerminalVelocity(Radius);
}

/// <summary>
/// La pluie, tirée pas à pas et toujours la même : les impacts d'un pas ne dépendent que de son numéro. Une part tombe près de la mise au
/// point, pour que le cadre ait toujours un impact à montrer ; le reste sur toute la grille. Ce qui tombe sur l'emprise de la vitre touche
/// la vitre. Taux physique : une averse forte (environ 2 300 gouttes par mètre carré et par seconde, toutes tailles).
/// </summary>
internal static class GouttesRain
{
    public const int TicksPerSecond = 60;

    /// <summary>Impacts par seconde physique sur toute la grille.</summary>
    public const float Rate = 300f;

    public const float FocusShare = 0.35f;
    public const float FocusRadius = 3.2f;
    public const float PanelShare = 0.16f;

    public static double SceneTimeOf(long tick) => tick / (double)TicksPerSecond;

    public static double PhysicalTimeOf(long tick) => GouttesWorld.PhysicalTime(SceneTimeOf(tick));

    /// <summary>Impacts du pas <paramref name="tick"/> (8 au plus), écrits dans <paramref name="output"/>.</summary>
    public static int ImpactsOf(long tick, Span<RainImpact> output)
    {
        var p0 = PhysicalTimeOf(tick);
        var p1 = PhysicalTimeOf(tick + 1);
        var lambda = Rate * (p1 - p0);
        var count = Poisson(lambda, Unit(tick, 0, 0));
        count = Math.Min(count, Math.Min(output.Length, 8));
        var scene = SceneTimeOf(tick);
        var panelWeight = (float)Math.Clamp((scene - 40.0) / 14.0, 0.0, 1.0);
        for (var i = 0; i < count; i++)
        {
            var time = p0 + (Unit(tick, i, 1) * (p1 - p0));
            var size = Unit(tick, i, 2);
            var radius = 0.035f + (0.19f * MathF.Pow(size, 2.6f));
            var seed = Unit(tick, i, 3);
            var choice = Unit(tick, i, 4);
            float x;
            float z;
            if (choice < PanelShare * panelWeight)
            {
                // Sur la vitre, près de ce que la caméra regarde, et au-dessus : les gouttes qui y grossissent descendent dans le cadre.
                var focus = GouttesCamera.RainFocusOnPanel(scene);
                var u = focus.X + ((Unit(tick, i, 5) - 0.5f) * 7f);
                var v = Math.Clamp(focus.Y + ((Unit(tick, i, 6) - 0.3f) * 7f), 0.05f, GouttesWorld.PanelHeight - 0.05f);
                var point = GouttesWorld.PanelPoint(u, v);
                x = point.X;
                z = point.Z;
            }
            else if (choice < (PanelShare * panelWeight) + FocusShare)
            {
                var focus = GouttesCamera.RainFocusOnWater(scene);
                var angle = Unit(tick, i, 5) * MathF.Tau;
                var distance = FocusRadius * MathF.Sqrt(Unit(tick, i, 6));
                x = focus.X + (distance * MathF.Cos(angle));
                z = focus.Y + (distance * MathF.Sin(angle));
            }
            else
            {
                x = GouttesWorld.GridOrigin.X + 1f + (Unit(tick, i, 5) * (GouttesWorld.GridSize - 2f));
                z = GouttesWorld.GridOrigin.Y + 1f + (Unit(tick, i, 6) * (GouttesWorld.GridSize - 2f));
            }

            if (GouttesWorld.HitsPanel(x, z, out var along))
            {
                var u = x - GouttesWorld.PanelEdgeX;
                output[i] = new RainImpact(GouttesWorld.PanelPoint(u, along), time, radius, true, u, along, seed);
            }
            else
            {
                output[i] = new RainImpact(new Vector3(x, 0f, z), time, radius, false, 0f, 0f, seed);
            }
        }

        return count;
    }

    /// <summary>Tirage de Poisson par l'inverse de la répartition, borné à 8.</summary>
    private static int Poisson(double lambda, float u)
    {
        var p = Math.Exp(-lambda);
        var cumulative = p;
        var k = 0;
        while (u > cumulative && k < 8)
        {
            k++;
            p *= lambda / k;
            cumulative += p;
        }

        return k;
    }

    /// <summary>Hasard reproductible dans [0, 1) : SplitMix64 du pas, du numéro et du flux.</summary>
    public static float Unit(long tick, int index, int stream)
    {
        var x = unchecked((ulong)tick * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)index << 20) ^ ((ulong)(uint)stream << 44);
        x = unchecked((x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL);
        x = unchecked((x ^ (x >> 27)) * 0x94D049BB133111EBUL);
        x ^= x >> 31;
        return (x >> 40) * (1f / (1 << 24));
    }
}
