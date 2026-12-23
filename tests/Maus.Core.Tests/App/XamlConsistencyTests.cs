using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Maus.Tests;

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

    private static IEnumerable<string> CSharpFiles() => Directory.EnumerateFiles(AppFolder(), "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string CSharp() => string.Join("\n", CSharpFiles().Select(File.ReadAllText));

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

    /// <summary>Un TabItem contient sa page : la main posée sur lui s'afficherait partout où l'on ne peut pas cliquer.</summary>
    [Theory]
    [InlineData("PillTab")]
    [InlineData("NavTab")]
    public void The_hand_of_a_tab_is_on_its_header_only(string key)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var style = XDocument.Load(Path.Combine(AppFolder(), "Themes", "Maus.xaml")).Descendants()
            .Single(e => e.Name.LocalName == "Style" && (string?)e.Attribute(x + "Key") == key);

        Assert.DoesNotContain(style.Elements(), e => (string?)e.Attribute("Property") == "Cursor");
        var header = style.Descendants().Single(e => e.Name.LocalName == "Border" && (string?)e.Attribute(x + "Name") == "Bd");
        Assert.Equal("Hand", (string?)header.Attribute("Cursor"));
    }

    /// <summary>Sans bouton dans la barre des tâches, une fenêtre réduite paraît perdue.</summary>
    [Fact]
    public void A_window_absent_from_the_taskbar_cannot_be_minimized()
    {
        var hidden = XamlFiles()
            .Where(f => XDocument.Load(f).Root is { Name.LocalName: "Window" } root && (string?)root.Attribute("ShowInTaskbar") == "False" && (string?)root.Attribute("ResizeMode") != "NoResize")
            .ToList();

        Assert.Equal(5, hidden.Count);
        Assert.All(hidden, f => Assert.Contains("OwnedWindow.Apply(this);", File.ReadAllText(f + ".cs"), StringComparison.Ordinal));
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
        var tiles = TextBlockElement().Matches(MainWindowPages.Text()).Select(m => m.Value)
            .Where(t => t.Contains("FontSizeNote}", StringComparison.Ordinal) && Regex.IsMatch(t, @"\{Binding Workshop\.\w+Status\}")).ToList();
        Assert.Equal(6, tiles.Count);
        Assert.All(tiles, t => Assert.Contains("MaxHeight=", t, StringComparison.Ordinal));
    }

    [Fact]
    public void No_text_of_the_window_is_in_italic()
    {
        // L'italique gêne la lecture, surtout avec une dyslexie : le conseil se distingue par sa flèche, le risque par sa place.
        var offenders = XamlFiles().Where(f => ItalicAttribute().IsMatch(File.ReadAllText(f))).Select(Path.GetFileName)
            .Concat(CSharpFiles().Where(f => File.ReadAllText(f).Contains("FontStyles.Italic", StringComparison.Ordinal)).Select(Path.GetFileName))
            .ToList();

        Assert.True(offenders.Count == 0, "Texte en italique : " + string.Join(", ", offenders));
    }

    [Fact]
    public void No_size_of_the_text_scale_is_under_twelve()
    {
        // Microsoft donne 12 comme plus petite taille d'un texte normal : la note et le petit texte ne descendent pas dessous.
        var sizes = FontSizeKey().Matches(File.ReadAllText(Path.Combine(AppFolder(), "Themes", "Maus.xaml")))
            .ToDictionary(m => m.Groups[1].Value, m => double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);

        Assert.True(sizes.Count >= 8, $"{sizes.Count} tailles trouvées seulement : le motif de cet essai ne reconnaît plus l'échelle.");
        Assert.All(sizes, size => Assert.True(size.Value >= 12, $"{size.Key} vaut {size.Value}, sous 12."));
    }

    [Fact]
    public void Finding_and_change_cards_keep_their_lines_short()
    {
        // Sans largeur maximale, une ligne de texte compte 130 signes ou plus : l'œil perd la ligne au retour. Le texte tient sur environ
        // 680 points. La carte n'est jamais alignée à gauche à la largeur de son texte (elle serait plus étroite qu'une voisine au texte
        // court) : elle remplit une colonne bornée, collée à gauche. La mesure est dans PagesTests ; ici, la forme du modèle.
        var width = double.Parse(ReadingCardWidth().Match(File.ReadAllText(Path.Combine(AppFolder(), "Themes", "Maus.xaml"))).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(width, 640, 780);

        var roots = CardRoot().Matches(MainWindowPages.Text()).Select(m => (Name: m.Groups[1].Value, Tag: m.Value)).ToList();
        Assert.Equal(["ChangeCard", "FindingCard"], roots.Select(r => r.Name).Order(StringComparer.Ordinal));
        Assert.All(roots, r =>
        {
            Assert.Contains("<Grid", r.Tag, StringComparison.Ordinal);
            Assert.DoesNotContain("HorizontalAlignment=\"Left\"", r.Tag, StringComparison.Ordinal);
            Assert.DoesNotContain("MaxWidth=", r.Tag, StringComparison.Ordinal);
            var template = Regex.Match(MainWindowPages.Text(), $@"<DataTemplate x:Key=""{r.Name}"".*?<ColumnDefinition[^>]*>", RegexOptions.Singleline).Value;
            Assert.Contains("<ColumnDefinition Width=\"*\" MaxWidth=\"{StaticResource ReadingCardWidth}\" />", template, StringComparison.Ordinal);
            Assert.True(template.Length < 900, $"{r.Name} : la colonne bornée doit être la première chose du modèle.");
        });
    }

    [Theory]
    [InlineData("PageTitle", "Level1")]
    [InlineData("ZoneTitle", "Level2")]
    [InlineData("CardTitle", "Level3")]
    public void The_titles_of_the_window_are_declared_as_headings(string style, string level)
    {
        // Au Narrateur, la touche H saute de titre en titre : sans cette déclaration, une page de trente constats se lit ligne par ligne.
        var body = Regex.Match(File.ReadAllText(Path.Combine(AppFolder(), "Themes", "Maus.xaml")), $@"<Style x:Key=""{style}""[^>]*>(.*?)</Style>", RegexOptions.Singleline).Groups[1].Value;

        Assert.Contains($"<Setter Property=\"AutomationProperties.HeadingLevel\" Value=\"{level}\" />", body, StringComparison.Ordinal);
    }

    [Fact]
    public void The_title_of_a_finding_and_of_a_fix_is_a_heading()
    {
        var window = MainWindowPages.Text();
        foreach (var card in new[] { "FindingCard", "ChangeCard" })
        {
            var template = Regex.Match(window, $@"<DataTemplate x:Key=""{card}"".*?(?:</Window\.Resources>|</DataTemplate>)", RegexOptions.Singleline).Value;
            var titles = TitleText().Matches(template).Select(m => m.Value).ToList();

            Assert.True(titles.Count == 1, $"{card} : {titles.Count} titres trouvés, un seul est attendu.");
            Assert.Contains("AutomationProperties.HeadingLevel=\"Level3\"", titles[0], StringComparison.Ordinal);
        }

        // Historique : la touche H va aussi de séance en séance.
        var session = Element("MainWindow.xaml", e => e.Name.LocalName == "DataTemplate" && Attribute(e, "DataType") == "{x:Type vm:SessionViewModel}");
        var header = session.Descendants().Single(e => e.Name.LocalName == "TextBlock" && Attribute(e, "Text") == "{Binding Header}");
        Assert.Equal("Level3", Attribute(header, "AutomationProperties.HeadingLevel"));
    }

    [Fact]
    public void The_repeated_buttons_say_what_they_are_about()
    {
        // Un bouton ou un dépliant qui se répète à chaque carte, à chaque correction ou à chaque ligne porte un nom qui dit de quoi il s'agit : sans
        // lui, un lecteur d'écran lit vingt fois « C'est voulu ». La liste est précise, un bouton qui n'y est pas garde son texte.
        var window = MainWindowPages.Text();
        var finding = Regex.Match(window, @"<DataTemplate x:Key=""FindingCard"".*?</Window\.Resources>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(finding);
        var simple = File.ReadAllText(Path.Combine(AppFolder(), "Views", "SimpleHome.xaml"));
        var score = File.ReadAllText(Path.Combine(AppFolder(), "Views", "ScoreWindow.xaml"));
        (string Where, string Content, string Name, int Count)[] repeated =
        [
            (finding, "Content=\"{Binding FixLabel, Mode=OneWay}\"", "FixName", 1),
            (finding, "Content=\"{x:Static app:Ui.TryMaxRefresh}\"", "TryRefreshName", 1),
            (finding, "ToolTip=\"{Binding Link, Mode=OneWay}\"", "OpenLinkName", 1),
            (finding, "ToolTip=\"{Binding CalloutLink, Mode=OneWay}\"", "OpenCalloutLinkName", 1),
            (finding, "ToolTip=\"{Binding SideNoteLink, Mode=OneWay}\"", "OpenSideNoteLinkName", 1),
            (finding, "Content=\"{x:Static app:Ui.OpenInWindows}\"", "OpenSettingsPageName", 1),
            (finding, "Content=\"{x:Static app:Ui.Wanted}\"", "AcknowledgeName", 1),
            (finding, "Content=\"{Binding UnacknowledgeLabel, Mode=OneWay}\"", "UnacknowledgeName", 1),
            (finding, "Header=\"{x:Static app:Ui.TechnicalDetails}\"", "DetailsName", 1),
            (window, "Header=\"{x:Static app:Ui.MoreDetails}\"", "DetailsName", 1),
            (window, "Header=\"{x:Static app:Ui.SessionChanges}\"", "ChangesName", 1),
            (window, "Header=\"{x:Static app:Ui.TechnicalDetails}\"", "DetailsName", 2),
            (window, "Content=\"{Binding UndoLabel}\"", "UndoName", 1),
            (window, "Content=\"{x:Static app:Ui.RevertSession}\"", "RevertName", 1),
            (window, "Content=\"{x:Static app:Ui.Revert}\"", "RevertName", 1),
            (window, "Content=\"{x:Static app:Ui.ShowEntry}\"", "ShowName", 3),
            (window, "Content=\"{Binding Button, Mode=OneWay}\"", "ButtonName", 1),
            (window, "Content=\"{x:Static app:Ui.OpenEntry}\"", "OpenName", 1),
            (window, "Content=\"{x:Static app:Ui.SeeSource}\"", "SeeSourceName", 1),
            (window, "Content=\"{x:Static app:Ui.RestartDriver}\"", "RestartName", 1),
            (window, "Content=\"{x:Static app:Ui.ReinstallDevice}\"", "ReinstallName", 1),
            (window, "Content=\"{x:Static app:Ui.BackupDriver}\"", "BackupName", 1),
            (window, "Content=\"{x:Static app:Ui.RemoveDriver}\"", "RemoveName", 1),
            (window, "Content=\"{x:Static app:Ui.DriverPage}\"", "DownloadName", 1),
            // Accueil simple, bloc rouge et « À faire vous-même » : les mêmes boutons, pour les mêmes constats.
            (simple, "ToolTip=\"{Binding Link, Mode=OneWay}\"", "OpenLinkName", 2),
            (simple, "ToolTip=\"{Binding CalloutLink, Mode=OneWay}\"", "OpenCalloutLinkName", 1),
            (simple, "Content=\"{x:Static app:Ui.OpenInWindows}\"", "OpenSettingsPageName", 2),
            (simple, "Content=\"{x:Static vm:SimpleHomeViewModel.SeeFixText}\"", "SeeFixName", 2),
            (simple, "Content=\"{x:Static vm:SimpleHomeViewModel.ReadFirstText}\"", "ReadFirstName", 1),
            (simple, "Content=\"{x:Static app:Ui.SeeFinding}\"", "SeeFindingName", 1),
            (simple, "Content=\"{x:Static vm:SimpleHomeViewModel.RecheckText}\"", "RecheckName", 2),
            (score, "Content=\"{x:Static app:Ui.SeeFinding}\"", "SeeFindingName", 1),
        ];

        foreach (var (where, content, name, count) in repeated)
        {
            var buttons = ButtonTag().Matches(where).Select(m => m.Value).Where(tag => tag.Contains(content, StringComparison.Ordinal)).ToList();
            Assert.True(buttons.Count == count, $"{content} : {buttons.Count} boutons trouvés, {count} attendus.");
            Assert.All(buttons, tag => Assert.Contains($"AutomationProperties.Name=\"{{Binding {name}, Mode=OneWay}}\"", tag, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_title_of_a_line_to_do_yourself_is_a_heading()
    {
        // Même défaut que sur la carte d'un constat : sans titre déclaré, la touche H du Narrateur ne s'arrête pas à chaque point à faire.
        var simple = File.ReadAllText(Path.Combine(AppFolder(), "Views", "SimpleHome.xaml"));
        var template = Regex.Match(simple, @"<DataTemplate DataType=""\{x:Type vm:SimpleRow\}"">\s*<ContentControl Style=""\{StaticResource SimpleGlass\}"" Padding=""18,16"".*?</DataTemplate>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(template);
        var titles = TitleText().Matches(template).Select(m => m.Value).ToList();

        Assert.True(titles.Count == 1, $"{titles.Count} titres trouvés, un seul est attendu.");
        Assert.Contains("AutomationProperties.HeadingLevel=\"Level2\"", titles[0], StringComparison.Ordinal);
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

    /// <summary>Le compte rendu des corrections et des annulations commence au même endroit que le reste de sa carte.</summary>
    [Fact]
    public void The_fix_reports_have_no_margin_of_their_own()
    {
        var reports = XamlFiles().SelectMany(file => InputElement().Matches(File.ReadAllText(file)))
            .Select(match => match.Value)
            .Where(tag => tag.Contains("{Binding FixReport", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(2, reports.Count);
        Assert.All(reports, tag => Assert.Contains(" Padding=\"0\"", tag, StringComparison.Ordinal));
    }

    /// <summary>Un texte à sélectionner, sans cadre, s'aligne sur les textes voisins : sans marge à lui, il ne paraît pas décalé.</summary>
    [Fact]
    public void Read_only_text_without_a_border_has_no_padding()
    {
        var plain = XamlFiles()
            .SelectMany(file => InputElement().Matches(File.ReadAllText(file)).Select(m => (File: Path.GetFileName(file), Tag: Regex.Replace(m.Value, @"\s+", " "))))
            .Where(x => x.Tag.StartsWith("<TextBox ", StringComparison.Ordinal) && x.Tag.Contains("IsReadOnly=\"True\"", StringComparison.Ordinal) && x.Tag.Contains("BorderThickness=\"0\"", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(plain);
        Assert.Empty(plain.Where(x => !x.Tag.Contains("Padding=\"0\"", StringComparison.Ordinal)).Select(x => x.File + " : " + x.Tag));
    }

    [Fact]
    public void Inputs_have_a_name_for_screen_readers()
    {
        // Liste déroulante, case à cocher sans texte, zone de saisie : le Narrateur doit pouvoir dire à quoi elle sert.
        // Exemptés : un contrôle qui porte son propre texte (Content, ou un texte entre ses balises) et un texte en lecture seule. Un
        // panneau entre les balises n'est pas un texte : WPF n'en tire aucun nom.
        var offenders = new List<string>();
        foreach (var file in XamlFiles())
        {
            var xaml = File.ReadAllText(file);
            foreach (Match match in InputElement().Matches(xaml))
            {
                var tag = match.Value;
                var named = tag.Contains("AutomationProperties.Name", StringComparison.Ordinal) || tag.Contains("AutomationProperties.LabeledBy", StringComparison.Ordinal);
                var selfLabelled = tag.Contains("Content=", StringComparison.Ordinal)
                    || (!tag.EndsWith("/>", StringComparison.Ordinal) && OwnText().IsMatch(xaml.AsSpan(match.Index + match.Length)));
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
        // Une clé mal écrite ne se voit pas à la compilation : la couleur manque sans bruit.
        var missing = Undefined(XamlFiles().SelectMany(f => DynamicResourceKey().Matches(File.ReadAllText(f)).Select(m => (Path.GetFileName(f), m.Groups[1].Value))));

        Assert.True(missing.Count == 0, "Ressources dynamiques absentes : " + string.Join(", ", missing));
    }

    /// <summary>
    /// La même chose pour les fenêtres écrites en C#, quand la clé est écrite dans l'appel lui-même. Ne sont pas contrôlées une clé
    /// faite de plusieurs morceaux (« "Pastel" + nom ») ni une clé rangée d'abord dans une variable (BenchmarkOverlay.xaml.cs).
    /// Une nouvelle méthode d'aide qui reçoit une clé, comme « Sized », s'ajoute à <see cref="ResourceCall"/>.
    /// </summary>
    [Fact]
    public void Every_resource_named_in_the_code_exists()
    {
        var used = CSharpFiles()
            .SelectMany(f => ResourceCall().Matches(File.ReadAllText(f)).SelectMany(call => QuotedText().Matches(call.Value)).Select(m => (Path.GetFileName(f), Key: m.Groups["key"].Value)))
            .Where(u => u.Key.Length > 0)
            .ToList();
        Assert.Contains(used, u => u.Key == "FontSizePageTitle");
        Assert.True(used.Count > 40, $"{used.Count} clés trouvées seulement : le motif de cet essai ne reconnaît plus SetResourceReference et FindResource.");

        var missing = Undefined(used);
        Assert.True(missing.Count == 0, "Clés de ressource qui n'existent pas : " + string.Join(", ", missing) + ". Le bouton ou le texte perdrait son style sans erreur : corriger la clé, ou l'ajouter à Themes/Maus.xaml.");
    }

    /// <summary>Les clés que rien ne définit, avec leur fichier. Restent admis : le thème Fluent, les pastels et ce que le code pose lui-même.</summary>
    private static List<string> Undefined(IEnumerable<(string File, string Key)> used)
    {
        string[] fluent = ["AccentTextFillColorPrimaryBrush", "ApplicationBackgroundBrush", "CardBackgroundFillColorDefaultBrush", "CardStrokeColorDefaultBrush", "SubtleFillColorSecondaryBrush", "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush"];
        var defined = XamlFiles().SelectMany(f => Key().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).Concat(fluent).ToHashSet(StringComparer.Ordinal);
        var code = CSharp();
        return used
            .Where(u => !defined.Contains(u.Key) && !code.Contains($"[\"{u.Key}\"]", StringComparison.Ordinal) && !PastelKey().IsMatch(u.Key))
            .Select(u => $"{u.File} : {u.Key}")
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    [GeneratedRegex(@"\b(?:SetResourceReference|FindResource|TryFindResource|Sized)\((?:[^()]|\([^()]*\))*\)")]
    private static partial Regex ResourceCall();

    /// <summary>Chaque texte entre guillemets ; « key » reste vide s'il est collé à un autre par « + ».</summary>
    [GeneratedRegex(@"(?<=\+\s*)""[^""]*""|""[^""]*""(?=\s*\+)|""(?<key>[^""]+)""")]
    private static partial Regex QuotedText();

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
    public void The_history_page_scrolls_as_a_whole_and_comes_back_to_its_report()
    {
        // Titre, cartes et points de restauration défilent avec les séances : une longue liste de points ne cache aucun bouton « Annuler ».
        var page = Element("MainWindow.xaml", e => e.Name.LocalName == "TabItem" && Attribute(e, "Header") == "{x:Static app:Ui.TabHistory}").Elements().Single();

        Assert.Equal("ScrollViewer", page.Name.LocalName);
        Assert.Equal("True", Attribute(page, "PageScroll.Enabled"));
        Assert.DoesNotContain(page.Descendants(), e => e.Name.LocalName == "ScrollViewer");
        foreach (var binding in new[] { "{Binding RevertEverythingLabel}", "{Binding RestorePointsText}", "{Binding Sessions}" })
        {
            Assert.Contains(page.Descendants(), e => e.Attributes().Any(a => a.Value == binding));
        }

        var report = page.Descendants().Single(e => Attribute(e, "Text") == "{Binding FixReport, Mode=OneWay}");
        Assert.Equal("{Binding RevertAnswers, Mode=OneWay}", Attribute(report, "Motion.BringIntoViewOnChange"));
        Assert.Null(Attribute(report, "MaxHeight"));
    }

    [Fact]
    public void The_box_of_a_fix_says_its_title_then_what_to_know_before_ticking_it()
    {
        var card = Element("MainWindow.xaml", e => e.Name.LocalName == "DataTemplate" && Attribute(e, "Key") == "ChangeCard");
        var box = card.Descendants().Single(e => e.Name.LocalName == "CheckBox" && Attribute(e, "IsChecked") == "{Binding IsSelected}");

        Assert.Equal("{Binding Title, Mode=OneWay}", Attribute(box, "AutomationProperties.Name"));
        Assert.Equal("{Binding Help, Mode=OneWay}", Attribute(box, "AutomationProperties.HelpText"));
    }

    [Fact]
    public void A_finding_says_what_was_found_before_why_it_matters()
    {
        // Les titres sont neutres : sans ces deux lignes, une carte fermée ne dirait pas ce qui ne va pas.
        var card = Element("MainWindow.xaml", e => e.Name.LocalName == "DataTemplate" && Attribute(e, "Key") == "FindingCard");
        var order = card.Descendants().Select(e => Attribute(e, "Text") ?? Attribute(e, "Glossary.Text")).OfType<string>().ToList();
        string[] first = ["{Binding Title}", "{x:Static app:Ui.FoundLabel}", "{Binding Found}", "{x:Static app:Ui.ExpectedLabel}", "{Binding Expected}", "{x:Static app:Ui.WhyItMatters}", "{Binding Explanation}"];

        Assert.Equal(first, order.Where(first.Contains));
        foreach (var binding in new[] { "{Binding Found}", "{Binding Expected}" })
        {
            Assert.DoesNotContain(card.Descendants().Single(e => Attribute(e, "Text") == binding).Ancestors(), e => e.Name.LocalName == "Expander");
        }

        // Trop long pour la carte, le texte entier reste sous « Détails techniques ».
        var whole = card.Descendants().Single(e => Attribute(e, "Text") == "{Binding Values}");
        Assert.Contains(whole.Ancestors(), e => e.Name.LocalName == "Expander");
        Assert.StartsWith("{Binding IsFoundCut,", Attribute(whole, "Visibility"), StringComparison.Ordinal);
    }

    [Fact]
    public void On_the_fixes_page_only_the_warnings_and_the_apply_button_stay_in_place()
    {
        // À 960 × 600, un titre et des profils fixes ne laissaient pas une correction entière à la liste.
        var page = Element("MainWindow.xaml", e => e.Name.LocalName == "TabItem" && Attribute(e, "Header") == "{x:Static app:Ui.TabFixes}");
        bool Scrolls(string attribute, string binding) => page.Descendants().Single(e => Attribute(e, attribute) == binding).Ancestors().Any(e => e.Name.LocalName == "ScrollViewer");

        Assert.True(Scrolls("Text", "{Binding ChangesSummary}"));
        Assert.True(Scrolls("ItemsSource", "{Binding Profiles}"));
        Assert.True(Scrolls("ItemsSource", "{Binding ImportantChanges}"));
        Assert.False(Scrolls("Text", "{Binding BlockingReason}"));
        Assert.False(Scrolls("Text", "{Binding OtherAccountNotice, Mode=OneWay}"));
        Assert.False(Scrolls("Command", "{Binding ApplyCommand}"));
        Assert.False(Scrolls("IsChecked", "{Binding CreateRestorePoint}"));
    }

    [Fact]
    public void The_chosen_entry_of_the_menu_carries_a_single_accent_mark()
    {
        var mark = Element("MainWindow.xaml", e => Attribute(e, "Name") == "PART_NavMark");
        Assert.Equal("{DynamicResource MausAccent}", Attribute(mark, "Background"));

        // Cachée d'avance, elle ne se placerait pas quand la barre apparaît (Motion.OnNavMarkVisibleChanged).
        Assert.Null(Attribute(mark, "Visibility"));

        // Dans une fenêtre basse, le menu défile : la marque reste en face de son entrée si elle défile avec elle.
        var scrolled = Assert.Single(mark.Ancestors(), e => e.Name.LocalName == "ScrollViewer");
        Assert.Contains(scrolled.Descendants(), e => Attribute(e, "IsItemsHost") == "True");

        var entry = Document("Maus.xaml").Descendants().Single(e => e.Name.LocalName == "Style" && Attribute(e, "Key") == "NavTab");
        Assert.DoesNotContain(entry.Descendants(), e => Attribute(e, "Property") == "BorderBrush" && Attribute(e, "Value") == "{DynamicResource MausAccent}");
    }

    [Fact]
    public void Each_choice_of_the_fixes_page_has_its_label_beside_its_list()
    {
        // Une étiquette centrée dans sa ligne reste en face de la liste si la ligne ne contient qu'elles deux : les notes ont la leur.
        var grid = Element("MainWindow.xaml", e => Attribute(e, "ItemsSource") == "{Binding LaptopOptions}").Parent!;
        var cells = grid.Elements().Where(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal)).ToLookup(e => Attribute(e, "Grid.Row") ?? "0");
        var lists = grid.Elements().Where(e => e.Name.LocalName == "ComboBox").ToList();

        Assert.Equal(4, lists.Count);
        foreach (var list in lists)
        {
            var label = Assert.Single(cells[Attribute(list, "Grid.Row") ?? "0"], e => e != list);
            Assert.Equal(Attribute(list, "AutomationProperties.Name"), Attribute(label, "Text"));
        }

        // Le deux-points de ses voisines : le même texte sans lui sert de titre dans les Paramètres.
        Assert.Contains(lists, list => Attribute(list, "AutomationProperties.Name") == "{x:Static app:Ui.WeeklyNotificationField}");

        var rows = grid.Elements().Single(e => e.Name.LocalName == "Grid.RowDefinitions").Elements().Count();
        Assert.Equal(rows, cells.Count);
        Assert.Single(grid.Elements(), e => Attribute(e, "Text") == "{x:Static app:Ui.LaptopPowerNote}");
        Assert.Single(grid.Elements(), e => Attribute(e, "Text") == "{x:Static app:Ui.GameBarProfileNote}");
    }

    [Fact]
    public void A_status_line_takes_no_room_while_it_is_empty()
    {
        // Une ligne d'état est vide avant le premier clic. Un « Visibility » sur l'élément l'emporterait sur le déclencheur du style.
        var styles = Document("Maus.xaml").Descendants().Where(e => Attribute(e, "Key") is "StatusLine" or "MutedStatusLine").ToList();
        Assert.Equal(2, styles.Count);
        Assert.All(styles, style => Assert.Single(style.Descendants(), e => e.Name.LocalName == "Trigger" && Attribute(e, "Property") == "Text" && Attribute(e, "Value")?.Length == 0));

        var lines = XamlFiles()
            .SelectMany(f => XDocument.Load(f).Descendants().Where(e => e.Name.LocalName == "TextBlock" && StatusBinding().IsMatch(Attribute(e, "Text") ?? string.Empty)).Select(e => (File: Path.GetFileName(f), Element: e)))
            .ToList();
        Assert.True(lines.Count > 30, $"{lines.Count} lignes d'état seulement : le motif du test ne trouve plus rien");
        // Exceptées : les tuiles à hauteur fixe des Tests, une ligne à droite d'un bouton, qui ne prend pas de hauteur en plus, et celle
        // dont le cadre se cache lui-même.
        var offenders = lines
            .Where(l => Attribute(l.Element, "MaxHeight") is null && !BesideAButton(l.Element) && (l.Element.Parent?.Name.LocalName != "Border" || Attribute(l.Element.Parent, "Visibility") is null))
            .Where(l => Attribute(l.Element, "Style") is "{StaticResource StatusLine}" or "{StaticResource MutedStatusLine}"
                ? Attribute(l.Element, "Visibility") is not null
                : Attribute(l.Element, "Visibility") is null)
            .Select(l => $"{l.File} : {Attribute(l.Element, "Text")}")
            .ToList();

        Assert.True(offenders.Count == 0, "Lignes d'état qui gardent leur place une fois vides : " + string.Join(", ", offenders));
    }

    private static bool BesideAButton(XElement line) => line.Parent is { } row && Attribute(row, "Orientation") == "Horizontal" && row.Elements().Any(e => e.Name.LocalName == "Button");

    [GeneratedRegex(@"^\{Binding [\w.]*Status(?:, Mode=OneWay)?\}$")]
    private static partial Regex StatusBinding();

    /// <summary>
    /// Trois boutons à texte ou plus sur une seule ligne : traduits, ou avec l'affichage agrandi, ils sortent de leur carte, et c'est le premier,
    /// le plus important, qui disparaît d'une rangée rangée à droite. Un WrapPanel les fait passer à la ligne.
    /// </summary>
    [Fact]
    public void A_row_of_several_buttons_can_wrap()
    {
        var offenders = XamlFiles()
            .SelectMany(f => XDocument.Load(f).Descendants()
                .Where(e => e.Name.LocalName == "StackPanel" && Attribute(e, "Orientation") == "Horizontal")
                .Where(e => e.Elements().Count(c => c.Name.LocalName == "Button" && Attribute(c, "Content") is { Length: > 1 }) > 2)
                .Select(e => $"{Path.GetFileName(f)} : {Attribute(e.Elements().First(c => c.Name.LocalName == "Button"), "Content")}"))
            .ToList();

        Assert.True(offenders.Count == 0, "Rangées de boutons qui ne passent pas à la ligne : " + string.Join(", ", offenders));
    }

    [Fact]
    public void A_label_never_leaves_its_list()
    {
        // Dans une rangée qui passe à la ligne, une étiquette pouvait rester seule au bout de la première, sa liste au début de la suivante.
        var offenders = XamlFiles()
            .SelectMany(f => XDocument.Load(f).Descendants().Where(e => e.Name.LocalName == "WrapPanel").SelectMany(p => p.Elements().Zip(p.Elements().Skip(1)))
                .Where(pair => pair.First.Name.LocalName == "TextBlock" && pair.Second.Name.LocalName is "ComboBox" or "TextBox")
                .Select(pair => $"{Path.GetFileName(f)} : {Attribute(pair.First, "Text")}"))
            .ToList();

        Assert.True(offenders.Count == 0, "Étiquettes à grouper avec leur liste : " + string.Join(", ", offenders));
    }

    [Fact]
    public void A_tall_window_fits_the_screen_before_it_opens()
    {
        // 1080p : 672 de haut utile à 150 %, 492 à 200 %. La fenêtre de surveillance règle elle-même sa place et sa hauteur.
        var offenders = XamlFiles()
            .Where(f => WindowHeight().Match(File.ReadAllText(f)) is { Success: true } m && int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) > 480)
            .Where(f => Path.GetFileName(f) != "MonitorWindow.xaml" && !FitsBeforeOpening().IsMatch(File.ReadAllText(f + ".cs")))
            .Select(Path.GetFileName)
            .ToList();

        Assert.True(offenders.Count == 0, "Fenêtres qui peuvent dépasser de l'écran : " + string.Join(", ", offenders));

        // Celle-ci se règle sur son contenu : pas de hauteur fixe à lire.
        Assert.Matches(FitsBeforeOpening(), File.ReadAllText(Path.Combine(AppFolder(), "Views", "DisclaimerWindow.xaml.cs")));
        Assert.Matches(FitsBeforeOpening(), File.ReadAllText(Path.Combine(AppFolder(), "Views", "LaptopChoiceWindow.xaml.cs")));
        Assert.Contains("Controls.ScreenFit.Apply(this);", File.ReadAllText(Path.Combine(AppFolder(), "Views", "MausDialog.cs")), StringComparison.Ordinal);
        foreach (var dialog in Directory.EnumerateFiles(Path.Combine(AppFolder(), "Views"), "*.cs").Select(File.ReadAllText).Where(code => code.Contains(" : MausDialog", StringComparison.Ordinal)))
        {
            // Le contenu passe par « Fill », qui garde les boutons à l'écran.
            Assert.Matches(@"\bFill\(", dialog);
            Assert.DoesNotMatch(@"\bContent = panel;", dialog);
        }

        foreach (var question in new[] { "QuestionWindow.cs", "EngineConfirmationWindow.cs" })
        {
            Assert.Contains("MaxHeight = Controls.ScreenFit.TextHeight(", File.ReadAllText(Path.Combine(AppFolder(), "Views", question)), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Long_options_wrap_and_big_scores_shrink_instead_of_being_cut()
    {
        // Le texte donné tel quel à une case à cocher ne passe jamais à la ligne.
        var boxes = Document("SettingsWindow.xaml").Descendants().Where(e => e.Name.LocalName == "CheckBox").ToList();
        Assert.Equal(4, boxes.Count);
        Assert.All(boxes, box =>
        {
            Assert.Null(Attribute(box, "Content"));
            Assert.Equal("Wrap", Attribute(Assert.Single(box.Elements()), "TextWrapping"));
        });

        foreach (var score in new[] { "BenchmarkOverall", "BenchmarkGpu", "BenchmarkCpu", "BenchmarkRayTracing" })
        {
            var box = Element("MainWindow.xaml", e => Attribute(e, "Motion.RollingText") == $"{{Binding Workshop.{score}, Mode=OneWay}}").Parent!;
            Assert.Equal("Viewbox", box.Name.LocalName);
            Assert.Equal("DownOnly", Attribute(box, "StretchDirection"));
        }
    }

    [Fact]
    public void Every_button_and_every_tab_takes_a_style_of_the_theme()
    {
        // Sans style, l'apparence est celle du thème de Windows : presque carrée, et l'onglet choisi se confond avec les autres.
        var offenders = XamlFiles()
            .SelectMany(f => XDocument.Load(f).Descendants().Where(e => e.Name.LocalName is "Button" or "TabItem")
                .Where(e => Attribute(e, "Style") is null && Attribute(e, "Visibility") != "Collapsed" && !e.Elements().Any(c => c.Name.LocalName == e.Name.LocalName + ".Style"))
                .Select(e => $"{Path.GetFileName(f)} : {Attribute(e, "Content") ?? Attribute(e, "Header")}"))
            .ToList();

        // La question du moteur administrateur garde des boutons sans mise en avant, exprès.
        offenders.AddRange(Directory.EnumerateFiles(Path.Combine(AppFolder(), "Views"), "*.cs").Where(f => Path.GetFileName(f) != "EngineConfirmationWindow.cs")
            .SelectMany(f =>
            {
                var code = File.ReadAllText(f);
                return NewButton().Matches(code)
                    .Where(m => !m.Value.Contains("Style = ", StringComparison.Ordinal) && !code.Contains(m.Groups[1].Value + ".SetResourceReference(StyleProperty, ", StringComparison.Ordinal))
                    .Select(m => $"{Path.GetFileName(f)} : {m.Groups[1].Value}");
            }));

        Assert.True(offenders.Count == 0, "Sans style : " + string.Join(" | ", offenders));
    }

    [GeneratedRegex(@"var (\w+) = new Button\b.*")]
    private static partial Regex NewButton();

    [Fact]
    public void No_text_and_no_curve_takes_the_dark_blue_or_red_of_the_logo()
    {
        // Ces deux couleurs ne changent pas avec le thème : sur une carte sombre, elles se confondent avec le fond.
        var offenders = XamlFiles()
            .SelectMany(f => XDocument.Load(f).Descendants().Select(e => (File: Path.GetFileName(f), Element: e.Name.LocalName, Color: e.Name.LocalName == "Sparkline" ? Attribute(e, "Stroke") : e.Name.LocalName == "TextBlock" ? Attribute(e, "Foreground") : null)))
            .Where(x => x.Color is "{StaticResource MausRed}" or "{StaticResource MausBlue}" or "{Binding Stroke}")
            .ToList();

        Assert.True(offenders.Count == 0, "Couleurs du logo sur un texte ou une courbe : " + string.Join(", ", offenders));

        // Une icône est un texte aussi, coloré par un convertisseur ; une barre de mesure est un rectangle posé sur la carte.
        var drawn = XamlFiles()
            .SelectMany(f => XDocument.Load(f).Descendants().Select(e => (File: Path.GetFileName(f), Element: e.Name.LocalName, Color: e.Name.LocalName switch
            {
                "TextBlock" => Attribute(e, "Foreground"),
                "Rectangle" => Attribute(e, "Fill"),
                _ => null,
            })))
            .Where(x => x.Color is not null && (x.Color.Contains("StatusToBrush", StringComparison.Ordinal) || x.Color.Contains("LetterToBrush", StringComparison.Ordinal)
                || (x.Element == "Rectangle" && Regex.IsMatch(x.Color, @"\bMaus(Blue|Red)\b"))))
            .ToList();

        Assert.True(drawn.Count == 0, "Couleurs du logo sur une icône ou une barre : " + string.Join(", ", drawn));
    }

    [Fact]
    public void A_secondary_button_does_not_take_the_grey_of_its_card()
    {
        // Le fond par défaut du bouton est celui de la carte grise : sans un autre fond, il se lit comme du texte en gras.
        static bool IsGreyCard(XElement e) => Attribute(e, "Style") == "{StaticResource SoftCard}" && Attribute(e, "Background") is null or "{DynamicResource PastelGrey}";
        static bool HasItsOwnBackground(XElement e) => Attribute(e, "Style") == "{StaticResource SoftCard}" || Attribute(e, "Background") is not null;

        var offenders = XamlFiles()
            .SelectMany(f => XDocument.Load(f).Descendants()
                .Where(e => Attribute(e, "Style") == "{StaticResource SoftButton}" && Attribute(e, "Background") is null
                    && e.Ancestors().FirstOrDefault(HasItsOwnBackground) is { } card && IsGreyCard(card))
                .Select(e => $"{Path.GetFileName(f)} : {Attribute(e, "Content")}"))
            .ToList();

        Assert.True(offenders.Count == 0, "Boutons gris sur une carte grise : " + string.Join(" | ", offenders));
    }

    [Theory]
    [InlineData("Maus.xaml")]
    [InlineData("SimpleHome.xaml")]
    public void A_main_button_keeps_an_outline_while_it_is_greyed(string file)
    {
        var template = Element(file, e => e.Name.LocalName == "ControlTemplate" && e.Descendants().Any(d => Attribute(d, "Name") == "Sheen"));
        var greyed = template.Descendants().Single(e => e.Name.LocalName == "Trigger" && Attribute(e, "Property") == "IsEnabled" && Attribute(e, "Value") == "False");

        Assert.Contains(greyed.Elements(), s => Attribute(s, "Property") == "BorderBrush" && Attribute(s, "Value") == "{DynamicResource PastelGreyStroke}");
        Assert.Contains(greyed.Elements(), s => Attribute(s, "Property") == "BorderThickness" && Attribute(s, "Value") == "1");
    }

    [Theory]
    [InlineData("WifiSeries", "HasWifiCurve")]
    [InlineData("ScoreSeries", "HasScoreCurve")]
    [InlineData("BenchmarkTrend", "HasBenchmarkCurve")]
    public void An_empty_curve_takes_no_room(string values, string shown)
    {
        var curve = Element("MainWindow.xaml", e => e.Name.LocalName == "Sparkline" && Attribute(e, "Values") == $"{{Binding Workshop.{values}, Mode=OneWay}}");

        Assert.Contains(new[] { curve, curve.Parent! }, e => Attribute(e, "Visibility")?.StartsWith($"{{Binding Workshop.{shown},", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void A_button_beside_a_text_keeps_its_own_height()
    {
        var stretched = Elements("MonitorWindow.xaml")
            .Where(e => e.Name.LocalName == "Button" && Attribute(e, "DockPanel.Dock") == "Right" && Attribute(e, "VerticalAlignment") is null)
            .Select(e => Attribute(e, "Content"));

        Assert.Empty(stretched);
    }

    [Fact]
    public void The_legend_of_a_gauge_is_shown_with_its_numbers_beside_their_unit() =>
        Assert.DoesNotContain("Gauge.Legend}", File.ReadAllText(Path.Combine(AppFolder(), "MainWindow.xaml")), StringComparison.Ordinal);

    [Fact]
    public void A_core_chip_takes_its_background_and_its_text_from_the_same_tone()
    {
        var chip = Element("MainWindow.xaml", e => e.Name.LocalName == "DataTemplate" && Attribute(e, "DataType") == "{x:Type ws:CoreChipViewModel}").Elements().Single();

        Assert.Equal("{Binding Tone, Converter={StaticResource Pastel}}", Attribute(chip, "Background"));
        Assert.Equal("{Binding Tone, Converter={StaticResource Pastel}, ConverterParameter=Ink}", Attribute(chip.Elements().Single(), "Foreground"));
    }

    [Fact]
    public void A_colour_that_follows_the_theme_is_never_read_once_for_all()
    {
        // Ces ressources sont remplacées quand le thème ou la couleur change : « StaticResource » garderait celle du chargement.
        var offenders = XamlFiles()
            .SelectMany(f => StaticResource().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Key: m.Groups[1].Value)))
            .Where(x => ThemedColour().IsMatch(x.Key))
            .ToList();

        Assert.True(offenders.Count == 0, "Couleurs du thème lues une seule fois : " + string.Join(", ", offenders));
    }

    /// <summary>Clés réécrites par AppearanceManager et Pastel.Apply (« Pastel » seul est le convertisseur, qui ne change pas).</summary>
    [GeneratedRegex(@"^(MausAccent\w*|MausSidebarTint|MausDisabledText|OnAccentText|Pastel\w+)$")]
    private static partial Regex ThemedColour();

    [Fact]
    public void Copying_from_the_benchmark_answers_next_to_the_button()
    {
        var overlay = Document("BenchmarkOverlay.xaml");
        Assert.Contains(overlay.Descendants(), e => Attribute(e, "Text") == "{Binding Workshop.BenchmarkStatus, Mode=OneWay}");
        foreach (var file in new[] { "BenchmarkOverlay.xaml", "MainWindow.xaml" })
        {
            Assert.Contains(Elements(file), e => Attribute(e, "Text") == "{Binding Workshop.BenchmarkImageStatus, Mode=OneWay}");
        }

        // L'image s'ouvre en grand sans la réponse d'une copie d'avant.
        Assert.Matches(@"ClearBenchmarkImageStatus\(\);\s+BenchmarkOverlay\.ShowPicture\(", File.ReadAllText(Path.Combine(AppFolder(), "MainWindow.xaml.cs")));
    }

    private static XDocument Document(string file) => XDocument.Load(XamlFiles().Single(f => Path.GetFileName(f) == file));

    private static XElement Element(string file, Func<XElement, bool> wanted) => Elements(file).Single(wanted);

    /// <summary>« MainWindow.xaml » vaut pour la fenêtre et les pages qui en seraient sorties (<see cref="MainWindowPages"/>).</summary>
    private static IEnumerable<XElement> Elements(string file) =>
        file == "MainWindow.xaml" ? MainWindowPages.Files().SelectMany(f => XDocument.Load(f).Descendants()) : Document(file).Descendants();

    private static string? Attribute(XElement element, string name) => element.Attributes().SingleOrDefault(a => a.Name.LocalName == name)?.Value;

    [GeneratedRegex(@"^<Window\b[^>]*?\sHeight=""(\d+)""", RegexOptions.Singleline)]
    private static partial Regex WindowHeight();

    [GeneratedRegex(@"InitializeComponent\(\);\s+Controls\.ScreenFit\.Apply\(this\);")]
    private static partial Regex FitsBeforeOpening();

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

    [GeneratedRegex(@"FontStyle\s*=\s*""Italic""|Property=""FontStyle""\s+Value=""Italic""")]
    private static partial Regex ItalicAttribute();

    [GeneratedRegex(@"x:Key=""(FontSize\w+)"">(\d+(?:\.\d+)?)</sys:Double>")]
    private static partial Regex FontSizeKey();

    [GeneratedRegex(@"x:Key=""ReadingCardWidth"">(\d+(?:\.\d+)?)</sys:Double>")]
    private static partial Regex ReadingCardWidth();

    [GeneratedRegex(@"<DataTemplate x:Key=""(ChangeCard|FindingCard)""[^>]*>\s*<(?:Grid|Border)\b[^>]*>", RegexOptions.Singleline)]
    private static partial Regex CardRoot();

    [GeneratedRegex(@"<TextBlock Text=""\{Binding Title\}""[^>]*>", RegexOptions.Singleline)]
    private static partial Regex TitleText();

    [GeneratedRegex(@"<(?:Button|Expander)(?![.\w])[^>]*>", RegexOptions.Singleline)]
    private static partial Regex ButtonTag();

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

    /// <summary>Contenu qui donne son nom au contrôle : du texte, ou un seul bloc de texte.</summary>
    [GeneratedRegex(@"^\s*(?:[^<\s]|<(?:TextBlock|AccessText)\b)")]
    private static partial Regex OwnText();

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
