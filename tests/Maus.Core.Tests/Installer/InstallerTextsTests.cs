using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.Core.Localization;

namespace Maus.Core.Tests.Installer;

/// <summary>Les textes de l'installateur (installer/MAUS.iss) sont écrits à part de ceux de MAUS : ils doivent rester lisibles et citer les vrais boutons.</summary>
public sealed partial class InstallerTextsTests
{
    private static string Script([CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "installer", "MAUS.iss"));

    /// <summary>
    /// <c>CustomMessage</c> rend le texte tel qu'il est écrit : seul <c>FmtMessage</c>, que MAUS n'emploie pas, ramène « %% » à « % ».
    /// </summary>
    [Fact]
    public void A_message_shown_as_is_has_no_doubled_percent()
    {
        var script = Script();
        var shown = ShownMessage().Matches(script).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        var texts = MessageLine().Matches(script).Where(m => shown.Contains(m.Groups["name"].Value)).Select(m => m.Value).ToList();

        Assert.DoesNotContain("FmtMessage(", script, StringComparison.Ordinal);
        Assert.NotEmpty(shown);
        Assert.Equal(shown.Count * Texts.Languages.Count, texts.Count);
        Assert.DoesNotContain(texts, text => text.Contains("%%", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("fr", "fr", "« ", " »")]
    [InlineData("en", "en", "\"", "\"")]
    [InlineData("es", "es", "«", "»")]
    [InlineData("de", "de", "„", "“")]
    [InlineData("pt-BR", "ptbr", "“", "”")]
    public void The_uninstall_question_names_the_buttons_as_they_are_on_screen(string language, string prefix, string open, string close)
    {
        var question = Assert.Single(MessageLine().Matches(Script()), m => m.Groups["language"].Value == prefix && m.Groups["name"].Value == "ConfirmUninstall").Value;
        var translations = Texts.Load(language);

        // Dans l'ordre à suivre : « Tout annuler » défait toutes les séances, l'autre bouton seulement celles du jour.
        // Les deux derniers portent un nombre à l'écran : « Tout annuler (3 séances) ».
        string[] buttons = ["Plus d'outils", "Historique", "Toutes les fonctionnalités", "Actualiser", "Tout annuler ({0} séances)", "Tout annuler d'aujourd'hui ({0})"];
        var previous = -1;
        foreach (var button in buttons)
        {
            var label = language == "fr" ? button : translations[button];
            var position = question.IndexOf(open + label.Split(" (")[0] + close, StringComparison.Ordinal);
            Assert.True(position > previous, $"{language} : « {label} » absent ou mal placé.");
            previous = position;
        }
    }

    [GeneratedRegex(@"\bCustomMessage\('(?<name>\w+)'\)")]
    private static partial Regex ShownMessage();

    [GeneratedRegex(@"^(?<language>[a-z]+)\.(?<name>\w+)=[^\r\n]*", RegexOptions.Multiline)]
    private static partial Regex MessageLine();
}
