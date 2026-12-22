using System.Globalization;
using System.Text.RegularExpressions;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Benchmark;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>Une pièce sur l'image à partager : sa lettre (la même que dans « Mon PC »), son nom et ce qui a été lu.</summary>
public sealed record ShareCardLine(string Letter, string Label, string Value);

/// <summary>Un score par appareil, sous le score principal du benchmark.</summary>
public sealed record ShareCardPart(string Label, string Points);

/// <summary>Le score du benchmark sur l'image : le chiffre, ce qu'il compte, sa date, sa résolution, son interface et les scores par appareil.</summary>
public sealed record ShareCardScore(string Title, string Points, string Caption, string Details, IReadOnlyList<ShareCardPart> Parts);

/// <summary>Score de santé d'un audit gardé sur le PC.</summary>
public sealed record ShareCardHealth(int Score, DateTimeOffset At, bool Partial);

/// <summary>Le score de santé tel qu'il est écrit sur l'image, toujours avec ce qu'il veut dire.</summary>
public sealed record ShareCardHealthText(string Label, string Value, string Meaning);

/// <summary>Ce que MAUS a sous la main pour l'image, sans rien lire de plus dans Windows ni demander au moteur.</summary>
public sealed record ShareCardSource
{
    /// <summary>Fiche « Mon PC » déjà lue, ou <c>null</c> si elle ne l'a pas été.</summary>
    public HardwareInventory? Inventory { get; init; }

    public WindowsInfo? Windows { get; init; }

    /// <summary>Passes du benchmark gardées sur le PC, de la plus ancienne à la plus récente.</summary>
    public IReadOnlyList<BenchmarkReport> Benchmarks { get; init; } = [];

    /// <summary>Dernier score de santé gardé, ou <c>null</c>.</summary>
    public ShareCardHealth? Health { get; init; }
}

/// <summary>Le contenu de l'image, et les phrases de l'aperçu qui ne sont pas sur l'image.</summary>
public sealed record ShareCardContent(
    string Title,
    IReadOnlyList<ShareCardLine> Hardware,
    ShareCardScore? Score,
    ShareCardHealthText? Health,
    string Brand,
    string Address,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Removed)
{
    /// <summary>Tout ce qui est écrit sur l'image, et rien d'autre (les notes de l'aperçu n'y sont pas).</summary>
    public IReadOnlyList<string> ImageTexts
    {
        get
        {
            var texts = new List<string> { Title };
            texts.AddRange(Hardware.SelectMany(l => new[] { l.Label, l.Value }));
            if (Score is { } score)
            {
                texts.AddRange([score.Title, score.Points, score.Caption, score.Details]);
                texts.AddRange(score.Parts.SelectMany(p => new[] { p.Label, p.Points }));
            }

            if (Health is { } health)
            {
                texts.AddRange([health.Label, health.Value, health.Meaning]);
            }

            texts.AddRange([Brand, Address]);
            return texts;
        }
    }
}

/// <summary>
/// Image à partager (0.8.8) : le PC (processeur, carte graphique, mémoire, Windows), le dernier score du benchmark s'il y en a un,
/// le score de santé seulement si l'utilisateur le demande, et le nom de MAUS avec l'adresse de sa page du Store, en texte.
/// Rien de privé : seulement des noms de pièces, passés par <see cref="PrivacyFilter"/> par précaution ; aucun classement, aucune
/// comparaison avec d'autres PC. MAUS n'envoie rien : l'utilisateur enregistre ou copie l'image, et la partage où il veut.
/// </summary>
public static partial class ShareCard
{
    /// <summary>Taille courante des aperçus de liens (Open Graph) : 1200 × 630 pixels.</summary>
    public const int Width = 1200;

    public const int Height = 630;

    /// <summary>Au plus deux cartes graphiques sur l'image (une intégrée et une dédiée, le plus souvent).</summary>
    private const int MostGpus = 2;

    private const int LongestName = 80;

    /// <param name="privacy">Filtre de la session : il masque un nom d'utilisateur, de PC ou de domaine glissé dans un nom de pièce.</param>
    /// <param name="withHealth">L'utilisateur a coché la case du score de santé (par défaut non).</param>
    public static ShareCardContent Build(ShareCardSource source, PrivacyFilter privacy, bool withHealth)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(privacy);

        var notes = new List<string>();
        var shown = Shown(source.Benchmarks, source.Inventory);

        // Sans la fiche « Mon PC », les noms viennent de la passe du benchmark : la même pièce, lue au moment de la passe.
        var named = shown ?? (source.Benchmarks.Count > 0 ? source.Benchmarks[^1] : null);
        var hardware = new List<ShareCardLine>();
        if ((Clean(source.Inventory?.Cpu.Name) ?? Clean(named?.Cpu)) is { } cpu)
        {
            hardware.Add(new("P", T("Processeur"), privacy.Mask(cpu)));
        }

        if ((Gpus(source.Inventory) ?? Clean(named?.Gpu)) is { } gpu)
        {
            hardware.Add(new("G", T("Carte graphique"), privacy.Mask(gpu)));
        }

        if (Memory(source.Inventory) is { } memory)
        {
            hardware.Add(new("R", T("Mémoire"), privacy.Mask(memory)));
        }
        else if (source.Inventory is null)
        {
            notes.Add(T("La mémoire n'est pas sur l'image : ouvrez une fois Atelier > Mon PC, puis recréez l'image."));
        }

        if (source.Windows is { } windows && Clean($"{windows.ProductName} {windows.DisplayVersion}") is { } name)
        {
            hardware.Add(new("W", "Windows", privacy.Mask(name)));
        }

        var score = shown is null ? null : ScoreOf(shown, privacy);
        notes.AddRange(BenchmarkNotes(source.Benchmarks, shown));

        ShareCardHealthText? health = null;
        if (withHealth && source.Health is { } kept)
        {
            health = HealthOf(kept);
        }
        else if (withHealth)
        {
            notes.Add(T("Aucun score de santé gardé sur ce PC : l'image n'en montre pas."));
        }

        notes.Add(T("Sur l'image : seulement les pièces, Windows et les scores ci-dessus. Ni nom d'utilisateur, ni nom du PC, ni numéro de série, ni adresse MAC, ni domaine."));
        if (privacy.Removed.Count > 0)
        {
            notes.Add(T("Masqué par précaution : {0}.", string.Join(", ", privacy.Removed)));
        }

        return new(T("Mon PC"), hardware, score, health, T("MAUS — gratuit et libre"), ProjectLinks.StorePageShort, notes, [.. privacy.Removed]);
    }

    /// <summary>
    /// La passe montrée : la dernière passe complète de l'édition actuelle du benchmark. Une passe arrêtée avant la fin n'a qu'un
    /// score partiel, et les points d'une édition précédente ne se comparent pas aux points actuels : ni l'une ni l'autre ne va sur
    /// une image faite pour circuler. Avec la fiche « Mon PC », les pièces mesurées doivent aussi porter le nom de celles de l'image.
    /// </summary>
    internal static BenchmarkReport? Shown(IReadOnlyList<BenchmarkReport> runs, HardwareInventory? inventory) =>
        runs.LastOrDefault(r => IsShareable(r) && IsFromThisPc(r, inventory));

    private static bool IsShareable(BenchmarkReport run) =>
        run.Completed && MainPoints(run) > 0 && BenchmarkScoring.EditionOf(run) == BenchmarkScoring.CurrentEdition;

    /// <summary>
    /// Chaque pièce mesurée par la passe porte un nom de la fiche. Une pièce que la passe n'a pas mesurée ne compte pas (passe
    /// « Processeur seul » ou « Carte graphique seule »), et un nom qui n'a pas été lu n'écarte rien.
    /// </summary>
    private static bool IsFromThisPc(BenchmarkReport run, HardwareInventory? inventory)
    {
        var gpuMeasured = run.GpuScore > 0 || run.RayTracingScore > 0;
        return (!gpuMeasured || Matches(run.Gpu, (inventory?.Gpus ?? []).Select(g => g.Info.Name).Where(n => !IsWindowsAdapter(n))))
            && (run.CpuScore <= 0 || Matches(run.Cpu, [inventory?.Cpu.Name]));
    }

    private static bool Matches(string? measured, IEnumerable<string?> read)
    {
        // Textes écrits à la place d'un nom qui n'a pas pu être lu (HardwareProfileBuilder, HardwareInventory, BenchmarkRunner).
        string[] unread = [T("GPU inconnu"), T("Processeur inconnu"), T("Processeur")];
        string? Known(string? name) => unread.Contains(name?.Trim(), StringComparer.Ordinal) ? null : PartName(name);

        var names = read.Select(Known).OfType<string>().ToList();
        return names.Count == 0 || Known(measured) is not { } part || names.Contains(part, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Adaptateur d'affichage de Windows, sans le pilote de la vraie carte : « Microsoft Basic Display Adapter », ou le même nom traduit,
    /// où « Microsoft » peut venir à la fin.
    /// </summary>
    private static bool IsWindowsAdapter(string? name) => name?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Nom à comparer : sans « (R) », sans espaces en trop ni marque au début (DirectX et Windows ne l'écrivent pas toujours). Le reste
    /// doit être égal : « RTX 3080 » et « RTX 3080 Ti » sont deux cartes.
    /// </summary>
    private static string? PartName(string? name) => Clean(name) is { } clean && Maker().Replace(clean, "") is { Length: > 0 } part ? part : null;

    /// <summary>Même pièce : noms entiers égaux une fois nettoyés (<see cref="PartName"/>) ; un nom vide ne désigne aucune pièce.</summary>
    internal static bool SamePart(string? a, string? b) => PartName(a) is { } part && part.Equals(PartName(b), StringComparison.OrdinalIgnoreCase);

    private static double MainPoints(BenchmarkReport run) => run.OverallScore > 0 ? run.OverallScore : Math.Max(run.GpuScore, run.CpuScore);

    private static IEnumerable<string> BenchmarkNotes(IReadOnlyList<BenchmarkReport> runs, BenchmarkReport? shown)
    {
        if (runs.Count == 0)
        {
            yield return T("Pas encore de score du benchmark : l'image montre seulement le PC.");
        }
        else if (shown is null && runs.Any(IsShareable))
        {
            yield return T("Le nom de la carte graphique ou du processeur n'est plus celui de la passe gardée : l'image ne montre pas de score. Relancez le benchmark pour en avoir un.");
        }
        else if (shown is null)
        {
            yield return T("Aucune passe complète de la version actuelle du benchmark : l'image ne montre pas de score.");
        }
        else if (!ReferenceEquals(shown, runs[^1]) && IsShareable(runs[^1]))
        {
            yield return T("La dernière passe n'est pas sur l'image (sa carte graphique ou son processeur n'a pas le même nom que sur ce PC) : l'image montre la passe complète du {0:d}.", shown.Date.LocalDateTime);
        }
        else if (!ReferenceEquals(shown, runs[^1]))
        {
            yield return T("La dernière passe n'est pas sur l'image (incomplète, ou faite avec une version précédente du benchmark) : l'image montre la passe complète du {0:d}.", shown.Date.LocalDateTime);
        }
    }

    private static ShareCardScore ScoreOf(BenchmarkReport run, PrivacyFilter privacy)
    {
        string caption;
        if (run.OverallScore > 0)
        {
            caption = T("points · score combiné");
        }
        else if (run.GpuScore >= run.CpuScore)
        {
            caption = T("points · carte graphique seule");
        }
        else
        {
            caption = T("points · processeur seul");
        }

        var parts = new List<ShareCardPart>();
        if (run.OverallScore > 0 && run.GpuScore > 0 && run.CpuScore > 0)
        {
            parts.Add(new(T("Carte graphique"), BenchmarkTexts.Points(run.GpuScore)));
            parts.Add(new(T("Processeur"), BenchmarkTexts.Points(run.CpuScore)));
        }

        if (run.RayTracingScore > 0)
        {
            parts.Add(new(T("Lancer de rayons (score à part)"), BenchmarkTexts.Points(run.RayTracingScore)));
        }

        var details = string.Join(" · ", new[] { run.Date.ToLocalTime().ToString("d", Culture), Clean(run.RenderResolution), Clean(BenchmarkTexts.Api(run.Api)) }.Where(s => !string.IsNullOrEmpty(s)));
        return new("MAUS Benchmark", BenchmarkTexts.Points(MainPoints(run)), caption, privacy.Mask(details), parts);
    }

    private static ShareCardHealthText HealthOf(ShareCardHealth health)
    {
        var score = Math.Clamp(health.Score, 0, 100);
        var label = health.Partial
            ? T("Score de santé · audit partiel du {0:d}", health.At.LocalDateTime)
            : T("Score de santé · audit du {0:d}", health.At.LocalDateTime);
        return new(label, T("{0} sur 100", score), T("L'état de Windows et de ses réglages selon l'audit de MAUS ; ce n'est pas une mesure de vitesse."));
    }

    /// <summary>Les cartes graphiques de « Mon PC » : la dédiée d'abord, sans les adaptateurs d'affichage de Windows.</summary>
    private static string? Gpus(HardwareInventory? inventory)
    {
        var names = (inventory?.Gpus ?? [])
            .OrderBy(g => g.Info.IsIntegrated)
            .Select(g => Clean(g.Info.Name))
            .OfType<string>()
            .Where(n => !IsWindowsAdapter(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MostGpus)
            .ToList();
        return names.Count > 0 ? string.Join(" + ", names) : null;
    }

    /// <summary>
    /// Capacité totale, type et vitesse appliquée, lus par Windows dans le BIOS (SMBIOS). Ce qui n'est pas lu, ou pas pareil sur
    /// toutes les barrettes (type), n'est pas écrit ; la vitesse est la plus basse lue, jamais une vitesse annoncée par la barrette.
    /// </summary>
    private static string? Memory(HardwareInventory? inventory)
    {
        var modules = inventory?.Memory ?? [];
        var total = modules.Sum(m => Math.Max(0, m.CapacityBytes));
        if (total <= 0)
        {
            return null;
        }

        var parts = new List<string> { T("{0:0.#} Go", total / 1073741824.0) };
        var generations = modules.Select(m => m.Generation).Distinct().ToList();
        if (generations.Count == 1 && generations[0] is > 0 and var generation)
        {
            parts.Add("DDR" + generation.ToString(CultureInfo.InvariantCulture));
        }

        var speeds = modules.Where(m => m.ConfiguredSpeedMts is > 0).Select(m => m.ConfiguredSpeedMts!.Value).ToList();
        if (speeds.Count > 0)
        {
            parts.Add(T("{0} MT/s appliqués", speeds.Min()));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Nom affichable : sans « (R) », « (TM) », ni ce qui ne s'affiche pas, et pas trop long ; <c>null</c> s'il ne reste rien.</summary>
    internal static string? Clean(string? name)
    {
        if (name is null)
        {
            return null;
        }

        var text = Spaces().Replace(Trademarks().Replace(StoredValues.Text(name, 4 * LongestName), " "), " ").Trim();
        text = StoredValues.Text(text, LongestName).Trim();
        return text.Length > 0 ? text : null;
    }

    [GeneratedRegex(@"\((?:R|TM)\)|®|™", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Trademarks();

    [GeneratedRegex(@"^(?:NVIDIA|AMD|Intel) ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Maker();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();
}
