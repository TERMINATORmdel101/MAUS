using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Le chargement de la ville calcule ses textures à côté : chacune arrive entière à sa place, par le fil du chargement, et une ville quittée, même en
/// route, ne laisse rien derrière elle. Sans carte : <see cref="FakeDevice"/> note ce qu'on lui demande.
/// </summary>
/// <remarks>Jouée sans autre test : ses calculs passent après tous les autres, et le contrôle complet, six séries à la fois, les laisse sinon sans un cœur.</remarks>
[Collection(VilleProcesseurAlone.Name)]
public class VilleChargementTests
{
    /// <summary>Largement au-dessus de ce que dure chaque attente : un essai bloqué échoue au lieu de ne jamais finir.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>Les six textures des matières, au registre où ville_materials.hlsli, ville_scans.hlsli et ville_ground_damage.hlsli les lisent.</summary>
    private static readonly Dictionary<int, string> Materials = new()
    {
        [2] = "Ville : fissures",
        [3] = "Ville : dégâts du sol",
        [4] = "Ville : béton",
        [5] = "Ville : photos, couleur et rugosité",
        [6] = "Ville : photos, relief et usure",
        [7] = "Ville : plan de la rue",
    };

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

    /// <summary>Tant que le rendu travaille, les calculs lui laissent les cœurs. Quand il ne fait plus que les attendre, ils reprennent son rang.</summary>
    [Fact]
    public void The_last_calculations_stop_giving_way_once_everything_waits_for_them()
    {
        using var queue = new VilleLoadQueue(1);
        var hurried = false;
        queue.Add(_ =>
        {
            hurried = SpinWait.SpinUntil(() => Thread.CurrentThread.Priority == ThreadPriority.Normal, Limit);
            return () => { };
        });

        queue.Send(all: true);

        Assert.True(hurried);
        Assert.Throws<ObjectDisposedException>(() => queue.Add(_ => () => { }));
    }

    /// <summary>
    /// Des fils à un rang réduit ne vont qu'avec un programme qui passe devant les autres : sinon, sur un PC occupé, le ramasse-miettes les attend des
    /// secondes, et la scène qui part aussi. Le rang n'est touché que s'il est celui de tout le monde, et il revient.
    /// </summary>
    [Fact]
    public void The_program_goes_one_step_ahead_for_a_loading_then_comes_back()
    {
        var rank = ProcessPriorityClass.Normal;
        using (VilleLoadRank.Raise(() => rank, value => rank = value))
        {
            Assert.Equal(ProcessPriorityClass.AboveNormal, rank);
        }

        Assert.Equal(ProcessPriorityClass.Normal, rank);
        Assert.Null(VilleLoadRank.Raise(() => rank, _ => throw new Win32Exception(5)));
        foreach (var chosen in new[] { ProcessPriorityClass.Idle, ProcessPriorityClass.BelowNormal, ProcessPriorityClass.AboveNormal, ProcessPriorityClass.High })
        {
            Assert.Null(VilleLoadRank.Raise(() => chosen, _ => Assert.Fail("un rang choisi par quelqu'un ne change pas")));
        }

        // Et c'est bien ce que fait une ville ordinaire, sur le vrai rang du programme.
        using var scene = new VilleScene();
        Assert.Equal((Func<IDisposable?>)VilleLoadRank.Raise, scene.GoAhead);
        using var program = Process.GetCurrentProcess();
        var before = program.PriorityClass;
        scene.GoAhead()?.Dispose();
        program.Refresh();
        Assert.Equal(before, program.PriorityClass);
    }

    /// <summary>L'eau se prépare pendant le chargement, mais n'avance qu'après : le bilan du processeur ne compte que la mesure.</summary>
    [Fact]
    public void The_water_is_ready_when_the_loading_ends_and_takes_no_step_before()
    {
        using var loaded = new ManualResetEventSlim();
        using var prepared = new ManualResetEventSlim();
        var work = new CountedWorkload(prepared);
        using var thread = new VilleCpuThread(new VilleScene.HeldWorkload(work, loaded), workers: 2);
        thread.SetInput(0.0, Vector3.Zero);
        thread.Start();

        Assert.True(prepared.Wait(Limit));
        Thread.Sleep(60);
        Assert.Equal(0, work.Steps);

        loaded.Set();
        thread.AcquireAfterJump(0.0);
        Assert.NotEqual(0, work.Steps);
        Assert.Null(thread.Stop().Failure);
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
        AssertWhole(device);
        Assert.Equal([Environment.CurrentManagedThreadId], device.Threads.Distinct());
        bank.Dispose();
        Assert.All(device.Textures, texture => Assert.Equal(0, texture.Disposed));
        bank.Dispose();
        Assert.All(device.Textures, texture => Assert.Equal(1, texture.Disposed));
    }

    /// <summary>
    /// Les calculs finissent dans le désordre : chacun remplit quand même sa texture à lui, à son étage, et chaque texture va au registre où les
    /// shaders la lisent. Une photo se reconnaît à ses seize taches de couleur, tirées ici de son fichier sans passer par le chargement.
    /// </summary>
    [Fact]
    public void Every_picture_fills_its_own_place_and_every_texture_its_own_register()
    {
        using var device = new FakeDevice();
        var bank = VilleMaterialBank.Acquire(new VilleLoad(new SceneContext(device, new ShaderLibrary(), null!) { Light = true }, VilleLayout.Create(light: true), null!));
        var commands = new FakeCommands();
        bank.Bind(commands);
        bank.Dispose();

        Assert.Equal(Materials.OrderBy(texture => texture.Key), commands.Textures.Select(texture => KeyValuePair.Create(texture.Key, texture.Value.Desc.Name)).OrderBy(texture => texture.Key));
        var loops = new ParallelOptions();
        AssertComputed(2, (width, _) => VilleMaterialBake.Cracks(width, loops));
        AssertComputed(3, (width, height) => VilleMaterialBake.Damage(width, height, loops));
        AssertComputed(4, (width, _) => VilleMaterialBake.Concrete(width, loops));
        AssertComputed(7, (width, height) => VilleMaterialBake.Street(width, height, loops));
        AssertPhotos(5, scan => scan.ColorFile);
        AssertPhotos(6, scan => scan.ShapeFile);

        void AssertComputed(int slot, Func<int, int, byte[]> pixels)
        {
            var texture = commands.Textures[slot];
            var levels = ImageAssets.MipChain(pixels(texture.Desc.Width, texture.Desc.Height), texture.Desc.Width, texture.Desc.Height, ImageRole.Data);
            Assert.Equal(levels.Select((level, mip) => KeyValuePair.Create((0, mip), FakeTexture.Print(level.Pixels))), texture.Prints.OrderBy(print => print.Key));
        }

        void AssertPhotos(int slot, Func<VilleScan, string> file)
        {
            var texture = commands.Textures[slot];
            var photos = VilleScans.All.AsParallel().AsOrdered().Select(scan => Patches(ImageFile.LoadRgba(SceneFiles.Open(file(scan))))).ToList();
            var nearest = Enumerable.Range(0, photos.Count).Select(slice => photos.IndexOf(photos.MinBy(photo => Distance(photo, texture.Small[(slice, texture.Desc.MipLevels - 3)]))!));
            Assert.Equal(Enumerable.Range(0, photos.Count), nearest);
        }

        // Quatre points de côté, trois couleurs chacun : la moyenne de seize carrés de l'image.
        static float[] Patches((byte[] Pixels, int Width, int Height) image)
        {
            var sums = new float[48];
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    var patch = ((y * 4 / image.Height) * 4) + (x * 4 / image.Width);
                    for (var k = 0; k < 3; k++)
                    {
                        sums[(patch * 3) + k] += image.Pixels[(((y * image.Width) + x) * 4) + k];
                    }
                }
            }

            return Array.ConvertAll(sums, sum => sum * 16f / (image.Width * image.Height));
        }

        static float Distance(float[] photo, byte[] level) => Enumerable.Range(0, 48).Sum(i => MathF.Pow(photo[i] - level[((i / 3) * 4) + (i % 3)], 2f));
    }

    /// <summary>
    /// Une ville entière : quand le chargement rend la main, tout est sur la carte, et rien n'est remis à la première image, qui est mesurée. Une fois
    /// quittée, plus aucun fil ne la tient.
    /// </summary>
    [Fact]
    public void A_loaded_city_lacks_nothing_and_leaves_nothing_running()
    {
        AssertLeft(Visit(_ => { }, (device, error) =>
        {
            Assert.Null(error);
            AssertWhole(device);
        }));
    }

    /// <summary>
    /// La carte refuse un tampon au milieu du chargement, ou une texture à la banque des matières : l'erreur sort telle quelle, et la scène se libère
    /// sans attendre dix secondes le fil du processeur, qui se préparait à côté.
    /// </summary>
    [Theory]
    [InlineData(1, null)]
    [InlineData(40, null)]
    [InlineData(int.MaxValue, "Ville : photos, relief et usure")]
    public void A_city_whose_loading_fails_gives_the_reason_and_leaves_nothing_running(int buffers, string? texture)
    {
        AssertLeft(Visit(
            device => (device.BuffersLeft, device.Refused) = (buffers, texture),
            (_, error) => Assert.Equal(FakeDevice.Refusal, Assert.IsType<InvalidOperationException>(error).Message)));
    }

    /// <summary>Charge une ville en mode léger, la montre, et la quitte. Rien de ce qu'elle a créé ne sort d'ici, sauf de quoi savoir si elle tient encore.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Visit(Action<FakeDevice> prepare, Action<FakeDevice, Exception?> show)
    {
        var device = new FakeDevice();
        using var post = new PostProcess(device, new ShaderLibrary(), new RenderSize(64, 36));
        prepare(device);
        var before = device.Ahead.Count;
        var scene = new VilleScene { GoAhead = device.GoAhead };
        var error = Record.Exception(() => scene.Load(new SceneContext(device, new ShaderLibrary(), post) { Light = true }));
        show(device, error);
        Assert.All(device.Ahead.Skip(before), Assert.True);
        Assert.False(device.IsAhead, "le programme est resté devant les autres");

        var watch = Stopwatch.StartNew();
        scene.Dispose();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(9), $"libérée en {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal((2, false), (device.TimesAhead, device.IsAhead));
        Assert.Equal([Environment.CurrentManagedThreadId], device.Threads.Distinct());
        return new WeakReference(device);
    }

    /// <summary>Un fil encore en route tiendrait la carte d'essai par ce qu'il calcule ou attend : elle ne s'en va qu'une fois tous partis.</summary>
    private static void AssertLeft(WeakReference device) => Assert.True(
        SpinWait.SpinUntil(
            () =>
            {
                GC.Collect();
                return !device.IsAlive;
            },
            Limit),
        "la scène quittée tourne encore");

    /// <summary>Chaque niveau de chaque étage des six textures des matières, une fois et une seule.</summary>
    private static void AssertWhole(FakeDevice device)
    {
        foreach (var name in Materials.Values)
        {
            var texture = Assert.Single(device.Textures, texture => texture.Desc.Name == name);
            var expected = Enumerable.Range(0, texture.Desc.Slices).SelectMany(slice => Enumerable.Range(0, texture.Desc.MipLevels)
                .Select(mip => (slice, mip, texture.Desc.MipWidth(mip) * texture.Desc.MipHeight(mip) * 4, texture.Desc.MipWidth(mip) * 4)));
            Assert.Equal(expected, texture.Uploads.Order());
        }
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

            // Une ville quittée arrête aussi ces boucles-là.
            var left = new ParallelOptions { CancellationToken = new CancellationToken(canceled: true) };
            Assert.Equal(size == 1, Record.Exception(() => ImageAssets.MipChain(noise, size, size, ImageRole.Data, left)) is not OperationCanceledException);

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

    /// <summary>Un travail du processeur qui ne calcule rien : il compte ce qu'on lui demande après sa préparation.</summary>
    private sealed class CountedWorkload(ManualResetEventSlim prepared) : IVilleCpuWorkload
    {
        private int _steps;

        public int Steps => Volatile.Read(ref _steps);

        public void Prepare(VilleCpuPool pool) => prepared.Set();

        public void Reset(long tick, VilleCpuView view) => Interlocked.Increment(ref _steps);

        public long Advance(long tick, VilleCpuView view) => Interlocked.Increment(ref _steps);

        public long Publish(long tick, VilleCpuFrame output) => Interlocked.Increment(ref _steps);
    }

    /// <summary>
    /// Une carte qui ne dessine rien : elle note les textures, leurs envois, les fils qui l'appellent et le rang du programme à ce moment-là, et refuse
    /// un tampon ou une texture quand on le lui dit.
    /// </summary>
    private sealed class FakeDevice : IGpuDevice
    {
        public const string Refusal = "carte d'essai : refusé";

        public List<FakeTexture> Textures { get; } = [];

        public ConcurrentQueue<int> Threads { get; } = [];

        /// <summary>À chaque appel, vrai si le programme passait devant les autres.</summary>
        public ConcurrentQueue<bool> Ahead { get; } = [];

        public bool IsAhead { get; private set; }

        /// <summary>Une fois pour le chargement, une fois pour le départ.</summary>
        public int TimesAhead { get; private set; }

        /// <summary>Tampons encore acceptés.</summary>
        public int BuffersLeft { get; set; } = int.MaxValue;

        /// <summary>Nom de la texture refusée.</summary>
        public string? Refused { get; set; }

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

        /// <summary>Le rang du programme, tenu ici au lieu de Windows.</summary>
        public IDisposable GoAhead()
        {
            IsAhead = true;
            TimesAhead++;
            return new Back(this);
        }

        public ITexture CreateTexture(TextureDesc desc)
        {
            Called();
            if (desc.Name == Refused)
            {
                throw new InvalidOperationException(Refusal);
            }

            var texture = new FakeTexture(desc);
            Textures.Add(texture);
            return texture;
        }

        public void UploadTexture(ITexture texture, int mip, ReadOnlySpan<byte> data, int rowPitch, int slice = 0)
        {
            Called();
            var target = (FakeTexture)texture;
            Assert.Equal(0, target.Disposed);
            target.Uploads.Add((slice, mip, data.Length, rowPitch));
            target.Prints[(slice, mip)] = FakeTexture.Print(data);
            if (data.Length <= 64)
            {
                target.Small[(slice, mip)] = data.ToArray();
            }
        }

        public IBuffer CreateBuffer(BufferDesc desc, ReadOnlySpan<byte> initialData = default)
        {
            Called();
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

        private void Called()
        {
            Threads.Enqueue(Environment.CurrentManagedThreadId);
            Ahead.Enqueue(IsAhead);
        }

        private sealed class Back(FakeDevice device) : IDisposable
        {
            public void Dispose() => device.IsAhead = false;
        }
    }

    private sealed class FakeTexture(TextureDesc desc) : ITexture
    {
        public TextureDesc Desc { get; } = desc;

        public List<(int Slice, int Mip, int Bytes, int RowPitch)> Uploads { get; } = [];

        /// <summary>Empreinte de ce que contient chaque niveau.</summary>
        public Dictionary<(int Slice, int Mip), string> Prints { get; } = [];

        /// <summary>Les niveaux de seize points ou moins, tels quels.</summary>
        public Dictionary<(int Slice, int Mip), byte[]> Small { get; } = [];

        public int Disposed { get; private set; }

        public static string Print(ReadOnlySpan<byte> pixels) => Convert.ToHexString(SHA256.HashData(pixels));

        public void Dispose() => Disposed++;
    }

    /// <summary>Une liste de commandes qui retient les textures posées, et rien d'autre.</summary>
    private sealed class FakeCommands : ICommandList
    {
        public Dictionary<int, FakeTexture> Textures { get; } = [];

        public void SetTexture(int slot, ITexture? texture, int mip = -1) => Textures.Add(slot, (FakeTexture)texture!);

        public void SetRenderTargets(ReadOnlySpan<ITexture> colors, ITexture? depth, int mip = 0, int slice = 0) => throw new NotSupportedException();

        public void SetViewport(float x, float y, float width, float height) => throw new NotSupportedException();

        public void SetScissor(int left, int top, int right, int bottom) => throw new NotSupportedException();

        public void Clear(ITexture target, ColorF color, int mip = 0, int slice = 0) => throw new NotSupportedException();

        public void ClearDepth(ITexture depth, float value) => throw new NotSupportedException();

        public void SetPipeline(IPipeline pipeline) => throw new NotSupportedException();

        public void SetComputePipeline(IComputePipeline pipeline) => throw new NotSupportedException();

        public void SetConstants<T>(int slot, in T data)
            where T : unmanaged => throw new NotSupportedException();

        public void SetBuffer(int slot, IBuffer? buffer) => throw new NotSupportedException();

        public void SetStorageBuffer(int slot, IBuffer? buffer) => throw new NotSupportedException();

        public void SetVertexBuffer(int slot, IBuffer? buffer, int stride) => throw new NotSupportedException();

        public void SetTransientVertices<T>(int slot, ReadOnlySpan<T> vertices)
            where T : unmanaged => throw new NotSupportedException();

        public void SetIndexBuffer(IBuffer? buffer) => throw new NotSupportedException();

        public void Draw(int vertexCount, int instanceCount = 1, int firstVertex = 0, int firstInstance = 0) => throw new NotSupportedException();

        public void DrawIndexed(int indexCount, int instanceCount = 1, int firstIndex = 0, int baseVertex = 0, int firstInstance = 0) => throw new NotSupportedException();

        public void Dispatch(int groupsX, int groupsY, int groupsZ) => throw new NotSupportedException();

        public void UpdateBuffer<T>(IBuffer buffer, ReadOnlySpan<T> data, int offsetBytes = 0)
            where T : unmanaged => throw new NotSupportedException();

        public void CopyTexture(ITexture destination, ITexture source) => throw new NotSupportedException();

        public void Flush() => throw new NotSupportedException();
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
