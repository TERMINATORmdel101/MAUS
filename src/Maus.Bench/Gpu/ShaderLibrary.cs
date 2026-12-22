using System.Reflection;
using Maus.Core.Diagnostics;

namespace Maus.Bench.Gpu;

/// <summary>
/// Shaders du benchmark. Ceux de <see cref="ShaderManifest"/> sont compilés pendant la fabrication de MAUS (tools/ShaderPack) et embarqués
/// ici, rangés par leur empreinte : aucun de ces shaders n'est compilé au lancement, et rien n'est lu ni écrit dans le profil de la personne.
/// Le compilateur de Windows (d3dcompiler_47.dll) reste nécessaire : Direct3D 12 lui demande sa petite signature racine à chaque création du
/// périphérique (<see cref="D3D12.D3D12GpuDevice"/>), et il compile en mémoire un shader qui manque (oublié dans la liste, ou MAUS fabriqué
/// sans Windows), noté au journal : la scène démarre plus tard, avec le même dessin.
/// </summary>
/// <param name="missing">Ce qui note un shader absent ; par défaut, le journal de diagnostic.</param>
public sealed class ShaderLibrary(Action<string>? missing = null)
{
    private const string Prepared = "Maus.Bench.Dxbc.";
    private static readonly Assembly Self = typeof(ShaderLibrary).Assembly;
    private readonly Action<string> _missing = missing ?? (what => CrashLog.Write(new InvalidOperationException(what), "benchmark : shader compilé au lancement (la passe continue)"));
    private readonly Dictionary<string, ShaderCode> _ready = new(StringComparer.Ordinal);

    /// <summary>Empreintes des shaders demandés jusqu'ici.</summary>
    internal IReadOnlyCollection<string> Requested => _ready.Keys;

    /// <summary>Un point d'entrée d'un fichier HLSL embarqué : préparé avec MAUS, sinon compilé maintenant.</summary>
    /// <param name="file">Nom du fichier embarqué (« terrain.hlsl »).</param>
    /// <param name="entry">Point d'entrée (« PSMain »).</param>
    /// <param name="profile">vs_5_0, ps_5_0 ou cs_5_0.</param>
    /// <param name="defines">Définitions de préprocesseur (variantes d'un même shader).</param>
    public ShaderCode Get(string file, string entry, string profile, params (string Name, string Value)[] defines)
    {
        ArgumentNullException.ThrowIfNull(defines);

        var source = Resolve(file, 0);
        var key = ShaderCompiler.Key(source, entry, profile, defines);
        if (_ready.TryGetValue(key, out var ready))
        {
            return ready;
        }

        var name = $"{file}:{entry}";
        if (Resource(Prepared + key + ".dxbc") is { } bytes)
        {
            return _ready[key] = new ShaderCode(name, bytes);
        }

        _missing($"Shader absent de cette fabrication de MAUS : {name}, {profile}{string.Concat(defines.Select(d => $", {d.Name}={d.Value}"))}. {PreparedWith ?? "Aucun shader n'y a été préparé."}");
        return _ready[key] = new ShaderCode(name, ShaderCompiler.Compile(source, file, entry, profile, defines));
    }

    /// <summary>Compilateur et options des shaders préparés, tels que tools/ShaderPack les a notés ; <c>null</c> s'il n'a pas tourné.</summary>
    internal static string? PreparedWith =>
        Resource(Prepared + "liste.txt") is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes).Split('\n')[0].Trim() : null;

    /// <summary>
    /// Shader compilé pendant la fabrication de MAUS par DXC (modèle 6.5, lancer de rayons) ; <c>null</c> s'il est absent de
    /// cette version (fabriquée sans Windows).
    /// </summary>
    public static ShaderCode? Precompiled(string name) =>
        Resource("Maus.Bench.Dxil." + name + ".dxil") is { } bytes ? new ShaderCode(name, bytes) : null;

    /// <summary>Texte d'un fichier embarqué, includes résolus (au plus 8 niveaux).</summary>
    internal static string Resolve(string file, int depth) => ShaderCompiler.Resolve(file, Read, depth);

    private static string Read(string file)
    {
        using var stream = Self.GetManifestResourceStream("Maus.Bench.Shaders." + file)
            ?? throw new FileNotFoundException("Shader embarqué introuvable : " + file);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static byte[]? Resource(string name)
    {
        using var stream = Self.GetManifestResourceStream(name);
        if (stream is null)
        {
            return null;
        }

        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
