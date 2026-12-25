using System.Diagnostics;
using System.Numerics;
using Maus.Bench;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Desert;
using Maus.Bench.Scenes.Ville;
using Xunit.Abstractions;

namespace Maus.Core.Tests.Workshop;

/// <summary>Le désert reste hors de la passe normale, ses shaders compilent sans carte, son sol et son processeur rendent toujours la même chose.</summary>
public class DesertSceneTests(ITestOutputHelper output)
{
    [Fact]
    public void The_normal_pass_does_not_contain_the_desert()
    {
        var scenes = BenchmarkProgram.CreateScenes([]);
        try
        {
            Assert.DoesNotContain(scenes, s => s.Id == DesertScene.SceneId);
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
    public void The_desert_comes_only_when_asked_by_name()
    {
        var scenes = BenchmarkProgram.CreateScenes(new HashSet<string>(["DESERT"], StringComparer.OrdinalIgnoreCase));
        var scene = Assert.Single(scenes);
        Assert.Equal(DesertScene.SceneId, scene.Id);
        scene.Dispose();
    }

    /// <summary>Chaque point d'entrée a son shader, en mode normal et léger, sans carte graphique.</summary>
    [Theory]
    [InlineData("desert_ground.hlsl", "GroundPS", "ps_5_0")]
    [InlineData("desert_air.hlsl", "MarchPS", "ps_5_0")]
    [InlineData("desert_air.hlsl", "SettlePS", "ps_5_0")]
    [InlineData("desert_air.hlsl", "ComposePS", "ps_5_0")]
    [InlineData("desert_air.hlsl", "CopyVeilPS", "ps_5_0")]
    [InlineData("desert_grains.hlsl", "GrainVS", "vs_5_0")]
    [InlineData("desert_grains.hlsl", "GrainPS", "ps_5_0")]
    public void The_shaders_compile(string file, string entry, string profile)
    {
        var shaders = new ShaderLibrary();
        Assert.NotEmpty(shaders.Get(file, entry, profile).Bytecode.ToArray());
        Assert.NotEmpty(shaders.Get(file, entry, profile, ("MAUS_LIGHT", "1")).Bytecode.ToArray());
    }

    [Fact]
    public void The_dune_profile_has_a_sharp_crest_and_a_slip_face_at_the_angle_of_repose()
    {
        const float lee = 0.2f;
        Assert.Equal(0f, DesertTerrain.DuneProfile(0f, lee), 3);
        Assert.Equal(1f, DesertTerrain.DuneProfile(1f - lee, lee), 2);
        Assert.Equal(0f, DesertTerrain.DuneProfile(0.9999f, lee), 2);

        // Pente juste avant la crête bien plus douce que juste après : la crête est vive.
        const float e = 0.004f;
        var before = DesertTerrain.DuneProfile(1f - lee, lee) - DesertTerrain.DuneProfile(1f - lee - e, lee);
        var after = DesertTerrain.DuneProfile(1f - lee, lee) - DesertTerrain.DuneProfile(1f - lee + e, lee);
        Assert.True(after > before * 4f, $"crête trop ronde : {before} avant, {after} après");
    }

    [Fact]
    public void The_ground_is_the_same_from_the_baked_grid_and_from_the_formula()
    {
        for (var k = 0; k < 64; k++)
        {
            var x = -500f + (k * 17.3f);
            var z = -200f + (k * 23.9f);
            var baked = DesertTerrain.FieldsAt(x, z);
            var exact = DesertTerrain.Fields(x, z);
            Assert.True(Vector4.Distance(baked, exact) < 0.05f, $"champs trop différents en ({x}, {z}) : {baked} et {exact}");
        }
    }

    [Fact]
    public void The_camera_stays_above_the_sand()
    {
        for (var t = 0.0; t <= DesertCamera.Duration; t += 0.25)
        {
            var p = DesertCamera.At(t).Position;
            Assert.True(p.Y - DesertTerrain.Height(p.X, p.Z) > 0.8f, $"caméra trop basse à t = {t}");
        }
    }

    [Fact]
    public void The_storm_comes_closer_and_stronger()
    {
        Assert.True(DesertStorm.FrontAt(90) < DesertStorm.FrontAt(5));
        Assert.True(DesertStorm.StrengthAt(90) > DesertStorm.StrengthAt(30));
        Assert.True(DesertStorm.WindAt(90) > DesertStorm.WindAt(5));
    }

    /// <summary>Mêmes pas, mêmes grains, quel que soit le nombre de fils : l'image capturée ne dépend pas du processeur.</summary>
    [Fact]
    public void The_same_steps_give_the_same_sand_whatever_the_threads()
    {
        Assert.Equal(RunSand(1), RunSand(4));
    }

    [Fact]
    public void The_thread_publishes_veils_and_grains_after_a_jump()
    {
        using var thread = new DesertCpuThread(workers: 2, light: true);
        thread.Start();
        thread.SetInput(80.0, DesertCamera.At(80.0).Position);
        var frame = thread.AcquireAfterJump(80.0);
        Assert.True(frame.HasFields);
        Assert.InRange(frame.SimulationTime, 79.0, 81.0);
        Assert.Contains(frame.Veil, cell => (cell & 0xFFFF) > 0);
        Assert.Null(thread.Stop().Failure);
    }

    /// <summary>Indicatif (dépend du processeur et de ce qui tourne à côté) : durée d'un pas de la simulation entière, pour régler le nombre de grains.</summary>
    [Fact]
    public void A_full_step_is_timed()
    {
        using var pool = new VilleCpuPool(VilleCpuThread.DefaultWorkers(false), new VilleCpuLoad()) { LimitSeconds = 60 };
        var sand = new DesertSand();
        sand.Prepare(pool, light: false);
        var tick = DesertCpuThread.TickOf(60);
        var view = VilleCpuView.Of(DesertCamera.At(60));
        var watch = Stopwatch.StartNew();
        sand.Reset(tick, view);
        output.WriteLine($"retour à l'état établi : {watch.Elapsed.TotalMilliseconds:0} ms");
        watch.Restart();
        for (var k = 1; k <= 10; k++)
        {
            sand.Advance(tick + k, view);
        }

        output.WriteLine($"un pas : {watch.Elapsed.TotalMilliseconds / 10:0.0} ms pour {sand.Grains} grains sur {pool.Workers} fils");
        watch.Restart();
        sand.Publish(tick + 10, view, new DesertCpuFrame());
        output.WriteLine($"publication : {watch.Elapsed.TotalMilliseconds:0.0} ms");
    }

    private static ulong RunSand(int workers)
    {
        using var pool = new VilleCpuPool(workers, new VilleCpuLoad()) { LimitSeconds = 60 };
        var sand = new DesertSand();
        var frame = new DesertCpuFrame();
        sand.Prepare(pool, light: true);
        var tick = DesertCpuThread.TickOf(70);
        sand.Reset(tick, VilleCpuView.Of(DesertCamera.At(70)));
        for (var k = 1; k <= 6; k++)
        {
            sand.Advance(tick + k, VilleCpuView.Of(DesertCamera.At((tick + k) / (double)DesertCpuThread.TicksPerSecond)));
        }

        sand.Publish(tick + 6, VilleCpuView.Of(DesertCamera.At((tick + 6) / (double)DesertCpuThread.TicksPerSecond)), frame);
        var hash = 14695981039346656037UL;
        foreach (var cell in frame.Veil)
        {
            hash = (hash ^ cell) * 1099511628211UL;
        }

        for (var i = 0; i < frame.GrainCount; i++)
        {
            hash = (hash ^ (ulong)BitConverter.SingleToInt32Bits(frame.Grains[i].Position.X)) * 1099511628211UL;
        }

        return hash ^ (ulong)frame.GrainCount;
    }
}
