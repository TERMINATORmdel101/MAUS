using System.Numerics;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Étalonnage de la scène. L'exposition ne dépend que du temps, jamais de ce que la caméra voit : un processeur ou une carte différents
/// donnent la même image, et elle ne pompe pas. Échelle de lumière et seuil du halo : voir PLAN.md.
/// </summary>
internal static class VilleLook
{
    /// <summary>Réglages de <see cref="VilleLensFilm"/>.</summary>
    public static readonly FilmLook Film = new();

    /// <summary>Réglages de <see cref="VilleLensBlur"/>.</summary>
    public static readonly LensLook Lens = new();

    /// <summary>Chaîne commune : halo, vignettage, aberration et courbe de type ACES.</summary>
    public static readonly ColorGrade Grade = new()
    {
        Exposure = 1f,
        BloomIntensity = 0.55f,

        // Seuil en luminance : il garde les néons colorés (rouge ou bleu profond, luminance de 1,2 à 3) et laisse les façades (0,25 au plus).
        BloomThreshold = 1f,
        Vignette = 0.3f,

        // Le grain vient de VilleLensFilm : il ne reste ici que le tramage qui casse les dégradés.
        Grain = 0.002f,

        // Franges de couleur au bord de l'image : moins d'un pixel dans les coins en 2560 x 1440. Plus, un fil d'eau fin se séparerait en trois.
        Aberration = 0.0012f,

        // Étalonnage de nuit : la balance des blancs (VilleLensFilm) a déjà ramené le blanc chaud vers le neutre ; ici, aucun gain teinté
        // qui rendrait l'image sépia. Noirs francs, à peine froids : le rouge et le vert descendent un peu plus que le bleu.
        Lift = new Vector3(-0.08f, -0.04f, 0.02f),
        Saturation = 1.04f,
        Gain = Vector3.One,
        Contrast = 1.15f,

        // Le masque flou commun cerne les néons de noir en lumière réelle : VilleLensFilm s'en charge autrement.
        Sharpen = 0f,
    };

    // Exposition selon le temps, comme un opérateur qui ouvre sur le trajet : la rue, le trottoir sous les enseignes, puis la ruelle plus sombre.
    private static readonly (double Time, float Value)[] ExposureKeys =
    [
        (0, 1.1f), (32, 1.1f), (48, 0.95f), (64, 0.85f), (72, 0.9f), (84, 1.55f), (96, 1.85f),
    ];

    // Contraste selon le temps : des noirs francs dans la rue, où les vitrines et les lampadaires donnent toujours un repère clair ; un
    // contraste plus doux dans la ruelle, où trois sources seulement éclairent les murs et où l'œil cherche dans l'ombre. Il s'applique
    // avant la courbe commune, dont le pied écrase déjà les basses lumières : à 1,3, le ciel et les façades sans lampe tombaient au noir
    // et les caissons vifs devenaient des aplats.
    private static readonly (double Time, float Value)[] ContrastKeys =
    [
        (0, 1.15f), (72, 1.15f), (84, 1.08f), (96, 1.05f),
    ];

    public static float ExposureAt(double time) => VilleKeys.Smooth(ExposureKeys, time);

    public static float ContrastAt(double time) => VilleKeys.Smooth(ContrastKeys, time);

    public static ColorGrade GradeAt(double time) => Grade with { Exposure = ExposureAt(time), Contrast = ContrastAt(time) };
}

/// <summary>Valeurs réglées par instants clés : passage adouci de l'une à la suivante, sans à-coup, constant avant la première et après la dernière.</summary>
internal static class VilleKeys
{
    public static float Smooth((double Time, float Value)[] keys, double time)
    {
        var i = 0;
        while (i < keys.Length - 2 && time > keys[i + 1].Time)
        {
            i++;
        }

        var (from, low) = keys[i];
        var (to, high) = keys[i + 1];
        var t = (float)Math.Clamp((time - from) / (to - from), 0, 1);
        return low + ((high - low) * t * t * (3f - (2f * t)));
    }
}

/// <summary>Voile, reflets internes, grain : tout doit rester discret. L'exposition n'en fait pas partie : elle ne dépend que du temps.</summary>
internal sealed record FilmLook
{
    /// <summary>Luminance à partir de laquelle une source produit des reflets internes.</summary>
    public float FlareThreshold { get; init; } = 1.2f;

    public float Ghosts { get; init; } = 0.012f;

    public float Streak { get; init; } = 0.018f;

    public float Halo { get; init; } = 0.004f;

    /// <summary>Part de la lumière diffusée sur toute l'image par l'objectif : 2 à 3 % pour une bonne optique de cinéma.</summary>
    public float Veil { get; init; } = 0.025f;

    /// <summary>Grain proportionnel à la lumière, et part fixe qui ne se voit que dans les ombres, comme un capteur poussé la nuit.</summary>
    public float Grain { get; init; } = 0.04f;

    public float ShadowGrain { get; init; } = 0.0025f;

    public float Sharpen { get; init; } = 0.4f;

    /// <summary>Part de chaque couleur versée dans chacune des deux autres.</summary>
    public float Crosstalk { get; init; } = 0.03f;

    /// <summary>
    /// Balance des blancs de la caméra : réglée sur la lumière la plus présente (blanc chaud vers 3 000 K et sodium), comme le ferait un
    /// opérateur la nuit. Le blanc chaud devient presque neutre, le sodium reste orangé, les diodes et les néons froids tirent vers le bleu :
    /// la couleur vient des sources, pas d'une dominante. Normalisée à luminance égale dans le shader.
    /// </summary>
    public Vector3 WhiteBalance { get; init; } = new(0.88f, 1f, 1.14f);

    /// <summary>Saturation des surfaces peu éclairées : façades et bitume gardent presque leur couleur, sans virer au brun.</summary>
    public float SurfaceSaturation { get; init; } = 1f;

    /// <summary>Saturation des sources (enseignes, néons, vitrines) : la courbe commune délave les couleurs vives, on la devance.</summary>
    public float SourceSaturation { get; init; } = 1.2f;

    /// <summary>Part de bleu-vert froid dans les ombres.</summary>
    public float ColdShadows { get; init; } = 0.6f;

    /// <summary>
    /// Halo rouge des hautes lumières (halation) : la lumière traverse l'émulsion, se réfléchit sur le support et revient sur la couche
    /// rouge. Il ne cerne que les sources fortes ; une part plus grande donnerait une image rose.
    /// </summary>
    public float Halation { get; init; } = 0.05f;
}

/// <summary>Objectif et air : réglages de <see cref="VilleLensBlur"/>.</summary>
internal sealed record LensLook
{
    /// <summary>
    /// Flou de l'air, en pixels de la demi-image à 1440 lignes : au loin, la pluie et la brume diffusent la lumière vers l'avant et
    /// étalent chaque point, d'autant plus que le trajet dans l'air est long. Il s'ajoute au flou de l'objectif derrière le plan net.
    /// </summary>
    public float AirBlur { get; init; } = 3.2f;

    /// <summary>Distance (mètres) avant laquelle l'air ne floute rien : les décors proches restent lisibles.</summary>
    public float AirStart { get; init; } = 18f;

    /// <summary>Distance (mètres) sur laquelle le flou de l'air gagne les deux tiers de sa valeur.</summary>
    public float AirScale { get; init; } = 90f;
}
