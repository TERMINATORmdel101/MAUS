using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace Maus.Core.Workshop;

public sealed record MemoryTestOptions(long Bytes)
{
    /// <summary>Fils de calcul ; par défaut, un par processeur logique (jamais plus que de blocs).</summary>
    public int? Threads { get; init; }

    /// <summary>Durée voulue : les passages se suivent tant qu'elle n'est pas atteinte, et le dernier va jusqu'au bout. Zéro : un seul passage.</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>Pour les tests : temps écoulé depuis le début, à la place de l'horloge.</summary>
    internal Func<TimeSpan>? Elapsed { get; init; }

    /// <summary>Pour les tests : altère un bloc après écriture (bloc, numéro de motif) pour simuler une barrette défaillante.</summary>
    internal SpanAction? Fault { get; init; }

    /// <summary>Pour les tests : taille d'un bloc (64 Mo d'habitude).</summary>
    internal long BlockBytes { get; init; } = MemoryTest.ChunkBytes;

    /// <summary>Pour les tests : appelé après chaque bloc traité (motif, bloc, relecture), depuis le fil qui l'a traité.</summary>
    internal Action<int, int, bool>? Visited { get; init; }

    /// <summary>Pour les tests : appelé entre les deux réservations de la mesure de débit, pour simuler un PC presque plein.</summary>
    internal Action? Reserving { get; init; }

    internal delegate void SpanAction(Span<ulong> block, int pattern);
}

/// <param name="Pass">Rang du passage en cours, à partir de 1.</param>
public sealed record MemoryTestProgress(double Percent, string Step, long Errors, int Pass = 1);

/// <summary>Résultat du test de la RAM : erreurs de motif, débit de copie et latence d'accès.</summary>
public sealed record MemoryTestResult(
    long TestedBytes,
    long Errors,
    double? CopyGigabytesPerSecond,
    double? LatencyNanoseconds,
    TimeSpan Duration,
    bool Aborted,
    string? AbortReason = null)
{
    /// <summary>Passages terminés : les quatre motifs écrits, puis relus, sur toute la quantité.</summary>
    public int Passes { get; init; } = 1;

    /// <summary>Au moins un octet écrit puis relu : sans cela, il n'y a pas de verdict.</summary>
    public bool Verified => TestedBytes > 0;

    public bool Stable => Verified && !Aborted && Errors == 0;
}

/// <summary>
/// Test de la mémoire vive en mode utilisateur, lancé uniquement par l'utilisateur : écriture puis relecture de motifs
/// (adresse, bits baladeurs, pseudo-aléatoire, inverse) sur la quantité choisie. Il ne couvre pas la mémoire déjà utilisée
/// par Windows : une erreur est un signal fort, l'absence d'erreur n'est pas une preuve absolue.
/// </summary>
/// <remarks>
/// Depuis la 0.8.8, chaque motif est d'abord écrit sur tous les blocs, puis relu sur tous les blocs, dans le même ordre (comme
/// le test de la mémoire vidéo), sur plusieurs fils à la fois. Chaque bloc n'est donc relu qu'après l'écriture ou la relecture
/// de tous les autres, soit à peu près toute la quantité testée : au moins 256 Mo, d'habitude plusieurs gigaoctets, quand les
/// plus gros caches L3 des processeurs de bureau font 128 Mo (Ryzen 9 9950X3D). C'est la barrette qui répond, pas le cache, et
/// une écriture qui abîme un autre bloc se voit. Avant, chaque bloc de 64 Mo était relu aussitôt écrit, sur un seul fil, et pouvait
/// encore se trouver en bonne partie dans le cache d'un processeur à 3D V-Cache. En plus, sur x64, l'écriture se fait par des
/// instructions « non temporelles » (MOVNTI) : la donnée va en mémoire sans passer par le cache, et une ligne déjà dans le cache
/// en est retirée (Intel, Software Developer's Manual, vol. 1, « Caching of Temporal vs. Non-Temporal Data »).
/// <para>
/// Un test long refait les quatre motifs, chaque fois avec d'autres valeurs : « multiple passes increase effectiveness » (MemTest86,
/// https://www.memtest86.com/tech_individual-test-descr.html). Il s'arrête à la fin du passage où une erreur est trouvée : une seule
/// suffit, et un PC dont la mémoire se trompe n'a pas à tourner des heures de plus.
/// </para>
/// </remarks>
public static unsafe class MemoryTest
{
    internal const long ChunkBytes = 64L * 1024 * 1024;

    private const ulong FirstSeed = 0xA5A5_5A5A_0F0F_F0F0UL;

    /// <summary>Test plus rapide : la moitié de la mémoire libre, au moins 256 Mo (sans plafond : 16, 24, 32, 64 Go…).</summary>
    public static long SuggestedBytes(long availableBytes) => Math.Max(availableBytes / 2, 256L << 20);

    /// <summary>
    /// Le maximum (demande du porteur) : toute la mémoire libre, quelle que soit la quantité installée, moins une marge que
    /// MAUS laisse à Windows (1 Go, ou un seizième de la mémoire si c'est plus) pour qu'il n'écrive pas sur le disque
    /// pendant le test. Au moins 256 Mo.
    /// </summary>
    public static long MaximumBytes(long availableBytes, long totalBytes) =>
        Math.Max(256L << 20, availableBytes - Math.Max(1L << 30, totalBytes / 16));

    public static Task<MemoryTestResult> RunAsync(
        MemoryTestOptions options,
        IProgress<MemoryTestProgress>? progress = null,
        Func<string?>? abortCheck = null,
        CancellationToken cancellationToken = default) =>
        // Jeton déjà annulé : Run renvoie un résultat « interrompu » au lieu d'une tâche annulée qui ferait planter l'interface.
        Task.Factory.StartNew(() => Run(options, progress, abortCheck, cancellationToken), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static MemoryTestResult Run(MemoryTestOptions options, IProgress<MemoryTestProgress>? progress, Func<string?>? abortCheck, CancellationToken cancellationToken)
    {
        var fault = options.Fault;
        var clock = Stopwatch.StartNew();
        var chunks = new List<(nint Pointer, long Bytes)>();
        long errors = 0;
        var passes = 0;
        var aborted = false;
        string? abortReason = null;
        var elapsed = options.Elapsed ?? (() => clock.Elapsed);

        // Un seul passage : la part des motifs déjà faits. Un test long : la part du temps voulu, jamais 100 % avant la fin du dernier passage.
        double Percent(double pass) => options.Duration > TimeSpan.Zero ? Math.Min(99, 100 * (elapsed() / options.Duration)) : 100 * pass;
        try
        {
            var blockBytes = Math.Max(8, options.BlockBytes & ~7L);
            for (var remaining = options.Bytes & ~7L; remaining > 0; remaining -= blockBytes)
            {
                var size = Math.Min(blockBytes, remaining);
                try
                {
                    chunks.Add(((nint)NativeMemory.AlignedAlloc((nuint)size, 64), size));
                }
                catch (OutOfMemoryException)
                {
                    // Windows n'a plus de place (un programme a pris de la mémoire entre-temps) : on teste ce qui a été réservé.
                    break;
                }
            }

            // Rang du premier mot de chaque bloc dans la suite des motifs.
            var firsts = new long[chunks.Count];
            for (var k = 1; k < chunks.Count; k++)
            {
                firsts[k] = firsts[k - 1] + (chunks[k - 1].Bytes / 8);
            }

            var workers = Math.Clamp(options.Threads ?? Environment.ProcessorCount, 1, Math.Max(1, chunks.Count));
            do
            {
                // Chaque passage a ses valeurs : les mêmes, refaites cent fois, n'essaieraient rien de plus que le premier.
                var done = passes;
                var pass = done + 1;
                var seed = done == 0 ? FirstSeed : Mix(FirstSeed + (ulong)done);
                var patterns = new (string Name, Func<long, ulong, ulong> Value)[]
                {
                    (Localization.Texts.T("motif d'adresse"), (index, seed) => (ulong)index ^ seed),
                    (Localization.Texts.T("bits baladeurs"), (index, _) => 1UL << (int)((index + done) % 64)),
                    (Localization.Texts.T("motif pseudo-aléatoire"), (index, seed) => Mix((ulong)index + seed)),
                    (Localization.Texts.T("motif inversé"), (index, seed) => ~((ulong)index ^ seed)),
                };
                var steps = patterns.Length;
                for (var p = 0; p < patterns.Length; p++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var pattern = p;
                    var (name, value) = patterns[p];
                    long handled = 0;

                    // Avancement tous les 16 blocs (1 Go) : avec 32 ou 64 Go, un motif dure plus d'une minute.
                    void Advance(string step)
                    {
                        var count = Interlocked.Increment(ref handled);
                        if (count % 16 == 0)
                        {
                            progress?.Report(new MemoryTestProgress(Percent((pattern + (count / (2.0 * chunks.Count))) / steps), step, Interlocked.Read(ref errors), pass));
                        }
                    }

                    // 1. Le motif sur tous les blocs.
                    var writing = Localization.Texts.T("{0} : écriture", name);
                    abortReason = EachBlock(chunks.Count, workers, k =>
                    {
                        var cells = (ulong*)chunks[k].Pointer;
                        var length = chunks[k].Bytes / 8;
                        var first = firsts[k];
                        if (Sse2.X64.IsSupported)
                        {
                            for (long i = 0; i < length; i++)
                            {
                                Sse2.X64.StoreNonTemporal(cells + i, value(first + i, seed));
                            }

                            // Les écritures non temporelles sont terminées avant que ce bloc soit relu, par ce fil ou un autre.
                            Sse.StoreFence();
                        }
                        else
                        {
                            for (long i = 0; i < length; i++)
                            {
                                cells[i] = value(first + i, seed);
                            }
                        }

                        fault?.Invoke(new Span<ulong>(cells, (int)length), pattern);
                        options.Visited?.Invoke(pattern, k, false);
                        Advance(writing);
                    }, abortCheck, cancellationToken);
                    StopIfAsked(abortReason, cancellationToken);

                    // 2. La relecture, dans le même ordre : le bloc écrit le premier est relu le premier.
                    var reading = Localization.Texts.T("{0} : relecture", name);
                    abortReason = EachBlock(chunks.Count, workers, k =>
                    {
                        var span = new ReadOnlySpan<ulong>((void*)chunks[k].Pointer, (int)(chunks[k].Bytes / 8));
                        var first = firsts[k];
                        long wrong = 0;
                        for (var i = 0; i < span.Length; i++)
                        {
                            if (span[i] != value(first + i, seed))
                            {
                                wrong++;
                            }
                        }

                        if (wrong > 0)
                        {
                            Interlocked.Add(ref errors, wrong);
                        }

                        options.Visited?.Invoke(pattern, k, true);
                        Advance(reading);
                    }, abortCheck, cancellationToken);
                    StopIfAsked(abortReason, cancellationToken);
                    progress?.Report(new MemoryTestProgress(Percent((p + 1.0) / steps), name, Interlocked.Read(ref errors), pass));
                }

                passes = pass;
            }
            while (chunks.Count > 0 && Interlocked.Read(ref errors) == 0 && elapsed() < options.Duration);
        }
        catch (OperationCanceledException)
        {
            aborted = true;
        }
        finally
        {
            foreach (var (pointer, _) in chunks)
            {
                NativeMemory.AlignedFree((void*)pointer);
            }
        }

        var tested = chunks.Sum(c => c.Bytes);
        var (bandwidth, latency) = aborted ? (null, null) : Measure(Math.Min(tested, 256L << 20), options.Reserving);
        clock.Stop();
        return new MemoryTestResult(tested, errors, bandwidth, latency, clock.Elapsed, aborted, abortReason) { Passes = passes };
    }

    /// <summary>
    /// Traite tous les blocs, de plusieurs fils à la fois ; chaque fil prend le bloc suivant dans l'ordre, le plus ancien d'abord.
    /// Avant chaque bloc : arrêt demandé, ou alarme de chaleur (<paramref name="abortCheck"/>) ; rend la raison de l'alarme.
    /// </summary>
    private static string? EachBlock(int count, int workers, Action<int> body, Func<string?>? abortCheck, CancellationToken cancellationToken)
    {
        var next = -1;
        var stop = 0;
        string? alarm = null;
        var tasks = new Task[workers];
        for (var w = 0; w < workers; w++)
        {
            tasks[w] = Task.Factory.StartNew(() =>
            {
                while (Volatile.Read(ref stop) == 0 && Interlocked.Increment(ref next) is var k && k < count)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        Volatile.Write(ref stop, 1);
                        return;
                    }

                    // Arrêt automatique en cas de surchauffe (alarme « danger » des capteurs), vérifié avant chaque bloc de 64 Mo.
                    if (abortCheck?.Invoke() is { } reason)
                    {
                        Interlocked.CompareExchange(ref alarm, reason, null);
                        Volatile.Write(ref stop, 1);
                        return;
                    }

                    body(k);
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        Task.WaitAll(tasks, CancellationToken.None);
        return alarm;
    }

    private static void StopIfAsked(string? alarm, CancellationToken cancellationToken)
    {
        if (alarm is not null)
        {
            throw new OperationCanceledException(alarm);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Débit de copie (Go/s) et latence d'accès aléatoire (ns, parcours de pointeurs dans un grand tableau). Rien si Windows n'a plus
    /// de place pour cette mesure : le verdict des motifs, lui, reste.
    /// </summary>
    private static (double? Bandwidth, double? Latency) Measure(long bytes, Action? reserving)
    {
        if (bytes < 16L << 20)
        {
            return (null, null);
        }

        void* source = null;
        void* target = null;
        try
        {
            source = NativeMemory.AlignedAlloc((nuint)bytes, 64);
            reserving?.Invoke();
            target = NativeMemory.AlignedAlloc((nuint)bytes, 64);
            NativeMemory.Fill(source, (nuint)bytes, 0x5A);
            Buffer.MemoryCopy(source, target, bytes, bytes);
            var clock = Stopwatch.StartNew();
            const int copies = 4;
            for (var i = 0; i < copies; i++)
            {
                Buffer.MemoryCopy(source, target, bytes, bytes);
            }

            var bandwidth = copies * bytes / clock.Elapsed.TotalSeconds / 1e9;

            // Cycle aléatoire sur des lignes de 64 octets : chaque lecture dépend de la précédente.
            var slots = (int)(bytes / 64);
            var order = Enumerable.Range(0, slots).ToArray();
            new Random(42).Shuffle(order);
            var cells = (long*)source;
            for (var i = 0; i < slots; i++)
            {
                cells[order[i] * 8L] = order[(i + 1) % slots] * 8L;
            }

            const int hops = 2_000_000;
            long position = 0;
            clock.Restart();
            for (var i = 0; i < hops; i++)
            {
                position = cells[position];
            }

            var latency = clock.Elapsed.TotalNanoseconds / hops + (position < 0 ? 1 : 0);
            return (Math.Round(bandwidth, 1), Math.Round(latency, 1));
        }
        catch (OutOfMemoryException)
        {
            return (null, null);
        }
        finally
        {
            // Sans effet sur une réservation qui n'a pas eu lieu (null).
            NativeMemory.AlignedFree(source);
            NativeMemory.AlignedFree(target);
        }
    }

    private static ulong Mix(ulong value)
    {
        value ^= value >> 33;
        value *= 0xFF51AFD7ED558CCDUL;
        value ^= value >> 33;
        value *= 0xC4CEB9FE1A85EC53UL;
        return value ^ (value >> 33);
    }
}
