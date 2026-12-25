using System.Collections.Concurrent;
using System.Diagnostics;
using Maus.Bench.Gpu.D3D12;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// La préparation des pipelines sur plusieurs fils, sans carte : un faux pipeline, dont l'essai décide quand il est prêt. Le vrai pilote est dans
/// <see cref="GpuPipelineTests"/>.
/// </summary>
public class PipelineBuildsTests
{
    private const long Plenty = 1L << 40;

    /// <summary>Largement au-dessus de ce que dure chaque attente : un essai bloqué échoue au lieu de ne jamais finir.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(1, 64L << 30, 1, 4L << 30)]
    [InlineData(8, 16L << 30, 7, 1L << 30)]
    [InlineData(64, 16L << 30, 16, 1L << 30)]
    [InlineData(8, null, 7, 0L)]
    public void The_limits_follow_the_cores_and_the_memory_left(int processors, long? available, int threads, long memory) =>
        Assert.Equal((threads, memory), D3D12PipelineBuilds<Fake>.Limits(processors, available));

    [Fact]
    public void Everything_asked_is_ready_at_the_end_and_made_only_once()
    {
        using var builds = new D3D12PipelineBuilds<Fake>(6, Plenty);
        var made = new int[300];
        var asked = Enumerable.Range(0, made.Length).Select(i => builds.Start(i % 7, () =>
        {
            Interlocked.Increment(ref made[i]);
            return new Fake();
        })).ToList();

        Assert.Null(builds.Finish());

        Assert.All(asked, build => Assert.True(build.IsDone));
        Assert.All(asked, build => Assert.Same(build.Result, build.Result));
        Assert.Equal(asked.Count, asked.Select(build => build.Result).Distinct().Count());
        Assert.All(made, times => Assert.Equal(1, times));
    }

    /// <summary>Un programme plus gros que toute la mémoire permise passe quand même, mais seul.</summary>
    [Fact]
    public void Never_more_at_the_same_time_than_the_threads_and_the_memory_allow()
    {
        const int Threads = 4;
        const long Memory = 1000L * D3D12PipelineBuilds<Fake>.MemoryPerByte;
        using var builds = new D3D12PipelineBuilds<Fake>(Threads, Memory);
        var gate = new object();
        var (together, bytes) = (0, 0L);
        var problems = new ConcurrentQueue<string>();
        int[] sizes = [5000, .. Enumerable.Range(0, 80).Select(i => 100 + (i * 37 % 600))];
        foreach (var size in sizes)
        {
            builds.Start(size, () =>
            {
                lock (gate)
                {
                    together++;
                    bytes += size;
                    if (together > Threads || (bytes > 1000 && together > 1))
                    {
                        problems.Enqueue($"{together} à la fois, {bytes} octets");
                    }
                }

                Thread.Sleep(1);
                lock (gate)
                {
                    together--;
                    bytes -= size;
                }

                return new Fake();
            });
        }

        Assert.Null(builds.Finish());
        Assert.Empty(problems);
    }

    /// <summary>Un gros programme tient seul toute la mémoire permise. Une fois fini, sa place va à plusieurs petits à la fois, pas à un seul.</summary>
    [Fact]
    public void The_room_left_by_a_big_program_goes_to_several_small_ones()
    {
        const int Threads = 3;
        using var builds = new D3D12PipelineBuilds<Fake>(Threads, 1000L * D3D12PipelineBuilds<Fake>.MemoryPerByte);
        using var open = new ManualResetEventSlim();
        using var together = new CountdownEvent(Threads);
        builds.Start(1000, () => Wait(open));
        for (var i = 0; i < Threads; i++)
        {
            builds.Start(10, () =>
            {
                together.Signal();
                return together.Wait(Limit) ? new Fake() : throw new TimeoutException("jamais ensemble");
            });
        }

        open.Set();

        Assert.True(together.Wait(Limit));
        Assert.Null(builds.Finish());
    }

    [Fact]
    public void The_biggest_programs_start_first()
    {
        using var builds = new D3D12PipelineBuilds<Fake>(1, Plenty);
        using var open = new ManualResetEventSlim();
        var order = new ConcurrentQueue<string>();
        builds.Start(1, () => Wait(open));
        foreach (var (name, size) in new[] { ("petit", 10), ("gros", 30), ("moyen", 20), ("gros, demandé après", 30) })
        {
            builds.Start(size, () =>
            {
                order.Enqueue(name);
                return new Fake();
            });
        }

        open.Set();
        Assert.Null(builds.Finish());
        Assert.Equal(["gros", "gros, demandé après", "moyen", "petit"], order);
    }

    [Fact]
    public void The_first_error_in_the_order_of_the_requests_comes_out_once_and_as_it_is()
    {
        using var builds = new D3D12PipelineBuilds<Fake>(2, Plenty);
        using var open = new ManualResetEventSlim();
        var first = new InvalidOperationException("demandé d'abord");
        var second = new InvalidOperationException("raté d'abord");
        var late = builds.Start(1, () =>
        {
            _ = Wait(open);
            throw first;
        });
        builds.Start(1, () =>
        {
            open.Set();
            throw second;
        });
        var good = builds.Start(1, () => new Fake());

        var failure = builds.Finish();

        Assert.Same(first, failure?.SourceException);
        Assert.Null(builds.Finish());
        Assert.Same(first, Assert.Throws<InvalidOperationException>(() => late.Result));
        Assert.NotNull(good.Result);
    }

    /// <summary>Personne n'attend plus un pipeline jeté : son erreur n'arrête pas le chargement.</summary>
    [Fact]
    public void The_error_of_a_pipeline_thrown_away_is_forgotten()
    {
        using var builds = new D3D12PipelineBuilds<Fake>(1, Plenty);
        using var open = new ManualResetEventSlim();
        var bad = builds.Start(1, () =>
        {
            _ = Wait(open);
            throw new InvalidOperationException();
        });
        bad.Release(_ => Assert.Fail("rien n'était prêt"));
        open.Set();

        Assert.Null(builds.Finish());
    }

    [Fact]
    public void An_immediate_request_gives_its_error_on_the_spot()
    {
        using var builds = new D3D12PipelineBuilds<Fake>(4, Plenty);
        var here = Environment.CurrentManagedThreadId;
        var where = 0;
        var build = builds.Now(1, () =>
        {
            where = Environment.CurrentManagedThreadId;
            return new Fake();
        });

        Assert.True(build.IsDone);
        Assert.Equal(here, where);
        var error = new InvalidOperationException("tout de suite");
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => builds.Now(1, () => throw error)));
        Assert.Null(builds.Finish());
    }

    /// <summary>Un dessin qui a besoin d'un pipeline pas commencé le fait lui-même : il n'attend pas ceux des autres.</summary>
    [Fact]
    public void Asking_for_a_result_not_yet_started_makes_it_on_the_spot()
    {
        using var builds = new D3D12PipelineBuilds<Fake>(1, Plenty);
        using var open = new ManualResetEventSlim();
        var slow = builds.Start(1000, () => Wait(open));
        var where = 0;
        var wanted = builds.Start(1, () =>
        {
            where = Environment.CurrentManagedThreadId;
            return new Fake();
        });

        Assert.NotNull(wanted.Result);
        Assert.Equal(Environment.CurrentManagedThreadId, where);
        Assert.False(slow.IsDone);
        open.Set();
        Assert.NotNull(slow.Result);
    }

    /// <summary>Un chargement interrompu : ce qui est commencé se termine, le reste ne se fait pas, et plus rien ne tourne au retour.</summary>
    [Fact]
    public void Leaving_waits_for_what_is_started_and_forgets_the_rest()
    {
        using var builds = new D3D12PipelineBuilds<Fake>(1, Plenty);
        using var open = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        var made = 0;
        var running = builds.Start(1000, () =>
        {
            started.Set();
            _ = Wait(open);
            made++;
            return new Fake();
        });
        Assert.True(started.Wait(Limit));
        var forgotten = Enumerable.Range(0, 5).Select(_ => builds.Start(1, () =>
        {
            made++;
            return new Fake();
        })).ToList();

        var leaving = new Thread(builds.Stop);
        leaving.Start();
        Assert.False(leaving.Join(50), "l'arrêt n'a pas attendu la création commencée");
        open.Set();
        Assert.True(leaving.Join(Limit));

        Assert.Equal(1, made);
        Assert.True(running.IsDone);
        Assert.All(forgotten, build => Assert.False(build.IsDone));

        // Oublié ne veut pas dire cassé : qui en a quand même besoin l'obtient.
        Assert.NotNull(forgotten[0].Result);
        Assert.Equal(2, made);
    }

    [Fact]
    public void A_pipeline_thrown_away_is_freed_once_whatever_its_state()
    {
        using var builds = new D3D12PipelineBuilds<Fake>(1, Plenty);
        using var open = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        var late = new Fake();
        var retired = new List<Fake>();
        var running = builds.Start(1000, () =>
        {
            started.Set();
            _ = Wait(open);
            return late;
        });
        Assert.True(started.Wait(Limit));
        var waiting = builds.Start(1, () => throw new InvalidOperationException("jeté avant d'être commencé : ne doit jamais se faire"));

        waiting.Release(retired.Add);
        running.Release(retired.Add);
        running.Release(retired.Add);
        open.Set();
        Assert.Null(builds.Finish());

        // En cours : personne ne l'a vu, il est libéré à son arrivée. Prêt : la carte le lit peut-être encore, il part par la file de la carte.
        Assert.Empty(retired);
        Assert.Equal(1, late.Disposed);
        Assert.False(waiting.IsDone);
        Assert.Throws<ObjectDisposedException>(() => waiting.Result);
        var ready = builds.Now(1, () => new Fake());
        ready.Release(retired.Add);
        ready.Release(retired.Add);
        Assert.Equal(0, Assert.Single(retired).Disposed);
    }

    /// <summary>Beaucoup de demandes, de rejets et de lectures en même temps : rien ne se perd, rien ne se fait deux fois, rien ne reste.</summary>
    [Fact]
    public void Requests_reads_and_rejections_can_cross()
    {
        for (var round = 0; round < 40; round++)
        {
            using var builds = new D3D12PipelineBuilds<Fake>(1 + (round % 5), 300L * D3D12PipelineBuilds<Fake>.MemoryPerByte);
            var made = new ConcurrentBag<Fake>();
            var retired = new ConcurrentBag<Fake>();
            var random = new Random(round);
            var kept = new List<Fake>();
            for (var i = 0; i < 60; i++)
            {
                var spins = random.Next(200);
                var build = builds.Start(random.Next(400), () =>
                {
                    Thread.SpinWait(spins);
                    var fake = new Fake();
                    made.Add(fake);
                    return fake;
                });
                switch (random.Next(3))
                {
                    case 0:
                        build.Release(retired.Add);
                        break;
                    case 1:
                        kept.Add(build.Result);
                        break;
                }
            }

            Assert.Null(builds.Finish());
            Assert.All(kept, fake => Assert.Equal(0, fake.Disposed));
            Assert.All(made, fake => Assert.InRange(fake.Disposed, 0, 1));
            Assert.All(retired, fake => Assert.Equal(0, fake.Disposed));
        }
    }

    /// <summary>Un fil neuf passe devant pour démarrer, pas pour travailler : le fil du chargement attendrait alors derrière lui.</summary>
    [Fact]
    public void Preparations_run_at_the_rank_of_everyone()
    {
        using var builds = new D3D12PipelineBuilds<Fake>(4, Plenty);
        var ranks = new ConcurrentBag<ThreadPriority>();
        for (var i = 0; i < 20; i++)
        {
            builds.Start(1, () =>
            {
                ranks.Add(Thread.CurrentThread.Priority);
                Thread.Sleep(2);
                return new Fake();
            });
        }

        Assert.Null(builds.Finish());
        Assert.Equal([ThreadPriority.Normal], ranks.Distinct());
    }

    private static Fake Wait(ManualResetEventSlim open) => open.Wait(Limit) ? new Fake() : throw new TimeoutException("l'essai n'a pas ouvert");

    /// <summary>Un pipeline sans carte, qui compte ses libérations.</summary>
    [DebuggerDisplay("libéré {Disposed} fois")]
    internal sealed class Fake : IDisposable
    {
        private int _disposed;

        public int Disposed => Volatile.Read(ref _disposed);

        public void Dispose() => Interlocked.Increment(ref _disposed);
    }
}
