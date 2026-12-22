using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Bilan du fil du processeur, à part de la mesure de la carte graphique.</summary>
/// <param name="Workers">Fils de calcul.</param>
/// <param name="Seconds">Durée mesurée, préparation exclue.</param>
/// <param name="CpuSeconds">Temps de processeur réellement consommé par ces fils (Windows), préparation comprise.</param>
/// <param name="Units">Unités de travail de la partie fixe, celle qui nourrit le sol.</param>
/// <param name="Steps">Pas de 1/120 s faits.</param>
/// <param name="SurplusUnits">Unités de travail de la charge de mesure, sans effet sur l'image.</param>
/// <param name="SurplusPasses">Tranches de charge de mesure faites.</param>
/// <param name="SurplusChecksum">Total de contrôle de la charge de mesure : celui des <paramref name="SurplusPasses"/> tranches, à rejouer pour prouver le calcul.</param>
/// <param name="SurplusSliceMaxMilliseconds">Plus longue tranche de charge de mesure : le pas fixe attend sa fin.</param>
/// <param name="SurplusSlicesOverTarget">Tranches plus longues qu'un pas.</param>
/// <param name="SurplusStopped">La charge de mesure s'est arrêtée d'elle-même : une tranche a dépassé sa durée au plus.</param>
/// <param name="BehindMaxSteps">Plus grand retard du sol sur le temps de la scène, en pas de 1/120 s.</param>
/// <param name="TimeJumps">Sauts du temps de la scène (plans de capture), sans lien avec la vitesse du processeur.</param>
/// <param name="LateSkips">Sauts faute d'avoir suivi : le processeur a pris trop de retard. Doit rester à zéro.</param>
/// <param name="ResetMaxMilliseconds">Plus long retour à l'état établi : doit rester nettement sous la seconde.</param>
/// <param name="Acquired">Images où le rendu a demandé un résultat.</param>
/// <param name="AcquiredOld">Dont celles sans résultat neuf.</param>
/// <param name="AcquireMaxMicroseconds">Plus longue reprise de résultat par le rendu : ce que le processeur lui coûte au pire.</param>
/// <param name="JumpWaitMaxMilliseconds">Plus longue attente au chargement, après un saut du temps ou en capture, hors mesure.</param>
/// <param name="JumpWaitTotalMilliseconds">Toutes ces attentes : en capture, elles comptent dans le temps par image affiché.</param>
/// <param name="JumpWaits">Nombre de ces attentes.</param>
/// <param name="Failure">Panne du travail, sinon <c>null</c>.</param>
internal sealed record VilleCpuReport(
    int Workers,
    double Seconds,
    double CpuSeconds,
    long Units,
    long Steps,
    long SurplusUnits,
    long SurplusPasses,
    ulong SurplusChecksum,
    double SurplusSliceMaxMilliseconds,
    long SurplusSlicesOverTarget,
    bool SurplusStopped,
    long BehindMaxSteps,
    long TimeJumps,
    long LateSkips,
    double ResetMaxMilliseconds,
    long Acquired,
    long AcquiredOld,
    double AcquireMaxMicroseconds,
    double JumpWaitMaxMilliseconds,
    double JumpWaitTotalMilliseconds,
    long JumpWaits,
    string? Failure)
{
    public double UnitsPerSecond => Seconds > 0 ? Units / Seconds : 0;

    public double SurplusUnitsPerSecond => Seconds > 0 ? SurplusUnits / Seconds : 0;

    /// <summary>« Sous double charge » seulement si un surplus a vraiment tourné, sans panne. Dans tous les cas, non comparable.</summary>
    private string LoadWords => Failure is not null ? "en panne" : SurplusPasses > 0 ? "sous double charge" : "sans charge de mesure";

    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"ville : processeur à part, {LoadWords}, non comparable aux six autres scènes : partie fixe {UnitsPerSecond / 1e6:0.0} M unités/s ({Steps} pas), charge de mesure {SurplusUnitsPerSecond / 1e6:0.0} M unités/s ({SurplusPasses} tranches, contrôle {SurplusChecksum:X16}, tranche au pire {SurplusSliceMaxMilliseconds:0.0} ms, {SurplusSlicesOverTarget} au-delà d'un pas{(SurplusStopped ? ", arrêtée : tranche trop longue" : string.Empty)}), retard du sol au pire {BehindMaxSteps} pas, {Seconds:0.0} s, {CpuSeconds:0.0} s de processeur sur {Workers} fils ; {TimeJumps} sauts du temps, {LateSkips} retards, retour à l'état établi au pire {ResetMaxMilliseconds:0.0} ms ; rendu : {Acquired} reprises dont {AcquiredOld} sans neuf, au pire {AcquireMaxMicroseconds:0.0} µs ; attente au pire {JumpWaitMaxMilliseconds:0.0} ms, en tout {JumpWaitTotalMilliseconds:0.0} ms sur {JumpWaits} attentes{(Failure is null ? string.Empty : " ; PANNE : " + Failure)}");
}

/// <summary>Compteurs du fil du processeur : écrits par lui et par le rendu sans verrou ; lus à la fin.</summary>
internal sealed class VilleCpuLoad
{
    private int _workers;
    private long _measureStart;
    private long _measureEnd;
    private long _units;
    private long _steps;
    private long _surplusUnits;
    private long _surplusPasses;
    private ulong _surplusChecksum;
    private long _surplusSliceMax;
    private long _surplusSlicesOver;
    private bool _surplusStopped;
    private long _behindMax;
    private long _jumps;
    private long _late;
    private long _resetMax;
    private long _acquired;
    private long _acquiredOld;
    private long _acquireMax;
    private long _jumpWaitMax;
    private long _jumpWaitTotal;
    private long _jumpWaits;
    private long _cpuTicks;
    private string? _failure;

    public void Begin(int workers) => _workers = workers;

    public void BeginMeasure() => Volatile.Write(ref _measureStart, Stopwatch.GetTimestamp());

    public void End() => _measureEnd = Stopwatch.GetTimestamp();

    public void NoteSteps(long units, long steps)
    {
        _units += units;
        _steps += steps;
    }

    public void NoteSurplus(long units, long ticks)
    {
        _surplusUnits += units;
        _surplusPasses += units > 0 ? 1 : 0;
        _surplusSliceMax = Math.Max(_surplusSliceMax, ticks);
        _surplusSlicesOver += ticks * 1e3 / Stopwatch.Frequency > VilleCpuThread.SurplusSliceTargetMilliseconds ? 1 : 0;
    }

    public void NoteSurplusStopped() => _surplusStopped = true;

    public void NoteBehind(long steps) => _behindMax = Math.Max(_behindMax, steps);

    public void NoteSurplusChecksum(ulong checksum) => _surplusChecksum = checksum;

    /// <summary>Le premier départ n'est pas un saut : seuls les suivants comptent.</summary>
    public void NoteJump(bool counted)
    {
        if (counted)
        {
            _jumps++;
        }
    }

    public void NoteLate() => _late++;

    public void NoteReset(long ticks) => _resetMax = Math.Max(_resetMax, ticks);

    /// <summary>Appelé par le rendu seulement.</summary>
    public void NoteAcquire(bool isNew, long ticks)
    {
        _acquired++;
        if (!isNew)
        {
            _acquiredOld++;
        }

        _acquireMax = Math.Max(_acquireMax, ticks);
    }

    /// <summary>Appelé par le rendu seulement.</summary>
    public void NoteJumpWait(long ticks)
    {
        _jumpWaitMax = Math.Max(_jumpWaitMax, ticks);
        _jumpWaitTotal += ticks;
        _jumpWaits++;
    }

    public void AddCpuTicks(long ticks) => Interlocked.Add(ref _cpuTicks, ticks);

    public void NoteFailure(string failure) => _failure = failure;

    public VilleCpuReport Report()
    {
        var start = Volatile.Read(ref _measureStart);
        var seconds = start == 0 ? 0 : (_measureEnd - start) / (double)Stopwatch.Frequency;
        return new VilleCpuReport(
            _workers,
            seconds,
            Interlocked.Read(ref _cpuTicks) / 1e7,
            _units,
            _steps,
            _surplusUnits,
            _surplusPasses,
            _surplusChecksum,
            _surplusSliceMax * 1e3 / Stopwatch.Frequency,
            _surplusSlicesOver,
            _surplusStopped,
            _behindMax,
            _jumps,
            _late,
            _resetMax * 1e3 / Stopwatch.Frequency,
            _acquired,
            _acquiredOld,
            _acquireMax * 1e6 / Stopwatch.Frequency,
            _jumpWaitMax * 1e3 / Stopwatch.Frequency,
            _jumpWaitTotal * 1e3 / Stopwatch.Frequency,
            _jumpWaits,
            _failure);
    }
}

/// <summary>Temps de processeur d'un fil, d'après Windows (tranches de 100 ns).</summary>
internal static partial class VilleCpuClock
{
    public static long CurrentThreadTicks() => GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user) ? kernel + user : 0;

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentThread();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);
}
