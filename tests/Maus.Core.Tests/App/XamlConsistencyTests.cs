using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Maus.Core.Tests.App;

/// <summary>
/// Garde-fou pour l'interface WPF, qui ne peut pas être lancée sous Linux : les erreurs qui font planter une fenêtre
/// au chargement (ressource statique absente, texte Ui inexistant, type de modèle inconnu) sont détectées ici.
/// </summary>
public partial class XamlConsistencyTests
{
    private static string AppFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src", "Maus.App"));

    private static IEnumerable<string> XamlFiles() =>
        Directory.EnumerateFiles(AppFolder(), "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string CSharp() => string.Join("\n", Directory.EnumerateFiles(AppFolder(), "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        .Select(File.ReadAllText));

    [Fact]
    public void Every_static_resource_is_within_reach()
    {
        var missing = OutOfReach(XamlFiles().ToDictionary(f => Path.GetRelativePath(AppFolder(), f).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal));

        Assert.True(missing.Count == 0, "Ressources statiques hors de portée : " + string.Join(", ", missing));
    }

    [Fact]
    public void A_resource_of_another_window_is_out_of_reach()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["App.xaml"] = """<Converter x:Key="Shared" />""",
            ["Themes/Maus.xaml"] = """<Style x:Key="Card" />""",
            ["MainWindow.xaml"] = """<DataTemplate x:Key="Row" /><Border Style="{StaticResource Card}" Tag="{StaticResource Row}" />""",
            ["Views/Panel.xaml"] = """<Border Style="{StaticResource Card}" Tag="{StaticResource Row}" Uid="{StaticResource Shared}" />""",
        };

        Assert.Equal([("Views/Panel.xaml", "Row")], OutOfReach(files));
    }

    /// <summary>
    /// WPF cherche une ressource statique dans le fichier lui-même, puis dans celles de l'application (<c>App.xaml</c> et le thème
    /// qu'il charge), jamais dans une autre fenêtre : la page planterait à son ouverture.
    /// </summary>
    private static List<(string File, string Key)> OutOfReach(Dictionary<string, string> files)
    {
        static IEnumerable<string> Keys(string xaml) => Key().Matches(xaml).Select(m => m.Groups[1].Value);

        var shared = Keys(files["App.xaml"]).Concat(Keys(files["Themes/Maus.xaml"])).ToHashSet(StringComparer.Ordinal);
        return files
            .SelectMany(f => StaticResource().Matches(f.Value).Select(m => m.Groups[1].Value).Except(Keys(f.Value)).Except(shared).Select(key => (f.Key, key)))
            .ToList();
    }

    [Fact]
    public void Every_ui_text_exists()
    {
        var code = CSharp();
        var missing = XamlFiles().SelectMany(f => UiStatic().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Distinct()
            .Where(name => !Regex.IsMatch(code, $@"public static (string|IReadOnlyList<string>) {name}\b"))
            .ToList();

        Assert.True(missing.Count == 0, "Textes Ui absents : " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_data_type_exists()
    {
        var code = CSharp();
        var missing = XamlFiles().SelectMany(f => DataType().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Distinct()
            .Where(type => !Regex.IsMatch(code, $@"\b(class|record) {type}\b"))
            .ToList();

        Assert.True(missing.Count == 0, "Types de modèles absents : " + string.Join(", ", missing));
    }

    [Fact]
    public void Everything_that_can_be_greyed_says_why()
    {
        // Demande du porteur (1/11/2026) : un élément grisé explique pourquoi au survol. Une nouvelle condition doit avoir sa raison.
        var reasons = File.ReadAllText(Path.Combine(AppFolder(), "Appearance", "WhyDisabled.cs"));
        var missing = XamlFiles()
            .SelectMany(f => EnabledBinding().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value.Split('.')[^1]))
            .Distinct()
            .Where(path => !reasons.Contains($"\"{path}\" =>", StringComparison.Ordinal))
            .ToList();

        Assert.True(missing.Count == 0, "Sans explication : " + string.Join(", ", missing));

        // Sans la propriété posée sur l'élément, WPF ne prévient jamais le mécanisme : le message n'apparaîtrait pas.
        var notWatched = XamlFiles().Where(f => NotExplained().IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToList();
        Assert.True(notWatched.Count == 0, "Sans WhyDisabled.Explain : " + string.Join(", ", notWatched));
    }

    [Theory]
    [InlineData("Row")]
    [InlineData("Column")]
    public void Every_grid_place_exists(string axis)
    {
        // Au-delà de la dernière ligne ou colonne, WPF y ramène l'élément sans rien dire : il recouvre celui qui s'y trouve.
        var offenders = new List<string>();
        foreach (var file in XamlFiles())
        {
            foreach (var grid in XDocument.Load(file, LoadOptions.SetLineInfo).Descendants().Where(e => e.Name.LocalName == "Grid"))
            {
                var defined = grid.Elements().FirstOrDefault(e => e.Name.LocalName == $"Grid.{axis}Definitions")?.Elements().Count()
                    ?? grid.Attribute($"{axis}Definitions")?.Value.Split(',').Length ?? 0;
                offenders.AddRange(grid.Elements()
                    .Where(child => int.TryParse(child.Attribute($"Grid.{axis}")?.Value, out var place) && place >= Math.Max(1, defined))
                    .Select(child => $"{Path.GetFileName(file)}:{((System.Xml.IXmlLineInfo)child).LineNumber}"));
            }
        }

        Assert.True(offenders.Count == 0, $"Grid.{axis} au-delà de la grille : " + string.Join(", ", offenders));
    }

    [Fact]
    public void A_shortened_muted_text_stays_on_one_line()
    {
        // Le style Muted passe à la ligne : sans NoWrap, TextTrimming ne coupe rien et une tuile grandit avec son texte.
        var offenders = XamlFiles()
            .SelectMany(f => TextBlockElement().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Tag: m.Value)))
            .Where(t => t.Tag.Contains("{StaticResource Muted}", StringComparison.Ordinal) && t.Tag.Contains("TextTrimming=", StringComparison.Ordinal)
                && !t.Tag.Contains("TextWrapping=\"NoWrap\"", StringComparison.Ordinal))
            .Select(t => $"{t.File} : {t.Tag}")
            .ToList();
        Assert.True(offenders.Count == 0, "Texte raccourci qui passe à la ligne : " + string.Join(" | ", offenders));

        // Les états des tests contiennent parfois de vrais retours à la ligne, que NoWrap garde : la tuile a aussi une hauteur limite.
        var tiles = TextBlockElement().Matches(File.ReadAllText(Path.Combine(AppFolder(), "MainWindow.xaml"))).Select(m => m.Value)
            .Where(t => t.Contains("FontSizeNote}", StringComparison.Ordinal) && Regex.IsMatch(t, @"\{Binding Workshop\.\w+Status\}")).ToList();
        Assert.Equal(6, tiles.Count);
        Assert.All(tiles, t => Assert.Contains("MaxHeight=", t, StringComparison.Ordinal));
    }

    [Fact]
    public void Two_way_bindings_target_settable_properties()
    {
        // Le plantage de la V0.1 : une liaison bidirectionnelle (par défaut sur IsChecked, SelectedItem, Text d'une TextBox…)
        // vers une propriété en lecture seule. Chaque propriété liée ainsi doit avoir un « set ». Les colonnes d'un DataGrid
        // (attribut Binding) sont aussi bidirectionnelles par défaut.
        var code = CSharp();
        var offenders = new List<string>();
        foreach (var file in XamlFiles())
        {
            foreach (Match match in TwoWayBinding().Matches(File.ReadAllText(file)))
            {
                var property = match.Groups[2].Value.Split('.')[^1];
                if (!Regex.IsMatch(code, $@"public [^\n]*\b{property}\s*\{{[^}}]*\bset\b", RegexOptions.Singleline) &&
                    !Regex.IsMatch(code, $@"public [^\n(]*\b{property}\s*\n\s*\{{\s*\n\s*get[^\n]*\n(\s*[^\n]*\n)*?\s*set\b"))
                {
                    offenders.Add($"{Path.GetFileName(file)} : {match.Groups[1].Value}={property}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Liaisons bidirectionnelles vers une propriété sans « set » : " + string.Join(", ", offenders));
    }

    [Fact]
    public void Inputs_have_a_name_for_screen_readers()
    {
        // Liste déroulante, case à cocher sans texte, zone de saisie : le Narrateur doit pouvoir dire à quoi elle sert.
        // Exemptés : un contrôle qui porte son propre texte (Content ou contenu entre balises) et un texte en lecture seule.
        var offenders = new List<string>();
        foreach (var file in XamlFiles())
        {
            foreach (Match match in InputElement().Matches(File.ReadAllText(file)))
            {
                var tag = match.Value;
                var named = tag.Contains("AutomationProperties.Name", StringComparison.Ordinal) || tag.Contains("AutomationProperties.LabeledBy", StringComparison.Ordinal);
                var selfLabelled = tag.Contains("Content=", StringComparison.Ordinal) || !tag.EndsWith("/>", StringComparison.Ordinal);
                var readOnly = tag.Contains("IsReadOnly=\"True\"", StringComparison.Ordinal);
                if (!named && !selfLabelled && !readOnly)
                {
                    offenders.Add($"{Path.GetFileName(file)} : {Regex.Replace(tag, @"\s+", " ")[..Math.Min(90, tag.Length)]}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Contrôles sans nom pour les lecteurs d'écran : " + string.Join(" | ", offenders));
    }

    [Fact]
    public void Controls_without_text_of_their_own_have_a_name_for_screen_readers()
    {
        // Bouton dont le contenu est un dessin, onglet dont l'en-tête est un dessin, grille, liste, barre : sans nom, le Narrateur
        // dit « bouton » ou lit le nom d'une classe .NET.
        var offenders = new List<string>();
        foreach (var file in XamlFiles())
        {
            foreach (Match match in UnnamedCandidate().Matches(File.ReadAllText(file)))
            {
                var attributes = match.Groups[2].Value;
                var ownText = match.Groups[1].Value switch
                {
                    "Button" or "RadioButton" or "ToggleButton" => attributes.Contains("Content=", StringComparison.Ordinal),
                    "TabItem" or "Expander" => attributes.Contains("Header=", StringComparison.Ordinal),
                    _ => false,
                };
                if (!ownText && !attributes.Contains("AutomationProperties.Name", StringComparison.Ordinal) && !attributes.Contains("AutomationProperties.LabeledBy", StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(file)} : {Regex.Replace(match.Value, @"\s+", " ")[..Math.Min(90, match.Length)]}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Contrôles sans nom pour les lecteurs d'écran : " + string.Join(" | ", offenders));
    }

    [Fact]
    public void A_name_is_never_put_on_a_plain_panel()
    {
        // Un cadre ou un panneau n'existe pas pour les lecteurs d'écran : son nom ne serait jamais lu. Voir Controls/AccessibleGroup.
        var offenders = XamlFiles().SelectMany(file => NamedPanel().Matches(File.ReadAllText(file)).Select(m => $"{Path.GetFileName(file)} : {m.Groups[1].Value}")).ToList();

        Assert.True(offenders.Count == 0, "Nom posé sur un panneau : " + string.Join(" | ", offenders));
    }

    [Fact]
    public void Every_dynamic_resource_exists()
    {
        // Une clé mal écrite ne se voit pas à la compilation : la couleur manque sans bruit. Restent le thème Fluent et les pastels.
        string[] fluent = ["AccentTextFillColorPrimaryBrush", "ApplicationBackgroundBrush", "CardBackgroundFillColorDefaultBrush", "CardStrokeColorDefaultBrush", "SubtleFillColorSecondaryBrush", "TextFillColorPrimaryBrush"];
        var files = XamlFiles().ToList();
        var defined = files.SelectMany(f => Key().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).Concat(fluent).ToHashSet(StringComparer.Ordinal);
        var code = CSharp();
        var missing = files
            .SelectMany(f => DynamicResourceKey().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Distinct(StringComparer.Ordinal)
            .Where(k => !defined.Contains(k) && !code.Contains($"[\"{k}\"]", StringComparison.Ordinal) && !PastelKey().IsMatch(k))
            .ToList();

        Assert.True(missing.Count == 0, "Ressources dynamiques absentes : " + string.Join(", ", missing));
    }

    [Fact]
    public void Visible_texts_go_through_the_translations()
    {
        // Admis : icônes, chiffres et lettres seules (étapes, logo), raccourcis, et ce qui se lit dans toutes les langues.
        var offenders = XamlFiles()
            .SelectMany(file => LiteralText().Matches(File.ReadAllText(file)).Select(m => (File: Path.GetFileName(file), Text: m.Groups[2].Value)))
            .Where(x => !x.Text.StartsWith("&#x", StringComparison.Ordinal) && x.Text.Length > 1 && !x.Text.StartsWith("Ctrl+", StringComparison.Ordinal)
                && x.Text != "MAUS" && !x.Text.StartsWith("Language", StringComparison.Ordinal))
            .Select(x => $"{x.File} : {x.Text}")
            .ToList();

        Assert.True(offenders.Count == 0, "Textes écrits en dur : " + string.Join(" | ", offenders));
    }

    [Fact]
    public void Background_tasks_are_never_discarded_silently()
    {
        // « _ = XxxAsync() » perdait l'erreur de la tâche sans rien afficher (liste des audits hebdomadaires qui montrait un
        // jour alors qu'aucune tâche n'existait). On écrit « XxxAsync().Forget(…) » : l'erreur est notée et affichée.
        var offenders = Directory.EnumerateFiles(AppFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => DiscardedTask().Matches(File.ReadAllText(f)).Select(m => $"{Path.GetFileName(f)} : {m.Value.Trim()}"))
            .ToList();

        Assert.True(offenders.Count == 0, "Tâches lancées sans surveiller leur erreur : " + string.Join(" | ", offenders));
    }

    [GeneratedRegex(@"\b_\s*=\s*(Task\.Run\b|[\w.]+Async\s*\()")]
    private static partial Regex DiscardedTask();

    [GeneratedRegex(@"<(Button|RadioButton|ToggleButton|TabItem|Expander|DataGrid|ListBox|ListView|ProgressBar)(?![.\w])([^>]*)>", RegexOptions.Singleline)]
    private static partial Regex UnnamedCandidate();

    [GeneratedRegex(@"<(Border|DockPanel|StackPanel|Grid|WrapPanel|UniformGrid)(?![.\w])[^>]*AutomationProperties\.Name", RegexOptions.Singleline)]
    private static partial Regex NamedPanel();

    [GeneratedRegex(@"<TextBlock(?![.\w])[^>]*>", RegexOptions.Singleline)]
    private static partial Regex TextBlockElement();

    [GeneratedRegex(@"\{DynamicResource\s+([\w.]+)\s*\}")]
    private static partial Regex DynamicResourceKey();

    [GeneratedRegex(@"^Pastel(Blue|Rose|Mint|Sand|Lilac|Aqua|Grey|Page)(Stroke|Ink)?$")]
    private static partial Regex PastelKey();

    [GeneratedRegex(@"\b(Text|Content|Header|ToolTip|Title)=""([^""{}]*\w[^""{}]*)""")]
    private static partial Regex LiteralText();

    [GeneratedRegex(@"<(ComboBox|CheckBox|TextBox|Slider|PasswordBox)\b[^>]*>", RegexOptions.Singleline)]
    private static partial Regex InputElement();

    [GeneratedRegex(@"x:Key=""([^""]+)""")]
    private static partial Regex Key();

    [GeneratedRegex(@"\{StaticResource\s+([\w.]+)\s*\}")]
    private static partial Regex StaticResource();

    [GeneratedRegex(@"\{x:Static\s+app:Ui\.(\w+)\s*\}")]
    private static partial Regex UiStatic();

    [GeneratedRegex(@"DataType=""\{x:Type\s+\w+:(\w+)\}""")]
    private static partial Regex DataType();

    [GeneratedRegex(@"\b(IsChecked|SelectedItem|SelectedIndex|SelectedValue|IsExpanded|Value|Binding)=""\{Binding\s+([\w.]+)(?![^}]*Mode=OneWay)[^}]*\}""")]
    private static partial Regex TwoWayBinding();

    [GeneratedRegex(@"IsEnabled=""\{Binding (?:Source=\{x:Static [^}]+\}, Path=)?([\w.]+)")]
    private static partial Regex EnabledBinding();

    [GeneratedRegex(@"(?<!WhyDisabled\.Explain=""True"" )IsEnabled=""\{Binding ")]
    private static partial Regex NotExplained();
}
