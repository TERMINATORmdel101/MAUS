using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Benchmark;

namespace Maus.Core.Tests.Reporting;

/// <summary>
/// L'image à partager (0.8.8) : le PC, le dernier score complet du benchmark, le score de santé seulement sur demande, le nom de
/// MAUS et l'adresse du Store ; rien qui identifie la personne ou le PC, aucun classement.
/// </summary>
public sealed class ShareCardTests
{
    private static readonly PrivacyFilter Nobody = new(null, null, null);

    private static MemoryModuleInfo Module(int? speed = 6000, int? generation = 5, long gib = 16) =>
        new("DIMM_A2", gib << 30, 6400, speed, "Marque", "REF-0001", generation, 1350, 1100, 1350);

    private static HardwareInventory Inventory(string cpu = "Intel(R) Core(TM) i5-13600K", IReadOnlyList<MemoryModuleInfo>? memory = null, IReadOnlyList<GpuIdentity>? gpus = null) => new(
        new CpuIdentity(cpu, "Intel", null, 14, 20, 3500, null, null, null, [], false, true, false),
        new BoardIdentity("Fabricant", "Carte Z790", "AMI", "1.0", null),
        memory ?? [Module(), Module()],
        gpus ?? [Gpu("AMD Radeon RX 7800 XT", integrated: false)],
        [new DiskIdentity("Disque NVMe 2 To", "NVMe", "SSD", 2_000_000_000_000, "FW-1", 40, 3, 1200)],
        []);

    private static GpuIdentity Gpu(string name, bool integrated) =>
        new(new GpuInfo(name, HardwareVendor.Amd, "32.0", null, @"PCI\VEN_1002", integrated), 16L << 30, null);

    private static readonly WindowsInfo Windows11 = new("Windows 11 Pro", "Professional", "25H2", 26200, 7000);

    private static BenchmarkReport Run(DateTimeOffset date, double overall = 12345, bool completed = true, int? edition = null) => new()
    {
        Date = date,
        Edition = edition ?? BenchmarkScoring.CurrentEdition,
        Api = "Direct3D 12",
        Gpu = "AMD Radeon RX 7800 XT",
        Cpu = "Intel(R) Core(TM) i5-13600K",
        RenderResolution = "1920×1080",
        GpuScore = 13000,
        CpuScore = 10500,
        OverallScore = overall,
        RayTracingScore = 7000,
        Completed = completed,
    };

    private static readonly DateTimeOffset Day = new(2026, 11, 20, 18, 0, 0, TimeSpan.Zero);

    private static Dictionary<string, string> Lines(ShareCardContent card) => card.Hardware.ToDictionary(l => l.Label, l => l.Value, StringComparer.Ordinal);

    [Fact]
    public void The_card_shows_the_processor_the_graphics_card_the_memory_and_windows()
    {
        var card = ShareCard.Build(new ShareCardSource { Inventory = Inventory(), Windows = Windows11 }, Nobody, withHealth: false);
        var lines = Lines(card);

        Assert.Equal("Intel Core i5-13600K", lines["Processeur"]);
        Assert.Equal("AMD Radeon RX 7800 XT", lines["Carte graphique"]);
        Assert.Equal("32 Go · DDR5 · 6000 MT/s appliqués", lines["Mémoire"]);
        Assert.Equal("Windows 11 Pro 25H2", lines["Windows"]);
        Assert.Equal(["P", "G", "R", "W"], card.Hardware.Select(l => l.Letter));
        Assert.Equal("MAUS — gratuit et libre", card.Brand);
        Assert.Equal("apps.microsoft.com/detail/9NXNPZX2LFQF", card.Address);
        Assert.Equal(1200, ShareCard.Width);
        Assert.Equal(630, ShareCard.Height);
    }

    [Fact]
    public void Only_the_parts_are_on_the_card_never_the_board_the_disks_or_a_driver()
    {
        var texts = string.Join("\n", ShareCard.Build(new ShareCardSource { Inventory = Inventory(), Windows = Windows11, Benchmarks = [Run(Day)] }, Nobody, withHealth: false).ImageTexts);

        foreach (var other in new[] { "Carte Z790", "Fabricant", "AMI", "Disque NVMe", "FW-1", "REF-0001", "Marque", "32.0", "26200", "Professional" })
        {
            Assert.DoesNotContain(other, texts, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Nothing_that_identifies_the_person_or_the_pc_reaches_the_card()
    {
        // Un nom glissé dans un nom de pièce (carte renommée, pilote d'un constructeur) : le filtre de confidentialité l'efface.
        var privacy = new PrivacyFilter("camille", "PC-CAMILLE", @"C:\Users\camille", "MAISON");
        var inventory = Inventory(cpu: "Processeur de camille", gpus: [Gpu("Carte PC-CAMILLE S/N: AB12345 00:1A:2B:3C:4D:5E", integrated: false)]);

        var card = ShareCard.Build(new ShareCardSource { Inventory = inventory, Windows = Windows11 with { ProductName = "Windows 11 Pro MAISON" } }, privacy, withHealth: false);
        var texts = string.Join("\n", card.ImageTexts);

        foreach (var secret in new[] { "camille", "PC-CAMILLE", "MAISON", "AB12345", "00:1A:2B:3C:4D:5E" })
        {
            Assert.DoesNotContain(secret, texts, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("nom du PC", card.Removed);
        Assert.Contains("nom d'utilisateur", card.Removed);
        Assert.Contains(card.Notes, n => n.StartsWith("Masqué par précaution", StringComparison.Ordinal));
        Assert.Contains(card.Notes, n => n.Contains("ni numéro de série, ni adresse MAC", StringComparison.Ordinal));
    }

    [Fact]
    public void The_last_complete_score_is_shown_with_its_date_resolution_and_api()
    {
        var card = ShareCard.Build(new ShareCardSource { Benchmarks = [Run(Day.AddDays(-3), overall: 11000), Run(Day)] }, Nobody, withHealth: false);
        var score = Assert.IsType<ShareCardScore>(card.Score);

        Assert.Equal("MAUS Benchmark", score.Title);
        Assert.Equal(BenchmarkTexts.Points(12345), score.Points);
        Assert.Equal("points · score combiné", score.Caption);
        Assert.Equal(Day.ToLocalTime().ToString("d", Maus.Core.Localization.Texts.Culture) + " · 1920×1080 · DirectX 12", score.Details);
        Assert.Equal(["Carte graphique", "Processeur", "Lancer de rayons (score à part)"], score.Parts.Select(p => p.Label));
    }

    [Fact]
    public void A_stopped_or_older_edition_pass_is_never_shared_and_the_preview_says_so()
    {
        var older = Run(Day.AddDays(-5), overall: 9000);
        var stopped = Run(Day, overall: 4000, completed: false);

        var card = ShareCard.Build(new ShareCardSource { Benchmarks = [older, stopped] }, Nobody, withHealth: false);

        Assert.Equal(BenchmarkTexts.Points(9000), card.Score?.Points);
        Assert.Contains(card.Notes, n => n.StartsWith("La dernière passe n'est pas sur l'image", StringComparison.Ordinal));

        var oldEdition = ShareCard.Build(new ShareCardSource { Benchmarks = [Run(Day, edition: BenchmarkScoring.CurrentEdition - 1)] }, Nobody, withHealth: false);
        Assert.Null(oldEdition.Score);
        Assert.Contains(oldEdition.Notes, n => n.StartsWith("Aucune passe complète de la version actuelle", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("AMD Radeon RX 9070 XT", "Intel(R) Core(TM) i5-13600K")]
    [InlineData("AMD Radeon RX 7800", "Intel(R) Core(TM) i5-13600K")]
    [InlineData("AMD Radeon RX 7800 XT", "AMD Ryzen 9 9900X3D 12-Core Processor")]
    public void A_score_measured_on_other_parts_is_not_shown_beside_these_ones_and_the_preview_says_so(string gpu, string cpu)
    {
        var card = ShareCard.Build(new ShareCardSource { Inventory = Inventory(cpu, gpus: [Gpu(gpu, integrated: false)]), Benchmarks = [Run(Day)] }, Nobody, withHealth: false);

        Assert.Null(card.Score);
        Assert.Contains(card.Notes, n => n.StartsWith("Le nom de la carte graphique ou du processeur n'est plus celui de la passe gardée", StringComparison.Ordinal));
        Assert.DoesNotContain(card.Notes, n => n.StartsWith("Aucune passe complète", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("AMD Radeon(TM) RX  7800 XT", "Intel Core i5-13600K ")]
    [InlineData("Radeon RX 7800 XT", "Intel(R)  Core(TM)  i5-13600K")]
    [InlineData("", "")]
    public void The_same_parts_written_differently_or_not_read_keep_their_score(string gpu, string cpu)
    {
        var inventory = Inventory(cpu, gpus: [Gpu("Carte intégrée", integrated: true), Gpu(gpu, integrated: false)]);
        if (gpu.Length == 0)
        {
            inventory = inventory with { Gpus = [] };
        }

        Assert.Equal(BenchmarkTexts.Points(12345), ShareCard.Build(new ShareCardSource { Inventory = inventory, Benchmarks = [Run(Day)] }, Nobody, withHealth: false).Score?.Points);
    }

    [Theory]
    [InlineData("Microsoft Basic Display Adapter", "Intel(R) Core(TM) i5-13600K")]
    [InlineData("Carte vidéo de base Microsoft", "Intel(R) Core(TM) i5-13600K")]
    [InlineData("GPU inconnu", "Processeur inconnu")]
    public void A_name_windows_could_not_give_is_not_another_part(string gpu, string cpu)
    {
        var card = ShareCard.Build(new ShareCardSource { Inventory = Inventory(cpu, gpus: [Gpu(gpu, integrated: false)]), Benchmarks = [Run(Day)] }, Nobody, withHealth: false);

        Assert.Equal(BenchmarkTexts.Points(12345), card.Score?.Points);
        if (gpu.Contains("Microsoft", StringComparison.Ordinal))
        {
            Assert.Equal("AMD Radeon RX 7800 XT", Lines(card)["Carte graphique"]);
        }
    }

    [Theory]
    [InlineData(0, 10500, 0, true, false)] // processeur seul : un changement de carte graphique ne l'écarte pas
    [InlineData(13000, 0, 0, false, true)] // carte graphique seule : un changement de processeur ne l'écarte pas
    [InlineData(0, 10500, 7000, false, false)] // le lancer de rayons mesure aussi la carte
    public void A_part_the_pass_did_not_measure_does_not_hide_its_score(double gpuScore, double cpuScore, double rayTracing, bool shownWithAnotherCard, bool shownWithAnotherProcessor)
    {
        var run = Run(Day, overall: 0) with { GpuScore = gpuScore, CpuScore = cpuScore, RayTracingScore = rayTracing };
        bool Shown(HardwareInventory inventory) => ShareCard.Build(new ShareCardSource { Inventory = inventory, Benchmarks = [run] }, Nobody, withHealth: false).Score is not null;

        Assert.True(Shown(Inventory()));
        Assert.Equal(shownWithAnotherCard, Shown(Inventory(gpus: [Gpu("AMD Radeon RX 9070 XT", integrated: false)])));
        Assert.Equal(shownWithAnotherProcessor, Shown(Inventory("AMD Ryzen 9 9900X3D 12-Core Processor")));
    }

    [Fact]
    public void The_last_pass_made_on_these_parts_is_shown_and_the_preview_says_why_it_is_not_the_latest()
    {
        var elsewhere = Run(Day, overall: 20000) with { Gpu = "AMD Radeon RX 9070 XT" };

        var card = ShareCard.Build(new ShareCardSource { Inventory = Inventory(), Benchmarks = [Run(Day.AddDays(-2)), elsewhere] }, Nobody, withHealth: false);

        Assert.Equal(BenchmarkTexts.Points(12345), card.Score?.Points);
        Assert.Contains(card.Notes, n => n.StartsWith("La dernière passe n'est pas sur l'image (sa carte graphique ou son processeur n'a pas le même nom", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_benchmark_the_card_shows_the_pc_only()
    {
        var card = ShareCard.Build(new ShareCardSource { Inventory = Inventory(), Windows = Windows11 }, Nobody, withHealth: false);

        Assert.Null(card.Score);
        Assert.Contains(card.Notes, n => n.StartsWith("Pas encore de score du benchmark", StringComparison.Ordinal));
    }

    [Fact]
    public void A_graphics_only_pass_says_what_its_points_count()
    {
        var gpuOnly = Run(Day, overall: 0) with { CpuScore = 0, RayTracingScore = 0 };

        var score = ShareCard.Build(new ShareCardSource { Benchmarks = [gpuOnly] }, Nobody, withHealth: false).Score;

        Assert.Equal(BenchmarkTexts.Points(13000), score?.Points);
        Assert.Equal("points · carte graphique seule", score?.Caption);
        Assert.Empty(score!.Parts);
    }

    [Fact]
    public void Without_the_pc_sheet_the_names_come_from_the_benchmark_and_the_memory_is_left_out()
    {
        var card = ShareCard.Build(new ShareCardSource { Windows = Windows11, Benchmarks = [Run(Day)] }, Nobody, withHealth: false);
        var lines = Lines(card);

        Assert.Equal("Intel Core i5-13600K", lines["Processeur"]);
        Assert.Equal("AMD Radeon RX 7800 XT", lines["Carte graphique"]);
        Assert.DoesNotContain("Mémoire", lines.Keys);
        Assert.Contains(card.Notes, n => n.StartsWith("La mémoire n'est pas sur l'image", StringComparison.Ordinal));
    }

    [Fact]
    public void The_health_score_is_only_there_when_ticked_and_always_with_what_it_means()
    {
        var source = new ShareCardSource { Inventory = Inventory(), Health = new ShareCardHealth(82, Day, Partial: false) };

        Assert.Null(ShareCard.Build(source, Nobody, withHealth: false).Health);
        Assert.DoesNotContain(ShareCard.Build(source, Nobody, withHealth: false).ImageTexts, t => t.Contains("82", StringComparison.Ordinal));

        var health = Assert.IsType<ShareCardHealthText>(ShareCard.Build(source, Nobody, withHealth: true).Health);
        Assert.Equal("82 sur 100", health.Value);
        Assert.StartsWith("Score de santé · audit du ", health.Label, StringComparison.Ordinal);
        Assert.Contains("pas une mesure de vitesse", health.Meaning, StringComparison.Ordinal);

        var partial = ShareCard.Build(source with { Health = new ShareCardHealth(70, Day, Partial: true) }, Nobody, withHealth: true).Health;
        Assert.StartsWith("Score de santé · audit partiel du ", partial?.Label, StringComparison.Ordinal);

        var none = ShareCard.Build(source with { Health = null }, Nobody, withHealth: true);
        Assert.Null(none.Health);
        Assert.Contains(none.Notes, n => n.StartsWith("Aucun score de santé gardé", StringComparison.Ordinal));
    }

    [Fact]
    public void No_ranking_and_no_comparison_with_other_pcs()
    {
        var card = ShareCard.Build(new ShareCardSource { Inventory = Inventory(), Windows = Windows11, Benchmarks = [Run(Day)], Health = new ShareCardHealth(82, Day, false) }, Nobody, withHealth: true);
        var texts = string.Join("\n", card.ImageTexts);

        Assert.DoesNotContain("%", texts, StringComparison.Ordinal);
        Assert.DoesNotContain("meilleur", texts, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("classement", texts, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MAUS-BENCH", texts, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_graphics_cards_at_most_the_dedicated_one_first_and_never_a_windows_display_adapter()
    {
        var gpus = new[] { Gpu("AMD Radeon(TM) Graphics", integrated: true), Gpu("Microsoft Basic Display Adapter", integrated: false), Gpu("AMD Radeon RX 7800 XT", integrated: false) };

        var lines = Lines(ShareCard.Build(new ShareCardSource { Inventory = Inventory(gpus: gpus) }, Nobody, withHealth: false));

        Assert.Equal("AMD Radeon RX 7800 XT + AMD Radeon Graphics", lines["Carte graphique"]);
    }

    [Fact]
    public void Memory_says_only_what_was_read()
    {
        var mixed = Inventory(memory: [Module(speed: null, generation: null), Module(speed: 5600, generation: null)]);
        var unknown = Inventory(memory: [Module(speed: null, generation: null)]);

        Assert.Equal("32 Go · 5600 MT/s appliqués", Lines(ShareCard.Build(new ShareCardSource { Inventory = mixed }, Nobody, false))["Mémoire"]);
        Assert.Equal("16 Go", Lines(ShareCard.Build(new ShareCardSource { Inventory = unknown }, Nobody, false))["Mémoire"]);
    }

    [Fact]
    public void The_store_address_is_the_one_of_the_readme()
    {
        Assert.Equal(new Uri("https://apps.microsoft.com/detail/9NXNPZX2LFQF"), ProjectLinks.StorePage);
        Assert.Equal("apps.microsoft.com/detail/9NXNPZX2LFQF", ProjectLinks.StorePageShort);
    }
}
