using System.Diagnostics;
using System.Security.Cryptography;
using Maus.Bench;
using Maus.Bench.Render;
using Maus.Bench.Scenes;
using Maus.Bench.Scenes.Montagne;
using Maus.Bench.Scenes.Terre;
using Maus.Core.Tests.Published;
using Maus.Core.Workshop.Benchmark;
using Xunit.Abstractions;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Images des scènes du benchmark, livrées en fichiers à côté de MAUS.exe : rien n'est oublié, rien n'est de trop, et un fichier absent,
/// illisible ou abîmé se dit avant la passe. Seul avec les essais du rendu logiciel : <see cref="SceneFiles.Opened"/> est commun à tout le processus.
/// </summary>
[Collection(WarpAlone.Name)]
public sealed class SceneFilesTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "maus-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>Les scènes sont trouvées dans le code ; <see cref="ShaderManifestTests"/> vérifie que chacune ne lit que ce qu'elle annonce.</summary>
    [Fact]
    public void The_files_the_scenes_expect_are_exactly_the_ones_copied_beside_maus()
    {
        var scenes = typeof(BenchScene).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(BenchScene)) && !t.IsAbstract).ToList();
        Assert.True(scenes.Count >= 12, "Les scènes n'ont pas été trouvées : cet essai ne vérifie plus rien.");
        var expected = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in scenes)
        {
            using var scene = (BenchScene)Activator.CreateInstance(type, nonPublic: true)!;
            expected.UnionWith(scene.Files);
        }

        Assert.Equal(expected, SceneFiles.Shipped.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Assets"), SceneFiles.Folder);

        var watch = Stopwatch.StartNew();
        SceneFiles.Check(SceneFiles.Folder, expected);
        output.WriteLine($"{expected.Count} fichiers contrôlés en {watch.Elapsed.TotalMilliseconds:0} ms");
        watch.Restart();
        _ = SceneFiles.Read(TerreTextures.Surface);
        output.WriteLine($"plus grande image lue et contrôlée en {watch.Elapsed.TotalMilliseconds:0} ms");
    }

    /// <summary>Un modèle glTF nomme lui-même sa forme et ses images : toutes sont livrées, et aucune autre.</summary>
    [Fact]
    public void Each_model_is_shipped_with_everything_it_names()
    {
        var models = SceneFiles.Shipped.Keys.Where(n => n.EndsWith(".gltf", StringComparison.Ordinal)).ToList();
        Assert.True(models.Count >= 10, "Les modèles n'ont pas été trouvés : cet essai ne vérifie plus rien.");
        foreach (var name in models)
        {
            var used = new SortedSet<string>(StringComparer.Ordinal);
            void Note(string file) => used.Add(file);
            SceneFiles.Opened += Note;
            try
            {
                var model = GltfModel.Load(name);
                used.UnionWith(model.Materials.SelectMany(m => new[] { m.BaseColor, m.Normal, m.MetalRough }).OfType<string>());
                Assert.NotEmpty(model.Primitives);
            }
            finally
            {
                SceneFiles.Opened -= Note;
            }

            Assert.Equal(SceneFiles.OfPolyHaven(name.Split('/')[1]).Order(StringComparer.Ordinal), used);
        }
    }

    [Fact]
    public void A_missing_damaged_or_unreadable_file_is_said_in_plain_words()
    {
        var name = TerreTextures.Clouds;
        var file = Path.Combine(_folder, name);
        var folderMissing = Assert.Throws<SceneFileException>(() => SceneFiles.Check(_folder, [name]));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var missing = Assert.Throws<SceneFileException>(() => SceneFiles.Read(_folder, name));

        var bytes = SceneFiles.Read(name);
        File.WriteAllBytes(file, bytes);
        SceneFiles.Check(_folder, [name]);
        Assert.Equal(bytes, SceneFiles.Read(_folder, name));

        // Un autre programme tient le fichier : il est là et entier, mais ne se lit pas.
        SceneFileException held;
        SceneFileException heldWhenRead;
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            held = Assert.Throws<SceneFileException>(() => SceneFiles.Check(_folder, [name]));
            heldWhenRead = Assert.Throws<SceneFileException>(() => SceneFiles.Read(_folder, name));
        }

        SceneFiles.Check(_folder, [name]);

        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        var damaged = Assert.Throws<SceneFileException>(() => SceneFiles.Check(_folder, [name]));
        var damagedWhenRead = Assert.Throws<SceneFileException>(() => SceneFiles.Read(_folder, name));

        Assert.All([folderMissing, missing, held, heldWhenRead, damaged, damagedWhenRead], error =>
        {
            Assert.Equal(name, error.Name);
            Assert.Equal(BenchmarkTexts.MissingFiles, BenchmarkProgram.FailureText(error));
            Assert.Equal(BenchmarkOutcome.MissingFiles, BenchmarkProgram.StartFailureCode(error));
            Assert.Contains("nuages", error.ToString(), StringComparison.Ordinal);
        });
        Assert.Contains("ne peuvent pas être lues", BenchmarkTexts.MissingFiles, StringComparison.Ordinal);
        Assert.EndsWith("Que faire : réessayez ; si cela continue, réinstallez MAUS.", BenchmarkTexts.MissingFiles, StringComparison.Ordinal);
    }

    /// <summary>Le contrôle vient avant la passe et avant les captures : sans leurs images, ni l'une ni les autres ne commencent.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(false, "--only", "gpu")]
    [InlineData(false, "--scene", "terre")]
    [InlineData(false, "--scene", "terre", "--capture", "captures")]
    [InlineData(true, "--only", "cpu")]
    public void Nothing_starts_without_the_files_of_the_chosen_scenes(bool starts, params string[] args)
    {
        Assert.True(BenchOptions.TryParse(args, elevated: false, out var options, out var error), error);
        var started = 0;
        int Work(BenchOptions given)
        {
            Assert.Same(options, given);
            started++;
            return 0;
        }

        // Dossier absent : aucune image n'y est.
        Assert.Equal(starts ? 0 : BenchmarkOutcome.MissingFiles, BenchmarkProgram.Start(options, _folder, Work));
        Assert.Equal(starts ? 1 : 0, started);

        // Dossier du programme : tout y est, la passe commence.
        Assert.Equal(0, BenchmarkProgram.Start(options, SceneFiles.Folder, Work));
        Assert.Equal(starts ? 2 : 1, started);
    }

    /// <summary>Un nom vient du code : un chemin, même vers un fichier qui existe, n'est jamais ouvert.</summary>
    [Fact]
    public void Only_a_file_of_the_shipped_list_can_be_opened()
    {
        var other = Path.Combine(AppContext.BaseDirectory, "Maus.Bench.dll");
        Assert.True(File.Exists(other));
        foreach (var name in new[] { other, "../Maus.Bench.dll", "Terre/../Terre/terre_nuages.jpg", "Terre/absente.jpg" })
        {
            Assert.Throws<InvalidOperationException>(() => SceneFiles.Read(name));
            Assert.Throws<InvalidOperationException>(() => SceneFiles.Check(SceneFiles.Folder, [name]));
        }
    }

    [Fact]
    public void A_pass_checks_the_files_of_its_own_scenes()
    {
        string[] FilesOf(params string[] args)
        {
            Assert.True(BenchOptions.TryParse(args, elevated: false, out var options, out var error), error);
            return [.. BenchmarkProgram.ScenesFor(options).SelectMany(s => s.Files)];
        }

        Assert.Empty(FilesOf("--only", "cpu"));
        Assert.Equal(4, FilesOf("--scene", "terre").Length);
        Assert.Equal(10, FilesOf("--scene", "montagne").Length);
        Assert.Contains(MontagneRelief.FileName, FilesOf("--scene", "montagne"));
        Assert.Contains(SceneFiles.PolyHaven("ballroom", "ballroom_2k.hdr"), FilesOf("--scene", "materials"));
    }

    /// <summary>
    /// L'installateur et le paquet du Store sont faits du dossier publié, entier ; la publication échoue si une image y manque. Une mise à
    /// jour n'efface aucun dossier : installé ailleurs que dans Program Files, MAUS peut côtoyer un dossier « Assets » de la personne.
    /// </summary>
    [Fact]
    public void The_installer_and_the_store_package_take_the_whole_published_folder()
    {
        string Read(params string[] parts) => File.ReadAllText(Path.Combine([PublishedList.SourceFolder(), "..", .. parts]));

        Assert.Contains("<Target Name=\"CheckPublishedSceneFiles\" AfterTargets=\"Publish\">", Read("src", "Maus.App", "Maus.App.csproj"), StringComparison.Ordinal);

        var setup = Read("installer", "MAUS.iss");
        var start = setup.IndexOf("[InstallDelete]", StringComparison.Ordinal);
        string[] deleted = [.. setup[start..setup.IndexOf("[Files]", start, StringComparison.Ordinal)].Split('\n').Where(line => line.StartsWith("Type:", StringComparison.Ordinal))];
        Assert.NotEmpty(deleted);
        Assert.All(deleted, line => Assert.StartsWith("Type: files; Name: \"{app}\\", line, StringComparison.Ordinal));

        // Une image se retire par son nom : « * » prendrait aussi les fichiers de la personne.
        Assert.DoesNotContain(deleted, line => line.Contains("\\Assets", StringComparison.OrdinalIgnoreCase) && line.Contains('*', StringComparison.Ordinal));
        Assert.Contains("Source: \"{#SourceDir}\\*\"; DestDir: \"{app}\"; Flags: ignoreversion recursesubdirs", setup, StringComparison.Ordinal);

        const string Publish = "dotnet publish (Join-Path $root 'src\\Maus.App\\Maus.App.csproj') -c Release -r win-x64 --self-contained true -o $files";
        var installer = Read("installer", "build-installer.ps1");
        Assert.Contains(Publish, installer, StringComparison.Ordinal);
        Assert.Contains("--define=SourceDir=$files", installer, StringComparison.Ordinal);
        var store = Read("installer", "msix", "build-msix.ps1");
        Assert.Contains(Publish, store, StringComparison.Ordinal);
        Assert.Contains("pack /d $files", store, StringComparison.Ordinal);
    }

    /// <summary>La liste embarquée dit la même chose qu'un calcul direct sur les fichiers du dépôt.</summary>
    [Fact]
    public void The_shipped_list_has_the_fingerprints_of_the_repository_files()
    {
        var bench = Path.Combine(PublishedList.SourceFolder(), "Maus.Bench");
        foreach (var (name, hash) in SceneFiles.Shipped)
        {
            var parts = name.Split('/', 2);
            var source = parts[0] == "PolyHaven" ? Path.Combine(bench, "Assets", name) : Path.Combine(bench, "Scenes", parts[0], "Assets", parts[1]);
            using var stream = File.OpenRead(source);
            Assert.True(SHA256.HashData(stream).AsSpan().SequenceEqual(hash), name);
        }
    }
}
