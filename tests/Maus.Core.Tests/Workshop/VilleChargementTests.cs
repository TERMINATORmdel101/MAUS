using System.Collections.Concurrent;
using System.Diagnostics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Le chargement de la ville calcule ses textures à côté : ce qu'elles contiennent ne change pas d'un octet, tout arrive à la carte par le fil du
/// chargement, et une ville quittée en route ne laisse rien derrière elle. Sans carte : <see cref="FakeDevice"/> note ce qu'on lui demande.
/// </summary>
public class VilleChargementTests
{
    /// <summary>Largement au-dessus de ce que dure chaque attente : un essai bloqué échoue au lieu de ne jamais finir.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public void Only_a_few_results_are_held_at_a_time_and_each_is_sent_once_by_the_loading_thread()
    {
        const int Together = 3;
        using var queue = new VilleLoadQueue(Together);
        var here = Environment.CurrentManagedThreadId;
        var sent = new List<int>();
        var (held, most) = (0, 0);
        for (var i = 0; i < 40; i++)
        {
            var number = i;
            queue.Add(_ =>
            {
                Max(ref most, Interlocked.Increment(ref held));
                Thread.SpinWait(number * 50);
                return () =>
                {
                    Assert.Equal(here, Environment.CurrentManagedThreadId);
                    sent.Add(number);
                    Interlocked.Decrement(ref held);
                };
            });
            if (i % 5 == 0)
            {
                queue.Send(all: false);
            }
        }

        queue.Send(all: true);

        Assert.Equal(Enumerable.Range(0, 40), sent.Order());
        Assert.Equal(0, held);
        Assert.InRange(most, 1, Together);
    }

    [Fact]
    public void Sending_what_is_ready_never_waits_for_the_rest()
    {
        using var queue = new VilleLoadQueue(2);
        using var open = new ManualResetEventSlim();
        var sent = 0;
        queue.Add(loops =>
        {
            Assert.True(open.Wait(Limit, loops.CancellationToken));
            return () => sent++;
        });

        queue.Send(all: false);
        Assert.Equal(0, sent);

        open.Set();
        queue.Send(all: true);
        Assert.Equal(1, sent);
    }

    /// <summary>Le benchmark choisit sa phrase d'après le type de l'erreur : un fichier abîmé ne doit pas arriver emballé dans une autre.</summary>
    [Fact]
    public void An_error_of_the_calculation_comes_out_as_it_is()
    {
        using var queue = new VilleLoadQueue(2);
        var error = new InvalidDataException("image abîmée");
        queue.Add(_ => throw error);

        Assert.Same(error, Assert.Throws<InvalidDataException>(() => queue.Send(all: true)));
    }

    [Fact]
    public void A_queue_left_on_the_way_stops_what_runs_and_never_starts_the_rest()
    {
        var queue = new VilleLoadQueue(2);
        using var running = new CountdownEvent(2);
        var (started, ended) = (0, 0);
        for (var i = 0; i < 9; i++)
        {
            queue.Add(loops =>
            {
                Interlocked.Increment(ref started);
                running.Signal();
                loops.CancellationToken.WaitHandle.WaitOne(Limit);
                // Un vrai calcul ne s'arrête qu'à sa ligne suivante : l'abandon doit l'attendre, sinon il écrirait dans une scène libérée.
                Thread.Sleep(80);
                Interlocked.Increment(ref ended);
                loops.CancellationToken.ThrowIfCancellationRequested();
                return () => Assert.Fail("rien ne doit partir à la carte après l'abandon");
            });
        }

        Assert.True(running.Wait(Limit));
        queue.Dispose();

        Assert.Equal((2, 2), (started, ended));
        Assert.True(SpinWait.SpinUntil(() => !queue.IsWorking, Limit));
        queue.Dispose();
        queue.Send(all: true);
    }

    /// <summary>
    /// Les fils partagés restent aux boucles des modules, et le fil du rendu passe devant : sur quatre cœurs, un module attendait sinon plus de trois
    /// secondes que la plus longue des textures finisse.
    /// </summary>
    [Fact]
    public void The_loops_of_a_calculation_stay_on_its_own_threads_behind_everyone()
    {
        using var queue = new VilleLoadQueue(1);
        using var seen = new ManualResetEventSlim();
        var places = new ConcurrentBag<(bool Shared, ThreadPriority Priority)>();
        queue.Add(loops =>
        {
            Parallel.For(0, 200, loops, _ =>
            {
                places.Add((Thread.CurrentThread.IsThreadPoolThread, Thread.CurrentThread.Priority));
                Thread.SpinWait(2000);
            });
            seen.Set();
            return () => { };
        });

        Assert.True(seen.Wait(Limit));
        Assert.Equal([(false, ThreadPriority.Lowest)], places.Distinct());

        // Une fois tout envoyé, aucun fil ne reste derrière pendant la mesure.
        queue.Send(all: true);
        Assert.True(SpinWait.SpinUntil(() => !queue.IsWorking, Limit));
    }

    /// <summary>Plus de calculs que de fils, chacun attendant ses propres boucles : aucun ne doit attendre un fil qui attend lui-même.</summary>
    [Fact]
    public async Task Calculations_that_all_wait_for_their_loops_do_not_block_each_other()
    {
        // Pas de « using » : bloquée, la file attendrait aussi pour se libérer, et l'essai ne finirait jamais au lieu d'échouer.
        var many = Environment.ProcessorCount * 2;
        var queue = new VilleLoadQueue(many);
        var (turns, sent) = (0, 0);
        for (var i = 0; i < many; i++)
        {
            queue.Add(loops =>
            {
                Parallel.For(0, 8, loops, _ => Parallel.For(0, 8, loops, _ => Interlocked.Increment(ref turns)));
                return () => sent++;
            });
        }

        await Task.Run(() => queue.Send(all: true)).WaitAsync(Limit);

        Assert.Equal((many * 64, many), (turns, sent));
        queue.Dispose();
    }

    [Fact]
    public void Every_level_of_every_texture_arrives_once_and_whole_from_the_loading_thread()
    {
        using var device = new FakeDevice();
        var layout = VilleLayout.Create(light: true);
        var load = new VilleLoad(new SceneContext(device, new ShaderLibrary(), null!) { Light = true }, layout, null!);
        var bank = VilleMaterialBank.Acquire(load);
        Assert.Same(bank, VilleMaterialBank.Acquire(load));
        bank.Send(all: true);

        Assert.Equal(6, device.Textures.Count);
        foreach (var texture in device.Textures)
        {
            var expected = Enumerable.Range(0, texture.Desc.Slices).SelectMany(slice => Enumerable.Range(0, texture.Desc.MipLevels)
                .Select(mip => (slice, mip, texture.Desc.MipWidth(mip) * texture.Desc.MipHeight(mip) * 4, texture.Desc.MipWidth(mip) * 4)));
            Assert.Equal(expected, texture.Uploads.Order());
        }

        Assert.Equal([Environment.CurrentManagedThreadId], device.Threads.Distinct());
        bank.Dispose();
        Assert.All(device.Textures, texture => Assert.Equal(0, texture.Disposed));
        bank.Dispose();
        Assert.All(device.Textures, texture => Assert.Equal(1, texture.Disposed));
    }

    /// <summary>
    /// La carte refuse un tampon au milieu du chargement : l'erreur sort telle quelle, et la scène se libère sans attendre dix secondes le fil du
    /// processeur, qui se préparait à côté.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    public void A_city_whose_loading_fails_gives_the_reason_and_leaves_nothing_running(int buffers)
    {
        using var device = new FakeDevice();
        using var post = new PostProcess(device, new ShaderLibrary(), new RenderSize(64, 36));
        var scene = new VilleScene();
        device.BuffersLeft = buffers;

        var error = Assert.Throws<InvalidOperationException>(() => scene.Load(new SceneContext(device, new ShaderLibrary(), post) { Light = true }));

        Assert.Equal(FakeDevice.Refusal, error.Message);
        var watch = Stopwatch.StartNew();
        scene.Dispose();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(9), $"libérée en {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal([Environment.CurrentManagedThreadId], device.Threads.Distinct());
    }

    [Fact]
    public void The_levels_of_detail_are_those_of_the_shared_code()
    {
        var random = new Random(11);
        foreach (var size in new[] { 1, 2, 8, 256 })
        {
            // Du bruit, puis un dégradé : une moyenne tombe alors souvent tout près du passage d'un octet au suivant.
            var noise = new byte[size * size * 4];
            random.NextBytes(noise);
            var ramp = Enumerable.Range(0, noise.Length).Select(i => (byte)((i % (size * 4)) + (i / (size * 4)))).ToArray();
            foreach (var pixels in new[] { noise, ramp })
            {
                AssertSame(ImageAssets.MipChain(pixels, size, size, ImageRole.Color), VilleScans.Levels(pixels, size, size, isColor: true));
                AssertSame(ImageAssets.MipChain(pixels, size, size, ImageRole.Data), VilleScans.Levels(pixels, size, size, isColor: false));
            }

            // Mode léger : les niveaux les plus fins sont sautés.
            AssertSame(ImageAssets.MipChain(noise, size, size, ImageRole.Color).TakeLast(1), VilleScans.Levels(noise, size, 1, isColor: true));
        }

        static void AssertSame(IEnumerable<(byte[] Pixels, int Width, int Height)> expected, List<byte[]> levels) =>
            Assert.Equal(expected.Select(level => level.Pixels), levels);
    }

    /// <summary>Le bruit lu dans une table donne, au bit près, celui qu'on tire coin par coin ; il boucle, et se lit aussi en dehors de l'image.</summary>
    [Fact]
    public void The_noises_read_from_a_table_are_those_drawn_corner_by_corner()
    {
        var random = new Random(3);
        var clouds = new VilleMaterialBake.Clouds(5, 3, 4, 77u);
        var places = Enumerable.Range(0, 97).Select(i => i / 97f).ToArray();
        var line = new float[places.Length];
        for (var n = 0; n < 60; n++)
        {
            var v = n == 0 ? 0f : random.NextSingle();
            clouds.Line(places, v, line);
            Assert.Equal(places.Select(u => Drawn(u, v)), line);
            var (outsideU, outsideV) = ((random.NextSingle() * 6f) - 3f, (random.NextSingle() * 6f) - 3f);
            Assert.Equal(Drawn(outsideU, outsideV), clouds.At(outsideU, outsideV));
        }

        var trail = new VilleMaterialBake.Trail(9u);
        var (x, y) = (-20f, 7f);
        for (var n = 0; n < 4000; n++)
        {
            // De petits pas, puis un saut : la case gardée ne doit jamais servir à une autre.
            (x, y) = n % 500 == 499 ? (random.NextSingle() * 900f, random.NextSingle() * -900f) : (x + 0.07f, y - 0.03f);
            Assert.Equal(VilleCpuNoise.Value(x, y, 9u), trail.Value(x, y));
        }

        static float Drawn(float u, float v)
        {
            var (sum, weight, total) = (0f, 0.5f, 0f);
            for (var octave = 0; octave < 4; octave++)
            {
                var (periodX, periodY) = (5 << octave, 3 << octave);
                var (px, py) = (u * periodX, v * periodY);
                var (ix, iy) = ((int)MathF.Floor(px), (int)MathF.Floor(py));
                var (fx, fy) = (px - ix, py - iy);
                var sx = fx * fx * fx * ((fx * ((fx * 6f) - 15f)) + 10f);
                var sy = fy * fy * fy * ((fy * ((fy * 6f) - 15f)) + 10f);
                float Corner(int dx, int dy) => VilleMaterialBake.Draw(Modulo(ix + dx, periodX), Modulo(iy + dy, periodY), 77u + ((uint)octave * 131u)) / (float)uint.MaxValue;
                var (a, b, c, d) = (Corner(0, 0), Corner(1, 0), Corner(0, 1), Corner(1, 1));
                sum += weight * (a + ((b - a) * sx) + ((c - a) * sy) + ((a - b - c + d) * sx * sy));
                total += weight;
                weight *= 0.5f;
            }

            return sum / total;
        }
    }

    [Fact]
    public void The_cells_read_from_a_table_are_the_nearest_ones()
    {
        const int PeriodX = 4;
        const int PeriodY = 7;
        var random = new Random(5);
        var cells = new VilleMaterialBake.Cells(PeriodX, PeriodY, 31u);
        for (var n = 0; n < 2000; n++)
        {
            var (x, y) = ((random.NextSingle() * 20f) - 10f, (random.NextSingle() * 20f) - 10f);
            var around = new List<(float Distance, uint Id)>();
            for (var j = -1; j <= 1; j++)
            {
                for (var i = -1; i <= 1; i++)
                {
                    var (cellX, cellY) = ((int)MathF.Floor(x) + i, (int)MathF.Floor(y) + j);
                    var id = VilleMaterialBake.Draw(Modulo(cellX, PeriodX), Modulo(cellY, PeriodY), 31u);
                    var (dx, dy) = (cellX + ((id & 0xFFFF) / 65535f) - x, cellY + ((id >> 16) / 65535f) - y);
                    around.Add((MathF.Sqrt((dx * dx) + (dy * dy)), id));
                }
            }

            around.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            Assert.Equal(around[0].Distance, cells.Nearest(x, y, out var nearest), 1e-4f);
            Assert.Equal(around[0].Id, nearest);
            var edge = cells.Edge(x, y, out var between);
            Assert.InRange(edge, 0f, around[1].Distance);
            Assert.Equal(around[0].Id ^ around[1].Id, between);
        }
    }

    private static int Modulo(int value, int period) => ((value % period) + period) % period;

    private static void Max(ref int most, int value)
    {
        for (var seen = Volatile.Read(ref most); value > seen;)
        {
            var before = Interlocked.CompareExchange(ref most, value, seen);
            if (before == seen)
            {
                return;
            }

            seen = before;
        }
    }

    /// <summary>Une carte qui ne dessine rien : elle note les textures, leurs envois et les fils qui l'appellent, et refuse un tampon quand on le lui dit.</summary>
    private sealed class FakeDevice : IGpuDevice
    {
        public const string Refusal = "carte d'essai : tampon refusé";

        public List<FakeTexture> Textures { get; } = [];

        public ConcurrentQueue<int> Threads { get; } = [];

        /// <summary>Tampons encore acceptés.</summary>
        public int BuffersLeft { get; set; } = int.MaxValue;

        public GpuApi Api => GpuApi.Direct3D12;

        public string AdapterName => "Carte d'essai";

        public string? DriverVersion => null;

        public long DedicatedVideoMemory => 0;

        public int OutputWidth => 64;

        public int OutputHeight => 36;

        public ITexture BackBuffer => throw new NotSupportedException();

        public ICommandList Commands => throw new NotSupportedException();

        public double LastGpuFrameMilliseconds => 0;

        public IRayTracing? RayTracing => null;

        public ITexture CreateTexture(TextureDesc desc)
        {
            Threads.Enqueue(Environment.CurrentManagedThreadId);
            var texture = new FakeTexture(desc);
            Textures.Add(texture);
            return texture;
        }

        public void UploadTexture(ITexture texture, int mip, ReadOnlySpan<byte> data, int rowPitch, int slice = 0)
        {
            Threads.Enqueue(Environment.CurrentManagedThreadId);
            var target = (FakeTexture)texture;
            Assert.Equal(0, target.Disposed);
            target.Uploads.Add((slice, mip, data.Length, rowPitch));
        }

        public IBuffer CreateBuffer(BufferDesc desc, ReadOnlySpan<byte> initialData = default)
        {
            Threads.Enqueue(Environment.CurrentManagedThreadId);
            return BuffersLeft-- > 0 ? new FakeBuffer(desc) : throw new InvalidOperationException(Refusal);
        }

        public IPipeline CreatePipeline(GraphicsPipelineDesc desc) => new FakePipeline(desc);

        public IComputePipeline CreateComputePipeline(ShaderCode computeShader) => new FakeComputePipeline(computeShader.Name);

        public void BeginFrame()
        {
        }

        public void Present()
        {
        }

        public void WaitIdle()
        {
        }

        public byte[] ReadTexture(ITexture texture) => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }

    private sealed class FakeTexture(TextureDesc desc) : ITexture
    {
        public TextureDesc Desc { get; } = desc;

        public List<(int Slice, int Mip, int Bytes, int RowPitch)> Uploads { get; } = [];

        public int Disposed { get; private set; }

        public void Dispose() => Disposed++;
    }

    private sealed class FakeBuffer(BufferDesc desc) : IBuffer
    {
        public BufferDesc Desc { get; } = desc;

        public void Dispose()
        {
        }
    }

    private sealed class FakePipeline(GraphicsPipelineDesc desc) : IPipeline
    {
        public GraphicsPipelineDesc Desc { get; } = desc;

        public void Dispose()
        {
        }
    }

    private sealed class FakeComputePipeline(string name) : IComputePipeline
    {
        public string Name { get; } = name;

        public void Dispose()
        {
        }
    }
}
