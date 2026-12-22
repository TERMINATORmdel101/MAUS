using Maus.Core.Platform;
using SharpGen.Runtime;
using Vortice.DXGI;

namespace Maus.Bench.Gpu;

/// <summary>Choix de la carte graphique et détection de sa perte (pilote réinitialisé par Windows).</summary>
internal static class GpuAdapters
{
    /// <summary>Nom qui demande le rendu logiciel de Windows (WARP), fait par le processeur : les essais automatiques.</summary>
    public const string Warp = "warp";

    /// <param name="card">
    /// <c>null</c> : la carte la plus performante, comme dans toute passe du benchmark ; <see cref="Warp"/> : le rendu logiciel de
    /// Windows (IDXGIFactory4.EnumWarpAdapter) ; sinon une partie du nom de la carte voulue, sans tenir compte des majuscules.
    /// </param>
    public static IDXGIAdapter1 Choose(IDXGIFactory2 factory, string? card)
    {
        if (string.Equals(card, Warp, StringComparison.OrdinalIgnoreCase))
        {
            using var factory4 = factory.QueryInterface<IDXGIFactory4>();
            return factory4.EnumWarpAdapter<IDXGIAdapter1>();
        }

        GraphicsCardAccess.ThrowIfRefused();
        return card is null ? Preferred(factory) : Named(factory, card);
    }

    /// <summary>
    /// La carte la plus performante (IDXGIFactory6.EnumAdapterByGpuPreference, préférence « haute performance » : la carte
    /// dédiée d'un portable), en écartant le rendu logiciel de Microsoft (WARP).
    /// </summary>
    private static IDXGIAdapter1 Preferred(IDXGIFactory2 factory)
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

        throw new NoGraphicsCardException();
    }

    /// <summary>La première carte dont le nom contient <paramref name="card"/> ; sinon une erreur qui donne les noms lus, jamais une autre carte.</summary>
    private static IDXGIAdapter1 Named(IDXGIFactory2 factory, string card)
    {
        var names = new List<string>();
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
        {
            var name = adapter.Description1.Description.Trim();
            if (!IsSoftware(adapter))
            {
                if (name.Contains(card, StringComparison.OrdinalIgnoreCase))
                {
                    return adapter;
                }

                names.Add(name);
            }

            adapter.Dispose();
        }

        // Un écran virtuel (casque, partage d'écran) fait voir deux fois la même carte à Windows.
        throw new InvalidOperationException($"Aucune carte graphique du PC ne porte le nom « {card} ». Cartes trouvées : {(names.Count > 0 ? string.Join(", ", names.Distinct()) : "aucune")}.");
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

    private static bool IsSoftware(IDXGIAdapter1 adapter)
    {
        var description = adapter.Description1;
        return IsSoftware(description.Flags, description.VendorId, description.DeviceId);
    }

    /// <summary>
    /// Rendu logiciel de Microsoft (« Microsoft Basic Render Driver », fabricant 0x1414, carte 0x8C). Sans pilote graphique, la carte
    /// principale de Windows peut être celle-là, sans le drapeau « logiciel » : elle se reconnaît à ses deux numéros
    /// (learn.microsoft.com, « DXGI overview », « New info about enumerating adapters for Windows 8 »).
    /// </summary>
    internal static bool IsSoftware(AdapterFlags flags, uint vendorId, uint deviceId) =>
        (flags & AdapterFlags.Software) != 0 || (vendorId == 0x1414 && deviceId == 0x8C);
}

/// <summary>Benchmark arrêté par sécurité : température au-delà du seuil donné par la carte ou le processeur, ou température qui n'est plus lue.</summary>
public sealed class SafetyStopException(string message) : Exception(message)
{
}

/// <summary>Le PC s'est arrêté pendant la mesure (mise en veille, par exemple) : le test en cours n'est pas compté. La durée va dans le journal.</summary>
public sealed class MeasureInterruptedException(TimeSpan gap) : Exception(FormattableString.Invariant($"mesure interrompue pendant {gap.TotalSeconds:0} s"))
{
}

/// <summary>Windows ne propose que son rendu de secours, fait par le processeur : le pilote de la carte graphique manque, par exemple.</summary>
public sealed class NoGraphicsCardException() : Exception("Aucune carte graphique compatible avec Direct3D n'a été trouvée.")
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
