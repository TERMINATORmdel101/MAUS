using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Maus.App.Controls;
using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.App.Views;
using Maus.Core.Engine.Broker;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Benchmark;

namespace Maus.App.Tests;

/// <summary>
/// L'image à partager (0.8.8), rendue hors écran : 1200 × 630, claire ou sombre, avec exactement les textes prévus ; l'aperçu
/// laisse la case du score de santé décochée ; le bouton ne demande rien au moteur. Aucune fenêtre n'est affichée.
/// </summary>
public sealed class ShareCardImageTests
{
    private static readonly DateTimeOffset Day = new(2026, 11, 24, 20, 30, 0, TimeSpan.FromHours(1));

    /// <summary>Un PC d'exemple, inventé : ce ne sont pas les pièces d'un vrai PC d'essai.</summary>
    private static ShareCardSource Fictional(bool withBenchmark = true) => new()
    {
        Inventory = new HardwareInventory(
            new CpuIdentity("Intel(R) Core(TM) i5-13600K", "Intel", null, 14, 20, 3500, null, null, null, [], false, true, false),
            new BoardIdentity(null, null, null, null, null),
            [
                new MemoryModuleInfo("DIMM_A2", 16L << 30, 6400, 6000, null, null, 5, null, null, null),
                new MemoryModuleInfo("DIMM_B2", 16L << 30, 6400, 6000, null, null, 5, null, null, null),
            ],
            [new GpuIdentity(new GpuInfo("AMD Radeon RX 7800 XT", HardwareVendor.Amd, null, null, @"PCI\VEN_1002", false), 16L << 30, null)],
            [],
            []),
        Windows = new WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 7000),
        Benchmarks = withBenchmark
            ?
            [
                new BenchmarkReport
                {
                    Date = Day,
                    Edition = BenchmarkScoring.CurrentEdition,
                    Api = "Direct3D 12",
                    Gpu = "AMD Radeon RX 7800 XT",
                    Cpu = "Intel(R) Core(TM) i5-13600K",
                    RenderResolution = "1920×1080",
                    GpuScore = 13210,
                    CpuScore = 10480,
                    OverallScore = 12378,
                    RayTracingScore = 7020,
                    Completed = true,
                },
            ]
            : [],
        Health = new ShareCardHealth(86, Day.AddDays(-1), Partial: false),
    };

    private static readonly PrivacyFilter Nobody = new(null, null, null);

    /// <summary>Les lettres de M·A·U·S et celles des pièces, comme dans « Mon PC » (S : score de santé).</summary>
    private static readonly string[] Letters = ["M", "A", "U", "S", "P", "G", "R", "W"];

    private static IEnumerable<DependencyObject> Visuals(DependencyObject parent) =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent))
            .Select(i => VisualTreeHelper.GetChild(parent, i))
            .SelectMany(child => (IEnumerable<DependencyObject>)[child, .. Visuals(child)]);

    private static FrameworkElement Laid(ShareCardContent content, bool dark)
    {
        var root = ShareCardImage.Compose(content, dark);
        root.Measure(new Size(ShareCard.Width, ShareCard.Height));
        root.Arrange(new Rect(0, 0, ShareCard.Width, ShareCard.Height));
        root.UpdateLayout();
        return root;
    }

    /// <summary>Luminosité moyenne (0 à 255) d'un carré de 10 pixels, en bas à gauche : le fond de l'image.</summary>
    private static double Background(BitmapSource image)
    {
        var pixels = new byte[10 * 10 * 4];
        image.CopyPixels(new Int32Rect(4, ShareCard.Height - 14, 10, 10), pixels, 10 * 4, 0);
        return pixels.Where((_, i) => i % 4 != 3).Average(b => (double)b);
    }

    [Fact]
    public void The_image_is_1200_by_630_in_the_dark_and_the_light_look() => UiThread.Run(() =>
    {
        var content = ShareCard.Build(Fictional(), Nobody, withHealth: false);

        var dark = ShareCardImage.Render(content, dark: true);
        var light = ShareCardImage.Render(content, dark: false);

        Assert.Equal((1200, 630), (dark.PixelWidth, dark.PixelHeight));
        Assert.Equal((1200, 630), (light.PixelWidth, light.PixelHeight));
        Assert.True(Background(dark) < 60, "fond sombre");
        Assert.True(Background(light) > 200, "fond clair");
        return Task.CompletedTask;
    });

    [Fact]
    public void Every_text_on_the_image_comes_from_the_card_and_every_line_of_the_card_is_on_it() => UiThread.Run(() =>
    {
        var content = ShareCard.Build(Fictional(), Nobody, withHealth: true);

        var visuals = Visuals(Laid(content, dark: true)).ToList();
        var written = visuals.OfType<TextBlock>().Select(t => t.Text).Order(StringComparer.Ordinal).ToList();
        var letters = visuals.OfType<LetterTile>().Select(t => t.Text).ToList();

        Assert.Equal(content.ImageTexts.Order(StringComparer.Ordinal), written);
        Assert.All(letters, l => Assert.Contains(l, Letters));
        Assert.Contains("MAUS — gratuit et libre", written);
        Assert.Contains("apps.microsoft.com/detail/9NXNPZX2LFQF", written);
        Assert.Contains("32 Go · DDR5 · 6000 MT/s appliqués", written);
        Assert.Contains("86 sur 100", written);
        return Task.CompletedTask;
    });

    [Fact]
    public void Without_a_score_the_image_has_no_score_panel() => UiThread.Run(() =>
    {
        var content = ShareCard.Build(Fictional(withBenchmark: false), Nobody, withHealth: false);

        var written = Visuals(Laid(content, dark: false)).OfType<TextBlock>().Select(t => t.Text).ToList();

        Assert.DoesNotContain("MAUS Benchmark", written);
        Assert.DoesNotContain(written, t => t.StartsWith("points", StringComparison.Ordinal));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_png_file_is_a_real_1200_by_630_png() => UiThread.Run(() =>
    {
        var png = ShareCardImage.Png(ShareCardImage.Render(ShareCard.Build(Fictional(), Nobody, false), dark: true));

        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png[..4]);
        using var stream = new MemoryStream(png);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((1200, 630), (frame.PixelWidth, frame.PixelHeight));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_preview_leaves_the_health_score_off_until_ticked() => UiThread.Run(() =>
    {
        // Construite, jamais affichée.
        var window = new ShareCardWindow(Fictional(), dark: false);

        Assert.False(window.HealthBox.IsChecked);
        Assert.True(window.HealthBox.IsEnabled);
        Assert.Null(window.Card.Health);
        Assert.Equal(1200, window.Picture?.PixelWidth);

        window.HealthBox.IsChecked = true;
        window.Refresh();
        Assert.Equal("86 sur 100", window.Card.Health?.Value);

        var none = new ShareCardWindow(Fictional() with { Health = null }, dark: true);
        Assert.False(none.HealthBox.IsEnabled);
        Assert.False(none.HealthBox.IsChecked);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_button_asks_nothing_of_the_engine_and_opens_the_preview_with_the_kept_score() => UiThread.Run(() =>
    {
        // Comme dans TestBench : le moteur d'essai note chaque opération demandée.
        var engine = DispatchProxy.Create<IMausEngine, FakeEngine>();
        EngineHost.Current = engine;
        var opened = new List<ShareCardSource>();
        using var workshop = new WorkshopViewModel((_, _) => true, new MemoryPreferencesStore())
        {
            ShowShareCard = opened.Add,
            HealthForShareCard = () => new ShareCardHealth(77, Day, Partial: true),
        };
        var runs = Fictional().Benchmarks;
        workshop.UseBenchmarkHistory(runs);

        workshop.CreateShareCardCommand.Execute(null);

        var source = Assert.Single(opened);
        Assert.Same(runs, source.Benchmarks);
        Assert.Equal(77, source.Health?.Score);
        Assert.Null(source.Inventory);
        Assert.Empty(((FakeEngine)(object)engine).Calls);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_health_score_offered_is_the_last_kept_one_with_a_score()
    {
        var scored = new AuditSnapshot(Day.AddDays(-2), "26200.7000", 81, [], IsPartial: true);
        var weeklyWithoutRights = new AuditSnapshot(Day, "26200.7000", AuditSnapshot.NoScore, [], Weekly: true);

        Assert.Equal(new ShareCardHealth(81, Day.AddDays(-2), true), MainViewModel.HealthForShareCardOf([scored, weeklyWithoutRights]));
        Assert.Null(MainViewModel.HealthForShareCardOf([weeklyWithoutRights]));
        Assert.Null(MainViewModel.HealthForShareCardOf([]));
    }

    /// <summary>
    /// Images d'exemple pour le porteur, seulement si <c>MAUS_SHARE_CARD_SAMPLES</c> donne un dossier (jamais sur GitHub ni dans le
    /// dépôt) : sombre et claire par défaut, et claire avec le score de santé coché. Un PC inventé, aucune pièce d'un vrai PC.
    /// </summary>
    [Fact]
    public void Sample_images_for_the_owner_when_asked() => UiThread.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("MAUS_SHARE_CARD_SAMPLES") is not { Length: > 0 } folder || !Directory.Exists(folder))
        {
            return Task.CompletedTask;
        }

        File.WriteAllBytes(Path.Combine(folder, "image-a-partager-exemple-sombre.png"), ShareCardImage.Png(ShareCardImage.Render(ShareCard.Build(Fictional(), Nobody, false), dark: true)));
        File.WriteAllBytes(Path.Combine(folder, "image-a-partager-exemple-clair.png"), ShareCardImage.Png(ShareCardImage.Render(ShareCard.Build(Fictional(), Nobody, false), dark: false)));
        File.WriteAllBytes(Path.Combine(folder, "image-a-partager-exemple-clair-avec-sante.png"), ShareCardImage.Png(ShareCardImage.Render(ShareCard.Build(Fictional(), Nobody, true), dark: false)));
        return Task.CompletedTask;
    });
}
