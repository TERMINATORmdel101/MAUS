using Maus.Core.Workshop.Memory.PawnIo;
using RAMSPDToolkit.I2CSMBus;
using RAMSPDToolkit.SPD;
using RAMSPDToolkit.SPD.Interop.Shared;
using RAMSPDToolkit.Windows.Driver;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop.Memory;

/// <summary>Bus SMBus indisponible : un autre programme le garde, ou une lecture est déjà en cours.</summary>
public sealed class SmbusBusyException(string message) : Exception(message);

/// <summary>
/// Lecture SPD par RAMSPDToolkit (MPL-2.0) sur le bus SMBus, via le pilote PawnIO, pendant qu'un « Computer »
/// LibreHardwareMonitor tient le pilote ouvert. Seules des lectures, plus le choix de la page SPD (registre prévu pour cela).
/// </summary>
public sealed class PawnIoSpdSource : ISpdSource
{
    /// <summary>Verrou partagé par les outils de surveillance pour ne pas se marcher dessus sur le bus SMBus.</summary>
    private const string SmbusMutexName = @"Global\Access_SMBUS.HTP.Method";

    /// <summary>Verrou que la détection des bus prend aussi : la bibliothèque l'attendrait sans limite.</summary>
    private const string PciMutexName = @"Global\Access_PCI";

    /// <summary>Attente maximale du bus : au-delà, un autre programme le garde, et la bibliothèque l'attendrait sans limite à chaque octet.</summary>
    private static readonly TimeSpan BusWait = TimeSpan.FromSeconds(10);

    /// <summary>Attente maximale d'une lecture des puces (celle qu'on lance ou celle déjà en cours).</summary>
    private static readonly TimeSpan ReadWait = TimeSpan.FromSeconds(75);

    private static readonly Lock ReadGate = new();

    /// <summary>
    /// Lecture partagée : « Mon PC » et « Mémoire » attendent la même, et le résultat sert jusqu'à la fermeture de MAUS
    /// (les barrettes ne changent pas sans redémarrer le PC). Une lecture qui a échoué, n'a rien trouvé ou a rendu une puce
    /// abîmée est refaite à la demande suivante.
    /// </summary>
    private static Task<List<SpdImage>>? s_read;

    public IReadOnlyList<SpdImage> ReadAll()
    {
        Task<List<SpdImage>> read;
        lock (ReadGate)
        {
            if (s_read is null || s_read.IsFaulted || s_read.IsCanceled || (s_read.IsCompletedSuccessfully && !IsComplete(s_read.Result)))
            {
                s_read = Task.Run(ReadLocked);
            }

            read = s_read;
        }

        try
        {
            if (!read.Wait(ReadWait))
            {
                throw new SmbusBusyException(T("La lecture des puces des barrettes ne se termine pas : le bus SMBus est très lent ou bloqué par un autre programme (une autre fenêtre de MAUS, HWiNFO, CPU-Z, un logiciel d'éclairage RGB ou de la carte mère…)."));
            }
        }
        catch (AggregateException ex) when (ex.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }

        return read.Result;
    }

    /// <summary>Une lecture vide ou dont une puce a une somme de contrôle fausse n'est pas gardée : un octet mal lu ne dit rien.</summary>
    internal static bool IsComplete(IReadOnlyList<SpdImage> images) =>
        images.Count > 0 && images.All(image => SpdDecoder.Decode(image) is { ChecksumOk: true });

    /// <summary>
    /// Température et tensions réglées des barrettes DDR5, relues à chaque demande : elles changent, au contraire de la puce SPD. Des lectures
    /// d'un octet seulement, par le même garde-fou. À demander après <see cref="ReadAll"/>, qui charge le pilote et trouve les bus.
    /// </summary>
    public IReadOnlyDictionary<int, ModuleState> ReadStates(IReadOnlyList<SpdModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        var states = new Dictionary<int, ModuleState>();
        using var smbus = OpenMutex(SmbusMutexName);
        var locked = TryAcquire(smbus, BusWait);
        if (smbus is not null && !locked)
        {
            return states;
        }

        using var fineTimer = Platform.TimerResolution.OneMillisecond();
        try
        {
            foreach (var module in modules.Where(m => m is { MemoryType: "DDR5", Slot: >= 0 and <= 7 }))
            {
                // Le concentrateur SPD et le circuit d'alimentation d'une barrette ont le même numéro, à partir de 0x50 et de 0x48 (JESD300-5).
                foreach (var bus in SMBusManager.RegisteredSMBuses)
                {
                    int Hub(byte register) => bus.i2c_smbus_read_byte_data((byte)(0x50 + module.Slot), register);
                    int Power(byte register) => bus.i2c_smbus_read_byte_data((byte)(0x48 + module.Slot), register);
                    if (!SpdHubTemperature.IsHub(Hub))
                    {
                        continue;
                    }

                    states[module.Slot] = new ModuleState(SpdHubTemperature.Read(Hub), module.Pmic == "PMIC5100" ? Pmic5100Supply.Read(Power) : null);
                    break;
                }
            }

            Step($"température et tensions des barrettes : {states.Count} lue(s)");
            return states;
        }
        finally
        {
            if (locked)
            {
                smbus!.ReleaseMutex();
            }
        }
    }

    private static List<SpdImage> ReadLocked()
    {
        // Le verrou du bus d'abord : la bibliothèque de lecture le reprend à chaque octet et l'attendrait sans limite ;
        // le tenir nous-mêmes pendant toute la lecture borne cette attente, et un verrou se reprend sans attendre sur le même fil.
        using var smbus = OpenMutex(SmbusMutexName);
        var locked = TryAcquire(smbus, BusWait);
        if (smbus is not null && !locked)
        {
            throw new SmbusBusyException(T("Le bus des barrettes est occupé par un autre programme (une autre fenêtre de MAUS, HWiNFO, CPU-Z, un logiciel d'éclairage RGB ou de la carte mère…). Fermez-le, puis relancez la lecture."));
        }

        // Horloge système à 1 ms pendant la lecture : la bibliothèque attend chaque échange par pauses de 0,25 ms, que
        // Windows arrondit sinon à 15,6 ms (lecture 10 à 15 fois plus lente).
        using var fineTimer = Platform.TimerResolution.OneMillisecond();
        try
        {
            Step("pilote SMBus : chargement");
            EnsureDriver();
            if (SMBusManager.RegisteredSMBuses.Count == 0)
            {
                Step("bus SMBus : détection");
                DetectBuses();
            }

            Step($"bus SMBus : {SMBusManager.RegisteredSMBuses.Count} trouvé(s)");
            var images = new List<SpdImage>();
            foreach (var bus in SMBusManager.RegisteredSMBuses)
            {
                for (var address = SPDConstants.SPD_BEGIN; address <= SPDConstants.SPD_END; address++)
                {
                    if (new SPDDetector(bus, address).Accessor is not { } accessor)
                    {
                        continue;
                    }

                    // « SPD Write Disable » actif (BIOS Intel) : la bibliothèque changerait de page par un appel de procédure, que
                    // le garde-fou refuse et qu'elle ne signale pas. Seul le début de la puce est alors lisible.
                    var ddr5 = accessor.MemoryType() is SPDMemoryType.SPD_DDR5_SDRAM or SPDMemoryType.SPD_LPDDR5_SDRAM;
                    var firstPageOnly = ddr5 && bus.HasSPDWriteProtection;
                    var length = firstPageOnly ? SpdDecoder.FirstPageBytes : ddr5 ? 1024 : 512;
                    Step($"barrette à l'adresse 0x{address:X2} : lecture de {length} octets");
                    var bytes = new byte[length];
                    for (var i = 0; i < length; i++)
                    {
                        bytes[i] = accessor.At((ushort)i);
                    }

                    images.Add(firstPageOnly
                        ? new SpdImage(accessor.Index, bytes, FirstPageOnly: true)
                        : new SpdImage(accessor.Index, bytes, Safe(accessor.GetModuleManufacturerString), Safe(accessor.GetDRAMManufacturerString)));
                    // Page 0 remise maintenant, sous le verrou : le finaliseur de la bibliothèque ne tourne pas à la fermeture, et il
                    // attendrait le verrou du bus sans limite.
                    _ = accessor.At(0);
#pragma warning disable CA1816
                    GC.SuppressFinalize(accessor);
#pragma warning restore CA1816
                    Step($"barrette à l'adresse 0x{address:X2} : lue");
                }
            }

            return images;
        }
        finally
        {
            if (locked)
            {
                smbus!.ReleaseMutex();
            }
        }
    }

    private static void Step(string step) => Diagnostics.Breadcrumbs.Add("mémoire : " + step);

    /// <summary>
    /// Détection des bus, sous le verrou PCI qu'elle prend aussi (attente bornée ici). Aucun bus et un module refusé par le
    /// pilote : la vraie raison remonte, au lieu d'une liste vide.
    /// </summary>
    private static void DetectBuses()
    {
        using var pci = OpenMutex(PciMutexName);
        var locked = TryAcquire(pci, BusWait);
        if (pci is not null && !locked)
        {
            throw new SmbusBusyException(T("Le bus PCI est gardé par un autre programme de surveillance : fermez-le, puis relancez la lecture."));
        }

        try
        {
            SMBusManager.DetectSMBuses();
        }
        finally
        {
            if (locked)
            {
                pci!.ReleaseMutex();
            }
        }

        if (SMBusManager.RegisteredSMBuses.Count == 0 && DriverManager.Driver is SpdBusDriver { LastFailure: { } failure })
        {
            throw new InvalidOperationException(failure);
        }
    }

    /// <summary>Pilote SMBus de MAUS (modules PawnIO officiels, écritures filtrées), chargé une fois par session.</summary>
    private static void EnsureDriver()
    {
        if (DriverManager.Driver is not SpdBusDriver)
        {
            DriverManager.Driver = new SpdBusDriver();
            SMBusManager.UseWMI = false;
        }

        if (!DriverManager.LoadDriver())
        {
            throw new SmbusBusyException(T("Le pilote du bus des barrettes n'a pas pu être chargé."));
        }
    }

    /// <summary>
    /// Prend un verrou partagé. S'il a été abandonné (programme fermé en pleine lecture), Windows le donne quand même :
    /// il est alors bien à nous et doit être rendu comme les autres.
    /// </summary>
    internal static bool TryAcquire(Mutex? mutex, TimeSpan timeout)
    {
        if (mutex is null)
        {
            return false;
        }

        try
        {
            return mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    internal static Mutex? OpenMutex(string name)
    {
        try
        {
            return new Mutex(false, name);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return null;
        }
    }

    private static string? Safe(Func<string> read)
    {
        try
        {
            return read() is { Length: > 0 } text ? text.Trim() : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }
}

/// <summary>Appels à un module PawnIO : un échec lève une erreur qui en dit la cause, jamais un zéro qui passerait pour une valeur lue.</summary>
internal interface IPawnIoCalls : IDisposable
{
    long[] Execute(string function, long[] input, int outputLength);
}

/// <summary>Module PawnIO pour processeur AMD, livré dans LibreHardwareMonitorLib : chaque appel passe sous le verrou PCI commun aux outils.</summary>
internal sealed class AmdPawnIoModule(string resourceName) : IPawnIoCalls
{
    private const string PciMutexName = @"Global\Access_PCI";
    private readonly PawnIoModule _module = PawnIoModule.Load(PawnIoModule.LibraryModule(resourceName));
    private readonly Mutex? _pci = PawnIoSpdSource.OpenMutex(PciMutexName);

    public long[] Execute(string function, long[] input, int outputLength)
    {
        var locked = PawnIoSpdSource.TryAcquire(_pci, TimeSpan.FromSeconds(5));
        if (_pci is not null && !locked)
        {
            // Adresse puis valeur : deux accès que personne ne doit couper, sinon la valeur est fausse.
            throw new SmbusBusyException(T("Le bus PCI est gardé par un autre programme de surveillance : fermez-le, puis relancez la lecture."));
        }

        try
        {
            return _module.Execute(function, input, outputLength);
        }
        finally
        {
            if (locked)
            {
                _pci!.ReleaseMutex();
            }
        }
    }

    public void Dispose()
    {
        _module.Dispose();
        _pci?.Dispose();
    }
}

/// <summary>Registres SMN des processeurs AMD par le module PawnIO « AMDFamily17 ». Seule sa lecture d'un registre est appelée.</summary>
public sealed class PawnIoSmnReader : ISmnReader, IDisposable
{
    private readonly IPawnIoCalls _module;

    public PawnIoSmnReader()
        : this(new AmdPawnIoModule("AMDFamily17.bin"))
    {
    }

    internal PawnIoSmnReader(IPawnIoCalls module) => _module = module;

    public uint Read(uint address) => (uint)_module.Execute("ioctl_read_smn", [address], 1)[0];

    public void Dispose() => _module.Dispose();
}

/// <summary>Table PM du SMU AMD par le module PawnIO « RyzenSMU » : sa version, son rafraîchissement et sa lecture, rien d'autre.</summary>
public sealed class PawnIoPmTableReader : IPmTableReader, IDisposable
{
    /// <summary>Le module ne lit jamais plus d'une page de la table (PawnIO.Modules 0.2.11, RyzenSMU.p, ioctl_read_pm_table).</summary>
    internal const int MaxTableBytes = 4096;

    /// <summary>
    /// Le processeur peut refuser une demande quand il est occupé, pour donner la version de la table comme pour la rafraîchir (PawnIO.Modules
    /// 0.2.11, RyzenSMU.p, send_command : STATUS_DEVICE_BUSY) : la même demande est refaite, avec une courte pause. ZenStates-Core
    /// (PowerTable.cs, relevé le 22/12/2026) essaie le rafraîchissement jusqu'à cinq fois, avec la même pause.
    /// </summary>
    internal const int Attempts = 3;

    private const int RetryPauseMs = 20;

    private readonly IPawnIoCalls _module;

    public PawnIoPmTableReader()
        : this(new AmdPawnIoModule("RyzenSMU.bin"))
    {
    }

    internal PawnIoPmTableReader(IPawnIoCalls module) => _module = module;

    public uint? Version()
    {
        var version = (uint)Ask("ioctl_resolve_pm_table", 2)[0];
        return version == 0 ? null : version;
    }

    public byte[] Read(int size)
    {
        Ask("ioctl_update_pm_table", 0);
        Thread.Sleep(50);
        var words = _module.Execute("ioctl_read_pm_table", [], (Math.Min(size, MaxTableBytes) + 7) / 8);
        var bytes = new byte[words.Length * 8];
        Buffer.BlockCopy(words, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private long[] Ask(string function, int outputLength)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return _module.Execute(function, [], outputLength);
            }
            catch (PawnIoException) when (attempt < Attempts)
            {
                Thread.Sleep(RetryPauseMs * attempt);
            }
        }
    }

    public void Dispose() => _module.Dispose();
}

/// <summary>
/// Lecture réelle, sur Windows avec PawnIO : SPD, puis registres et table PM si le processeur est un AMD Ryzen,
/// ou registres du contrôleur mémoire (modules officiels IntelMCHBAR et IntelMSR, lecture seule) s'il est Intel.
/// </summary>
public static class PawnIoMemoryDetails
{
    /// <summary>Lit la fiche mémoire. <paramref name="log"/> reçoit chaque étape (traces de diagnostic, utiles si une lecture bloque).</summary>
    /// <param name="windowsMemoryType">Type de mémoire déclaré par le BIOS à Windows, si connu : il sert quand aucune puce SPD n'est lue.</param>
    /// <param name="windowsSpeedMts">Vitesse appliquée que le BIOS déclare à Windows, pour contrôler l'horloge lue dans le contrôleur.</param>
    public static MemoryDetailReport Read(CpuIdInfo? cpu, string? windowsMemoryType, Action<string>? log = null, int? windowsSpeedMts = null)
    {
        log ??= _ => { };
        log($"processeur : {cpu?.Vendor} famille 0x{cpu?.Family:X} modèle 0x{cpu?.Model:X2}");
        ISpdSource spd = new LoggedSpdSource(new PawnIoSpdSource(), log);
        if (cpu is { IsIntel: true })
        {
            var intel = new IntelControllerAccess(
                cpu.Family,
                cpu.Model,
                () => Logged(log, "module IntelMCHBAR", () => new PawnIoMchbarReader()),
                () => Logged(log, "module IntelMSR", () => new PawnIoMsrReader()),
                windowsSpeedMts);
            var report = MemoryDetails.Read(spd, null, null, windowsMemoryType, intel);
            log($"contrôleur Intel : {(report.Intel is { } i ? $"{i.Timings.Count} timings, canaux {string.Join(",", i.Channels)}" : "non lu")}");
            return report;
        }

        if (cpu is not { IsAmd: true, Family: >= 0x17 })
        {
            return MemoryDetails.Read(spd, null, null, windowsMemoryType);
        }

        return ReadAmd(
            spd,
            () => Logged(log, "module AMDFamily17", () => new PawnIoSmnReader()),
            () => Logged(log, "module RyzenSMU", () => new PawnIoPmTableReader()),
            windowsMemoryType,
            windowsSpeedMts);
    }

    /// <summary>
    /// Processeur AMD : chaque module s'ouvre à part. Un module refusé donne sa cause dans la partie qu'il devait lire, sans faire
    /// perdre l'autre partie ni les barrettes.
    /// </summary>
    internal static MemoryDetailReport ReadAmd(ISpdSource spd, Func<ISmnReader> openSmn, Func<IPmTableReader> openPm, string? windowsMemoryType, int? windowsSpeedMts)
    {
        var smn = OpenOr(openSmn, reason => new RefusedModule(reason));
        var pm = OpenOr(openPm, reason => new RefusedModule(reason));
        try
        {
            return MemoryDetails.Read(spd, smn, pm, windowsMemoryType, windowsSpeedMts: windowsSpeedMts);
        }
        finally
        {
            (pm as IDisposable)?.Dispose();
            (smn as IDisposable)?.Dispose();
        }
    }

    private static T OpenOr<T>(Func<T> open, Func<string, T> refused)
    {
        try
        {
            return open();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return refused(ex.Message);
        }
    }

    /// <summary>Module que le pilote n'a pas voulu ouvrir : toute lecture redonne la cause du refus.</summary>
    private sealed class RefusedModule(string reason) : ISmnReader, IPmTableReader
    {
        public uint Read(uint address) => throw new PawnIoException(reason);

        public uint? Version() => throw new PawnIoException(reason);

        public byte[] Read(int size) => throw new PawnIoException(reason);
    }

    private static T Logged<T>(Action<string> log, string step, Func<T> open)
    {
        log(step + " : ouverture");
        try
        {
            var value = open();
            log(step + " : ouvert");
            return value;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log($"{step} : échec ({ex.GetType().Name}) {ex.Message}");
            throw;
        }
    }

    /// <summary>Note le début, la fin et la durée de la lecture des puces SPD.</summary>
    private sealed class LoggedSpdSource(ISpdSource inner, Action<string> log) : ISpdSource
    {
        public IReadOnlyDictionary<int, ModuleState> ReadStates(IReadOnlyList<SpdModule> modules) => inner.ReadStates(modules);

        public IReadOnlyList<SpdImage> ReadAll()
        {
            log("puces SPD : lecture");
            var started = DateTime.Now;
            try
            {
                var images = inner.ReadAll();
                log($"puces SPD : {images.Count} lue(s) en {(DateTime.Now - started).TotalSeconds:0.0} s");
                return images;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log($"puces SPD : échec après {(DateTime.Now - started).TotalSeconds:0.0} s ({ex.GetType().Name}) {ex.Message}");
                throw;
            }
        }
    }
}
