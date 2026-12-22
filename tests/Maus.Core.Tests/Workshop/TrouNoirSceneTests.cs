using System.Numerics;
using Maus.Bench;
using Maus.Bench.Scenes.TrouNoir;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>Le trou noir reste hors de la passe normale ; sa simulation du disque est reproductible et nourrit une grille utilisable, sans carte graphique.</summary>
public class TrouNoirSceneTests
{
    [Fact]
    public void The_normal_pass_does_not_contain_the_black_hole()
    {
        var scenes = BenchmarkProgram.CreateScenes([]);
        try
        {
            Assert.DoesNotContain(scenes, s => s.Id == TrouNoirScene.SceneId);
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
    public void The_black_hole_comes_only_when_asked_by_name()
    {
        var scenes = BenchmarkProgram.CreateScenes(new HashSet<string>(["TROUNOIR"], StringComparer.OrdinalIgnoreCase));
        var scene = Assert.Single(scenes);
        Assert.Equal(TrouNoirScene.SceneId, scene.Id);
        scene.Dispose();
    }

    [Fact]
    public void The_same_step_gives_the_same_disk_whatever_the_number_of_threads()
    {
        var (one, cellsOne) = Simulate(workers: 1);
        var (four, cellsFour) = Simulate(workers: 4);

        Assert.Equal(one, four);
        Assert.True(cellsOne.AsSpan().SequenceEqual(cellsFour), "la grille dépend du nombre de fils");
    }

    [Fact]
    public void The_grid_shows_gas_around_the_inner_edge_with_relative_density_near_one()
    {
        var (_, cells) = Simulate(workers: 2);
        var grid = TrouNoirGrid.For(light: true);
        var ring = (int)((MathF.Log(6f) - TrouNoirGrid.LogMin) / TrouNoirGrid.LogSpan * grid.Rings);
        var sum = 0.0;
        for (var j = 0; j < grid.Sectors; j++)
        {
            sum += (float)BitConverter.UInt16BitsToHalf((ushort)(cells[((ring * grid.Sectors) + j) * 2] & 0xFFFF));
        }

        Assert.InRange(sum / grid.Sectors, 0.7, 1.3);
    }

    [Fact]
    public void The_white_of_the_spectrum_is_a_6500_kelvin_black_body()
    {
        var table = TrouNoirSpectrum.Build();
        var x = (MathF.Log(6500f) - TrouNoirSpectrum.LogMin) / TrouNoirSpectrum.LogSpan * (TrouNoirSpectrum.Entries - 1);
        var white = table[(int)MathF.Round(x)];
        Assert.InRange(white.X, 0.9f, 1.1f);
        Assert.InRange(white.Y, 0.9f, 1.1f);
        Assert.InRange(white.Z, 0.85f, 1.15f);

        // Plus chaud : plus bleu ; plus froid : plus rouge.
        Assert.True(table[^1].Z > table[^1].X);
        Assert.True(table[0].X > table[0].Z);
    }

    [Fact]
    public void The_camera_stays_above_the_disk_and_comes_closer()
    {
        var start = TrouNoirCamera.At(0).Position;
        var end = TrouNoirCamera.At(96).Position;
        Assert.True(end.Length() < start.Length());
        for (var t = 0.0; t <= 96.0; t += 1.0)
        {
            var p = TrouNoirCamera.At(t).Position;
            var r = new Vector2(p.X, p.Z).Length();
            Assert.True(r > TrouNoirDisk.OuterEdge * 1.2f || p.Y > 3.5f * TrouNoirDisk.HalfThickness(r), $"caméra dans le disque à t = {t}");
        }
    }

    private static (ulong Checksum, uint[] Cells) Simulate(int workers)
    {
        using var pool = new VilleCpuPool(workers, new VilleCpuLoad());
        var sim = new TrouNoirDiskSim(light: true);
        var cells = new uint[sim.Grid.Cells * 2];
        sim.Prepare(pool);
        sim.Reset(30 * TrouNoirDiskSim.TicksPerSecond);
        sim.Advance((30 * TrouNoirDiskSim.TicksPerSecond) + 1);
        sim.Publish(cells);
        return (sim.Checksum(), cells);
    }
}
