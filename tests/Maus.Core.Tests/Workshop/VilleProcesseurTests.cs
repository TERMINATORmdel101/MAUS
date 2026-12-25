using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;
using Xunit.Abstractions;

namespace Maus.Core.Tests.Workshop;

/// <summary>Le travail du processeur de la ville : borné et juste, sans rien allouer, et ses chiffres de coût.</summary>
/// <remarks>Seul pendant qu'il tourne : le compte des octets alloués et les temps ne doivent pas prendre ceux des autres tests.</remarks>
[Collection(VilleProcesseurAlone.Name)]
public class VilleProcesseurTests(ITestOutputHelper output)
{
    [Fact]
    public void The_water_stays_bounded_over_a_long_run()
    {
        // Une capture ne voit que quelques pas : ici, vingt secondes continues après la fin du remplissage.
        using var pool = new VilleCpuPool(4, new VilleCpuLoad()) { LimitSeconds = 60 };
        var workload = new VilleCpuWorkload();
        workload.Prepare(pool);
        const long First = 96 * VilleCpuThread.TicksPerSecond;
        var camera = new Vector3(0f, 1.6f, 60f);
        workload.Reset(First, new VilleCpuView(camera, Vector3.UnitZ));
        var start = workload.Water.Volume();
        var volumes = new List<double>();
        var energies = new List<double>();
        for (var tick = First + 1; tick <= First + (20 * VilleCpuThread.TicksPerSecond); tick++)
        {
            workload.Advance(tick, new VilleCpuView(camera, Vector3.UnitZ));
            if (tick % VilleCpuThread.TicksPerSecond == 0)
            {
                volumes.Add(workload.Water.Volume());
                energies.Add(workload.Ripples.Energy());
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"volume : départ {start:0.000} m³, puis {string.Join(" ", volumes.Select(v => v.ToString("0.000", CultureInfo.InvariantCulture)))}"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"énergie des ondes : {string.Join(" ", energies.Select(e => e.ToString("0.000e0", CultureInfo.InvariantCulture)))}"));
        Assert.All(volumes, v => Assert.InRange(v, start * 0.95, start * 1.05));

        // Pas de pente sur les dix dernières secondes : moins de 1 % d'écart entre leurs deux moitiés.
        var early = volumes.Skip(10).Take(5).Average();
        var late = volumes.Skip(15).Average();
        Assert.InRange(late / early, 0.99, 1.01);
        Assert.All(energies, e => Assert.InRange(e, energies[0] * 0.5, energies[0] * 2.0));
    }

    [Fact]
    public void The_ground_has_puddles_film_and_rings_in_believable_amounts()
    {
        using var pool = new VilleCpuPool(4, new VilleCpuLoad()) { LimitSeconds = 60 };
        var workload = new VilleCpuWorkload();
        var frame = new VilleCpuFrame();
        workload.Prepare(pool);
        const long Tick = 60 * VilleCpuThread.TicksPerSecond;
        var view = new VilleCpuView(new Vector3(0f, 1.6f, 80f), Vector3.UnitZ);
        workload.Reset(Tick, view);
        for (var tick = Tick + 1; tick <= Tick + 60; tick++)
        {
            workload.Advance(tick, view);
        }

        workload.Publish(Tick + 60, frame);

        var road = 0;
        var puddles = 0;
        var films = 0;
        var deepest = 0f;
        var fastest = 0f;
        for (var row = 0; row < VilleWaterSpec.WaterLength; row++)
        {
            for (var column = 0; column < VilleWaterSpec.WaterWidth; column++)
            {
                var x = VilleWaterSpec.WaterMinX + ((column + 0.5f) * VilleWaterSpec.WaterCell);
                var cell = frame.Water[(row * VilleWaterSpec.WaterWidth) + column];
                var depth = cell.A * VilleWaterSpec.WaterUnit;
                deepest = MathF.Max(deepest, depth);
                fastest = MathF.Max(fastest, cell.B * VilleWaterSpec.FlowUnit);
                if (MathF.Abs(x) < VilleLayout.RoadHalfWidth)
                {
                    road++;
                    puddles += depth > 0.002f ? 1 : 0;
                    films += depth > 0.0002f && depth <= 0.002f ? 1 : 0;
                }
            }
        }

        var slopes = frame.Ripples.Select(r => MathF.Sqrt((r.A * (float)r.A) + (r.B * (float)r.B)) * VilleWaterSpec.SlopeUnit).Where(s => s > 0.002f).Order().ToArray();
        var ringShare = slopes.Length / (double)frame.Ripples.Length;
        var slopeMean = slopes.Length > 0 ? slopes[slopes.Length * 9 / 10] : 0f;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"chaussée : flaques (plus de 2 mm) {100.0 * puddles / road:0.0} %, nappe visible {100.0 * films / road:0.0} %, plus profond {deepest * 1000f:0.0} mm, plus rapide {fastest:0.00} m/s"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"ondulations : {100.0 * ringShare:0.0} % des cases en mouvement, pente au 9e décile {slopeMean:0.000}, couronnes {frame.ImpactCount}"));
        Assert.InRange(100.0 * puddles / road, 3.0, 45.0);
        Assert.InRange(deepest, 0.004f, 0.06f);
        Assert.InRange(slopeMean, 0.005f, 0.4f);
        Assert.Equal(VilleCpuFrame.MaxImpacts, frame.ImpactCount);
    }

    [Fact]
    public void The_street_drains_to_a_thin_stream_along_the_kerbs()
    {
        // Une rue mouillée, pas inondée : l'eau libre (celle que le dessin montre comme une flaque) court au pied des bordures, le milieu de la
        // chaussée et les trottoirs s'égouttent et ne gardent que quelques flaques.
        using var pool = new VilleCpuPool(4, new VilleCpuLoad()) { LimitSeconds = 60 };
        var water = new VilleCpuStreetWater();
        var frame = new VilleCpuFrame();
        water.Prepare(pool);
        var puddleStart = VilleMateriauxTests.Constant(ShaderLibrary.Resolve("ville_water.hlsli", 0), "PuddleStart");
        foreach (var time in new[] { 0.0, 50.0, 96.0 })
        {
            water.Reset(time, pool);
            water.Publish(pool, frame);

            double Share(float from, float to)
            {
                var cells = 0;
                var free = 0;
                for (var row = 0; row < VilleWaterSpec.WaterLength; row++)
                {
                    var z = VilleWaterSpec.WaterMinZ + ((row + 0.5f) * VilleWaterSpec.WaterCell);
                    for (var column = 0; z < 130f && column < VilleWaterSpec.WaterWidth; column++)
                    {
                        var across = MathF.Abs(VilleWaterSpec.WaterMinX + ((column + 0.5f) * VilleWaterSpec.WaterCell));
                        if (across >= from && across < to)
                        {
                            cells++;
                            free += frame.Water[(row * VilleWaterSpec.WaterWidth) + column].A * VilleWaterSpec.WaterUnit > puddleStart ? 1 : 0;
                        }
                    }
                }

                return 100.0 * free / cells;
            }

            const float Kerb = VilleLayout.RoadHalfWidth;
            var middle = Share(0f, 1f);
            var lanes = Share(0f, Kerb - VilleCpuGround.GutterWidth - 0.2f);
            var stream = Share(Kerb - 0.25f, Kerb);
            var walks = Share(Kerb, VilleLayout.FacadeX);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"t = {time:0} s : milieu {middle:0.0} %, voies {lanes:0.0} %, pied des bordures {stream:0.0} %, trottoirs {walks:0.0} %"));
            Assert.InRange(middle, 0.0, 1.0);
            Assert.InRange(lanes, 0.5, 12.0);
            Assert.InRange(stream, 60.0, 100.0);
            Assert.InRange(walks, 1.0, 15.0);
        }
    }

    [Fact]
    public void The_crowns_fall_on_the_ground_in_front_of_the_camera()
    {
        using var pool = new VilleCpuPool(2, new VilleCpuLoad()) { LimitSeconds = 60 };
        var workload = new VilleCpuWorkload();
        var frame = new VilleCpuFrame();
        workload.Prepare(pool);
        var camera = new Vector3(-2f, 1.6f, 40f);
        workload.Reset(4800, new VilleCpuView(camera, Vector3.UnitZ));
        workload.Publish(4800, frame);
        for (var i = 0; i < frame.ImpactCount; i++)
        {
            var p = frame.Impacts[i].PositionAge;
            Assert.True(p.Z > camera.Z, "une couronne derrière la caméra");
            Assert.True(MathF.Abs(p.X) <= VilleLayout.FacadeX, "une couronne dans un immeuble");
            Assert.InRange(p.W, 0f, 1f);
            var expected = MathF.Abs(p.X) < VilleLayout.RoadHalfWidth ? 0.01f : VilleLayout.SidewalkHeight + 0.01f;
            Assert.Equal(expected, p.Y, 4);
        }
    }

    [Fact]
    public void Steps_and_publications_allocate_nothing()
    {
        using var pool = new VilleCpuPool(3, new VilleCpuLoad()) { LimitSeconds = 60 };
        var workload = new VilleCpuWorkload();
        var frame = new VilleCpuFrame();
        workload.Prepare(pool);
        workload.Reset(3600, VilleCpuView.Of(VilleCamera.At(30.0)));

        // Un premier tour chauffe le compilateur ; seul le second est compté.
        for (var round = 0; round < 2; round++)
        {
            var before = GC.GetTotalAllocatedBytes(precise: true);
            for (var tick = 3601L + (round * 10); tick <= 3610 + (round * 10); tick++)
            {
                workload.Advance(tick, VilleCpuView.Of(VilleCamera.At(tick / 120.0)));
            }

            workload.Publish(3610 + (round * 10), frame);
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            if (round == 1)
            {
                output.WriteLine($"octets alloués : {allocated}");
                Assert.True(allocated < 4096, $"{allocated} octets alloués par les pas ou l'écriture");
            }
        }
    }

    /// <summary>Les chiffres de coût, indicatifs (ils dépendent du processeur et de ce qui tourne à côté, en Debug ou en Release selon la commande) : à lire dans la sortie du test.</summary>
    [Fact]
    public void Cost_figures_are_written_for_the_notes()
    {
        foreach (var workers in new[] { 1, 2, 4, VilleCpuThread.DefaultWorkers(light: false) })
        {
            using var pool = new VilleCpuPool(workers, new VilleCpuLoad()) { LimitSeconds = 60 };
            var workload = new VilleCpuWorkload();
            var frame = new VilleCpuFrame();
            var watch = Stopwatch.StartNew();
            workload.Prepare(pool);
            var prepare = watch.Elapsed.TotalMilliseconds;
            const long First = 30 * VilleCpuThread.TicksPerSecond;
            watch.Restart();
            workload.Reset(First, VilleCpuView.Of(VilleCamera.At(30.0)));
            var reset = watch.Elapsed.TotalMilliseconds;
            var units = 0L;
            watch.Restart();
            const int Steps = 240;
            for (var tick = First + 1; tick <= First + Steps; tick++)
            {
                units += workload.Advance(tick, VilleCpuView.Of(VilleCamera.At(tick / 120.0)));
            }

            var step = watch.Elapsed.TotalMilliseconds / Steps;
            var stepUnits = units / (watch.Elapsed.TotalSeconds * 1e6);
            watch.Restart();
            for (var n = 0; n < 20; n++)
            {
                workload.Publish(First + Steps, frame);
            }

            var publish = watch.Elapsed.TotalMilliseconds / 20;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{workers} fils : préparation {prepare:0} ms, retour {reset:0.0} ms, pas {step:0.00} ms ({stepUnits:0.0} M unités/s), écriture {publish:0.00} ms"));
        }
    }
}

/// <summary>Collection jouée sans aucun autre test en parallèle.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class VilleProcesseurAlone
{
    public const string Name = "Processeur de la ville, seul";
}
