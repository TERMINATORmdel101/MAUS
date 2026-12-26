using System.Diagnostics;
using System.Text.RegularExpressions;
using Maus.Bench;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes;
using Maus.Bench.Ui;
using Maus.Core.Diagnostics;
using Maus.Core.Tests.Published;
using Xunit.Abstractions;

namespace Maus.Core.Tests.Workshop;

/// <summary>Les shaders du benchmark sont compilés en fabriquant MAUS : la liste est complète, et chacun est embarqué.</summary>
[Collection(WarpAlone.Name)]
public class ShaderManifestTests(ITestOutputHelper output)
{
    [Fact]
    public void Every_shader_of_the_list_is_shipped_with_maus()
    {
        Assert.StartsWith("Shaders préparés avec D3DCompiler_47 10.", ShaderLibrary.PreparedWith, StringComparison.Ordinal);
        Assert.Equal(ShaderManifest.All.Count, ShaderManifest.All.Distinct().Count());

        var missing = new List<string>();
        var shaders = new ShaderLibrary(missing.Add);
        foreach (var shader in ShaderManifest.All)
        {
            Assert.True(ShaderCompiler.IsCompleteBytecode(shaders.Get(shader.File, shader.Entry, shader.Profile, shader.Defines).Bytecode.Span), shader.ToString());
        }

        Assert.Empty(missing);
    }

    /// <summary>
    /// Les shaders du lancer de rayons (modèle 6.5) sont préparés à part, par DXC. S'il en manque un, la galerie des glaces et son score
    /// disparaissent sans erreur : elle se dit seulement « absente de cette version ». Leurs noms sont lus dans le code de la scène.
    /// </summary>
    [Fact]
    public void Every_ray_tracing_shader_is_shipped_with_maus()
    {
        var scene = File.ReadAllText(Path.Combine(PublishedList.SourceFolder(), "Maus.Bench", "Scenes", nameof(MirrorHallScene) + ".cs"));
        var names = Regex.Matches(scene, "\"(raytracing\\.[^\"]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.True(names.Count >= 3, "Les noms des shaders n'ont pas été trouvés : cet essai ne vérifie plus rien.");
        Assert.All(names, name => Assert.True(ShaderLibrary.Precompiled(name) is { } shader && ShaderCompiler.IsCompleteBytecode(shader.Bytecode.Span), $"{name} manque, ou est incomplet"));
    }

    /// <summary>
    /// Chaque scène de MAUS, trouvée dans le code et non dans une liste, est chargée en mode normal et en mode léger par le rendu logiciel de
    /// Windows : ses demandes sont exactement celles de <see cref="ShaderManifest"/>. Une image, dessinée en mode léger seulement (plus court),
    /// montre que rien d'autre n'est demandé après le chargement. De même pour les fichiers d'images : ceux que la scène annonce, dans Load.
    /// </summary>
    [WarpFact]
    public void The_list_is_exactly_what_the_scenes_ask_for() => Warp.Run(
        () =>
        {
            var asked = new HashSet<string>(StringComparer.Ordinal);
            var missing = new List<string>();
            var opened = new SortedSet<string>(StringComparer.Ordinal);
            void Note(string file) => opened.Add(file);
            var scenes = typeof(BenchScene).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(BenchScene)) && !t.IsAbstract).ToList();
            Assert.True(scenes.Count >= 12, "Les scènes n'ont pas été trouvées : cet essai ne vérifie plus rien.");
            SceneFiles.Opened += Note;
            try
            {
                LoadAll(light: false);
                LoadAll(light: true);
            }
            finally
            {
                SceneFiles.Opened -= Note;
            }

            Assert.True(missing.Count == 0, "À ajouter à ShaderManifest :\n" + string.Join("\n", missing));
            var unused = ShaderManifest.All.Where(s => !asked.Contains(ShaderCompiler.Key(ShaderLibrary.Resolve(s.File, 0), s.Entry, s.Profile, s.Defines))).ToList();
            Assert.True(unused.Count == 0, "Plus demandés, à retirer de ShaderManifest :\n" + string.Join("\n", unused));

            void LoadAll(bool light)
            {
                foreach (var type in scenes)
                {
                    var watch = Stopwatch.StartNew();
                    using var device = Warp.Device(GpuApi.Direct3D12, 64, 36);
                    if (type == typeof(MirrorHallScene) && MirrorHallScene.Unavailable(device) is not null)
                    {
                        // Rendu logiciel sans lancer de rayons : cette scène n'emploie que les shaders de modèle 6.5, préparés à part.
                        continue;
                    }

                    var shaders = new ShaderLibrary(what => missing.Add($"{type.Name} : {what}"));
                    using var post = new PostProcess(device, shaders, new RenderSize(64, 36));
                    using var font = FontAtlas.Create(device);
                    using var ui = new UiRenderer(device, shaders, font);
                    var context = new SceneContext(device, shaders, post) { Light = light };
                    using var scene = (BenchScene)Activator.CreateInstance(type, nonPublic: true)!;
                    device.BeginFrame();
                    opened.Clear();
                    scene.Load(context);
                    var read = opened.ToList();
                    device.Present();
                    device.WaitIdle();
                    var loaded = watch.Elapsed;
                    var askedByLoad = shaders.Requested.ToList();
                    if (light)
                    {
                        BenchmarkProgram.RenderFrame(device, context, post, new FrameBuilder(), scene, 5);
                        device.Present();
                        device.WaitIdle();
                    }

                    // Le relief de la montagne n'est lu qu'une fois par processus : un autre essai a pu le demander avant.
                    Assert.Equal(scene.Files.Order(StringComparer.Ordinal), read.Union(scene.Files.Where(f => f == Maus.Bench.Scenes.Montagne.MontagneRelief.FileName)).Order(StringComparer.Ordinal));
                    Assert.Equal(read, opened);
                    Assert.True(askedByLoad.Count == shaders.Requested.Count, $"{type.Name} demande un shader en dessinant : tout demander dans Load, avant la mesure.");
                    asked.UnionWith(askedByLoad);
                    output.WriteLine($"{type.Name}{(light ? ", mode léger" : "")} : chargée en {loaded.TotalSeconds:0.0} s, dessinée en {(watch.Elapsed - loaded).TotalSeconds:0.0} s");
                }
            }
        },
        TimeSpan.FromMinutes(20));

    /// <summary>Un shader oublié n'arrête rien : il est compilé en mémoire, une seule fois, et noté.</summary>
    [Fact]
    public void A_shader_missing_from_the_list_is_compiled_at_launch_and_noted()
    {
        var missing = new List<string>();
        var shaders = new ShaderLibrary(missing.Add);

        var first = shaders.Get("post.hlsl", "CopyPS", "ps_5_0", ("ESSAI", "1"));
        var second = shaders.Get("post.hlsl", "CopyPS", "ps_5_0", ("ESSAI", "1"));

        Assert.Same(first, second);
        Assert.True(ShaderCompiler.IsCompleteBytecode(first.Bytecode.Span));
        var note = Assert.Single(missing);
        Assert.Contains("post.hlsl:CopyPS, ps_5_0, ESSAI=1", note, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_shader_is_noted_in_the_diagnostic_log()
    {
        new ShaderLibrary().Get("post.hlsl", "CopyPS", "ps_5_0", ("ESSAI_JOURNAL", "1"));

        Assert.Contains(Directory.GetFiles(CrashLog.Folder!), file => File.ReadAllText(file).Contains("post.hlsl:CopyPS, ps_5_0, ESSAI_JOURNAL=1", StringComparison.Ordinal));
    }

    [Fact]
    public void A_shader_is_recognized_by_everything_that_changes_its_code()
    {
        (string, string)[] none = [];
        string[] keys =
        [
            ShaderCompiler.Key("a", "PS", "ps_5_0", none), ShaderCompiler.Key("b", "PS", "ps_5_0", none), ShaderCompiler.Key("a", "PS2", "ps_5_0", none),
            ShaderCompiler.Key("a", "PS", "vs_5_0", none), ShaderCompiler.Key("a", "PS", "ps_5_0", [("MAUS_LIGHT", "1")]), ShaderCompiler.Key("a", "PS", "ps_5_0", [("MAUS_LIGHT", "2")]),
        ];

        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Equal(keys[0], ShaderCompiler.Key("a", "PS", "ps_5_0", none));
    }
}
