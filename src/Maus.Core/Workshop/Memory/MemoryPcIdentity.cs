using System.Text;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Workshop.Memory;

/// <summary>
/// Le PC à qui appartient une fiche mémoire : processeur, carte mère, BIOS et version d'AGESA (le code d'AMD dans le BIOS, qui règle la
/// mémoire). Tout vient du registre de Windows, sans pilote ni droits particuliers.
/// </summary>
public sealed record MemoryPcIdentity(string? Processor, string? Board, string? BiosVersion, string? AgesaVersion)
{
    internal const string ProcessorKey = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";
    internal const string BoardKey = @"HARDWARE\DESCRIPTION\System\BIOS";

    /// <summary>Tables que le BIOS donne à Windows. Elles contiennent aussi des numéros de série : seule la version d'AGESA en est tirée.</summary>
    internal const string FirmwareTablesKey = @"SYSTEM\CurrentControlSet\Services\mssmbios\Data";

    private const int LongestVersion = 60;

    /// <summary>Une valeur absente ou refusée reste inconnue : la fiche s'affiche sans elle.</summary>
    public static MemoryPcIdentity Read(IRegistryReader registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        object? Value(string key, string name)
        {
            try
            {
                return registry.GetValue(RegistryHive.LocalMachine, key, name);
            }
            catch (Exception ex) when (ex is MausAccessDeniedException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        string? Text(string key, string name) => Value(key, name) is string text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

        return new MemoryPcIdentity(
            Text(ProcessorKey, "ProcessorNameString"),
            Text(BoardKey, "BaseBoardProduct"),
            Text(BoardKey, "BIOSVersion"),
            Value(FirmwareTablesKey, "SMBiosData") is byte[] tables ? AgesaIn(tables) : null);
    }

    /// <summary>
    /// Version d'AGESA écrite dans les tables du BIOS, après la marque « AGESA!V9 » ou « AGESA!BB » (ZenStates-Core, AgesaUtils.cs, relevé le
    /// 27/12/2026). La marque peut revenir plusieurs fois : seule une suite qui a un chiffre et un point est une version.
    /// </summary>
    internal static string? AgesaIn(ReadOnlySpan<byte> tables)
    {
        foreach (var marker in new[] { "AGESA!V9", "AGESA!BB" })
        {
            var rest = tables;
            for (var at = rest.IndexOf(Encoding.ASCII.GetBytes(marker)); at >= 0; at = rest.IndexOf(Encoding.ASCII.GetBytes(marker)))
            {
                rest = rest[(at + marker.Length)..];
                var start = rest.IndexOfAnyExcept((byte)0, (byte)' ');
                if (start is < 0 or > 4)
                {
                    continue;
                }

                var end = start;
                while (end < rest.Length && end - start < LongestVersion && (char.IsAsciiLetterOrDigit((char)rest[end]) || rest[end] is (byte)' ' or (byte)'.' or (byte)'-'))
                {
                    end++;
                }

                var version = Encoding.ASCII.GetString(rest[start..end]).Trim();
                if (version.Any(char.IsAsciiDigit) && version.Contains('.', StringComparison.Ordinal))
                {
                    return version;
                }
            }
        }

        return null;
    }
}
