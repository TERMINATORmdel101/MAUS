using Maus.Bench;
using Maus.Bench.Scenes.Gouttes;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>Les gouttes restent hors de la passe normale ; l'eau et la vitre du processeur sont reproductibles et plausibles, sans carte graphique.</summary>
public class GouttesSceneTests
{
    [Fact]
    public void The_normal_pass_does_not_contain_the_drops()
    {
        var scenes = BenchmarkProgram.CreateScenes([]);
        try
        {
            Assert.DoesNotContain(scenes, s => s.Id == GouttesScene.SceneId);
        }
        finally
        {
            foreach (var scene in scenes)
            {
                scene.Dispose();
            }
        }
    }

    [Fact]
    public void The_drops_come_only_when_asked_by_name()
    {
        var scenes = BenchmarkProgram.CreateScenes(new HashSet<string>(["GOUTTES"], StringComparer.OrdinalIgnoreCase));
        var scene = Assert.Single(scenes);
        Assert.Equal(GouttesScene.SceneId, scene.Id);
        scene.Dispose();
    }

    [Fact]
    public void Physical_time_is_the_integral_of_the_slow_motion()
    {
        var previous = GouttesWorld.PhysicalTime(0);
        for (var t = 0.05; t <= 96.0; t += 0.05)
        {
            var now = GouttesWorld.PhysicalTime(t);
            var expected = 0.025 * (GouttesWorld.SlowAt(t - 0.05) + GouttesWorld.SlowAt(t));
            Assert.InRange(now - previous, expected * 0.98, expected * 1.02);
            previous = now;
        }
    }

    [Fact]
    public void The_same_step_gives_the_same_water_whatever_the_number_of_threads()
    {
        Assert.Equal(SimulateWater(workers: 1), SimulateWater(workers: 4));
    }

    [Fact]
    public void Impacts_make_rings_that_stay_bounded()
    {
        using var pool = new VilleCpuPool(2, new VilleCpuLoad());
        var water = new GouttesWater(light: true);
        water.Reset(5 * GouttesRain.TicksPerSecond, pool);
        Assert.True(water.Energy() > 0, "aucun anneau");
        for (var k = 1; k <= 120; k++)
        {
            water.Advance((5 * GouttesRain.TicksPerSecond) + k, pool);
        }

        var max = 0f;
        for (var j = 0; j < water.Size; j++)
        {
            for (var i = 0; i < water.Size; i++)
            {
                max = MathF.Max(max, MathF.Abs(water.HeightAt(i, j)));
            }
        }

        Assert.InRange(max, 1e-4f, 0.3f);
    }

    [Fact]
    public void Drops_on_the_glass_merge_and_the_heavy_ones_slide_down()
    {
        var glass = new GouttesGlass();
        glass.Reset(GouttesGlass.FirstTick);
        var before = glass.Count;

        // Deux gouttes qui se touchent n'en font plus qu'une, du même volume.
        var a = GlassDrop.Create(20f, 10f, 0.1f, 0.2f);
        var b = GlassDrop.Create(20.12f, 10f, 0.1f, 0.4f);
        var heavy = GlassDrop.Create(22f, 12f, 0.42f, 0.3f);
        glass.Add(a);
        glass.Add(b);
        glass.Add(heavy);
        var volume = glass.TotalVolume();
        glass.Advance(GouttesGlass.FirstTick + 1);
        Assert.True(glass.Count < before + 3, "pas de fusion");
        Assert.InRange(glass.TotalVolume(), volume * 0.95, volume * 1.01);

        var start = glass.Snapshot().MaxBy(d => d.Volume);
        for (var k = 2; k < 400; k++)
        {
            glass.Advance(GouttesGlass.FirstTick + k);
        }

        var end = glass.Snapshot().MaxBy(d => d.Volume);
        Assert.True(start.Sliding || end.Sliding || end.V < start.V, "la grosse goutte ne glisse pas");
        Assert.True(glass.Snapshot().Length > 0);
    }

    [Fact]
    public void The_glass_replays_the_same_way()
    {
        var one = new GouttesGlass();
        var two = new GouttesGlass();
        one.Reset(300);
        two.Reset(300);
        Assert.Equal(one.Checksum(), two.Checksum());
        Assert.InRange(one.Count, 200, GouttesGlass.MaxDrops);
    }

    [Fact]
    public void The_camera_stays_above_the_water_and_in_front_of_the_glass()
    {
        for (var t = 0.0; t <= 96.0; t += 0.5)
        {
            var p = GouttesCamera.At(t).Position;
            Assert.True(p.Y > 1f, $"caméra dans l'eau à t = {t}");
            var toPanel = System.Numerics.Vector3.Dot(p - GouttesWorld.PanelPoint(p.X - GouttesWorld.PanelEdgeX, 0f), GouttesWorld.PanelNormal);
            Assert.True(toPanel > 3f || p.X < GouttesWorld.PanelEdgeX, $"caméra derrière la vitre à t = {t}");
            var (focus, aperture) = GouttesCamera.LensAt(t);
            Assert.InRange(focus, 5f, 30f);
            Assert.InRange(aperture, 0.1f, 0.4f);
        }
    }

    [Fact]
    public void A_sliding_drop_leaves_a_chain_of_small_drops_behind_it()
    {
        // Vitre sans graine : seule la grosse goutte (et la pluie). Les petites gouttes laissées dans le sillon pèsent moins de 2e-5 cm³,
        // bien moins que toute goutte de pluie ou tout éclat.
        var glass = new GouttesGlass();
        glass.Add(GlassDrop.Create(22f, 12f, 0.4f, 0.3f));
        for (var k = 1; k <= 600; k++)
        {
            glass.Advance(GouttesGlass.FirstTick + k);
        }

        var drops = glass.Snapshot();
        var slider = drops.MaxBy(d => d.Volume);
        Assert.True(slider.V < 11.5f, "la grosse goutte n'a pas glissé");
        var beads = drops.Count(d => d.Volume < 2e-5f && d.V > slider.V && MathF.Abs(d.U - slider.U) < 0.6f);
        Assert.True(beads >= 3, $"{beads} petites gouttes laissées dans le sillon");
    }

    [Fact]
    public void Around_one_minute_several_drops_slide_through_the_frame()
    {
        // À t = 60 s, dans la part de vitre que montre la caméra : plusieurs gouttes glissent, assez vite pour qu'on les voie bouger
        // (plus de 1 cm/s physique, 2,5 mm par seconde de la scène au ralenti × 4).
        var glass = new GouttesGlass();
        glass.Reset(60 * GouttesRain.TicksPerSecond);
        var target = GouttesCamera.At(60).Target - GouttesWorld.PanelPoint(0f, 0f);
        var u = target.X;
        var v = System.Numerics.Vector3.Dot(target, GouttesWorld.PanelSlope);
        var moving = glass.Snapshot().Count(d => d.Sliding && d.Speed > 1f && MathF.Abs(d.U - u) < 3.5f && MathF.Abs(d.V - v) < 2.1f);
        Assert.True(moving >= 6, $"{moving} gouttes qui glissent dans le cadre");
    }

    [Fact]
    public void The_water_map_covers_the_glass_the_camera_sees()
    {
        const float aspect = 16f / 9f;
        var window = GouttesGlassWindow.Compute(aspect);
        Assert.InRange(window.U0, 0f, GouttesWorld.PanelWidth);
        Assert.InRange(window.U1, window.U0 + 3f, GouttesWorld.PanelWidth);
        Assert.InRange(window.V0, 0f, GouttesWorld.PanelHeight);
        Assert.InRange(window.V1, window.V0 + 2f, GouttesWorld.PanelHeight);
        foreach (var time in new[] { 54.0, 60.0, 75.0, 90.0, 96.0 })
        {
            Assert.True(GouttesGlassWindow.VisibleAt(time, aspect), $"vitre hors du cadre à t = {time}");
            var target = GouttesCamera.At(time).Target - GouttesWorld.PanelPoint(0f, 0f);
            var u = target.X;
            var v = System.Numerics.Vector3.Dot(target, GouttesWorld.PanelSlope);
            Assert.InRange(u, window.U0 + 1f, window.U1 - 1f);
            Assert.InRange(v, window.V0 + 1f, window.V1 - 1f);
        }
    }

    private static ulong SimulateWater(int workers)
    {
        using var pool = new VilleCpuPool(workers, new VilleCpuLoad());
        var water = new GouttesWater(light: true);
        water.Reset(30 * GouttesRain.TicksPerSecond, pool);
        water.Advance((30 * GouttesRain.TicksPerSecond) + 1, pool);
        return water.Checksum();
    }
}
