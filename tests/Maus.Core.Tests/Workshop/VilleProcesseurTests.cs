using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Maus.Bench.Scenes.Ville;
using Xunit.Abstractions;

namespace Maus.Core.Tests.Workshop;

/// <summary>Le travail du processeur de la ville : partie fixe bornée et juste, charge de mesure stable, chiffres de coût.</summary>
/// <remarks>Seul pendant qu'il tourne : le compte des octets alloués et les temps ne doivent pas prendre ceux des autres tests.</remarks>
[Collection(VilleProcesseurAlone.Name)]
public class VilleProcesseurTests(ITestOutputHelper output)
{
    [Fact]
    public void The_water_stays_bounded_over_a_long_run()
    {
        // Une capture ne voit que quelques pas : ici, vingt secondes continues après la fin du remplissage.
        using var pool = new VilleCpuPool(4, new VilleCpuLoad());
        var workload = new VilleCpuWorkload();
        workload.Prepare(VilleLayout.Create(light: true), pool, light: true);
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
        using var pool = new VilleCpuPool(4, new VilleCpuLoad());
        var workload = new VilleCpuWorkload();
        var frame = new VilleCpuFrame();
        workload.Prepare(VilleLayout.Create(light: true), pool, light: true);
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
    public void The_crowns_fall_on_the_ground_in_front_of_the_camera()
    {
        using var pool = new VilleCpuPool(2, new VilleCpuLoad());
        var workload = new VilleCpuWorkload();
        var frame = new VilleCpuFrame();
        workload.Prepare(VilleLayout.Create(light: true), pool, light: true);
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
    public void The_measuring_load_stays_stable_and_proves_its_computation()
    {
        using var pool = new VilleCpuPool(Math.Max(2, VilleCpuThread.DefaultWorkers(light: false)), new VilleCpuLoad());
        var workload = new VilleCpuWorkload();
        workload.Prepare(VilleLayout.Create(light: false), pool, light: false);
        var units = 0L;
        for (var k = 0; k < VilleCpuWorkload.SlicesPerCycle * 3; k++)
        {
            units += workload.Surplus();
        }

        var speed = workload.Wind!.MaxSpeed();
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"trois cycles : {units / 1e6:0.0} M unités, vent au plus {speed:0.00} m/s, contrôle {workload.SurplusChecksum:X16}"));
        Assert.True(float.IsFinite(speed));
        Assert.InRange(speed, 0.1f, 30f);
    }

    [Fact]
    public void Steps_slices_and_publications_allocate_nothing()
    {
        using var pool = new VilleCpuPool(3, new VilleCpuLoad());
        var workload = new VilleCpuWorkload();
        var frame = new VilleCpuFrame();
        workload.Prepare(VilleLayout.Create(light: false), pool, light: false);
        workload.Reset(3600, VilleCpuView.Of(VilleCamera.At(30.0)));

        // Un premier tour chauffe le compilateur ; seul le second est compté.
        for (var round = 0; round < 2; round++)
        {
            var before = GC.GetTotalAllocatedBytes(precise: true);
            for (var tick = 3601L + (round * 10); tick <= 3610 + (round * 10); tick++)
            {
                workload.Advance(tick, VilleCpuView.Of(VilleCamera.At(tick / 120.0)));
                workload.Surplus();
            }

            for (var k = 0; k < VilleCpuWorkload.SlicesPerCycle; k++)
            {
                workload.Surplus();
            }

            workload.Publish(3610 + (round * 10), frame);
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            if (round == 1)
            {
                output.WriteLine($"octets alloués : {allocated}");
                Assert.True(allocated < 4096, $"{allocated} octets alloués par la partie fixe ou la charge de mesure");
            }
        }
    }

    /// <summary>Les chiffres de coût, indicatifs (machine partagée, Debug ou Release selon la commande) : à lire dans la sortie du test.</summary>
    [Fact]
    public void Cost_figures_are_written_for_the_notes()
    {
        var layout = VilleLayout.Create(light: false);
        foreach (var workers in new[] { 1, 2, 4, VilleCpuThread.DefaultWorkers(light: false) })
        {
            using var pool = new VilleCpuPool(workers, new VilleCpuLoad());
            var workload = new VilleCpuWorkload();
            var frame = new VilleCpuFrame();
            var watch = Stopwatch.StartNew();
            workload.Prepare(layout, pool, light: false);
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
            var stages = new double[VilleCpuWorkload.SlicesPerCycle];
            var surplusUnits = 0L;
            watch.Restart();
            for (var k = 0; k < VilleCpuWorkload.SlicesPerCycle * 2; k++)
            {
                var stage = workload.NextStage;
                var slice = Stopwatch.StartNew();
                surplusUnits += workload.Surplus();
                stages[stage] = Math.Max(stages[stage], slice.Elapsed.TotalMilliseconds);
            }

            var cycle = watch.Elapsed.TotalMilliseconds / 2;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{workers} fils : préparation {prepare:0} ms, retour {reset:0.0} ms, pas fixe {step:0.00} ms ({stepUnits:0.0} M unités/s), écriture {publish:0.00} ms, cycle de charge {cycle:0} ms ({surplusUnits / (cycle * 2e3):0.0} M unités/s), tranches au pire {string.Join(" ", stages.Select(s => s.ToString("0.0", CultureInfo.InvariantCulture)))} ms"));
        }
    }
}

/// <summary>Collection jouée sans aucun autre test en parallèle.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class VilleProcesseurAlone
{
    public const string Name = "Processeur de la ville, seul";
}
