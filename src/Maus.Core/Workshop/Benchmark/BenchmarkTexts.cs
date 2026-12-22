using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop.Benchmark;

/// <summary>Textes d'un résultat du benchmark, dans la langue du moment : le benchmark et la page Benchmark de MAUS disent la même chose.</summary>
public static class BenchmarkTexts
{
    public static string Name(string id) => id switch
    {
        "fractal" => T("Forge fractale (calcul)"),
        "materials" => T("Cabinet de curiosités (textures)"),
        "galaxy" => T("Collision galactique (bande passante)"),
        "ring" => T("Anneau de la géante (géométrie)"),
        "battle" => T("Champ de bataille (effets)"),
        "raytracing" => T("Galerie des glaces (lancer de rayons)"),
        "ville" => T("Ville sous la pluie (reflets)"),
        "terre" => T("La Terre vue de l'orbite (atmosphère)"),
        "montagne" => T("Aube en montagne (relief)"),
        "cpu-render" => T("Rendu sur tous les cœurs"),
        "cpu-single" => T("Rendu sur un seul cœur"),
        "cpu-vector" => T("Calcul vectoriel"),
        _ => id,
    };

    /// <summary>Unité de la mesure d'un test, d'après son identifiant.</summary>
    public static string Unit(string id) => id switch
    {
        "cpu-render" or "cpu-single" => T("millions de rayons par seconde"),
        "cpu-vector" => T("milliards d'itérations par seconde"),
        _ => T("images par seconde"),
    };

    /// <summary>« DirectX 12 », le nom du réglage sur la page ; le résultat gardé dit « Direct3D 12 », comme les codes de partage.</summary>
    public static string Api(string api)
    {
        ArgumentNullException.ThrowIfNull(api);
        return api.Replace("Direct3D", "DirectX", StringComparison.Ordinal);
    }

    public static string Points(double score) => score > 0 ? score.ToString("N0", Culture) : "—";

    /// <summary>Un test que la veille du PC a interrompu (<see cref="MeasureGap"/>) : écrite avec la passe, et dite par la page si rien n'a été gardé.</summary>
    public static string MeasureInterrupted =>
        T("La mesure a été interrompue pendant plus de {0:0} secondes (mise en veille du PC, par exemple) : ce test n'est pas compté. Relancez le benchmark.", MeasureGap.Limit.TotalSeconds);

    /// <summary>
    /// À côté de la durée annoncée, qui ne compte pas cette attente : les tests longs à préparer (<see cref="BenchmarkItem.LongPreparation"/>).
    /// <c>null</c> s'il n'y en a pas ; à faire suivre de <see cref="FixedScreen"/>.
    /// </summary>
    public static string? LongPreparation(IEnumerable<BenchmarkItem> items)
    {
        var names = string.Join(", ", items.Where(i => i.LongPreparation).Select(i => Name(i.Id)));
        return names.Length > 0 ? T("Comptez en plus la préparation de « {0} », qui peut prendre plusieurs minutes.", names) : null;
    }

    /// <summary>Pendant une longue préparation, rien n'est dessiné et aucune touche n'est lue.</summary>
    public static string FixedScreen => T("L'écran reste fixe pendant cette préparation, et Échap n'agit qu'ensuite.");

    /// <summary>Phrase du bilan : à quelle édition appartiennent ces points.</summary>
    public static string EditionNote(BenchmarkReport report) =>
        BenchmarkScoring.EditionOf(report) < BenchmarkScoring.CurrentEdition
            ? T("Version {0} du benchmark, plus ancienne : ses points ne se comparent pas à ceux de la version actuelle ({1}).", BenchmarkScoring.EditionOf(report), BenchmarkScoring.CurrentEdition)
            : T("Version {0} du benchmark : ses points ne se comparent pas à ceux des versions précédentes.", BenchmarkScoring.EditionOf(report));

    /// <summary>Avertissement sous le dernier résultat, quand il vient d'une version précédente du benchmark ; vide sinon.</summary>
    public static string OldEditionWarning(BenchmarkReport report)
    {
        var edition = BenchmarkScoring.EditionOf(report);
        if (edition >= BenchmarkScoring.CurrentEdition)
        {
            return "";
        }

        var warning = T("Ce résultat vient d'une ancienne version du benchmark. Relancez-le : les nouveaux points ne se comparent pas à ceux-ci.");
        return edition < BenchmarkScoring.CpuRecalibratedEdition ? warning + " " + T("Le processeur y comptait environ 4 fois trop de points.") : warning;
    }

    /// <summary>« 34,1 images/s », ou la mesure d'un test du processeur avec son unité.</summary>
    public static string Measure(BenchmarkTestResult test)
    {
        ArgumentNullException.ThrowIfNull(test);

        if (test.Device != "cpu")
        {
            return T("{0} images/s", test.Value.ToString("0.0", Culture));
        }

        // Test inconnu de cette version (code collé d'une version plus récente) : l'unité écrite avec le résultat.
        var unit = test.Id is "cpu-render" or "cpu-single" or "cpu-vector" ? Unit(test.Id) : test.Unit;
        return test.Value.ToString("0.00", Culture) + " " + unit;
    }
}
