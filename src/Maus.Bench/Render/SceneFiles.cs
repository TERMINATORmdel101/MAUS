using System.Security.Cryptography;
using Maus.Core.Workshop.Benchmark;

namespace Maus.Bench.Render;

/// <summary>
/// Images, modèles et relief des scènes, livrés en fichiers dans le dossier Assets à côté de MAUS.exe. Leur nom vient du code, et la
/// fabrication écrit dans Maus.Bench.dll la liste de ces fichiers avec leur empreinte SHA-256 (cible ListSceneFiles du projet) : un
/// fichier absent, illisible ou différent n'est jamais employé, et donne une phrase claire (<see cref="SceneFileException"/>).
/// </summary>
internal static class SceneFiles
{
    private const string PolyHavenFolder = "PolyHaven/";

    private static readonly Lazy<IReadOnlyDictionary<string, byte[]>> List = new(ReadList);

    /// <summary>Le dossier du programme, et lui seul : ni le profil de la personne, ni le dossier courant.</summary>
    public static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "Assets");

    /// <summary>Les fichiers livrés (« Terre/terre_nuages.jpg », avec des « / ») et leur empreinte.</summary>
    public static IReadOnlyDictionary<string, byte[]> Shipped => List.Value;

    /// <summary>Pour les tests : nom de chaque fichier lu.</summary>
    internal static event Action<string>? Opened;

    /// <summary>Nom d'un fichier de Poly Haven, rangé dans le dossier de son modèle ou de sa matière.</summary>
    public static string PolyHaven(string folder, string file) => PolyHavenFolder + folder + "/" + file;

    /// <summary>Tous les fichiers livrés d'un modèle, d'une matière ou d'un ciel de Poly Haven.</summary>
    public static IReadOnlyList<string> OfPolyHaven(string folder)
    {
        var start = PolyHaven(folder, string.Empty);
        string[] files = [.. Shipped.Keys.Where(name => name.StartsWith(start, StringComparison.Ordinal))];
        return files.Length > 0 ? files : throw NotShipped(start);
    }

    /// <summary>Le fichier glTF d'un modèle de Poly Haven.</summary>
    public static string Model(string folder) => OfPolyHaven(folder).Single(name => name.EndsWith(".gltf", StringComparison.Ordinal));

    /// <summary>Le contenu d'un fichier livré, contrôlé par son empreinte.</summary>
    public static byte[] Read(string name) => Read(Folder, name);

    public static Stream Open(string name) => new MemoryStream(Read(name), writable: false);

    internal static byte[] Read(string folder, string name)
    {
        var expected = Expected(name);
        Opened?.Invoke(name);
        var bytes = Reading(name, () => File.ReadAllBytes(Path.Combine(folder, name)));
        return SHA256.HashData(bytes).AsSpan().SequenceEqual(expected) ? bytes : throw Damaged(name);
    }

    /// <summary>Contrôle, avant toute mesure, que ces fichiers sont là et entiers : une passe ne s'arrête pas au milieu pour un fichier manquant.</summary>
    /// <param name="folder"><see cref="Folder"/> ; un autre dossier seulement dans les tests.</param>
    /// <param name="names">Noms de la liste livrée.</param>
    /// <exception cref="SceneFileException">Le premier fichier absent, illisible ou abîmé.</exception>
    public static void Check(string folder, IEnumerable<string> names)
    {
        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            var expected = Expected(name);
            var found = Reading(name, () =>
            {
                using var stream = File.OpenRead(Path.Combine(folder, name));
                return SHA256.HashData(stream);
            });
            if (!found.AsSpan().SequenceEqual(expected))
            {
                throw Damaged(name);
            }
        }
    }

    private static byte[] Expected(string name) => Shipped.TryGetValue(name, out var hash) ? hash : throw NotShipped(name);

    private static byte[] Reading(string name, Func<byte[]> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SceneFileException(name, ex);
        }
    }

    private static SceneFileException Damaged(string name) => new(name, new InvalidDataException("empreinte différente de celle de la fabrication : " + name));

    /// <summary>Un nom que la fabrication n'a pas livré : une erreur du programme, que les essais trouvent avant la publication.</summary>
    private static InvalidOperationException NotShipped(string name) => new("fichier de scène absent de la liste livrée : " + name);

    /// <summary>Une ligne par fichier : l'empreinte, deux espaces, puis le chemin à côté de MAUS.exe (Assets\…).</summary>
    private static Dictionary<string, byte[]> ReadList()
    {
        using var stream = typeof(SceneFiles).Assembly.GetManifestResourceStream("Maus.Bench.SceneFiles.txt")
            ?? throw new InvalidOperationException("liste des fichiers des scènes absente de Maus.Bench.dll");
        using var reader = new StreamReader(stream);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            if (line.Split("  ", 2) is [var hash, var path])
            {
                files.Add(path.Replace('\\', '/')["Assets/".Length..], Convert.FromHexString(hash));
            }
        }

        return files;
    }
}

/// <summary>Un fichier d'image des scènes est absent, illisible ou abîmé : le message est pour la personne, le nom du fichier va dans le journal.</summary>
internal sealed class SceneFileException(string name, Exception inner) : IOException(BenchmarkTexts.MissingFiles, inner)
{
    public string Name { get; } = name;
}
