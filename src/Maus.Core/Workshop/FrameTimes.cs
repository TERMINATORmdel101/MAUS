using System.Globalization;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Bilan des images d'un jeu (toute la mesure, ou ses dernières secondes).</summary>
/// <param name="Application">Programme qui a affiché le plus d'images (le jeu).</param>
/// <param name="AverageFps">Images par seconde en moyenne : nombre d'images divisé par le temps total.</param>
/// <param name="Low1Ms">Plus courte des images du 1 % le plus lent : 1 % des images ont duré au moins autant.</param>
/// <param name="Low01Ms">Même chose pour le 0,1 % le plus lent ; <c>null</c> sous 1 000 images (ce ne serait que la pire image).</param>
/// <param name="GpuBusyShare">
/// Part du temps de chaque image pendant laquelle la carte graphique a travaillé (méthode « GPU Busy » d'Intel PresentMon,
/// colonne msGPUActive) ; <c>null</c> si PresentMon ne la fournit pas.
/// </param>
/// <param name="VSyncShare">Part des images envoyées avec la synchronisation verticale (colonne SyncInterval ≥ 1).</param>
public sealed record FrameSummary(string Application, int Frames, double AverageFps, double Low1Ms, double? Low01Ms, double? GpuBusyShare, double VSyncShare)
{
    /// <summary>
    /// Images par seconde de la dernière seconde seulement (<see cref="FrameTimeLog.CurrentWindow"/>) : le chiffre en direct,
    /// qui suit le jeu sans attendre la moyenne longue ; <c>null</c> s'il n'y a pas eu au moins deux images dans cette seconde.
    /// </summary>
    public double? CurrentFps { get; init; }

    /// <summary>Le chiffre à afficher en grand : celui de la dernière seconde, sinon la moyenne.</summary>
    public double LiveFps => CurrentFps ?? AverageFps;

    /// <summary>
    /// Assez d'images pour le 1 % le plus lent (<see cref="FrameTimeLog.MinimumFrames"/>) : le compteur en direct s'affiche
    /// plus tôt (<see cref="FrameTimeLog.MinimumLiveFrames"/>), mais sur une poignée d'images ce ne serait que la pire.
    /// </summary>
    public bool HasLows => Frames >= FrameTimeLog.MinimumFrames;

    public double Low1Fps => Low1Ms > 0 ? 1000 / Low1Ms : 0;

    public double? Low01Fps => Low01Ms is > 0 ? 1000 / Low01Ms : null;

    public string Describe() => Low01Fps is { } low01
        ? T("{0} : {1:0} images par seconde en moyenne ; 1 % le plus lent : {2:0} images par seconde ; 0,1 % le plus lent : {3:0} ({4} images).", Application, AverageFps, Low1Fps, low01, Frames)
        : T("{0} : {1:0} images par seconde en moyenne ; 1 % le plus lent : {2:0} images par seconde ({3} images).", Application, AverageFps, Low1Fps, Frames);
}

/// <summary>
/// Durées d'image relevées par PresentMon (Intel, licence MIT ; colonnes « Application », « TimeInSeconds »,
/// « msBetweenPresents », « Dropped », « SyncInterval » et « msGPUActive » de sa sortie CSV en mode <c>--v1_metrics</c>,
/// vérifiées le 05/10/2026 avec la version 2.6.0). Les lignes arrivent d'un autre fil : l'ajout et le bilan sont protégés.
/// </summary>
/// <param name="keep">Durée gardée en mémoire (compteur en direct) ; <c>null</c> = tout garder (relevé de partie).</param>
/// <param name="clock">Horloge en millisecondes (tests) ; par défaut <see cref="Environment.TickCount64"/>.</param>
public sealed class FrameTimeLog(TimeSpan? keep = null, Func<long>? clock = null)
{
    /// <summary>Moins d'images que cela : pas de bilan (une poignée d'images ne dit rien d'une partie).</summary>
    public const int MinimumFrames = 100;

    /// <summary>Le 0,1 % le plus lent n'a de sens qu'à partir de 1 000 images (en dessous, ce serait la seule pire image).</summary>
    public const int MinimumFramesFor01 = 1000;

    /// <summary>
    /// Compteur en direct : chiffre affiché dès ce nombre d'images (au démarrage du jeu ou après une pause), sans attendre
    /// les <see cref="MinimumFrames"/> du bilan, soit plus de trois secondes dans un jeu à 30 images par seconde.
    /// </summary>
    public const int MinimumLiveFrames = 20;

    /// <summary>Durée du chiffre en direct (<see cref="FrameSummary.CurrentFps"/>).</summary>
    public static readonly TimeSpan CurrentWindow = TimeSpan.FromSeconds(1);

    /// <summary>Le compositeur de Windows et MAUS affichent aussi des images : jamais pris pour le jeu.</summary>
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase) { "dwm.exe", "MAUS.exe", "<error>", "<unknown>" };

    private readonly Lock _gate = new();

    /// <summary>Par programme, puis par chaîne d'affichage (colonne SwapChainAddress) : le bilan porte sur sa chaîne la plus active.</summary>
    private readonly Dictionary<string, Dictionary<string, SwapChain>> _frames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Heure (horloge du PC) de la dernière image reçue de chaque programme : un jeu fermé ou en pause n'envoie plus rien.</summary>
    private readonly Dictionary<string, long> _lastSeen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private Dictionary<string, int>? _columns;
    private double _latest;

    private readonly record struct Frame(double Time, double Ms, double? GpuMs, bool Synced);

    /// <summary>Images affichées d'une chaîne, et temps des images écartées depuis la dernière d'entre elles.</summary>
    private sealed class SwapChain
    {
        public List<Frame> Frames { get; } = [];

        public double DroppedMs { get; set; }

        public double DroppedGpuMs { get; set; }
    }

    /// <summary>Ajoute une ligne de la sortie CSV (la première est l'en-tête).</summary>
    public void AddCsvLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        var cells = line.Split(',');
        lock (_gate)
        {
            if (_columns is null)
            {
                _columns = cells.Select((c, i) => (Name: c.Trim(), i)).GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().i, StringComparer.OrdinalIgnoreCase);
                return;
            }

            string? Cell(string name) => _columns.TryGetValue(name, out var i) && i < cells.Length ? cells[i].Trim() : null;
            double? Number(string name) => double.TryParse(Cell(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

            if (Cell("Application") is not { Length: > 0 } application
                || Number("msBetweenPresents") is not { } ms || ms <= 0 || ms > 10_000)
            {
                return;
            }

            if (!_frames.TryGetValue(application, out var chains))
            {
                _frames[application] = chains = new(StringComparer.OrdinalIgnoreCase);
            }

            var address = Cell("SwapChainAddress") ?? string.Empty;
            if (!chains.TryGetValue(address, out var chain))
            {
                chains[address] = chain = new SwapChain();
            }

            var gpu = Number("msGPUActive") is { } g && g >= 0 ? Math.Min(g, ms) : (double?)null;

            // Image jamais affichée : le joueur ne l'a pas vue, mais son temps s'est écoulé (msBetweenPresents compte depuis
            // l'appel précédent, affiché ou non). Il revient à l'image affichée suivante, comme à l'écran.
            if (Cell("Dropped") == "1")
            {
                chain.DroppedMs += ms;
                chain.DroppedGpuMs += gpu ?? 0;
                return;
            }

            ms += chain.DroppedMs;
            gpu += chain.DroppedGpuMs;
            chain.DroppedMs = chain.DroppedGpuMs = 0;
            var time = Number("TimeInSeconds") ?? _latest;
            _latest = Math.Max(_latest, time);
            var list = chain.Frames;
            list.Add(new Frame(time, ms, gpu, Number("SyncInterval") >= 1));
            _lastSeen[application] = _clock();

            // Les images trop anciennes partent par paquets (deux secondes de marge), pas une par une à chaque image :
            // à plusieurs centaines d'images par seconde, retirer à chaque ligne recopierait toute la liste à chaque fois.
            if (keep is { } window && list.Count > 4096 && list[0].Time < _latest - window.TotalSeconds - 2)
            {
                list.RemoveAll(f => f.Time < _latest - window.TotalSeconds);
            }
        }
    }

    /// <summary>
    /// Compteur en direct : seulement les images depuis la dernière pause (jeu en pause, réduit, chargement). L'image qui suit
    /// une pause « dure » toute la pause : comptée, elle ferait croire à quelques images par seconde pendant dix secondes
    /// (constaté le 10/10/2026 avec une fenêtre d'essai : 7 au lieu de 60 à la reprise).
    /// </summary>
    private static List<Frame> SincePause(List<Frame> frames, TimeSpan? silentAfter)
    {
        if (silentAfter is not { } silence)
        {
            return frames;
        }

        var pause = frames.FindLastIndex(f => f.Ms >= silence.TotalMilliseconds);
        return pause < 0 ? frames : frames[(pause + 1)..];
    }

    /// <summary>Bilan du programme qui a affiché le plus d'images, ou <c>null</c> s'il n'y en a pas assez.</summary>
    /// <param name="last">Seulement les dernières secondes (compteur en direct) ; <c>null</c> = toute la mesure.</param>
    /// <param name="silentAfter">
    /// Compteur en direct : un programme qui n'a envoyé aucune image depuis cette durée (jeu fermé, en pause, réduit) n'est plus
    /// affiché, au lieu de garder son dernier chiffre comme s'il était encore vrai ; <c>null</c> = pas de limite (relevé).
    /// </param>
    /// <param name="minimumFrames">Moins d'images que cela : pas de bilan (<see cref="MinimumLiveFrames"/> pour le compteur en direct).</param>
    public FrameSummary? Summarize(TimeSpan? last = null, TimeSpan? silentAfter = null, int minimumFrames = MinimumFrames)
    {
        lock (_gate)
        {
            var since = last is { } window ? _latest - window.TotalSeconds : double.MinValue;
            var now = _clock();
            var game = _frames
                .Where(f => !NotGames.Contains(f.Key))
                .Where(f => silentAfter is not { } silence || (_lastSeen.TryGetValue(f.Key, out var seen) && now - seen <= silence.TotalMilliseconds))
                .Select(f => (Application: f.Key, Frames: f.Value.Values.Select(c => SincePause(c.Frames.Where(x => x.Time >= since).ToList(), silentAfter)).MaxBy(c => c.Count)!))
                .OrderByDescending(f => f.Frames.Count)
                .FirstOrDefault();
            if (game.Frames is not { } frames || frames.Count < Math.Max(2, minimumFrames))
            {
                return null;
            }

            // Le 1 % (ou 0,1 %) le plus lent : les ⌈n / 100⌉ images les plus longues ; on garde la plus courte d'entre elles.
            var sorted = frames.Select(f => f.Ms).Order().ToList();
            double Slowest(double share) => sorted[^(int)Math.Ceiling(sorted.Count * share)];
            var total = frames.Sum(f => f.Ms);
            var withGpu = frames.Where(f => f.GpuMs is not null).ToList();
            // Chiffre en direct : images de la dernière seconde du jeu, comptées d'après leurs heures (la durée de la première
            // d'entre elles, qui peut contenir une attente, n'entre pas dans le calcul).
            var gameLatest = frames.Max(f => f.Time);
            var recent = frames.Where(f => f.Time >= gameLatest - CurrentWindow.TotalSeconds).ToList();
            var recentSpan = recent.Count >= 2 ? recent.Max(f => f.Time) - recent.Min(f => f.Time) : 0;
            return new FrameSummary(
                game.Application,
                frames.Count,
                frames.Count * 1000.0 / total,
                Slowest(0.01),
                frames.Count >= MinimumFramesFor01 ? Slowest(0.001) : null,
                withGpu.Count == frames.Count && total > 0 ? withGpu.Sum(f => f.GpuMs!.Value) / total : null,
                frames.Count(f => f.Synced) / (double)frames.Count)
            {
                CurrentFps = recentSpan > 0 ? (recent.Count - 1) / recentSpan : null,
            };
        }
    }
}

/// <summary>Ce qui a limité le nombre d'images, d'après PresentMon. Il ne distingue pas le processeur, la mémoire et un limiteur d'images.</summary>
public enum FrameLimit
{
    /// <summary>Rien de net, ou mesure de la carte graphique absente.</summary>
    Unknown,

    /// <summary>La synchronisation verticale, à la fréquence de l'écran.</summary>
    Display,

    /// <summary>La carte graphique, occupée presque toute la durée de chaque image.</summary>
    Graphics,

    /// <summary>Autre chose que la carte graphique, qui attend souvent.</summary>
    NotGraphics,
}

/// <summary>
/// Explication en clair d'un bilan d'images, pour aider à choisir une amélioration. Repères publiés :
/// <list type="bullet">
/// <item>méthode « GPU Busy » d'Intel (PresentMon) : si la carte graphique travaille presque toute la durée de chaque image,
/// c'est elle qui limite ; si l'image dure nettement plus longtemps, c'est le processeur, la mémoire ou une limite d'images ;</item>
/// <item>NVIDIA (Reflex) : plus d'images par seconde réduisent la latence, ce qui compte surtout dans les jeux compétitifs.</item>
/// </list>
/// Les bornes « presque toute » (95 %) et « nettement moins » (85 %) sont celles que MAUS emploie déjà pour la charge de la
/// carte graphique dans le bilan du relevé : ce sont des repères de MAUS, pas des normes publiées, et l'écran le dit.
/// PresentMon dit seulement que le jeu demande la synchronisation verticale (SyncInterval ≥ 1), pas qu'elle limite : elle n'est
/// donnée comme limite que si la moyenne est aussi proche de la fréquence de l'écran. Seule la fréquence de l'écran principal est
/// connue : une moyenne au-dessus d'elle, avec la V-Sync, peut venir d'un jeu affiché sur un autre écran, et MAUS ne conclut pas.
/// </summary>
public static class FrameAdvice
{
    public const double GpuBound = 0.95;
    public const double NotGpuBound = 0.85;

    /// <summary>Écart entre la moyenne et une fréquence en dessous duquel les deux sont dites proches ; choisi par MAUS.</summary>
    public const double Near = 0.03;

    /// <summary>Part des images avec synchronisation verticale à partir de laquelle elle compte ; choisie par MAUS.</summary>
    private const double VSyncAsked = 0.5;

    /// <summary>Les bornes de ce conseil ne viennent pas d'une norme : l'écran le dit.</summary>
    public static string ThresholdNote => T("Bornes de ce conseil : carte graphique occupée {0:0} % de la durée de l'image ou plus, elle limite ; moins de {1:0} %, c'est autre chose. V-Sync : comptée si au moins la moitié des images la demandent. Moyenne comparée à la fréquence de l'écran, à sa moitié et à son tiers, à {2:0} % près. Ces bornes sont choisies par MAUS, sans source publiée.", GpuBound * 100, NotGpuBound * 100, Near * 100);

    /// <summary>Ce qui a limité le nombre d'images, d'après les images seules.</summary>
    /// <param name="frames">Bilan des images.</param>
    /// <param name="refreshHz">Fréquence de l'écran principal, si connue.</param>
    public static FrameLimit Limit(FrameSummary frames, int? refreshHz)
    {
        ArgumentNullException.ThrowIfNull(frames);

        return AsksVSync(frames) && refreshHz is > 0 and var hz && IsNear(frames.AverageFps, hz) ? FrameLimit.Display
            : AboveMainScreen(frames, refreshHz) ? FrameLimit.Unknown
            : frames.GpuBusyShare >= GpuBound ? FrameLimit.Graphics
            : frames.GpuBusyShare <= NotGpuBound && !AtVSyncFraction(frames, refreshHz) && !VSyncOnUnknownScreen(frames, refreshHz) ? FrameLimit.NotGraphics
            : FrameLimit.Unknown;
    }

    private static bool AsksVSync(FrameSummary frames) => frames.VSyncShare >= VSyncAsked;

    /// <summary>V-Sync demandée et fréquence de l'écran inconnue : la carte attend peut-être l'écran, à sa fréquence ou à une fraction.</summary>
    private static bool VSyncOnUnknownScreen(FrameSummary frames, int? refreshHz) => AsksVSync(frames) && refreshHz is not > 0;

    private static bool IsNear(double fps, double hz) => Math.Abs(fps - hz) <= hz * Near;

    /// <summary>
    /// Moyenne proche de la moitié ou du tiers de la fréquence de l'écran, avec la V-Sync : chaque image y attend le rafraîchissement
    /// suivant. La carte graphique attend alors aussi, sans que cela dise ce qui manque de puissance.
    /// </summary>
    private static bool AtVSyncFraction(FrameSummary frames, int? refreshHz) =>
        AsksVSync(frames) && refreshHz is > 0 and var hz && (IsNear(frames.AverageFps, hz / 2.0) || IsNear(frames.AverageFps, hz / 3.0));

    /// <summary>
    /// Moyenne nettement au-dessus de la fréquence de l'écran principal, avec la V-Sync : le jeu est peut-être sur un autre écran,
    /// plus rapide, qui le plafonne. La carte graphique peut attendre pour cette seule raison.
    /// </summary>
    private static bool AboveMainScreen(FrameSummary frames, int? refreshHz) =>
        AsksVSync(frames) && refreshHz is > 0 and var hz && frames.AverageFps > hz && !IsNear(frames.AverageFps, hz);

    /// <param name="refreshHz">Fréquence de l'écran principal, si connue.</param>
    public static IReadOnlyList<string> Explain(FrameSummary frames, int? refreshHz)
    {
        ArgumentNullException.ThrowIfNull(frames);

        var lines = new List<string>();
        var aboveMainScreen = AboveMainScreen(frames, refreshHz);
        if (refreshHz is > 0 and var hz && !aboveMainScreen)
        {
            lines.Add(frames.AverageFps >= hz || IsNear(frames.AverageFps, hz)
                ? T("Écran à {0} Hz : la moyenne atteint sa fréquence, chaque rafraîchissement reçoit en moyenne une image neuve. Au-delà, l'écran ne montre pas d'images complètes en plus : le gain est surtout la réactivité (latence), utile dans les jeux compétitifs (CS2, Valorant…), beaucoup moins dans un jeu d'aventure (Red Dead Redemption 2, Cyberpunk 2077…).", hz)
                    + " " + T("Si le jeu utilise la génération d'images, ce chiffre peut compter les images fabriquées par la carte graphique : elles rendent le mouvement plus fluide, mais ne rendent pas le jeu plus réactif.")
                : T("Écran à {0} Hz : la moyenne reste sous sa fréquence : l'écran pourrait afficher plus d'images que le PC n'en fournit.", hz));
        }

        var limit = Limit(frames, refreshHz);
        var atFraction = AtVSyncFraction(frames, refreshHz);
        var unknownScreen = VSyncOnUnknownScreen(frames, refreshHz);
        if (AsksVSync(frames))
        {
            var share = frames.VSyncShare * 100;
            lines.Add(limit == FrameLimit.Display
                ? T("Synchronisation verticale (V-Sync) active sur {0:0} % des images : le nombre d'images par seconde est plafonné volontairement, ce n'est pas un manque de puissance.", share)
                : unknownScreen
                    ? T("Synchronisation verticale (V-Sync) demandée par le jeu sur {0:0} % des images. La fréquence de l'écran n'est pas connue : MAUS ne peut pas dire si c'est elle qui limite.", share)
                    : aboveMainScreen
                        ? T("Synchronisation verticale (V-Sync) demandée par le jeu sur {0:0} % des images. La moyenne dépasse la fréquence de l'écran principal ({1} Hz) : le jeu s'affiche peut-être sur un autre écran, et MAUS ne peut pas dire si c'est la V-Sync qui limite.", share, refreshHz)
                    : atFraction
                        ? T("Synchronisation verticale (V-Sync) demandée par le jeu sur {0:0} % des images, et moyenne proche de la moitié ou du tiers de la fréquence de l'écran. Quand le PC ne suit pas cette fréquence, la V-Sync peut faire descendre la moyenne jusque-là : son effet s'ajoute alors au manque de puissance.", share)
                        : T("Synchronisation verticale (V-Sync) demandée par le jeu sur {0:0} % des images, mais la moyenne n'est pas proche de la fréquence de l'écran principal : si le jeu s'affiche sur cet écran, ce n'est pas elle seule qui limite.", share));
        }

        if (frames.GpuBusyShare is { } busy)
        {
            // Un seul avis : avec un plafond, connu ou possible (autre écran, écran inconnu, fraction de la fréquence), la carte peut attendre l'écran.
            // Le chiffre est donné sans conclusion.
            var detail = T("La carte graphique a travaillé {0:0} % de la durée de chaque image (méthode « GPU Busy » d'Intel).", busy * 100);
            lines.Add(limit == FrameLimit.Display || aboveMainScreen || ((atFraction || unknownScreen) && limit == FrameLimit.Unknown)
                ? detail
                : busy >= GpuBound
                ? detail + " " + T("C'est elle qui limite : pour plus d'images, baissez la résolution ou les réglages graphiques, activez DLSS / FSR / XeSS, ou, pour une amélioration matérielle, c'est la carte graphique qui compte.")
                : busy <= NotGpuBound
                    ? detail + " " + T("Elle attend souvent : c'est plutôt le processeur, la mémoire ou une limite d'images (V-Sync, limiteur du jeu) qui freine. Baisser les graphismes aidera peu ; les réglages qui chargent le processeur (distance de vue, foule, physique) davantage.")
                    : detail + " " + T("Entre les deux : cette mesure ne désigne pas nettement ce qui limite."));
        }

        return lines;
    }
}
