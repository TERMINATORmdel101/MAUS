using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Maus.Core.Hardware;
using Maus.Core.Localization;
using Maus.Core.Platform;
using Maus.Core.Preferences;

namespace Maus.App.Pages.Tests;

/// <summary>Ce qui est demandé par les variables d'environnement. Mode d'emploi : <c>docs/guides/images-des-pages.md</c>.</summary>
/// <param name="Folder">Dossier où ranger les images et <c>controles.txt</c>.</param>
/// <param name="Size">Taille de la fenêtre principale, sans sa barre de titre.</param>
internal sealed record PageImageRequest(string Folder, string Language, ThemeChoice Theme, Size Size)
{
    public const string FolderVariable = "MAUS_PAGES_IMAGES";
    public const string LanguageVariable = "MAUS_PAGES_LANGUE";
    public const string ThemeVariable = "MAUS_PAGES_THEME";
    public const string SizeVariable = "MAUS_PAGES_TAILLE";

    /// <summary><c>null</c> sans dossier : aucune image n'est demandée, et l'essai s'arrête là.</summary>
    /// <exception cref="ArgumentException">Une variable a une valeur que l'outil ne connaît pas : rien n'est fait à moitié.</exception>
    public static PageImageRequest? Read(Func<string, string?> variable)
    {
        if (variable(FolderVariable) is not { Length: > 0 } folder)
        {
            return null;
        }

        if (!Path.IsPathFullyQualified(folder))
        {
            throw new ArgumentException($"{FolderVariable} : donner le chemin complet du dossier, « {folder} » n'en est pas un.");
        }

        string Given(string name, string otherwise) => variable(name) is { Length: > 0 } value ? value : otherwise;
        var language = Given(LanguageVariable, "fr");
        if (!Texts.Languages.Any(l => l.Code == language))
        {
            throw new ArgumentException($"{LanguageVariable} : « {language} » n'est pas une langue de MAUS. Choix : {string.Join(", ", Texts.Languages.Select(l => l.Code))}.");
        }

        var theme = Given(ThemeVariable, "sombre");
        var size = Regex.Match(Given(SizeVariable, "1240x820"), @"^(\d{3,4})x(\d{3,4})$");
        if (!size.Success)
        {
            throw new ArgumentException($"{SizeVariable} : écrire largeur x hauteur en points, comme 1240x820.");
        }

        return new PageImageRequest(
            folder,
            language,
            theme switch
            {
                "sombre" => ThemeChoice.Dark,
                "clair" => ThemeChoice.Light,
                _ => throw new ArgumentException($"{ThemeVariable} : écrire sombre ou clair, pas « {theme} »."),
            },
            new Size(int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(size.Groups[2].Value, CultureInfo.InvariantCulture)));
    }
}

/// <summary>
/// Dessine des pages déjà mesurées et placées dans des fichiers PNG, sans fenêtre ni carte graphique, et note les remarques de
/// <see cref="PageChecks"/>. Une page qui montre un mot de ce PC (<paramref name="ofThisPc"/>) n'est pas dessinée.
/// </summary>
internal sealed class PageImages(string folder, IReadOnlyDictionary<string, string> ofThisPc)
{
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly StringBuilder _remarks = new();
    private byte[] _last = [];

    /// <summary>Pages refusées, avec ce qu'elles montraient de ce PC (la nature du mot, jamais le mot).</summary>
    public List<string> Refused { get; } = [];

    public void Save(string name, FrameworkElement page, Brush background)
    {
        var texts = string.Join('\n', PageChecks.TextsOf(page));
        var shown = ofThisPc.Where(w => Regex.IsMatch(texts, @"(?<!\w)" + Regex.Escape(w.Key) + @"(?!\w)", RegexOptions.IgnoreCase)).Select(w => w.Value).Distinct().ToList();
        if (shown.Count > 0)
        {
            Refused.Add($"{name} : {string.Join(", ", shown)}");
            return;
        }

        var size = new Size(Math.Ceiling(page.ActualWidth + page.Margin.Left + page.Margin.Right), Math.Ceiling(page.ActualHeight + page.Margin.Top + page.Margin.Bottom));
        var behind = new DrawingVisual();
        using (var drawing = behind.RenderOpen())
        {
            drawing.DrawRectangle(background, null, new Rect(size));
        }

        var image = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(behind);
        image.Render(page);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var bytes = new MemoryStream();
        png.Save(bytes);

        // Une partie dépliée plus bas que la fenêtre ne change rien à voir : pas de deuxième image, mais ses textes sont contrôlés.
        if (!_last.AsSpan().SequenceEqual(bytes.ToArray()))
        {
            _last = bytes.ToArray();
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), _last);
        }

        Note(name, page);
    }

    /// <summary>Les remarques de la page. Une remarque déjà faite sur une autre page n'est pas répétée.</summary>
    private void Note(string name, FrameworkElement page)
    {
        foreach (var (kind, detail) in PageChecks.Of(page))
        {
            if (_seen.Add(kind + detail))
            {
                _remarks.AppendLine(CultureInfo.InvariantCulture, $"[{kind}] {name} : {detail}");
            }
        }
    }

    public void WriteRemarks()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "controles.txt"), _remarks.Length == 0 ? "Rien à signaler." + Environment.NewLine : _remarks.ToString());
    }

    /// <summary>Ce qui nomme ce PC, avec sa nature. Lu sans rien modifier, et seulement quand des images sont demandées.</summary>
    public static IReadOnlyDictionary<string, string> WordsOfThisPc()
    {
        var registry = new WindowsRegistryReader();
        return WordsOf(Environment.UserName, Environment.MachineName, WindowsInfo.Read(registry).FullBuild, HardwareProfileBuilder.Build(new WmiCimReader(), registry));
    }

    /// <exception cref="InvalidOperationException">Le nom du processeur manque : Windows n'a pas répondu, et la recherche laisserait passer des noms sans le dire.</exception>
    public static IReadOnlyDictionary<string, string> WordsOf(string account, string machine, string windowsBuild, HardwareProfile hardware)
    {
        if (string.IsNullOrWhiteSpace(hardware.Cpu.Name))
        {
            throw new InvalidOperationException("Windows n'a pas donné le nom du processeur de ce PC : impossible de vérifier que les images ne nomment pas ses composants. Aucune image n'est faite. Relancer la commande.");
        }

        (string Word, string Kind)[] words =
        [
            (account, "nom du compte"),
            (machine, "nom du PC"),
            (windowsBuild, "version de Windows"),
            (hardware.Cpu.Name, "processeur"),
            (hardware.BoardProduct, "carte mère"),
            (hardware.Model, "modèle du PC"),
            .. hardware.Gpus.Select(g => (g.Name, "carte graphique")),
        ];

        // Un nom d'un ou deux caractères se retrouverait dans n'importe quelle phrase.
        var kept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (word, kind) in words.Select(w => (w.Word.Trim(), w.Kind)).Where(w => w.Item1.Length > 2))
        {
            kept.TryAdd(word, kind);
        }

        return kept;
    }
}
