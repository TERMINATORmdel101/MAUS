using System.Diagnostics;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Cœur physique : son numéro, et le premier processeur logique qui le représente (groupe et masque).</summary>
public sealed record CpuCore(int Index, ushort Group, ulong Mask, byte EfficiencyClass);

/// <summary>Liste des cœurs et épinglage d'un fil sur l'un d'eux (Windows, ou faux dans les tests).</summary>
public interface ICoreTopology
{
    /// <summary>Cœurs physiques, un seul processeur logique par cœur (SMT / Hyper-Threading ignoré).</summary>
    IReadOnlyList<CpuCore> Cores();

    /// <summary>Épingle le fil courant sur ce cœur ; <c>false</c> si Windows refuse.</summary>
    bool PinCurrentThread(CpuCore core);
}

/// <summary>
/// Trace écrite au début de chaque test de l'atelier, puis avant chaque cœur : si le PC gèle ou redémarre, elle dit au lancement
/// suivant quel test tournait, et sur quel cœur.
/// <paramref name="Phase"/> : 0 = test cœur par cœur, 1 = programme complet phase cœur par cœur, 2 = programme complet phase
/// de transitoires (tous les cœurs à la fois, <paramref name="Core"/> vaut alors −1). <paramref name="Test"/> : nom du test
/// (<see cref="TestTrace"/>) ; absent pour les deux tests de cœurs, que la phase et le cœur désignent déjà.
/// <paramref name="Uptime"/> (durée de marche de Windows, en millisecondes) et <paramref name="SessionOpenedAt"/> (ouverture de la
/// session) : notés à l'écriture du fichier, absents d'une trace plus ancienne.
/// </summary>
public sealed record CoreTestCheckpoint(DateTimeOffset StartedAt, int Core, int Position, int CoreCount, int Phase = 0, string? Test = null, long? Uptime = null, DateTimeOffset? SessionOpenedAt = null)
{
    /// <summary>
    /// Le PC a-t-il redémarré depuis cette trace ? <c>null</c> si l'horloge a changé et que rien ne permet de le dire. Une durée de marche
    /// plus courte le prouve ; la même session prouve le contraire, car un redémarrage en ouvre toujours une autre. Sinon, le démarrage
    /// calculé répond, sauf si l'ouverture de la session le contredit.
    /// </summary>
    /// <param name="lastBoot">Démarrage calculé de Windows (<see cref="Platform.SessionUser.LastBoot"/>) : il se déplace avec l'horloge.</param>
    /// <param name="opened">Ouverture de la session en cours (<see cref="Platform.SessionUser.OpenedAt"/>) ; <c>null</c> si elle est illisible.</param>
    /// <param name="uptime">Durée de marche de Windows, en millisecondes.</param>
    public bool? RestartedSince(DateTimeOffset lastBoot, DateTimeOffset? opened, long uptime)
    {
        if (uptime < Uptime)
        {
            return true;
        }

        if (opened is not null && opened == SessionOpenedAt)
        {
            return false;
        }

        var bootedAfter = lastBoot >= StartedAt;
        if (opened is null || opened >= StartedAt)
        {
            return bootedAfter;
        }

        // Session datée d'avant le test. Une autre session que celle du test n'a pu s'ouvrir qu'après lui : l'horloge a reculé, et un
        // démarrage daté d'avant ne prouve rien. Session du test inconnue : c'est un démarrage daté d'après qui ne prouve rien.
        var otherSession = SessionOpenedAt is not null;
        return bootedAfter == otherSession ? bootedAfter : null;
    }
}

/// <summary>Noms des tests dans la trace : écrits dans le fichier, jamais affichés, donc jamais traduits.</summary>
public static class TestTrace
{
    public const string Cpu = "cpu";
    public const string Ram = "ram";
    public const string Vram = "vram";
    public const string Cooling = "cooling";
    public const string Combined = "combined";
    public const string Disk = "disk";
    public const string Usb = "usb";
}

public interface ICoreTestCheckpoint
{
    CoreTestCheckpoint? Load();

    void Save(CoreTestCheckpoint state);

    void Clear();
}

public sealed record CoreCycleOptions(TimeSpan PerCore, int Rounds = 1, CpuStressMode Load = CpuStressMode.Automatic)
{
    /// <summary>Un cœur qui ne donne plus signe de vie pendant ce délai est déclaré figé.</summary>
    public TimeSpan FreezeAfter { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Pour les tests : altère un résultat (cœur, tour, résultat) pour simuler une erreur de calcul.</summary>
    internal Func<int, long, ulong, ulong>? Fault { get; init; }

    /// <summary>Pour les tests : ce cœur cesse de répondre (fil bloqué jusqu'à l'arrêt).</summary>
    internal Func<int, bool>? Stall { get; init; }
}

public sealed record CoreCycleProgress(int Core, int Position, int CoreCount, string Phase, double Percent, int FailedCores);

/// <summary>Bilan d'un cœur : tours de calcul vérifiés, erreurs, cœur figé, épinglage accepté par Windows.</summary>
public sealed record CoreVerdict(int Core, long Rounds, int Errors, bool Froze, bool Pinned)
{
    /// <summary>Aucune erreur ni gel constatés (vrai aussi pour un cœur jamais testé : voir <see cref="Tested"/>).</summary>
    public bool Stable => Errors == 0 && !Froze;

    /// <summary>Le cœur a fait au moins un tour vérifié : sans cela, « stable » ne veut rien dire.</summary>
    public bool Tested => Rounds > 0;
}

public sealed record CoreCycleResult(IReadOnlyList<CoreVerdict> Cores, TimeSpan Duration, bool Aborted, string? AbortReason, int? WheaEvents)
{
    /// <summary>
    /// Stable seulement si tout a vraiment été vérifié : test allé au bout, chaque cœur testé sans erreur ni gel, et journal
    /// des erreurs matérielles lu à zéro (illisible = pas de conclusion, jamais « aucune erreur »).
    /// </summary>
    public bool Stable => !Aborted && Cores.Count > 0 && Cores.All(c => c.Tested && c.Stable) && WheaEvents == 0;

    /// <summary>Cœurs jamais testés (durée trop courte pour faire le tour, ou arrêt).</summary>
    public IReadOnlyList<int> Untested => [.. Cores.Where(c => !c.Tested).Select(c => c.Core)];
}

/// <summary>
/// Test « cœur par cœur », pour valider un Curve Optimizer (AMD) ou un undervolt (Intel). Ces réglages lâchent surtout quand
/// un cœur seul monte à sa fréquence maximale, au réveil et aux changements de charge, rarement sous une charge continue sur
/// tous les cœurs (technique connue, popularisée par l'outil libre CoreCycler). MAUS teste donc chaque cœur à tour de rôle,
/// avec un seul fil épinglé, en alternant charge continue, à-coups et repos, et compare chaque calcul à la référence.
/// </summary>
public static class CoreCycleTest
{
    private static readonly TimeSpan SustainedPhase = TimeSpan.FromSeconds(3);
    private const int Bursts = 10;
    private static readonly TimeSpan BurstWork = TimeSpan.FromMilliseconds(60);
    private static readonly TimeSpan BurstPause = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan IdlePhase = TimeSpan.FromSeconds(1);

    public static async Task<CoreCycleResult> RunAsync(
        ICoreTopology topology,
        ICoreTestCheckpoint? checkpoint,
        CoreCycleOptions options,
        IProgress<CoreCycleProgress>? progress = null,
        Func<string?>? danger = null,
        Func<DateTimeOffset, int?>? wheaSince = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(topology);

        var started = DateTimeOffset.Now;
        var clock = Stopwatch.StartNew();
        var cores = topology.Cores();
        var kernel = CpuStress.Kernel(options.Load);
        var reference = kernel();
        var verdicts = cores.ToDictionary(c => c.Index, c => new CoreVerdict(c.Index, 0, 0, false, true));
        string? abortReason = null;
        var total = Math.Max(1, cores.Count * options.Rounds);
        var done = 0;

        for (var round = 0; round < options.Rounds && abortReason is null; round++)
        {
            for (var position = 0; position < cores.Count && abortReason is null; position++)
            {
                var core = cores[position];
                checkpoint?.Save(new CoreTestCheckpoint(started, core.Index, position, cores.Count));
                var phase = T("charge continue");
                var worker = new PinnedCoreWorker(core, topology, kernel, reference, options.Fault, options.Stall, w => Cycle(w, label => Volatile.Write(ref phase, label)));
                var thread = new Thread(worker.Run) { IsBackground = true, Name = $"MAUS core {core.Index}" };
                thread.Start();
                var coreClock = Stopwatch.StartNew();
                var froze = false;
                while (!worker.Finished && coreClock.Elapsed < options.PerCore)
                {
                    await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
                    var failed = verdicts.Values.Count(v => !v.Stable) + (worker.Errors > 0 && verdicts[core.Index].Stable ? 1 : 0);
                    progress?.Report(new CoreCycleProgress(core.Index, position, cores.Count, Volatile.Read(ref phase),
                        100.0 * (done + Math.Min(1, coreClock.Elapsed / options.PerCore)) / total, failed));
                    if (cancellationToken.IsCancellationRequested)
                    {
                        abortReason = T("Test arrêté par l'utilisateur.");
                        break;
                    }

                    if (danger?.Invoke() is { } alarm)
                    {
                        abortReason = T("arrêt de sécurité : {0}", alarm);
                        break;
                    }

                    if (worker.SilentFor > options.FreezeAfter)
                    {
                        froze = true;
                        break;
                    }
                }

                verdicts[core.Index] = worker.Finish(thread, froze, verdicts[core.Index]);
                done++;
            }
        }

        // Fin du test (même interrompu par l'utilisateur) : seule une vraie coupure laisse la trace pour le lancement suivant.
        checkpoint?.Clear();
        clock.Stop();
        var whea = wheaSince?.Invoke(started);

        return new CoreCycleResult(cores.Select(c => verdicts[c.Index]).ToList(), clock.Elapsed, abortReason is not null, abortReason, whea);
    }

    /// <summary>
    /// Découpe une durée totale en tours : chaque cœur passe au plus 2 minutes d'affilée (au moins 15 secondes), puis on
    /// recommence le tour des cœurs. Un test long revient donc plusieurs fois sur chaque cœur, à des températures différentes.
    /// </summary>
    public static CoreCycleOptions Plan(TimeSpan total, int coreCount)
    {
        var cores = Math.Max(1, coreCount);
        var slice = Math.Clamp(total.TotalSeconds / cores, 15, 120);
        var rounds = Math.Max(1, (int)Math.Round(total.TotalSeconds / (slice * cores)));
        return new CoreCycleOptions(TimeSpan.FromSeconds(slice), rounds);
    }

    /// <summary>Déroulé d'un tour sur un cœur : charge continue, à-coups qui réveillent le cœur, puis repos.</summary>
    private static void Cycle(PinnedCoreWorker worker, Action<string> phase)
    {
        while (!worker.Stopping)
        {
            phase(T("charge continue"));
            Work(worker, SustainedPhase);
            phase(T("à-coups (réveils du cœur)"));
            for (var i = 0; i < Bursts && !worker.Stopping; i++)
            {
                Work(worker, BurstWork);
                Pause(worker, BurstPause);
            }

            phase(T("repos"));
            Pause(worker, IdlePhase);
        }
    }

    private static void Work(PinnedCoreWorker worker, TimeSpan duration)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < duration && !worker.Stopping)
        {
            worker.Verify();
        }
    }

    private static void Pause(PinnedCoreWorker worker, TimeSpan duration)
    {
        worker.Rest(duration);
        worker.Beat();
    }
}

/// <summary>
/// Fil de calcul épinglé sur un cœur, commun au test des cœurs et au programme Curve Optimizer : il compte ses calculs et ses
/// erreurs, et signale régulièrement qu'il est vivant (battement). Le déroulé de la charge est propre à chaque test.
/// </summary>
internal sealed class PinnedCoreWorker(
    CpuCore core,
    ICoreTopology topology,
    Func<ulong> kernel,
    ulong reference,
    Func<int, long, ulong, ulong>? fault,
    Func<int, bool>? stall,
    Action<PinnedCoreWorker> body)
{
    private volatile bool _stopping;
    private volatile bool _finished;
    private long _heartbeat = Stopwatch.GetTimestamp();
    private long _rounds;
    private int _errors;

    public bool Stopping => _stopping;

    public bool Pinned { get; private set; } = true;

    public bool Finished => _finished;

    public long Rounds => Interlocked.Read(ref _rounds);

    public int Errors => Volatile.Read(ref _errors);

    public TimeSpan SilentFor => Stopwatch.GetElapsedTime(Interlocked.Read(ref _heartbeat));

    public void Stop() => _stopping = true;

    public void Run()
    {
        try
        {
            Pinned = topology.PinCurrentThread(core);
            if (stall?.Invoke(core.Index) == true)
            {
                while (!_stopping)
                {
                    Thread.Sleep(20);
                }

                return;
            }

            body(this);
        }
        catch (Exception)
        {
            // Une exception dans un fil d'arrière-plan fermerait MAUS : elle compte comme une erreur de ce cœur.
            Interlocked.Increment(ref _errors);
        }
        finally
        {
            _finished = true;
        }
    }

    /// <summary>Un calcul, comparé à la référence.</summary>
    public void Verify()
    {
        var result = kernel();
        var count = Interlocked.Increment(ref _rounds);
        if (fault is not null)
        {
            result = fault(core.Index, count, result);
        }

        if (result != reference)
        {
            Interlocked.Increment(ref _errors);
        }

        Beat();
    }

    /// <summary>Repos réel du cœur (il peut entrer en veille), par petites tranches pour répondre vite à l'arrêt.</summary>
    public void Rest(TimeSpan duration)
    {
        var watch = Stopwatch.StartNew();
        while (!_stopping && watch.Elapsed < duration)
        {
            Thread.Sleep(NextNap(duration - watch.Elapsed));
        }
    }

    /// <summary>
    /// Tranche de repos : 25 ms au plus, et jamais une durée négative. Sur un PC chargé, le fil peut reprendre après la fin prévue ;
    /// Thread.Sleep refuse alors la durée, ou attend sans fin à -1 ms : un cœur sain passerait pour instable, ou figé.
    /// </summary>
    internal static TimeSpan NextNap(TimeSpan left) => TimeSpan.FromMilliseconds(Math.Clamp(left.TotalMilliseconds + 1, 0, 25));

    /// <summary>Signe de vie : un fil muet trop longtemps est un cœur figé.</summary>
    public void Beat() => Interlocked.Exchange(ref _heartbeat, Stopwatch.GetTimestamp());

    /// <summary>Arrête le fil (sans l'attendre s'il est figé) et ajoute ce passage au verdict du cœur.</summary>
    public CoreVerdict Finish(Thread thread, bool froze, CoreVerdict previous)
    {
        Stop();
        if (!froze)
        {
            thread.Join(TimeSpan.FromSeconds(5));
        }

        return new CoreVerdict(core.Index, previous.Rounds + Rounds, previous.Errors + Errors, previous.Froze || froze, previous.Pinned && Pinned);
    }
}
