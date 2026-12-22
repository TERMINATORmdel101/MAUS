using SharpGen.Runtime;
using Vortice.DXGI;

namespace Maus.Bench.Gpu;

/// <summary>Choix de la carte graphique et détection de sa perte (pilote réinitialisé par Windows).</summary>
internal static class GpuAdapters
{
    /// <summary>
    /// La carte la plus performante (IDXGIFactory6.EnumAdapterByGpuPreference, préférence « haute performance » : la carte
    /// dédiée d'un portable), en écartant le rendu logiciel de Microsoft (WARP).
    /// </summary>
    public static IDXGIAdapter1 Preferred(IDXGIFactory2 factory)
    {
        using (var factory6 = factory.QueryInterfaceOrNull<IDXGIFactory6>())
        {
            if (factory6 is not null)
            {
                for (uint i = 0; factory6.EnumAdapterByGpuPreference(i, GpuPreference.HighPerformance, out IDXGIAdapter1? adapter).Success; i++)
                {
                    if (adapter is not null && !IsSoftware(adapter))
                    {
                        return adapter;
                    }

                    adapter?.Dispose();
                }
            }
        }

        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
        {
            if (!IsSoftware(adapter))
            {
                return adapter;
            }

            adapter.Dispose();
        }

        throw new InvalidOperationException("Aucune carte graphique compatible avec Direct3D n'a été trouvée.");
    }

    /// <summary>
    /// Version du pilote de la carte (IDXGIAdapter::CheckInterfaceSupport avec IDXGIDevice : Microsoft réserve cet appel aux
    /// interfaces de cette génération, il échoue avec celles de Direct3D 11 et 12). Une lecture impossible n'arrête pas la passe.
    /// </summary>
    public static string? DriverVersion(IDXGIAdapter adapter)
    {
        try
        {
            return adapter.CheckInterfaceSupport(typeof(IDXGIDevice).GUID, out long version).Success ? Maus.Core.Workshop.Benchmark.BenchmarkMarkers.DriverVersionText(version) : null;
        }
        catch (SharpGenException)
        {
            return null;
        }
    }

    private static bool IsSoftware(IDXGIAdapter1 adapter) => (adapter.Description1.Flags & AdapterFlags.Software) != 0;
}

/// <summary>Benchmark arrêté par sécurité : température au-delà du seuil donné par la carte ou le processeur, ou température qui n'est plus lue.</summary>
public sealed class SafetyStopException(string message) : Exception(message)
{
}

/// <summary>Le PC s'est arrêté pendant la mesure (mise en veille, par exemple) : le test en cours n'est pas compté. La durée va dans le journal.</summary>
public sealed class MeasureInterruptedException(TimeSpan gap) : Exception(FormattableString.Invariant($"mesure interrompue pendant {gap.TotalSeconds:0} s"))
{
}

/// <summary>La carte graphique a été perdue (plantage du pilote, réinitialisation par Windows, carte retirée).</summary>
public sealed class DeviceLostException(string message, Exception? inner = null) : Exception(message, inner)
{
}

internal static class DeviceLost
{
    /// <summary>
    /// Codes de DXGI qui signalent la perte de la carte (learn.microsoft.com, « DXGI_ERROR ») : DEVICE_REMOVED (0x887A0005),
    /// DEVICE_HUNG (0x887A0006), DEVICE_RESET (0x887A0007), DRIVER_INTERNAL_ERROR (0x887A0020). Un plantage du pilote arrive
    /// sous l'une de ces formes, à n'importe quel appel (fermeture d'une liste de commandes, présentation, attente).
    /// </summary>
    private static readonly HashSet<uint> LossCodes = [0x887A0005, 0x887A0006, 0x887A0007, 0x887A0020];

    public static bool IsLoss(SharpGen.Runtime.SharpGenException ex) => LossCodes.Contains(unchecked((uint)ex.ResultCode.Code));

    public static DeviceLostException From(SharpGen.Runtime.SharpGenException ex) =>
        new($"La carte graphique a cessé de répondre (code 0x{unchecked((uint)ex.ResultCode.Code):X8}).", ex);

    public static void ThrowIfRemoved(Result reason)
    {
        if (reason.Failure)
        {
            throw new DeviceLostException($"La carte graphique a cessé de répondre (code 0x{reason.Code:X8}).");
        }
    }
}
