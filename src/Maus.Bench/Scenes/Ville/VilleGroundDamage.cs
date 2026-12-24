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
internal readonly record struct VilleHole(Vector2 Center, Vector2 Half, float Turn, float Depth, uint Seed, VilleHoleKind Kind);

/// <summary>
/// Les trous du sol, une seule liste fixe : le shader du sol les creuse, l'eau du processeur s'y rassemble, les débris se posent autour.
/// Mêmes valeurs à chaque lancement.
/// </summary>
internal static class VilleGroundDamage
{
    /// <summary>Longueur de rue abîmée (mètres le long de z) : ce que la caméra voit d'assez près.</summary>
    private const float First = 3f;
    private const float Last = 150f;

    public static IReadOnlyList<VilleHole> Holes { get; } = Make();

    private static VilleHole[] Make()
    {
        var holes = new List<VilleHole>();
        for (var z = First; z < Last; z += 2.9f)
        {
            var slot = (uint)holes.Count + ((uint)(z * 10f) * 7919u);
            if (Draw(slot, 1u) > 0.86f)
            {
                continue;
            }

            // Un trou naît où l'eau et les roues passent : au bord du caniveau, puis dans les traces des roues.
            var side = Draw(slot, 2u) < 0.5f ? -1f : 1f;
            var gutter = Draw(slot, 3u) < 0.45f;
            var x = side * (gutter ? 3.1f + (1.0f * Draw(slot, 4u)) : 0.6f + (2.3f * Draw(slot, 4u)));
            var size = 0.12f + (0.5f * Draw(slot, 5u) * Draw(slot, 6u));
            holes.Add(new VilleHole(
                new Vector2(x, z + (2.4f * Draw(slot, 7u))),
                new Vector2(size, size * (0.6f + (0.9f * Draw(slot, 8u)))),
                MathF.PI * Draw(slot, 9u),
                0.02f + (0.11f * size),
                slot,
                VilleHoleKind.Road));
        }

        return [.. holes];
    }

    private static float Draw(uint slot, uint salt)
    {
        var h = (slot * 747796405u) ^ (salt * 2654435761u);
        h = ((h >> 16) ^ h) * 73244475u;
        h = ((h >> 16) ^ h) * 73244475u;
        return ((h >> 16) ^ h) / (float)uint.MaxValue;
    }
}
