using System.Security.Cryptography;
using System.Text;
using Maus.Bench;
using Maus.Core.Tests.Published;
using Maus.Core.Workshop.Benchmark;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Le benchmark gelé. Deux passes ne se comparent que si elles ont mesuré la même chose : benchmark-gele.txt, à côté de ce fichier, garde
/// l'ordre, les durées et les références de la suite livrée, la formule des points, puis une empreinte de chaque shader, de ce qui les
/// compile et de chaque fichier des tests du processeur. Quand l'un d'eux change, l'essai le nomme et dit quoi faire.
/// <para>
/// Non couverts, à relire à la main. Le C# des scènes et de la mesure (caméra, nombre d'objets, anticrénelage) : un simple rangement y ferait
/// échouer l'essai trop souvent. Les images, les modèles et les reliefs : ils ont déjà leur empreinte
/// (<see cref="Maus.Bench.Render.SceneFiles"/>), mais elle est refaite à chaque fabrication. Elle arrête un fichier abîmé chez la personne,
/// pas une image remplacée dans le dépôt. Le compilateur de shaders que .NET apporte (tools/ShaderPack) : il suit ses petites mises à jour.
/// </para>
/// </summary>
public sealed class BenchmarkFreezeTests
{
    private const string Table = "tests/Maus.Core.Tests/Workshop/benchmark-gele.txt";

    private const string Variable = "MAUS_NOTER_GEL";

    /// <summary>Le seul geste pour refaire le tableau : dans PowerShell, à la racine du dépôt.</summary>
    private const string Command =
        "$env:" + Variable + "='1'; dotnet test tests/Maus.Core.Tests --filter \"FullyQualifiedName~BenchmarkFreezeTests\"; $env:" + Variable + "=$null";

    private static readonly string[] Resolutions = ["720p", "1080p", "1440p", "4k"];

    [Fact]
    public void Shaders_durations_and_references_are_the_frozen_ones()
    {
        var path = Path.Combine(PublishedList.SourceFolder(), "..", Table);
        var table = File.ReadAllLines(path);
        var now = Lines();

        // Jamais sur GitHub : l'essai y serait toujours vert.
        if (Environment.GetEnvironmentVariable(Variable) == "1" && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null)
        {
            File.WriteAllLines(path, table.Where(line => line.StartsWith('#')).Concat(now));
            return;
        }

        var message = Explain([.. table.Where(line => line.Length > 0 && line[0] != '#')], now);
        Assert.True(message is null, message);
    }

    /// <summary>
    /// Une image plus grande va moins vite. Deux références égales, ou qui remontent : une mesure écrite dans la mauvaise table, ou un nombre
    /// d'essai resté là. Le tableau les garderait pour bonnes, et tous les points seraient faux. Une référence absente (0) est l'affaire de
    /// BenchmarkSuiteTests.
    /// </summary>
    [Fact]
    public void Each_reference_goes_down_when_the_picture_grows()
    {
        string[] wrong =
        [
            .. from item in BenchmarkSuite.Current.Scored
               where item.Device != "cpu"
               let measured = Resolutions.Select(resolution => BenchReference.For(item.Id, OptionsOf(resolution))).Where(reference => reference > 0).ToList()
               where measured.Zip(measured.Skip(1)).Any(pair => pair.First <= pair.Second)
               select item.Id + " : " + References(item.Id),
        ];

        Assert.True(wrong.Length == 0,
            "Une image plus grande ne va jamais aussi vite. Une mesure est dans la mauvaise table de BenchReference, ou un nombre d'essai y est resté. Au moindre doute, remesurer :\n" + string.Join('\n', wrong));
    }

    /// <summary>
    /// Les tests du processeur vont à la vitesse du code que .NET fabrique, et chaque version en fabrique un autre. MAUS.exe est livré avec
    /// celui que son projet demande : il pourrait changer sans celui des essais.
    /// </summary>
    [Fact]
    public void Dotnet_is_the_version_the_references_were_measured_with()
    {
        var maus = File.ReadAllText(Path.Combine(PublishedList.SourceFolder(), "Maus.App", "Maus.App.csproj"));
        Assert.True(Environment.Version.Major == 10 && maus.Contains("<TargetFramework>net10.", StringComparison.Ordinal),
            ".NET a changé : remesurer les trois références du processeur et décider d'une nouvelle édition. Ensuite seulement, écrire ici la nouvelle version.");
    }

    /// <summary>L'anneau place ses rochers avec ce tirage (RingScene). Les autres scènes se servent du même générateur, avec d'autres graines.</summary>
    [Fact]
    public void Dotnet_still_draws_the_same_numbers()
    {
        var random = new Random(20261006);
        float[] expected = [0.15158118f, 0.18882927f, 0.63701695f, 0.055410482f, 0.48833537f, 0.2634673f, 0.34420663f, 0.13771737f];

        var drawn = expected.Select(_ => random.NextSingle()).ToArray();

        Assert.True(expected.SequenceEqual(drawn),
            $".NET ne tire plus les mêmes nombres ({string.Join(", ", drawn.Select(n => FormattableString.Invariant($"{n}f")))}) : les rochers de l'anneau et le décor des autres scènes ont changé de place. Image changée : nouvelle édition, avec l'accord de l'auteur.");
    }

    /// <summary>
    /// Ce qui ne change pas une empreinte : une ligne de commentaire, une fin de ligne de Windows ou d'Unix. Tout le reste la change. Un
    /// « \r » seul ne finit pas une ligne : le compilateur de shaders lit la suite comme du commentaire.
    /// </summary>
    [Theory]
    [InlineData("float a = 1.0;\nfloat b = 2.0;\n", true)]
    [InlineData("// un autre texte\r\nfloat a = 1.0;\r\nfloat b = 2.0;\r\n", true)]
    [InlineData("float a = 1.0;\r\nfloat b = 2.1;\r\n", false)]
    [InlineData("float a = 1.0; // en bout de ligne\r\nfloat b = 2.0;\r\n", false)]
    [InlineData("float a = 1.0;\r\n    // un commentaire\rfloat b = 2.0;\r\n", false)]
    public void Only_the_code_counts_in_a_fingerprint(string text, bool same) =>
        Assert.Equal(same, Fingerprint(text) == Fingerprint("float a = 1.0;\r\n    // un commentaire\r\nfloat b = 2.0;\r\n"));

    /// <summary>
    /// Trois lignes de commentaire qui changent le shader, sans erreur ni avertissement : « \ » au bout avale la ligne suivante, une ligne
    /// glissée dans une macro l'arrête là, « */ » ferme un bloc. L'empreinte les voit : la même, sans cette ligne, est différente.
    /// </summary>
    [Theory]
    [InlineData("x += 1.0;\n// mesures : C:\\mesures\\\nx *= 2.0;")]
    [InlineData("#define PLUS x += 1.0; \\\n// la suite\nx *= 2.0;")]
    [InlineData("/*\n// */\nx *= 2.0;")]
    public void A_comment_that_touches_the_code_counts(string text) =>
        Assert.NotEqual(Fingerprint(text), Fingerprint(string.Join('\n', text.Split('\n').Where(line => !line.StartsWith("//", StringComparison.Ordinal)))));

    [Fact]
    public void The_message_names_every_change_and_gives_all_the_lines_at_once()
    {
        string[] frozen = ["a.hlsl = 1", "b.hlsl = 2", "c.hlsl = 3"];
        Assert.Null(Explain(frozen, [.. frozen]));

        var message = Explain(frozen, ["a.hlsl = 1", "b.hlsl = 9", "d.hlsl = 4"]);
        Assert.NotNull(message);
        Assert.Contains("changé, avant : b.hlsl = 2", message, StringComparison.Ordinal);
        Assert.Contains("disparu, ligne à retirer : c.hlsl = 3", message, StringComparison.Ordinal);
        Assert.Contains("nouveau : d.hlsl", message, StringComparison.Ordinal);
        Assert.Contains("b.hlsl = 9\nd.hlsl = 4", message, StringComparison.Ordinal);
    }

    /// <summary>Ce qui est gelé, tel qu'il est maintenant : un nom et sa valeur par ligne.</summary>
    private static List<string> Lines()
    {
        var suite = BenchmarkSuite.Current;
        var bench = Path.Combine(PublishedList.SourceFolder(), "Maus.Bench");
        var files = Directory.EnumerateFiles(bench, "*.hlsl*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(bench, "Cpu"), "*.cs", SearchOption.AllDirectories))

            // Les options de compilation des shaders, puis la version et les options de DXC : elles changent la vitesse, pas les shaders.
            .Append(Path.Combine(bench, "Gpu", "ShaderCompiler.cs"))
            .Append(Path.Combine(bench, "Maus.Bench.csproj"))
            .Select(file => Path.GetRelativePath(bench, file).Replace('\\', '/'))

            // ui.hlsl écrit les textes à l'écran : il ne dessine aucune scène.
            .Where(name => name != "Shaders/ui.hlsl" && name.Split('/')[0] is not ("bin" or "obj"))
            .Order(StringComparer.Ordinal);

        // L'ordre compte : le PC chauffe pendant la passe, et les références ont été prises dans cet ordre.
        var order = string.Join(", ", suite.Scored.Select(item => item.Id));

        // Un total inventé, qui change avec la formule : une carte deux fois plus rapide que la référence à un test et deux fois plus lente à
        // l'autre, un processeur deux fois plus lent.
        var card = BenchmarkScoring.Combine([BenchmarkScoring.TestScore(2, 1), BenchmarkScoring.TestScore(1, 2)]);
        var total = BenchmarkScoring.Overall(card, BenchmarkScoring.TestScore(1, 2));
        return
        [
            FormattableString.Invariant($"suite livrée = édition {suite.Edition} ; ordre : {order} ; mise en route : {BenchmarkSuite.WarmupSeconds} s"),
            FormattableString.Invariant($"formule des points = machine de référence : {BenchmarkScoring.ReferencePoints} ; poids : carte {BenchmarkScoring.GpuWeight}, processeur {BenchmarkScoring.CpuWeight} ; total inventé : {total:0}"),
            .. suite.Scored.Select(item => FormattableString.Invariant($"test {item.Id} = {item.MeasuredSeconds} s ; {References(item.Id)}")),
            .. files.Select(name => name + " = " + Fingerprint(File.ReadAllText(Path.Combine(bench, name)))),
        ];
    }

    /// <summary>La référence d'un test à chacune des quatre définitions, avec la taille réelle de l'image.</summary>
    private static string References(string id) => string.Join(" ; ", Resolutions.Select(OptionsOf).Select(options =>
        FormattableString.Invariant($"{options.RenderSize.Width}x{options.RenderSize.Height}{(options.Light ? " léger" : "")} : {BenchReference.For(id, options)}")));

    private static BenchOptions OptionsOf(string resolution)
    {
        Assert.True(BenchOptions.TryParse(["--benchmark", "--resolution", resolution], elevated: false, out var options, out var error), error);
        return options;
    }

    /// <summary>
    /// Empreinte du code seul. Les lignes de commentaire (« // » en tête, après des espaces ou non) n'y sont pas, sauf celles qui touchent au
    /// code (<see cref="A_comment_that_touches_the_code_counts"/>). Les fins de ligne sont ramenées à une seule sorte : git n'écrit pas les
    /// mêmes sur ce PC et sur GitHub.
    /// </summary>
    private static string Fingerprint(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var code = lines.Where((line, i) => !IsOnlyComment(line) || (i > 0 && RunsOn(lines[i - 1])));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', code))))[..16];

        static bool IsOnlyComment(string line) =>
            line.TrimStart().StartsWith("//", StringComparison.Ordinal) && !RunsOn(line) && !line.Contains("*/", StringComparison.Ordinal);

        // DXC accepte aussi des espaces après « \ ».
        static bool RunsOn(string line) => line.TrimEnd().EndsWith('\\');
    }

    /// <summary>Le message d'un essai rouge ; <c>null</c> si rien n'a changé. Écrit pour qui ne connaît pas le benchmark.</summary>
    private static string? Explain(IReadOnlyList<string> frozen, IReadOnlyList<string> now)
    {
        static string NameOf(string line) => line.Split(" = ")[0];
        string[] before = [.. frozen.Except(now)];
        string[] after = [.. now.Except(frozen)];
        if (before.Length + after.Length == 0)
        {
            return null;
        }

        string[] changes =
        [
            .. before.Select(line => (after.Any(l => NameOf(l) == NameOf(line)) ? "changé, avant : " : "disparu, ligne à retirer : ") + line),
            .. after.Select(NameOf).Except(before.Select(NameOf)).Select(name => "nouveau : " + name),
        ];
        return $"""
            Ce que mesure le benchmark a changé :
            {string.Join('\n', changes)}

            Deux cas, à trancher avant de toucher au tableau :
            - rangement : recopier l'empreinte. Un commentaire en bout de ligne, un nom, un fichier déplacé, un texte affiché, un shader ou une fonction dont aucune scène notée ne se sert : ni l'image ni la vitesse ne changent.
            - image changée : nouvelle édition, avec l'accord de l'auteur. Tout le reste, même quand l'image a l'air pareille : un calcul, un nombre, une durée, une référence, l'ordre des tests, la formule des points, une option ou un outil de compilation. Les références se remesurent alors. Sans cet accord, remettre le code comme il était.
            Au moindre doute, c'est le second cas : les points déjà obtenus deviendraient faux sans que personne ne le voie.

            Lignes à recopier dans {Table} (fichiers nommés depuis src/Maus.Bench) :
            {(after.Length == 0 ? "aucune" : string.Join('\n', after))}

            Pour refaire tout le tableau d'un coup, dans PowerShell, à la racine du dépôt :
            {Command}
            Le jour du gel, c'est le geste prévu : docs/guides/benchmark.md, « Geler ».
            """;
    }
}
