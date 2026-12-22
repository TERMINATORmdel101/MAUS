using System.Diagnostics;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Carte graphique proposée au test de la mémoire vidéo (index DXGI, nom, mémoire dédiée).</summary>
public sealed record GpuAdapterInfo(int Index, string Name, long DedicatedBytes);

/// <summary>Cartes graphiques testables et ouverture de leur mémoire (Direct3D 11 sous Windows, faux dans les tests).</summary>
public interface IGpuMemoryProvider
{
    IReadOnlyList<GpuAdapterInfo> Adapters();

    /// <summary>Ouvre la carte ; à appeler depuis le fil qui fera tout le test (contexte Direct3D non partagé).</summary>
    IGpuMemory Open(GpuAdapterInfo adapter);

    /// <summary>Mémoire vidéo que Windows laisse libre pour MAUS sur la carte (son budget) ; <c>null</c> si elle est inconnue.</summary>
    long? AvailableBytes(GpuAdapterInfo adapter) => null;
}

/// <summary>Mémoire d'une carte graphique : des blocs alloués dans sa mémoire dédiée, remplis puis relus par copie.</summary>
public interface IGpuMemory : IDisposable
{
    /// <summary>Alloue un bloc de mémoire vidéo ; <c>null</c> si la carte n'a plus de place.</summary>
    IGpuBlock? TryAllocate(int bytes);
}

/// <summary>Bloc de mémoire vidéo : on y copie des données, puis on les relit.</summary>
public interface IGpuBlock : IDisposable
{
    int Bytes { get; }

    void Upload(ReadOnlySpan<uint> data);

    void Download(Span<uint> data);
}

public sealed record VramTestOptions(long Bytes);

public sealed record VramTestProgress(double Percent, string Step, long Errors);

/// <summary>Résultat du test de la mémoire vidéo.</summary>
public sealed record VramTestResult(
    string Adapter,
    long TestedBytes,
    long Errors,
    double? ReadbackGigabytesPerSecond,
    TimeSpan Duration,
    bool Aborted,
    string? AbortReason,
    bool CardWasFull)
{
    /// <summary>La carte a refusé de continuer (Direct3D, pilote réinitialisé) : ni l'utilisateur ni la sécurité n'ont arrêté le test.</summary>
    public bool Refused { get; init; }

    /// <summary>Au moins un octet écrit puis relu : sans cela, il n'y a pas de verdict.</summary>
    public bool Verified => TestedBytes > 0;

    public bool Stable => Verified && !Aborted && Errors == 0;
}

/// <summary>
/// Test de la mémoire vidéo, lancé uniquement par l'utilisateur : des blocs de la mémoire dédiée de la carte reçoivent des
/// motifs (adresse, bits baladeurs, pseudo-aléatoire, inverse), puis sont relus et comparés. Comme pour la RAM, la mémoire
/// déjà utilisée par l'affichage n'est pas couverte : une erreur est un signal fort, l'absence d'erreur n'est pas une preuve absolue.
/// </summary>
public static class VramTest
{
    public const int BlockBytes = 64 * 1024 * 1024;

    /// <summary>Test plus rapide : 60 % de la mémoire dédiée, au moins 256 Mo, en laissant 512 Mo à l'affichage.</summary>
    public static long SuggestedBytes(long dedicatedBytes) =>
        Math.Max(256L << 20, Math.Min(dedicatedBytes * 6 / 10, dedicatedBytes - (512L << 20)));

    /// <summary>
    /// Le maximum (demande du porteur), quelle que soit la carte : la mémoire que Windows laisse libre sur la carte, moins
    /// 256 Mo que MAUS laisse à l'affichage ; si Windows ne donne pas cette information, la mémoire dédiée moins un dixième
    /// (au moins 512 Mo). Au moins 256 Mo.
    /// </summary>
    public static long MaximumBytes(long dedicatedBytes, long? availableBytes)
    {
        var usable = availableBytes is > 0 and var free
            ? Math.Min(free, dedicatedBytes) - (256L << 20)
            : dedicatedBytes - Math.Max(512L << 20, dedicatedBytes / 10);
        return Math.Max(256L << 20, usable);
    }

    public static Task<VramTestResult> RunAsync(
        IGpuMemoryProvider provider,
        GpuAdapterInfo adapter,
        VramTestOptions options,
        IProgress<VramTestProgress>? progress = null,
        Func<string?>? danger = null,
        CancellationToken cancellationToken = default) =>
        // Jeton déjà annulé : Run renvoie un résultat « interrompu » au lieu d'une tâche annulée qui ferait planter l'interface.
        Task.Factory.StartNew(() => Run(provider, adapter, options, progress, danger, cancellationToken), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static VramTestResult Run(IGpuMemoryProvider provider, GpuAdapterInfo adapter, VramTestOptions options, IProgress<VramTestProgress>? progress, Func<string?>? danger, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var blocks = new List<IGpuBlock>();
        long errors = 0;
        string? abortReason = null;
        var cardFull = false;
        var refused = false;
        double? readback = null;
        IGpuMemory? memory = null;
        try
        {
            memory = provider.Open(adapter);
            for (var remaining = options.Bytes; remaining > 0; remaining -= BlockBytes)
            {
                var size = (int)Math.Min(BlockBytes, remaining) & ~3;
                if (size == 0)
                {
                    break;
                }

                if (memory.TryAllocate(size) is not { } block)
                {
                    cardFull = true;
                    break;
                }

                blocks.Add(block);
            }

            var host = GC.AllocateUninitializedArray<uint>(BlockBytes / 4);
            var patterns = new (string Name, Func<long, uint, uint> Value)[]
            {
                (T("motif d'adresse"), (index, seed) => (uint)index ^ seed),
                (T("bits baladeurs"), (index, _) => 1u << (int)(index % 32)),
                (T("motif pseudo-aléatoire"), (index, seed) => Mix((uint)index + seed)),
                (T("motif inversé"), (index, seed) => ~((uint)index ^ seed)),
            };
            var steps = Math.Max(1, patterns.Length * blocks.Count * 2);
            var step = 0;
            long readBytes = 0;
            var readTime = TimeSpan.Zero;
            const uint seed = 0x5A5A_A5A5u;
            for (var p = 0; p < patterns.Length; p++)
            {
                var (name, value) = patterns[p];

                // Tout écrire d'abord : les données restent en mémoire vidéo pendant que les autres blocs sont remplis.
                long baseIndex = 0;
                foreach (var block in blocks)
                {
                    Check(danger, cancellationToken, ref abortReason);
                    var span = host.AsSpan(0, block.Bytes / 4);
                    for (var i = 0; i < span.Length; i++)
                    {
                        span[i] = value(baseIndex + i, seed);
                    }

                    block.Upload(span);
                    baseIndex += span.Length;
                    progress?.Report(new VramTestProgress(100.0 * ++step / steps, T("{0} : écriture", name), errors));
                }

                baseIndex = 0;
                foreach (var block in blocks)
                {
                    Check(danger, cancellationToken, ref abortReason);
                    var span = host.AsSpan(0, block.Bytes / 4);
                    var watch = Stopwatch.StartNew();
                    block.Download(span);
                    readTime += watch.Elapsed;
                    readBytes += block.Bytes;
                    for (var i = 0; i < span.Length; i++)
                    {
                        if (span[i] != value(baseIndex + i, seed))
                        {
                            errors++;
                        }
                    }

                    baseIndex += span.Length;
                    progress?.Report(new VramTestProgress(100.0 * ++step / steps, T("{0} : relecture", name), errors));
                }
            }

            readback = readTime > TimeSpan.Zero && readBytes > 0 ? readBytes / readTime.TotalSeconds / 1e9 : null;
        }
        catch (OperationCanceledException)
        {
            abortReason ??= T("arrêté par l'utilisateur");
        }
        catch (GpuMemoryException ex)
        {
            abortReason = ex.Message;
            refused = true;
        }
        finally
        {
            foreach (var block in blocks)
            {
                block.Dispose();
            }

            memory?.Dispose();
        }

        clock.Stop();
        return new VramTestResult(adapter.Name, blocks.Sum(b => (long)b.Bytes), errors, abortReason is null ? readback : null, clock.Elapsed, abortReason is not null, abortReason, cardFull) { Refused = refused };
    }

    private static void Check(Func<string?>? danger, CancellationToken cancellationToken, ref string? abortReason)
    {
        if (danger?.Invoke() is { } alarm)
        {
            abortReason = T("arrêt de sécurité : {0}", alarm);
            throw new OperationCanceledException(abortReason);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Mélange 32 bits (type « lowbias32 ») : motif reproductible sans stockage.</summary>
    private static uint Mix(uint x)
    {
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return x;
    }
}

/// <summary>Mémoire vidéo à la fin de la charge combinée.</summary>
public enum CombinedVramState
{
    /// <summary>Au moins un passage complet, aucune erreur, et la carte a suivi jusqu'au bout.</summary>
    Verified,

    /// <summary>Des valeurs relues différentes.</summary>
    Errors,

    /// <summary>Aucun passage complet : la mémoire vidéo n'a pas été testée. Ce n'est ni une réussite ni une erreur.</summary>
    NotTested,

    /// <summary>Des passages complets sans erreur, mais la carte a aussi refusé de continuer : charge combinée une partie du temps.</summary>
    Partial,
}

/// <summary>
/// Mémoire vidéo pendant la charge combinée (0.8.8) : le test de la mémoire vidéo est relancé tant que le processeur travaille.
/// Avant, un passage interrompu par la carte (Direct3D qui refuse, pilote réinitialisé) comptait comme réussi, et la boucle le
/// relançait sans pause pendant 5 minutes ; un passage qui n'avait rien pu réserver (carte pleine) comptait comme une erreur.
/// Ici, un tel passage n'est ni l'un ni l'autre : il est noté avec sa raison, et après <see cref="MaxFailuresInARow"/> échecs de
/// suite la boucle s'arrête. Un passage coupé par l'utilisateur ou par l'arrêt de sécurité n'est pas un échec de la carte.
/// </summary>
public sealed class CombinedVramTally
{
    /// <summary>Échecs de suite avant d'abandonner la mémoire vidéo (choisi par MAUS : une seconde chance après un incident passager).</summary>
    public const int MaxFailuresInARow = 2;

    /// <summary>Attente avant de réessayer après un échec, le temps qu'un pilote réinitialisé se rétablisse (choisie par MAUS).</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    /// <summary>Passages allés au bout (tous les motifs sur toute la mémoire réservée).</summary>
    public int CompletedRounds { get; private set; }

    /// <summary>Valeurs relues différentes, tous passages compris (y compris ceux qui se sont arrêtés ensuite).</summary>
    public long Errors { get; private set; }

    /// <summary>Passages refusés par la carte, en tout.</summary>
    public int Failures { get; private set; }

    public int FailuresInARow { get; private set; }

    /// <summary>Raison du dernier refus de la carte.</summary>
    public string? Failure { get; private set; }

    /// <summary>Trop d'échecs de suite : la mémoire vidéo n'est plus relancée.</summary>
    public bool GaveUp => FailuresInARow >= MaxFailuresInARow;

    public CombinedVramState State =>
        Errors > 0 ? CombinedVramState.Errors
        : CompletedRounds == 0 ? CombinedVramState.NotTested
        : Failures > 0 ? CombinedVramState.Partial
        : CombinedVramState.Verified;

    /// <summary>Ajoute un passage ; rend vrai s'il faut en relancer un.</summary>
    /// <param name="stopping">Arrêt demandé par l'utilisateur ou par la sécurité : le passage coupé n'est pas un échec de la carte.</param>
    public bool Add(VramTestResult round, bool stopping)
    {
        ArgumentNullException.ThrowIfNull(round);

        Errors += round.Errors;
        if (round.Verified && !round.Aborted)
        {
            CompletedRounds++;
            FailuresInARow = 0;
            return !stopping;
        }

        if (stopping)
        {
            return false;
        }

        Failures++;
        FailuresInARow++;
        Failure = round.AbortReason ?? (round.CardWasFull ? T("la carte n'a plus de mémoire libre") : T("la carte n'a rien laissé réserver"));
        return !GaveUp;
    }
}

/// <summary>La carte graphique a refusé une opération (pilote réinitialisé, mémoire perdue…) : le test s'arrête.</summary>
public sealed class GpuMemoryException : Exception
{
    public GpuMemoryException()
    {
    }

    public GpuMemoryException(string message)
        : base(message)
    {
    }

    public GpuMemoryException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
