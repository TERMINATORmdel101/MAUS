using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Vortice.D3DCompiler;

namespace Maus.Bench.Gpu;

/// <summary>
/// Compilation d'un shader HLSL (d3dcompiler_47, modèle 5.0 : DXBC accepté par Direct3D 11 et 12) et empreinte qui le désigne. Le même
/// code sert à deux endroits, avec les mêmes options : tools/ShaderPack, qui prépare les shaders pendant la fabrication de MAUS, et
/// <see cref="ShaderLibrary"/>, au lancement. Il ne dépend donc de rien d'autre dans MAUS.
/// </summary>
internal static partial class ShaderCompiler
{
    private const ShaderFlags Options = ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor;

    /// <summary>Texte d'un fichier, ses #include "x.hlsli" remplacés par le fichier visé (au plus 8 niveaux).</summary>
    /// <param name="file">Nom du fichier (« terrain.hlsl »).</param>
    /// <param name="read">Rend le texte d'un fichier d'après son nom.</param>
    public static string Resolve(string file, Func<string, string> read, int depth = 0)
    {
        if (depth > 8)
        {
            throw new InvalidOperationException("Inclusions HLSL trop profondes : " + file);
        }

        return IncludeLine().Replace(read(file), m => Resolve(m.Groups[1].Value, read, depth + 1));
    }

    /// <summary>
    /// Empreinte du source (includes résolus), du point d'entrée, du profil, des définitions et des options de compilation : un shader
    /// préparé ne sert que s'il vient exactement de ce qui est demandé.
    /// </summary>
    public static string Key(string source, string entry, string profile, (string Name, string Value)[] defines)
    {
        var text = new StringBuilder(source).Append('|').Append(entry).Append('|').Append(profile).Append('|').Append((uint)Options);
        foreach (var (name, value) in defines)
        {
            text.Append('|').Append(name).Append('=').Append(value);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32];
    }

    /// <param name="file">Nom cité par le compilateur dans ses erreurs.</param>
    public static byte[] Compile(string source, string file, string entry, string profile, (string Name, string Value)[] defines)
    {
        var header = new StringBuilder();
        foreach (var (name, value) in defines)
        {
            header.Append("#define ").Append(name).Append(' ').AppendLine(value);
        }

        return Compiler.Compile(header + source, entry, file, profile, Options).ToArray();
    }

    /// <summary>
    /// Fichier DXBC entier : il commence par « DXBC » et l'entier à l'octet 24 donne sa longueur totale (format du conteneur
    /// écrit par d3dcompiler). Un fichier tronqué ou étranger est recompilé.
    /// </summary>
    public static bool IsCompleteBytecode(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 28
        && bytes[..4].SequenceEqual("DXBC"u8)
        && BitConverter.ToInt32(bytes[24..28]) == bytes.Length;

    [GeneratedRegex("^\\s*#include\\s+\"([^\"]+)\"\\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex IncludeLine();
}
