using System.Text.RegularExpressions;
using Maus.Core.Engine;
using Maus.Core.Localization;
using Maus.Core.Reporting;
using Maus.Core.Tests.Localization;

namespace Maus.Core.Tests.Reporting;

/// <summary>Un texte qui renvoie à un module le nomme : « Module 8 » ne dit rien à qui ne connaît pas MAUS.</summary>
[Collection(nameof(LanguageSwitch))]
public partial class ModuleNamesTests
{
    [Fact]
    public void Every_module_has_the_name_it_shows()
    {
        var modules = AuditEngine.CreateWithBuiltInModules().Modules;

        Assert.NotEmpty(modules);
        Assert.All(modules, module =>
        {
            Assert.Equal(module.Title, ModuleNames.Of(int.Parse(module.Id.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Equal($"« {module.Title} »", ModuleNames.Quoted(module.Id));
            Assert.Equal(module.Title, ModuleNames.Plain(module.Id));
        });
        Assert.Null(ModuleNames.Of(0));
        Assert.Null(ModuleNames.Of(modules.Count + 1));
        Assert.Equal("MAUS", ModuleNames.Quoted("MAUS"));
        Assert.Equal("MAUS", ModuleNames.Plain("MAUS"));
    }

    [Theory]
    [InlineData("Microcode du processeur : voir le Module 8.", "Microcode du processeur : voir le Module « BIOS ».")]
    [InlineData("la mémoire vive, à tester en premier (Module 10) ; un pilote", "la mémoire vive, à tester en premier (Module « RAM : XMP / EXPO et dual channel ») ; un pilote")]
    [InlineData("le profil mémoire (Modules 10 et 15).", "le profil mémoire (Modules « RAM : XMP / EXPO et dual channel » et « Overclocking et undervolting »).")]
    [InlineData("par les Modules 5 (alimentation), 10 (mémoire) et 12 (démarrage).", "par les Modules « Alimentation », « RAM : XMP / EXPO et dual channel » et « Applications au démarrage ».")]
    [InlineData("vérifiez le disque (Module 11 ; pour un disque dur, « sain » ne suffit pas)", "vérifiez le disque (Module « Santé du matériel » ; pour un disque dur, « sain » ne suffit pas)")]
    [InlineData("voir Module 5 (sur secteur)", "voir Module « Alimentation » (sur secteur)")] // une précision qui n'est pas dans une énumération reste
    public void A_module_is_named_where_a_text_points_to_it(string text, string shown) => Assert.Equal(shown, ModuleNames.Spell(text));

    [Theory]
    [InlineData("Modules PawnIO.Modules 0.2.11 (LGPL-2.1) : lecture seulement")]
    [InlineData("Module 0")]
    [InlineData("Module 99")]
    [InlineData("Module 100")]
    [InlineData("Barrette de 8 Go, module 8")] // « module » sans majuscule : une barrette de mémoire, pas un module de MAUS
    [InlineData("")]
    public void Anything_else_stays_as_it_is(string text) => Assert.Equal(text, ModuleNames.Spell(text));

    [Fact]
    public void Nothing_to_show_stays_nothing()
    {
        Assert.Null(ModuleNames.Spell(null));
        Assert.Null(ShownText.For(null));
        Assert.Null(ShownText.WithShortLinks(null));
    }

    [Fact]
    public void A_quotation_mark_never_leaves_its_word_at_the_end_of_a_line()
    {
        Assert.Equal("Activer «\u00A0Mode Jeu\u00A0» (voir Module «\u00A0BIOS\u00A0»).", ShownText.For("Activer « Mode Jeu » (voir Module 8)."));
        Assert.Equal("Page officielle\u00A0: www.msi.com.", ShownText.WithShortLinks("Page officielle : https://www.msi.com/search/Z390."));
        Assert.Equal("Page\u00A0: https://www.msi.com/x", ShownText.For("Page : https://www.msi.com/x"));
    }

    [Theory]
    [InlineData("Prêt ? Oui !", "Prêt\u00A0? Oui\u00A0!")]
    [InlineData("Usure : 12 % ; reste : 88 %", "Usure\u00A0: 12\u00A0%\u00A0; reste\u00A0: 88\u00A0%")]
    [InlineData("Ready? Yes: 12%.", "Ready? Yes: 12%.")]
    [InlineData(@"C:\Program Files\x.exe /a", @"C:\Program Files\x.exe /a")]
    [InlineData(@"Le dossier %ProgramData%\MAUS", @"Le dossier %ProgramData%\MAUS")] // Un chemin se recopie tel quel.
    [InlineData("Barrette 1, voir Module 8", "Barrette 1, voir Module 8")] // Lu sur le PC, peut-être : aucun mot n'est remplacé.
    public void A_sign_never_starts_a_line_alone(string text, string shown) => Assert.Equal(shown, ShownText.WithSignsKept(text));

    /// <summary>Tous les textes de MAUS qui renvoient à un module, tels qu'ils s'affichent dans les cinq langues.</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("pt-BR")]
    public void No_text_points_to_a_module_by_its_number_alone(string language)
    {
        try
        {
            Texts.Use(language);
            var texts = Texts.Load("en").Keys.Where(k => French().IsMatch(k)).ToList();

            Assert.True(texts.Count > 50, $"{texts.Count} textes seulement : le motif du test ne trouve plus rien");
            Assert.All(texts, text =>
            {
                var shown = ModuleNames.Spell(Texts.T(text))!;
                Assert.DoesNotMatch(@"\bM[oó]d\w* \d", shown);
                Assert.Equal(French().Matches(text).Sum(m => Digits().Count(m.Value)), Names(language).Sum(name => Occurrences(shown, name)) - Names(language).Sum(name => Occurrences(Texts.T(text), name)));
            });
        }
        finally
        {
            Texts.Use("fr");
        }
    }

    private static List<string> Names(string language)
    {
        var (open, close) = language switch { "fr" => ("« ", " »"), "es" => ("«", "»"), "de" => ("„", "“"), "en" => ("\"", "\""), _ => ("“", "”") };
        return [.. Enumerable.Range(1, 20).Select(n => open + ModuleNames.Of(n) + close)];
    }

    private static int Occurrences(string text, string part) => text.Split(part).Length - 1;

    [GeneratedRegex(@"(?<![\w.])Modules? \d+(?: \([^()]*\))?(?:(?:, | et )\d+(?: \([^()]*\))?)*")]
    private static partial Regex French();

    [GeneratedRegex(@"\b\d+\b")]
    private static partial Regex Digits();
}
