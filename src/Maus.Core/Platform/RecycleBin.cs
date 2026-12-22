using System.Runtime.InteropServices;

namespace Maus.Core.Platform;

/// <summary>Ce que Windows dit de la Corbeille, tous lecteurs confondus.</summary>
public sealed record RecycleBinContent(long Bytes, long Items);

/// <summary>
/// Taille de la Corbeille, lue par <c>SHQueryRecycleBin</c> sans la vider ni l'ouvrir : sans lecteur précisé, Windows additionne les
/// corbeilles de tous les lecteurs (https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shqueryrecyclebinw). Structure
/// et champs : https://learn.microsoft.com/en-us/windows/win32/api/shellapi/ns-shellapi-shqueryrbinfo
/// </summary>
public static partial class RecycleBin
{
    /// <summary>
    /// <c>SHQUERYRBINFO</c> : <c>cbSize</c> doit être rempli avant l'appel ; <c>i64Size</c> et <c>i64NumItems</c> viennent de Windows.
    /// Alignement naturel : <c>shellapi.h</c> ne compacte cette structure (<c>pshpack1.h</c>) que dans un programme 32 bits
    /// (<c>#if !defined(_WIN64)</c>). En 64 bits elle fait 24 octets, <c>i64Size</c> au décalage 8 et <c>i64NumItems</c> au décalage 16.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct QueryInfo
    {
        public uint Size;
        public long Bytes;
        public long Items;
    }

    /// <summary>Le contenu de la Corbeille d'après Windows ; <c>null</c> s'il ne répond pas : la taille reste alors inconnue, jamais zéro.</summary>
    public static RecycleBinContent? Read()
    {
        try
        {
            var info = new QueryInfo { Size = (uint)Marshal.SizeOf<QueryInfo>() };
            return SHQueryRecycleBin(null, ref info) >= 0 && info.Bytes >= 0 && info.Items >= 0
                ? new RecycleBinContent(info.Bytes, info.Items)
                : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHQueryRecycleBin(string? rootPath, ref QueryInfo info);
}
