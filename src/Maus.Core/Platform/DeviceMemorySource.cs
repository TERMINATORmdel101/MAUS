using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Maus.Core.Platform;

/// <summary>Fenêtres mémoire par lesquelles le processeur atteint un périphérique (remplaçable dans les tests).</summary>
public interface IDeviceMemorySource
{
    /// <summary>Taille en octets de la plus grande fenêtre, ou <c>null</c> si le périphérique est absent, n'en donne aucune ou n'a pas été lu jusqu'au bout.</summary>
    long? LargestWindow(string instanceId);
}

/// <summary>
/// Les fenêtres mémoire que Windows a données au périphérique, lues par cfgmgr32 (fonctions documentées de lecture seule, sans droits
/// administrateur). La classe WMI <c>Win32_DeviceMemoryAddress</c> n'est pas utilisée : elle ne donne pas les fenêtres de 4 Go et
/// plus (<c>ResType_MemLarge</c>), sans le dire. Comparé le 23/12/2026 : cinq petites fenêtres d'un bus PCI d'un côté, les mêmes et une
/// sixième de près de 1 To de l'autre.
/// </summary>
public sealed partial class CfgMgrDeviceMemorySource : IDeviceMemorySource
{
    // cfgmgr32.h
    private const uint Success = 0;
    private const uint NoMoreResources = 0x0F;     // CR_NO_MORE_RES_DES : la seule fin normale d'une liste
    private const uint AllocatedConfiguration = 2; // ALLOC_LOG_CONF : celle que le périphérique emploie en ce moment
    private const uint AnyResource = 0;            // ResType_All
    private const uint Memory = 1;                 // ResType_Mem
    private const uint LargeMemory = 7;            // ResType_MemLarge

    public long? LargestWindow(string instanceId)
    {
        if (string.IsNullOrEmpty(instanceId))
        {
            return null;
        }

        try
        {
            if (CM_Locate_DevNodeW(out var node, instanceId, 0) != Success || CM_Get_First_Log_Conf(out var configuration, node, AllocatedConfiguration) != Success)
            {
                return null;
            }

            try
            {
                return Largest(Resources(configuration));
            }
            finally
            {
                _ = CM_Free_Log_Conf_Handle(configuration);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// La plus grande fenêtre d'une liste lue jusqu'au bout. Une liste coupée par une erreur, ou une fenêtre illisible, donne <c>null</c> : la
    /// fenêtre manquée est peut-être la plus grande.
    /// </summary>
    internal static long? Largest(IEnumerable<(uint Answer, uint Type, long? Size)> resources)
    {
        long? largest = null;
        foreach (var (answer, type, size) in resources)
        {
            if (answer == NoMoreResources)
            {
                return largest;
            }

            if (answer != Success || (type is Memory or LargeMemory && size is null))
            {
                return null;
            }

            if (size > (largest ?? 0))
            {
                largest = size;
            }
        }

        return null;
    }

    private static IEnumerable<(uint Answer, uint Type, long? Size)> Resources(nint configuration)
    {
        nint current = 0;
        try
        {
            while (true)
            {
                var answer = CM_Get_Next_Res_Des(out var next, current == 0 ? configuration : current, AnyResource, out var type, 0);
                if (answer != Success)
                {
                    yield return (answer, 0, null);
                    yield break;
                }

                if (current != 0)
                {
                    _ = CM_Free_Res_Des_Handle(current);
                }

                current = next;
                yield return (answer, type, type is Memory or LargeMemory ? Read(current) : null);
            }
        }
        finally
        {
            if (current != 0)
            {
                _ = CM_Free_Res_Des_Handle(current);
            }
        }
    }

    private static long? Read(nint resource)
    {
        if (CM_Get_Res_Des_Data_Size(out var size, resource, 0) != Success || size is 0 or > 4096)
        {
            return null;
        }

        var descriptor = new byte[size];
        return CM_Get_Res_Des_Data(resource, descriptor, size, 0) == Success ? SizeOf(descriptor) : null;
    }

    /// <summary><c>MEM_DES</c> et <c>MEM_LARGE_DES</c> commencent pareil : deux nombres de 32 bits, puis la première et la dernière adresse sur 64 bits.</summary>
    internal static long? SizeOf(ReadOnlySpan<byte> descriptor)
    {
        if (descriptor.Length < 24)
        {
            return null;
        }

        var first = BinaryPrimitives.ReadUInt64LittleEndian(descriptor[8..]);
        var last = BinaryPrimitives.ReadUInt64LittleEndian(descriptor[16..]);
        return last > first && last - first < long.MaxValue ? (long)(last - first) + 1 : null;
    }

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Get_First_Log_Conf(out nint logConf, uint devInst, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Free_Log_Conf_Handle(nint logConf);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Get_Next_Res_Des(out nint next, nint current, uint forResource, out uint resourceId, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Free_Res_Des_Handle(nint resDes);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Get_Res_Des_Data_Size(out uint size, nint resDes, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Get_Res_Des_Data(nint resDes, [Out] byte[] buffer, uint bufferLength, uint flags);
}
