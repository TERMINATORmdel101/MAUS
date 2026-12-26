using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>La ville se lance seule par son nom, et son fil du processeur ne bloque rien ni ne mélange ses tampons.</summary>
/// <remarks>Jouée sans autre test : ce fil passe après tous les autres, et le contrôle complet, six séries à la fois, le laisse sinon sans un cœur.</remarks>
[Collection(VilleProcesseurAlone.Name)]
public class VilleSceneTests
{
    [Fact]
    public void The_city_comes_only_when_asked_by_name()
    {
        var scenes = BenchmarkProgram.CreateScenes(new HashSet<string>(["VILLE"], StringComparer.OrdinalIgnoreCase));
        var scene = Assert.Single(scenes);
        Assert.Equal(VilleScene.SceneId, scene.Id);
        scene.Dispose();
    }

    [Fact]
    public void The_exchange_gives_complete_buffers_in_order()
    {
        var exchange = new VilleCpuExchange<long[]>(new long[64], new long[64], new long[64]);
        const long Last = 2_000_000;
        var writer = new Thread(() =>
        {
            for (var n = 1L; n <= Last; n++)
            {
                Array.Fill(exchange.Writer, n);
                exchange.Publish();
            }
        });
        writer.Start();
        var seen = 0L;
        while (seen < Last)
        {
            var buffer = exchange.Acquire(out _);
            var first = buffer[0];
            Assert.All(buffer, value => Assert.Equal(first, value));
            Assert.True(first >= seen, "un résultat plus ancien est revenu");
            seen = first;
        }

        writer.Join();
    }

    [Fact]
    public void A_jump_in_time_gives_back_the_puddles_and_ripples_at_once_and_the_same_way()
    {
        var camera = new Vector3(0f, 1.6f, 50f);
        var first = StepOnce(60, camera);
        var second = StepOnce(60, camera);

        Assert.Contains(first.Water, cell => cell.A > 0);
        Assert.Contains(first.Ripples, cell => cell.A != 0 || cell.B != 0);
        Assert.Equal(VilleCpuFrame.MaxImpacts, first.ImpactCount);
        Assert.True(first.Water.AsSpan().SequenceEqual(second.Water), "les flaques changent d'un lancement à l'autre");
        Assert.True(first.Ripples.AsSpan().SequenceEqual(second.Ripples), "les ondulations changent d'un lancement à l'autre");
    }

    [Fact]
    public void The_puddles_fill_up_with_time()
    {
        var camera = new Vector3(0f, 1.6f, 50f);
        Assert.True(StepOnce(90, camera).Water.Sum(c => (long)c.A) > StepOnce(5, camera).Water.Sum(c => (long)c.A));
    }

    [Fact]
    public void Without_a_result_the_empty_frame_has_no_fields()
    {
        Assert.False(VilleCpuFrame.Empty.HasFields);
        Assert.Empty(VilleCpuFrame.Empty.Water);
        Assert.False(new VilleCpuFrame().HasFields);
    }

    [Fact]
    public void After_a_jump_the_frame_belongs_to_the_new_time()
    {
        using var thread = new VilleCpuThread(new VilleCpuWorkload(), workers: 2);
        thread.Start();
        thread.SetInput(60.0, new Vector3(0f, 1.6f, 50f));
        var frame = thread.AcquireAfterJump(60.0);

        Assert.True(frame.HasFields);
        Assert.InRange(frame.SimulationTime, 59.0, 61.0);
    }

    private static VilleCpuFrame StepOnce(double time, Vector3 camera)
    {
        using var pool = new VilleCpuPool(2, new VilleCpuLoad()) { LimitSeconds = 60 };
        var workload = new VilleCpuWorkload();
        var output = new VilleCpuFrame();
        var tick = VilleCpuThread.TickOf(time);
        workload.Prepare(pool);
        workload.Reset(tick, new VilleCpuView(camera, Vector3.UnitZ));
        workload.Publish(tick, output);
        return output;
    }

    private static ulong Fingerprint(VilleCpuFrame frame)
    {
        var hash = 14695981039346656037UL;
        Add(MemoryMarshal.AsBytes(frame.Water.AsSpan()));
        Add(MemoryMarshal.AsBytes(frame.Ripples.AsSpan()));
        Add(MemoryMarshal.AsBytes(frame.Impacts.AsSpan()));
        return (hash * 1099511628211UL) ^ (uint)frame.ImpactCount;

        void Add(ReadOnlySpan<byte> bytes)
        {
            foreach (var value in bytes)
            {
                hash = (hash ^ value) * 1099511628211UL;
            }
        }
    }

    private static VilleCpuView ViewAt(long tick) => VilleCpuView.Of(VilleCamera.At(tick * (double)VilleCpuThread.FixedStep));

    /// <summary>Mêmes pas : l'empreinte du résultat.</summary>
    private static ulong RunSteps(int workers)
    {
        using var pool = new VilleCpuPool(workers, new VilleCpuLoad()) { LimitSeconds = 60 };
        var workload = new VilleCpuWorkload();
        var output = new VilleCpuFrame();
        const long First = 3600;
        workload.Prepare(pool);
        workload.Reset(First, ViewAt(First));
        for (var tick = First + 1; tick <= First + 24; tick++)
        {
            workload.Advance(tick, ViewAt(tick));
        }

        workload.Publish(First + 24, output);
        return Fingerprint(output);
    }

    [Fact]
    public void The_same_steps_give_the_same_fingerprint_whatever_the_threads()
    {
        var reference = RunSteps(workers: 1);
        Assert.Equal(reference, RunSteps(workers: 2));
        Assert.Equal(reference, RunSteps(workers: 8));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(8)]
    public void The_thread_reaches_the_same_result_with_any_number_of_threads(int workers)
    {
        var expected = RunThread(1);
        Assert.Equal(expected, RunThread(workers));
    }

    private static ulong RunThread(int workers)
    {
        using var thread = new VilleCpuThread(new VilleCpuWorkload(), workers);
        thread.Start();
        var frame = VilleCpuFrame.Empty;
        for (var k = 0; k <= 12; k++)
        {
            var time = 30.0 + (k / 60.0);
            thread.SetInput(time, VilleCamera.At(time).Position);
            frame = thread.AcquireExact(time);
            Assert.Equal(VilleCpuThread.TickOf(time), frame.SimulationTick);
        }

        var fingerprint = Fingerprint(frame);
        var report = thread.Stop();
        Assert.Null(report.Failure);
        Assert.Equal(0, report.LateSkips);
        Assert.True(report.ResetMaxMilliseconds < 1000, "le retour à l'état établi doit rester sous la seconde");
        return fingerprint;
    }

    [Fact]
    public void A_failure_at_each_stage_is_reported_and_never_stops_the_rendering()
    {
        foreach (var stage in new[] { Stage.Prepare, Stage.PrepareMemory, Stage.Reset, Stage.Advance, Stage.Publish, Stage.Pool, Stage.PoolMemory })
        {
            using var thread = new VilleCpuThread(new BrokenWorkload(stage), workers: 2);
            var time = DriveUntilStopped(thread);
            Assert.False(thread.IsWorking, stage.ToString());

            // Le fil est mort : le rendu ne l'attend plus, et il continue avec ce qui a été publié.
            var start = DateTime.UtcNow;
            thread.AcquireAfterJump(time);
            thread.AcquireExact(time);
            thread.Acquire();
            Assert.True(DateTime.UtcNow - start < TimeSpan.FromSeconds(1), stage.ToString());
            Assert.NotNull(thread.Stop().Failure);
        }
    }

    [Fact]
    public void An_image_without_its_exact_step_is_counted()
    {
        using var thread = new VilleCpuThread(new BrokenWorkload(Stage.Prepare), workers: 1);
        var time = DriveUntilStopped(thread);
        Assert.False(thread.IsWorking);
        Assert.Equal(0, thread.ExactMisses);

        thread.AcquireExact(time);
        Assert.Equal(1, thread.ExactMisses);
    }

    [Fact]
    public void A_step_that_takes_too_long_is_reported()
    {
        using var thread = new VilleCpuThread(new BrokenWorkload(Stage.Slow), workers: 1, stepLimitSeconds: 0.01);
        DriveUntilStopped(thread);
        Assert.Contains("durée maximale", thread.Stop().Failure);
    }

    /// <summary>Le temps de la scène avance comme pendant une mesure, jusqu'à la fin du fil.</summary>
    private static double DriveUntilStopped(VilleCpuThread thread)
    {
        var time = 10.0;
        thread.SetInput(time, Vector3.Zero);
        thread.Start();
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (thread.IsWorking && DateTime.UtcNow < deadline)
        {
            time += 1.0 / 60.0;
            thread.SetInput(time, Vector3.Zero);
            thread.Acquire();
            Thread.Sleep(1);
        }

        return time;
    }

    private enum Stage
    {
        Prepare,
        PrepareMemory,
        Reset,
        Advance,
        Publish,
        Pool,
        PoolMemory,
        Slow,
    }

    /// <summary>Faux travail qui tombe en panne à l'étape choisie.</summary>
    private sealed class BrokenWorkload(Stage stage) : IVilleCpuWorkload
    {
        private VilleCpuPool _pool = null!;

        public void Prepare(VilleCpuPool pool)
        {
            _pool = pool;
            Fail(Stage.Prepare);
            if (stage == Stage.PrepareMemory)
            {
                OutOfMemory();
            }
        }

        public void Reset(long tick, VilleCpuView view) => Fail(Stage.Reset);

        public long Advance(long tick, VilleCpuView view)
        {
            Fail(Stage.Advance);
            if (stage == Stage.Slow)
            {
                Thread.Sleep(50);
            }

            if (stage is Stage.Pool or Stage.PoolMemory)
            {
                _pool.Run(16, line =>
                {
                    if (line == 15 && stage == Stage.PoolMemory)
                    {
                        OutOfMemory();
                    }

                    if (line == 15)
                    {
                        throw new InvalidOperationException("panne d'essai");
                    }
                });
            }

            return 1;
        }

        public long Publish(long tick, VilleCpuFrame output)
        {
            Fail(Stage.Publish);
            return 1;
        }

        /// <summary>Un vrai manque de mémoire : ce tableau dépasse la taille permise.</summary>
        private static void OutOfMemory() => GC.KeepAlive(new byte[int.MaxValue]);

        private void Fail(Stage at)
        {
            if (stage == at)
            {
                throw new InvalidOperationException("panne d'essai");
            }
        }
    }

    [Fact]
    public void There_is_one_alley_and_nothing_is_built_in_it()
    {
        foreach (var light in new[] { false, true })
        {
            var layout = VilleLayout.Create(light);
            Assert.DoesNotContain(layout.Lots, lot => lot.Side > 0f && lot.ZMax > VilleAlley.ZMin && lot.ZMin < VilleAlley.ZMax);
            Assert.DoesNotContain(layout.Signs, sign => sign.Center.X > 0f && sign.Center.Z + sign.HalfExtents(0f).Z > VilleAlley.ZMin && sign.Center.Z - sign.HalfExtents(0f).Z < VilleAlley.ZMax);
        }
    }

    [Fact]
    public void The_signs_follow_the_chosen_place()
    {
        foreach (var light in new[] { false, true })
        {
            var layout = VilleLayout.Create(light);
            var across = layout.Signs.Count(sign => sign.Across) / (double)layout.Signs.Count;
            Assert.InRange(across, 0.40, 0.50);

            // Plus de la moitié en blanc chaud : aucune composante n'y descend sous 0,4.
            var warm = layout.Signs.Count(sign => MathF.Min(sign.Color.X, MathF.Min(sign.Color.Y, sign.Color.Z)) > 0.4f) / (double)layout.Signs.Count;
            Assert.True(warm > 0.5, $"blanc chaud : {warm}");

            // Une enseigne en drapeau sort de la façade, au-dessus de la tête, sans dépasser sur la chaussée.
            foreach (var sign in layout.Signs.Where(sign => sign.Across))
            {
                var half = sign.HalfExtents(0.08f);
                Assert.True(sign.Center.Y - half.Y >= 3f);
                Assert.True(MathF.Abs(sign.Center.X) + half.X <= VilleLayout.FacadeX);
                Assert.True(MathF.Abs(sign.Center.X) - half.X >= VilleLayout.RoadHalfWidth);
            }
        }
    }

    [Fact]
    public void The_sidewalk_blades_are_in_the_layout_and_every_seed_fits_in_a_float()
    {
        foreach (var light in new[] { false, true })
        {
            var layout = VilleLayout.Create(light);
            foreach (var z in new[] { 79.5f, 91.2f, 104.8f })
            {
                Assert.Single(layout.Signs, sign => sign.Across && sign.Center.X > 0f && MathF.Abs(sign.Center.Z - z) < 1f);
            }

            Assert.All(layout.Signs, sign => Assert.InRange(sign.Seed, 0, VilleLayout.SeedMask));
            Assert.All(layout.Shops, shop => Assert.InRange(shop.Seed, 0, VilleLayout.SeedMask));
            Assert.All(layout.Lots, lot => Assert.InRange(lot.Seed, 0, VilleLayout.SeedMask));
        }
    }

    [Fact]
    public void Some_lots_have_no_sign()
    {
        var layout = VilleLayout.Create(light: false);
        var bare = layout.Lots.Count(lot => !layout.Signs.Any(sign =>
            MathF.Sign(sign.Center.X) == (int)lot.Side && sign.Center.Z >= lot.ZMin && sign.Center.Z <= lot.ZMax));
        Assert.InRange(bare / (double)layout.Lots.Count, 0.15, 0.40);
    }

    [Fact]
    public void The_camera_stays_in_the_open_and_keeps_the_vanishing_point_away_from_the_center()
    {
        for (var time = 0.0; time <= 96.0; time += 0.25)
        {
            var position = VilleCamera.At(time).Position;
            var inAlley = position.Z > VilleAlley.ZMin && position.Z < VilleAlley.ZMax && position.X < VilleAlley.XEnd;
            Assert.True(MathF.Abs(position.X) < VilleLayout.FacadeX || inAlley, $"caméra dans un mur à t = {time}");
        }

        foreach (var time in new[] { 5.0, 30.0, 60.0 })
        {
            var pose = VilleCamera.At(time);
            var forward = Vector3.Normalize(pose.Target - pose.Position);
            var halfWidth = MathF.Tan(pose.FovYDegrees * MathF.PI / 360f) * 16f / 9f;
            var vanishing = MathF.Abs(forward.X / forward.Z) / halfWidth;
            Assert.InRange(vanishing, 0.2f, 0.6f);
            Assert.InRange(pose.FovYDegrees, 30f, 36f);
        }
    }

    [Fact]
    public void The_exposure_depends_on_the_time_alone()
    {
        Assert.Equal(VilleLook.ExposureAt(30), VilleLook.GradeAt(30).Exposure);
        Assert.InRange(VilleLook.ExposureAt(0), 0.9f, 1.1f);
        Assert.True(VilleLook.ExposureAt(96) > VilleLook.ExposureAt(60), "la ruelle, plus sombre, demande plus d'exposition");
    }

    [Fact]
    public void The_capture_option_reads_a_sequence()
    {
        Assert.True(BenchOptions.TryParse(["--capture", "x", "--sequence", "4"], elevated: false, out var options, out _));
        Assert.Equal(4, options.Sequence);
        Assert.True(BenchOptions.TryParse(["--capture", "x"], elevated: false, out options, out _));
        Assert.Equal(1, options.Sequence);
        Assert.False(BenchOptions.TryParse(["--sequence", "beaucoup"], elevated: false, out _, out _));
    }

    [Fact]
    public void Every_module_of_the_plan_is_registered_without_touching_the_scene()
    {
        // Les noms sont ceux de MAUS_VILLE_SANS ; les interfaces que chaque module porte suffisent à la route.
        var names = typeof(VilleScene).Assembly.GetTypes()
            .Where(type => typeof(IVilleModule).IsAssignableFrom(type) && !type.IsInterface)
            .Select(type => ((IVilleModule)Activator.CreateInstance(type)!).Name)
            .Order(StringComparer.Ordinal);
        Assert.Equal<string[]>(["brume", "debris", "enseignes", "film", "flou", "immeubles", "lumieres", "mobilier", "pluie", "reflets", "rue", "ruelle"], [.. names]);
    }

    [Fact]
    public void The_thread_publishes_without_waiting_and_reports_its_load()
    {
        using var thread = new VilleCpuThread(new VilleCpuWorkload(), workers: 2);
        thread.Start();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (thread.Acquire().Sequence == 0 && DateTime.UtcNow < deadline)
        {
            thread.SetInput(1.0, Vector3.Zero);
        }

        var report = thread.Stop();
        Assert.Null(report.Failure);
        Assert.True(report.Units > 0);
        Assert.True(report.CpuSeconds > 0, "le fil a consommé du processeur");
    }

    [Fact]
    public void The_waits_are_summed_apart_from_the_steps()
    {
        using var thread = new VilleCpuThread(new VilleCpuWorkload(), workers: 2);
        thread.SetInput(0.0, VilleCamera.At(0.0).Position);
        thread.Start();
        thread.AcquireAfterJump(0.0);
        thread.SetInput(0.05, VilleCamera.At(0.05).Position);
        Assert.Equal(VilleCpuThread.TickOf(0.05), thread.AcquireExact(0.05).SimulationTick);
        Assert.Equal(0, thread.ExactMisses);
        Thread.Sleep(20);

        var report = thread.Stop();
        Assert.Null(report.Failure);
        Assert.True(report.Steps > 0, "les pas ont tourné");
        Assert.Equal(2, report.JumpWaits);
        Assert.True(report.JumpWaitTotalMilliseconds >= report.JumpWaitMaxMilliseconds);
        Assert.Contains("attentes", report.Describe());
    }

    [Fact]
    public void Shops_stand_on_their_own_lot_after_the_alley_cut()
    {
        // Le tirage vient après la coupe de la ruelle : sinon VilleShop.Lot désignerait une autre parcelle.
        var layout = VilleLayout.Create(light: false);
        Assert.NotEmpty(layout.Shops);
        foreach (var shop in layout.Shops)
        {
            var lot = layout.Lots[shop.Lot];
            Assert.Equal(lot.Side * VilleLayout.FacadeX, shop.Center.X);
            Assert.True(shop.Size.X > 0f, "une vitrine a une largeur");
            Assert.InRange(shop.Center.Z - (shop.Size.X / 2f), lot.ZMin, lot.ZMax);
            Assert.InRange(shop.Center.Z + (shop.Size.X / 2f), lot.ZMin, lot.ZMax);
        }

        Assert.Equal<VilleShop>([.. layout.Shops], [.. VilleLayout.Create(light: false).Shops]);
    }
}
