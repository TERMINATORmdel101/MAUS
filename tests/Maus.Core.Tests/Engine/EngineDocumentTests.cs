using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Maus.Core.Tests.Engine;

/// <summary>
/// Le document lu par Microsoft (<c>docs/store-security-design.md</c>) annonce toutes les opérations du moteur (§1) et ce que chacune
/// reçoit (§4). Il est comparé au code, lu comme du texte : rien n'est lancé.
/// </summary>
public sealed partial class EngineDocumentTests
{
    private const string Document = "docs/store-security-design.md";

    private const string Advice = "Mettre à jour " + Document + " (§1 et §4, en anglais), puis relire si le pouvoir du moteur a changé ; si oui, demander à l'auteur avant de publier, car l'accord du Store "
        + "porte sur ce document.\n";

    /// <summary>
    /// Opérations rangées au §4 avec « None » alors que le code lit un argument, le temps d'une version en préparation : le document suit
    /// au moment de la publication, et l'essai demande alors de retirer le nom d'ici. Vide : code et document sont d'accord.
    /// </summary>
    private static readonly string[] WaitingForTheDocument = [];

    [Fact]
    public void The_security_document_lists_every_operation_of_the_engine()
    {
        var document = ReadFile("docs", "store-security-design.md");
        var listed = OperationRow().Matches(document).Select(m => m.Groups["name"].Value).ToList();
        var inCode = Operations().Keys;
        var announced = Announced().Matches(document).Select(m => int.Parse(m.Groups["count"].Value, CultureInfo.InvariantCulture)).ToList();

        Assert.True(listed.Count > 0 && announced.Count > 0, $"Le tableau du §1 de {Document}, ou la phrase « exactly the … operation names », ne se lit plus : adapter OperationRow ou Announced dans ce test.");
        var missing = inCode.Except(listed).Select(name => $"{name} : dans EngineServer, absente du §1").Concat(listed.Except(inCode).Select(name => $"{name} : au §1, absente d'EngineServer")).ToList();
        Assert.True(missing.Count == 0, "Les opérations du moteur (src/Maus.Core/Engine/Broker/EngineServer.cs et EngineServer.Workshop.cs) ne sont plus celles du document. " + Advice + string.Join("\n", missing));
        Assert.True(announced.TrueForAll(count => count == listed.Count), $"Le document annonce {string.Join(" et ", announced)} opérations, et son tableau en compte {listed.Count}. " + Advice);
    }

    [Fact]
    public void An_operation_announced_without_input_reads_no_argument()
    {
        var document = ReadFile("docs", "store-security-design.md");
        var row = WithoutInput().Match(document, Math.Max(0, document.IndexOf("| Operation | Inputs | Validation |", StringComparison.Ordinal)));
        Assert.True(row.Success, $"La ligne « None » du tableau du §4 de {Document} ne se lit plus : adapter WithoutInput dans ce test.");
        var names = Quoted().Matches(row.Groups["names"].Value).Select(m => m.Groups["name"].Value).ToList();
        var operations = Operations();

        var contradicted = names.Where(name => operations.TryGetValue(name, out var body) && ReadsArgument().IsMatch(body)).ToList();
        var wrong = contradicted.Except(WaitingForTheDocument)
            .Select(name => $"{name} : {string.Join(", ", ReadsArgument().Matches(operations[name]).Select(m => m.Value))}")
            .ToList();

        Assert.True(names.Count >= 10, $"Seulement {names.Count} opérations lues sur la ligne « None » du §4 de {Document} : adapter WithoutInput dans ce test.");
        var settled = WaitingForTheDocument.Except(contradicted).ToList();
        Assert.True(
            settled.Count == 0,
            $"Le §4 de {Document} et le code sont maintenant d'accord pour : {string.Join(", ", settled)}. Retirer ce nom de WaitingForTheDocument, dans "
            + "tests/Maus.Core.Tests/Engine/EngineDocumentTests.cs : l'opération sera de nouveau surveillée.");
        Assert.True(wrong.Count == 0, "Le §4 dit que ces opérations ne reçoivent rien, et le moteur lit pourtant un argument. " + Advice + string.Join("\n", wrong));
    }

    /// <summary>Chaque <c>case "…":</c> des deux aiguillages du moteur, avec son code.</summary>
    private static Dictionary<string, string> Operations()
    {
        var operations = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in new[] { "EngineServer.cs", "EngineServer.Workshop.cs" })
        {
            var code = ReadFile("src", "Maus.Core", "Engine", "Broker", file);
            var start = code.IndexOf("switch (request.Op)", StringComparison.Ordinal);
            var end = start < 0 ? -1 : code.IndexOf("default:", start, StringComparison.Ordinal);
            Assert.True(end > start, $"L'aiguillage des opérations ne se lit plus dans src/Maus.Core/Engine/Broker/{file} : adapter Operations dans ce test.");
            var body = code[start..end];
            var cases = Case().Matches(body);
            for (var i = 0; i < cases.Count; i++)
            {
                operations.Add(cases[i].Groups["name"].Value, body[cases[i].Index..(i + 1 < cases.Count ? cases[i + 1].Index : body.Length)]);
            }
        }

        return operations;
    }

    private static string ReadFile(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path]));

    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    [GeneratedRegex(@"^\| \d+ \| `(?<name>[^`]+)` \|", RegexOptions.Multiline)]
    private static partial Regex OperationRow();

    [GeneratedRegex(@"exactly the (?<count>\d+) operation names")]
    private static partial Regex Announced();

    [GeneratedRegex(@"^\| (?<names>`[^|]+) \| None \|", RegexOptions.Multiline)]
    private static partial Regex WithoutInput();

    [GeneratedRegex("`(?<name>[^`]+)`")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"case ""(?<name>[^""]+)"":")]
    private static partial Regex Case();

    /// <summary>Toute lecture des arguments de la demande : args passé à une fonction, ou lu directement.</summary>
    [GeneratedRegex(@"\w+(?:<[^()]*>)?\((?:args|request\.Args)\b[^)]*\)|\b(?:args|request\.Args)\s*[.\[]")]
    private static partial Regex ReadsArgument();
}
