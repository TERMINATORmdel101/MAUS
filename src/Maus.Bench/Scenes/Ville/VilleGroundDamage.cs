using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Où le sol est percé : un nid-de-poule de la chaussée, une dalle manquante du trottoir, un creux du béton de la ruelle.</summary>
internal enum VilleHoleKind
{
    Road,
    Slab,
    Alley,
}

/// <summary>Un trou du sol, en mètres : centre (x, z), demi-axes, angle autour de la verticale, profondeur au plus creux, tirage de son contour.</summary>
internal readonly record struct VilleHole(Vector2 Center, Vector2 Half, float Turn, float Depth, uint Seed, VilleHoleKind Kind)
{
    /// <summary>Son eau, en mètres sous la rue, quand elle est choisie à la main ; 0 : <see cref="VilleGroundShape"/> la tire.</summary>
    public float Level { get; init; }
}

/// <summary>
/// Les trous du sol, une seule liste fixe : le shader du sol les creuse, l'eau du processeur s'y rassemble, les débris se posent autour.
/// Mêmes valeurs à chaque lancement. Trois sortes sur la chaussée : le nid-de-poule (3 à 8 cm), la plaque de surface partie (large, 2 à 3 cm)
/// et l'éclat, petit, qui les accompagne. Sur le trottoir : la dalle manquante et le coin tombé, tous choisis à la main dans
/// <see cref="VilleGroundShape"/>.
/// </summary>
internal static class VilleGroundDamage
{
    /// <summary>Longueur de rue abîmée (mètres le long de z) : ce que la caméra voit d'assez près. La carte des dégâts la contient tout entière.</summary>
    public const float First = 3f;
    public const float Last = 147f;

    /// <summary>Au-dessous de cette profondeur, un grand trou de la chaussée est une plaque : seule la couche de surface est partie.</summary>
    public const float PlateDepth = 0.034f;

    /// <summary>Un trou de la chaussée tous les tant de mètres, en moyenne, avant d'écarter ceux qui tombent sur une plaque d'égout.</summary>
    private const float Step = 2.45f;

    // Les grands, posés à la main là où la caméra regarde de près (x, z, demi-largeur, demi-longueur, profondeur, niveau de l'eau). Le tirage
    // remplit le reste de la rue sans les toucher. L'eau d'un nid-de-poule laisse voir un à deux centimètres de paroi : plus haut il a l'air
    // d'une flaque, plus bas il est vide. Avant Holes : l'ordre des champs statiques est celui du fichier.
    internal static readonly (float X, float Z, float Wide, float Along, float Depth, float Level)[] Placed =
    [
        (-0.5f, 17.4f, 0.42f, 0.66f, 0.062f, 0.018f),
        (-0.9f, 23.2f, 0.55f, 0.85f, 0.078f, 0.021f),
        (-2.8f, 26.6f, 0.46f, 1.25f, 0.028f, 0f),
        (-1.9f, 31.5f, 0.46f, 0.74f, 0.068f, 0.015f),
        (1.4f, 34.3f, 0.52f, 1.3f, 0.025f, 0f),
        (-1.0f, 38.8f, 0.58f, 0.92f, 0.08f, 0.018f),
        (1.5f, 41.6f, 0.4f, 0.55f, 0.06f, 0.012f),
        (-0.5f, 46.6f, 0.46f, 0.66f, 0.066f, 0.015f),
        (2.0f, 50.6f, 0.5f, 1.35f, 0.027f, 0f),
        (1.7f, 57.3f, 0.52f, 0.84f, 0.074f, 0.021f),
        (-0.9f, 60.6f, 0.55f, 1.45f, 0.029f, 0f),
        (2.8f, 64.7f, 0.46f, 0.72f, 0.07f, 0.016f),
        (3.2f, 72.2f, 0.54f, 0.82f, 0.077f, 0.013f),
        (1.0f, 73.9f, 0.5f, 1.2f, 0.026f, 0f),
        (3.1f, 79.4f, 0.44f, 0.7f, 0.068f, 0.014f),
        (2.4f, 85.4f, 0.55f, 0.95f, 0.076f, 0.018f),
        (3.2f, 92.0f, 0.46f, 0.66f, 0.066f, 0.013f),
        (2.8f, 99.3f, 0.58f, 0.88f, 0.08f, 0.016f),
        (0.4f, 102.4f, 0.55f, 1.5f, 0.028f, 0f),
        (2.3f, 105.8f, 0.42f, 0.6f, 0.063f, 0.014f),
        (2.9f, 111.0f, 0.55f, 0.8f, 0.076f, 0.019f),
        (0.7f, 114.2f, 0.52f, 1.3f, 0.026f, 0f),
        (3.3f, 118.6f, 0.46f, 0.7f, 0.07f, 0.016f),

        // Devant les vitrines d'en face, là où leur reflet tombe : l'eau de ces trous le renvoie.
        (-1.25f, 90.2f, 0.5f, 0.8f, 0.07f, 0.013f),
        (-0.75f, 100.7f, 0.44f, 0.66f, 0.066f, 0.012f),
        (-2.6f, 105.1f, 0.5f, 0.85f, 0.072f, 0.015f),
        (-0.35f, 111.3f, 0.42f, 0.62f, 0.062f, 0.012f),
        (-2.7f, 116.9f, 0.52f, 0.9f, 0.074f, 0.016f),

        // Sur le chemin des reflets des enseignes d'en face (VilleLayout.FacingSigns) : quand la caméra avance sur l'autre trottoir, leur image
        // passe d'un trou au suivant. Les grands sont des affaissements : vu de si bas, il faut deux ou trois mètres d'eau pour y lire une
        // enseigne entière.
        (-1.7f, 66.4f, 0.56f, 0.9f, 0.072f, 0.014f),
        (2.2f, 83.2f, 0.95f, 1.6f, 0.076f, 0.013f),
        (0.7f, 88.6f, 0.45f, 0.8f, 0.064f, 0.014f),
        (2.25f, 90.3f, 0.95f, 1.7f, 0.08f, 0.012f),
        (1.95f, 94.8f, 0.74f, 1.15f, 0.074f, 0.014f),
        (0.75f, 98f, 0.4f, 0.58f, 0.058f, 0.011f),
        (1.4f, 100.5f, 0.75f, 1.2f, 0.072f, 0.013f),
        (2.6f, 103f, 0.8f, 1.25f, 0.078f, 0.012f),
        (1.75f, 108.5f, 0.95f, 1.65f, 0.08f, 0.014f),
        (1.35f, 117.4f, 0.7f, 1.15f, 0.073f, 0.013f),
    ];

    public static IReadOnlyList<VilleHole> Holes { get; } = Make();

    /// <summary>Tirage de 0 à 1, sans suite : ajouter un trou ne déplace pas les autres.</summary>
    internal static float Draw(uint seed, uint salt) => VilleCpuNoise.Unit(seed ^ (salt * 2654435761u));

    private static VilleHole[] Make()
    {
        var holes = new List<VilleHole>();
        for (var k = 0; k < Placed.Length; k++)
        {
            var at = Placed[k];
            var seed = VilleCpuNoise.Hash((uint)k + 0x71A9u);
            var hole = new VilleHole(new Vector2(at.X, at.Z), new Vector2(at.Wide, at.Along), (Draw(seed, 9u) - 0.5f) * 0.9f, at.Depth, seed, VilleHoleKind.Road) { Level = at.Level };
            if (Add(holes, hole) && hole.Depth >= PlateDepth)
            {
                Chips(holes, hole);
            }
        }

        for (var slot = 0; First + 1f + (slot * Step) < Last - 1.5f; slot++)
        {
            var seed = VilleCpuNoise.Hash((uint)slot + 0x5019u);
            var hole = RoadHole(First + 1f + (slot * Step), seed);
            if (Draw(seed, 1u) < 0.7f && Add(holes, hole) && hole.Depth >= PlateDepth)
            {
                Chips(holes, hole);
            }
        }

        holes.AddRange(VilleGroundShape.SlabHoles());
        return [.. holes];
    }

    // Un trou naît où l'eau et les roues passent : au bord du caniveau, dans les traces des roues, le long de la couture du milieu.
    private static VilleHole RoadHole(float z, uint seed)
    {
        var side = Draw(seed, 2u) < 0.5f ? -1f : 1f;
        var x = Draw(seed, 3u) switch
        {
            < 0.3f => side * (3.35f + (0.55f * Draw(seed, 4u))),
            < 0.64f => side * (2.8f + (0.5f * Draw(seed, 4u))),
            < 0.88f => side * (1.1f + (0.5f * Draw(seed, 4u))),
            _ => -0.8f + (0.8f * Draw(seed, 4u)),
        };
        var center = new Vector2(x, z + (Step * 0.8f * Draw(seed, 5u)));
        if (Draw(seed, 6u) < 0.36f)
        {
            // Plaque de surface partie, allongée dans le sens des roues.
            var wide = 0.26f + (0.36f * Draw(seed, 7u));
            var along = wide * (1.3f + (1.1f * Draw(seed, 8u)));
            return new VilleHole(center, new Vector2(wide, along), (Draw(seed, 9u) - 0.5f) * 0.7f, 0.02f + (0.012f * Draw(seed, 10u)), seed, VilleHoleKind.Road);
        }

        var size = 0.15f + (0.33f * MathF.Pow(Draw(seed, 7u), 1.4f));
        var half = new Vector2(size, size * (0.8f + (0.9f * Draw(seed, 8u))));
        return new VilleHole(center, half, MathF.PI * Draw(seed, 9u), 0.036f + (0.13f * (size - 0.15f)) + (0.004f * Draw(seed, 10u)), seed, VilleHoleKind.Road);
    }

    // Éclats autour d'un nid-de-poule, surtout devant et derrière, là où les roues tombent dedans et en sortent.
    private static void Chips(List<VilleHole> holes, VilleHole hole)
    {
        for (var k = 0u; k < 3u; k++)
        {
            var seed = VilleCpuNoise.Hash(hole.Seed + (k * 7919u) + 1u);
            if (Draw(seed, 1u) > 0.5f)
            {
                continue;
            }

            var way = Draw(seed, 2u) < 0.5f ? -1f : 1f;
            var away = MathF.Max(hole.Half.X, hole.Half.Y) * (1.35f + (0.8f * Draw(seed, 3u)));
            var angle = (Draw(seed, 4u) - 0.5f) * 1.7f;
            var size = 0.05f + (0.085f * Draw(seed, 5u));
            Add(holes, new VilleHole(
                hole.Center + (new Vector2(MathF.Sin(angle), way * MathF.Cos(angle)) * away),
                new Vector2(size, size * (0.8f + (0.6f * Draw(seed, 6u)))),
                MathF.PI * Draw(seed, 7u),
                0.016f + (0.014f * Draw(seed, 8u)),
                seed,
                VilleHoleKind.Road));
        }
    }

    // Faux si le trou mordrait sur le caniveau, une plaque d'égout ou un autre trou.
    private static bool Add(List<VilleHole> holes, VilleHole hole)
    {
        var reach = MathF.Max(hole.Half.X, hole.Half.Y);
        var off = MathF.Abs(hole.Center.X) + hole.Half.X > VilleLayout.RoadHalfWidth - 0.32f || hole.Center.Y - reach < First || hole.Center.Y + reach > Last;
        if (off || VilleGroundShape.OnCover(hole.Center, reach) || holes.Any(other => Vector2.Distance(other.Center, hole.Center) < 0.75f * (reach + MathF.Max(other.Half.X, other.Half.Y))))
        {
            return false;
        }

        holes.Add(hole);
        return true;
    }
}
