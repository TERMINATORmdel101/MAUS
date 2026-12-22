using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Maus.Core.Platform;

/// <summary>Ce que Windows dit d'un fichier ou d'un dossier sans le lire ; remplaçable pour les tests.</summary>
internal interface IFileProbe
{
    /// <summary>Attributs du moment et étiquette du point de réanalyse (0 s'il n'y en a pas) ; <c>null</c> si Windows ne les donne pas.</summary>
    (FileAttributes Attributes, uint Tag)? Read(string path);

    /// <summary>Place réellement prise sur le disque ; <c>null</c> si Windows ne la donne pas.</summary>
    long? BytesOnDisk(string path);
}

/// <summary>
/// Seules les propriétés sont demandées. Accès 0 : « query certain metadata […] without accessing that file » ; le point de réanalyse est
/// ouvert lui-même, jamais sa cible ; <c>FILE_FLAG_OPEN_NO_RECALL</c> : les données « should continue to be located in remote storage »
/// (Microsoft Learn, « CreateFileW function »).
/// </summary>
internal sealed partial class FileProbe : IFileProbe
{
    private const uint ShareAll = 7;
    private const uint OpenExisting = 3;
    private const uint OpenNoRecall = 0x00100000;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint BackupSemantics = 0x02000000;

    /// <summary>Rangs dans <c>FILE_INFO_BY_HANDLE_CLASS</c> (Microsoft Learn, minwinbase.h).</summary>
    private const int FileStandardInfo = 1;
    private const int FileAttributeTagInfo = 9;

    /// <summary><c>PHCM_EXPOSE_PLACEHOLDERS</c> (Microsoft Learn, « RtlSetThreadPlaceholderCompatibilityMode function »).</summary>
    private const sbyte ExposePlaceholders = 2;

    public (FileAttributes Attributes, uint Tag)? Read(string path)
    {
        using var handle = Open(path);
        return !handle.IsInvalid && GetFileInformationByHandleEx(handle, FileAttributeTagInfo, out AttributeTagInfo info, Marshal.SizeOf<AttributeTagInfo>())
            ? ((FileAttributes)info.Attributes, info.Tag)
            : null;
    }

    public long? BytesOnDisk(string path)
    {
        using var handle = Open(path);
        return !handle.IsInvalid && GetFileInformationByHandleEx(handle, FileStandardInfo, out StandardInfo info, Marshal.SizeOf<StandardInfo>())
            ? info.AllocationSize
            : null;
    }

    /// <summary>
    /// Taille et place libre d'un lecteur entier (« C:\ »), « without considering Quota setting » (Microsoft Learn,
    /// « DISK_SPACE_INFORMATION structure ») ; <c>null</c> si Windows ne les donne pas.
    /// </summary>
    public static (long Total, long Free)? VolumeSpace(string root)
    {
        if (GetDiskSpaceInformationW(root, out var space) != 0)
        {
            return null;
        }

        var unit = (long)space.SectorsPerAllocationUnit * space.BytesPerSector;
        return ((long)space.ActualTotal * unit, (long)space.ActualAvailable * unit);
    }

    /// <summary>
    /// Exécute <paramref name="work"/> en voyant les dossiers et les fichiers du nuage tels qu'ils sont. Windows peut les présenter à un
    /// programme comme des fichiers ordinaires : un fichier « en ligne seulement » compterait alors pour sa taille annoncée (Microsoft
    /// Learn, « Build a Cloud Sync Engine that Supports Placeholder Files »). Le réglage ne vaut que pour ce fil, et il est remis ensuite.
    /// </summary>
    public static void WithVisiblePlaceholders(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var before = RtlSetThreadPlaceholderCompatibilityMode(ExposePlaceholders);
        try
        {
            work();
        }
        finally
        {
            if (before >= 0)
            {
                _ = RtlSetThreadPlaceholderCompatibilityMode(before);
            }
        }
    }

    // « \\?\ » : un chemin complet de plus de 260 caractères s'ouvre aussi.
    private static SafeFileHandle Open(string path) =>
        CreateFileW(path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path, 0, ShareAll, 0, OpenExisting, BackupSemantics | OpenReparsePoint | OpenNoRecall, 0);

    /// <summary><c>FILE_ATTRIBUTE_TAG_INFO</c> (Microsoft Learn, winbase.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTagInfo
    {
        public uint Attributes;
        public uint Tag;
    }

    /// <summary><c>FILE_STANDARD_INFO</c> (Microsoft Learn, winbase.h) : les deux derniers champs sont des <c>BOOLEAN</c> d'un octet.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct StandardInfo
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    /// <summary><c>DISK_SPACE_INFORMATION</c> (Microsoft Learn, fileapi.h), en unités d'allocation.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DiskSpaceInformation
    {
        public ulong ActualTotal;
        public ulong ActualAvailable;
        public ulong ActualPoolUnavailable;
        public ulong CallerTotal;
        public ulong CallerAvailable;
        public ulong CallerPoolUnavailable;
        public ulong Used;
        public ulong TotalReserved;
        public ulong VolumeStorageReserve;
        public ulong AvailableCommitted;
        public ulong PoolAvailable;
        public uint SectorsPerAllocationUnit;
        public uint BytesPerSector;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetDiskSpaceInformationW(string root, out DiskSpaceInformation space);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out AttributeTagInfo info, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out StandardInfo info, int size);

    [LibraryImport("ntdll.dll")]
    private static partial sbyte RtlSetThreadPlaceholderCompatibilityMode(sbyte mode);
}
