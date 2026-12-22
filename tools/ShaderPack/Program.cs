using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Maus.Bench.Gpu;
using SharpGen.Runtime;
using Vortice.D3DCompiler;

namespace Maus.ShaderPack;

/// <summary>
/// Compile tous les shaders de <see cref="ShaderManifest"/> pendant la fabrication de MAUS, un fichier « empreinte.dxbc » chacun, que
/// Maus.Bench embarque. L'empreinte vient du source, des définitions et des options : un shader qui n'a pas changé garde son fichier et
/// n'est pas recompilé.
///   ShaderPack DOSSIER SOURCES      SOURCES : fichier texte, un chemin de .hlsl ou .hlsli par ligne
/// Le compilateur est celui que Microsoft livre avec .NET pour WPF (D3DCompiler_47_cor3.dll), et non celui de Windows, qui change d'un PC
/// à l'autre : avec le même .NET, le résultat est le même partout. Sa version est écrite en tête de liste.txt.
/// </summary>
internal static class Program
{
    /// <summary>Quatre cœurs sur les machines de GitHub ; ailleurs, le PC reste utilisable pendant la fabrication.</summary>
    private const int Threads = 4;

    private const int SlowestShown = 5;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args is not [var folder, var list])
        {
            Console.Error.WriteLine("ShaderPack DOSSIER SOURCES");
            return 2;
        }

        var compiler = UseCompilerOfDotNet();
        var sources = File.ReadAllLines(list).Where(line => line.Length > 0).ToDictionary(line => Path.GetFileName(line), File.ReadAllText, StringComparer.OrdinalIgnoreCase);
        var shaders = ShaderManifest.All
            .Select(shader => (Shader: shader, Source: ShaderCompiler.Resolve(shader.File, file => sources[file])))
            .Select(s => (s.Shader, s.Source, Key: ShaderCompiler.Key(s.Source, s.Shader.Entry, s.Shader.Profile, s.Shader.Defines)))
            .ToList();

        Directory.CreateDirectory(folder);
        var header = "Shaders préparés avec D3DCompiler_47 " + compiler;
        KeepOnlyThisCompiler(folder, header);
        var missing = shaders.Where(s => !IsReady(PathOf(s.Key))).ToList();

        // Les plus gros d'abord : un shader très long commencé en dernier ferait attendre tous les autres fils.
        var watch = Stopwatch.StartNew();
        var durations = new ConcurrentBag<(double Seconds, string Name)>();
        var failures = new ConcurrentBag<string>();
        Parallel.ForEach(
            Partitioner.Create(missing.OrderByDescending(s => s.Source.Length), EnumerablePartitionerOptions.NoBuffering),
            new ParallelOptions { MaxDegreeOfParallelism = Threads },
            s =>
            {
                var start = watch.Elapsed.TotalSeconds;
                try
                {
                    var code = ShaderCompiler.Compile(s.Source, s.Shader.File, s.Shader.Entry, s.Shader.Profile, s.Shader.Defines);

                    // Écrit à côté puis mis en place d'un seul coup : une fabrication arrêtée en plein milieu ne laisse pas un fichier tronqué.
                    File.WriteAllBytes(PathOf(s.Key) + ".tmp", code);
                    File.Move(PathOf(s.Key) + ".tmp", PathOf(s.Key), overwrite: true);
                    durations.Add((watch.Elapsed.TotalSeconds - start, s.Shader.ToString()));
                }
                catch (SharpGenException ex)
                {
                    failures.Add($"{s.Shader.File} : error SHADER: {s.Shader} (lignes comptées après les #include) : {ex.Message.ReplaceLineEndings(" ")}");
                }
            });

        if (!failures.IsEmpty)
        {
            foreach (var failure in failures.Order(StringComparer.Ordinal))
            {
                Console.Error.WriteLine(failure);
            }

            return 1;
        }

        var kept = shaders.Select(s => PathOf(s.Key)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder, "*.dxbc*").Where(file => !kept.Contains(file)))
        {
            File.Delete(file);
        }

        // En dernier : sa date dit à MSBuild que tout est fait. Après une erreur, l'ancienne reste plus vieille que le shader fautif.
        File.WriteAllLines(Path.Combine(folder, "liste.txt"), [header, .. shaders.Select(s => $"{s.Key} {s.Shader}").Order(StringComparer.Ordinal)]);
        string[] summary =
        [
            string.Create(CultureInfo.InvariantCulture, $"{header} : {missing.Count} compilé(s) sur {shaders.Count} en {watch.Elapsed.TotalSeconds:0} s, {Threads} fils au plus"),
            .. durations.OrderByDescending(d => d.Seconds).Take(SlowestShown).Select(d => string.Create(CultureInfo.InvariantCulture, $"  {d.Seconds,6:0.0} s  {d.Name}")),
        ];
        Console.WriteLine(string.Join(Environment.NewLine, summary));
        if (missing.Count > 0)
        {
            File.WriteAllLines(Path.Combine(folder, "durees.txt"), summary);
        }

        return 0;

        string PathOf(string key) => Path.Combine(folder, key + ".dxbc");
    }

    /// <summary>Un autre compilateur peut écrire un autre code : tout est alors à refaire. Le sien se note avant de commencer, et une fabrication arrêtée reprend où elle en était.</summary>
    private static void KeepOnlyThisCompiler(string folder, string header)
    {
        var note = Path.Combine(folder, "compilateur.txt");
        if (File.Exists(note) && File.ReadAllText(note) == header)
        {
            return;
        }

        foreach (var file in Directory.GetFiles(folder, "*.dxbc*"))
        {
            File.Delete(file);
        }

        File.WriteAllText(note, header);
    }

    private static bool IsReady(string file) => File.Exists(file) && ShaderCompiler.IsCompleteBytecode(File.ReadAllBytes(file));

    /// <summary>Branche Vortice sur le compilateur livré avec .NET et rend sa version ; une erreur s'il est absent, jamais un autre compilateur.</summary>
    private static string UseCompilerOfDotNet()
    {
        var path = ((string?)AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => Path.Combine(folder, "D3DCompiler_47_cor3.dll"))
            .FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("D3DCompiler_47_cor3.dll, livré avec .NET pour Windows (Microsoft.WindowsDesktop.App), est introuvable.");
        var library = NativeLibrary.Load(path);
        NativeLibrary.SetDllImportResolver(typeof(Compiler).Assembly, (name, _, _) => name.StartsWith("d3dcompiler_47", StringComparison.OrdinalIgnoreCase) ? library : 0);
        var version = FileVersionInfo.GetVersionInfo(path);
        return $"{version.FileMajorPart}.{version.FileMinorPart}.{version.FileBuildPart}.{version.FilePrivatePart}";
    }
}
