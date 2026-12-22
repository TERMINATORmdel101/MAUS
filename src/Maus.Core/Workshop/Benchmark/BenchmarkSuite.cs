namespace Maus.Core.Workshop.Benchmark;

/// <summary>Ce que vaut un test dans une suite.</summary>
public enum BenchmarkItemState
{
    /// <summary>Il donne des points et compte dans le score.</summary>
    Scored,

    /// <summary>Il se regarde, avec son propre bouton : ni points, ni ligne d'historique, ni place dans l'image à partager.</summary>
    Demonstration,
}

/// <summary>Fiche d'un test du benchmark : une scène de la carte graphique ou un calcul du processeur.</summary>
/// <param name="Id">Identifiant stable : résultats, ligne de commande, textes (<see cref="BenchmarkTexts"/>), références.</param>
/// <param name="Device">« gpu », « rt » (lancer de rayons, score à part) ou « cpu ».</param>
/// <param name="MeasuredSeconds">Durée de la mesure.</param>
/// <param name="LoadSeconds">Préparation avant l'image, arrondie, pour la durée annoncée seulement.</param>
/// <param name="State">Noté, ou en démonstration.</param>
public sealed record BenchmarkItem(string Id, string Device, double MeasuredSeconds, double LoadSeconds, BenchmarkItemState State = BenchmarkItemState.Scored)
{
    /// <summary>
    /// La carte n'a pas encore ses programmes (shaders) : les compiler peut prendre plusieurs minutes, écran fixe. La durée annoncée ne
    /// les compte pas, la page et les écrans le disent (<see cref="BenchmarkTexts.LongPreparation"/>). À retirer d'une fiche le jour où
    /// MAUS est livré avec ses programmes déjà compilés.
    /// </summary>
    public bool LongPreparation { get; init; }
}

/// <summary>
/// Une suite du benchmark : ses tests, dans l'ordre de la passe, et son édition. Deux suites existent, jamais mélangées.
/// <see cref="Chosen"/> est la seule ligne qui dit laquelle est livrée : la page, la passe, les points, l'édition et la durée annoncée
/// la suivent. Un test ajouté demande sa fiche ici, ses textes (<see cref="BenchmarkTexts"/>, image à partager) et ses quatre
/// références : BenchmarkSuiteTests nomme ce qui manque.
/// </summary>
public sealed class BenchmarkSuite
{
    /// <summary>Mise en route de chaque scène, à l'écran mais non mesurée.</summary>
    public const double WarmupSeconds = 3;

    /// <summary>Écran de présentation, puis bilan.</summary>
    private const double OpeningSeconds = 10;

    /// <summary>Valeur de <c>--only</c>, et des tests demandés au moteur, pour les scènes en démonstration.</summary>
    public const string DemonstrationScope = "demo";

    private static readonly BenchmarkItem Ring = new("ring", "gpu", 96, 2);
    private static readonly BenchmarkItem Battle = new("battle", "gpu", 96, 2);
    private static readonly BenchmarkItem MirrorHall = new("raytracing", "rt", 64, 2);

    // Préparations relevées pendant des captures, arrondies vers le haut, une fois les programmes de la carte (shaders) déjà compilés.
    // Ceux de la ville ont demandé 292 s sur le PC du projet : au premier lancement, et à chaque lancement avec les droits administrateur.
    private static readonly BenchmarkItem City = new("ville", "gpu", 96, 10) { LongPreparation = true };
    private static readonly BenchmarkItem Earth = new("terre", "gpu", 96, 4);
    private static readonly BenchmarkItem Mountain = new("montagne", "gpu", 96, 7);

    /// <summary>Processeur : les deux secondes avant la mesure tiennent lieu de préparation.</summary>
    private static readonly BenchmarkItem[] Processor = [new("cpu-render", "cpu", 50, 2), new("cpu-single", "cpu", 35, 2), new("cpu-vector", "cpu", 35, 2)];

    private static readonly AsyncLocal<BenchmarkSuite?> Tried = new();

    private BenchmarkSuite(int edition, params BenchmarkItem[] items)
    {
        Edition = edition;
        Items = items;
    }

    /// <summary>Suite « ancienne » : l'édition 4 et ses six scènes notées ; la ville, la Terre et la montagne à côté, en démonstration.</summary>
    public static BenchmarkSuite Former { get; } = new(
        4,
        [
            Ring, Battle, new("galaxy", "gpu", 96, 2), new("materials", "gpu", 96, 2), new("fractal", "gpu", 96, 2), MirrorHall, .. Processor,
            City with { State = BenchmarkItemState.Demonstration }, Earth with { State = BenchmarkItemState.Demonstration }, Mountain with { State = BenchmarkItemState.Demonstration },
        ]);

    /// <summary>
    /// Suite « nouvelle » : l'édition 5, trois scènes neuves et trois de l'édition 4, toutes notées. À ne livrer qu'une fois les trois
    /// scènes neuves mesurées sur la machine de référence : d'ici là, leurs références sont provisoires et un essai refuse cette suite.
    /// </summary>
    public static BenchmarkSuite New { get; } = new(5, [Ring, Battle, City, Earth, Mountain, MirrorHall, .. Processor]);

    /// <summary>LA suite livrée : <see cref="Former"/> ou <see cref="New"/>. Rien d'autre à changer pour passer de l'une à l'autre, ou revenir.</summary>
    internal static BenchmarkSuite Chosen => Former;

    /// <summary>La suite en service : celle qui est livrée, sauf pendant un essai qui en demande une autre (<see cref="Try"/>).</summary>
    public static BenchmarkSuite Current => Tried.Value ?? Chosen;

    /// <summary>Édition écrite avec chaque passe : les points de deux éditions ne se comparent pas (<see cref="BenchmarkScoring"/>).</summary>
    public int Edition { get; }

    public IReadOnlyList<BenchmarkItem> Items { get; }

    public IEnumerable<BenchmarkItem> Scored => Items.Where(i => i.State == BenchmarkItemState.Scored);

    public IEnumerable<BenchmarkItem> Demonstrations => Items.Where(i => i.State == BenchmarkItemState.Demonstration);

    /// <summary>Vrai seulement pour un test de cette suite qui donne des points.</summary>
    public bool IsScored(string id) => Scored.Any(i => i.Id == id);

    /// <summary>Durée annoncée de ces tests, en minutes entières (une au moins) : la page et l'écran de présentation disent la même.</summary>
    /// <param name="items">Les tests de la passe.</param>
    /// <param name="scale">Durées multipliées, pour une passe d'essai.</param>
    public static int Minutes(IEnumerable<BenchmarkItem> items, double scale = 1)
    {
        var seconds = items.Sum(i => i.MeasuredSeconds + i.LoadSeconds + (i.Device == "cpu" ? 0 : WarmupSeconds));
        return Math.Max(1, (int)Math.Round(((seconds * scale) + OpeningSeconds) / 60));
    }

    /// <summary>Tests seulement : une autre suite pour l'essai en cours, sans gêner ceux qui tournent à côté.</summary>
    internal static IDisposable Try(BenchmarkSuite suite)
    {
        Tried.Value = suite;
        return new Trial();
    }

    private sealed class Trial : IDisposable
    {
        public void Dispose() => Tried.Value = null;
    }
}
