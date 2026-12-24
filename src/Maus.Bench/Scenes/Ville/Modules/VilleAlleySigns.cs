using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Une enseigne de la ruelle : caisson à deux faces tournées vers ±x, texte en tubes de néon.</summary>
/// <param name="Half">Demi-épaisseur, demi-hauteur, demi-largeur (m).</param>
/// <param name="Color">Numéro dans <see cref="VilleAlleySigns.Palette"/>.</param>
/// <param name="Seed">Tirage du scintillement, celui de sa lumière (<see cref="VilleAlleyLight.Flicker"/>).</param>
internal readonly record struct VilleAlleySign(Vector3 Center, Vector3 Half, string Text, bool Vertical, int Color, float Seed);

/// <summary>Les enseignes de la ruelle et leurs traits de néon. Textes inventés et génériques.</summary>
internal static class VilleAlleySigns
{
    // Couleurs des néons : mêmes numéros que dans ville_alley.hlsl.
    public static readonly Vector3[] Palette =
    [
        new(1f, 0.1f, 0.32f), new(0.08f, 0.72f, 1f), new(1f, 0.5f, 0.1f), new(0.35f, 1f, 0.5f), new(0.65f, 0.25f, 1f), new(1f, 0.16f, 0.08f),
    ];

    private const float Center = (VilleAlley.ZMin + VilleAlley.ZMax) / 2f;

    /// <summary>
    /// Le bandeau au-dessus de l'entrée, un drapeau de chaque côté, et l'enseigne du bar posée sur le mur du fond. Les enseignes en drapeau du
    /// trottoir, sous lesquelles passe la caméra, sont à VilleLayout.Signs et au module des enseignes.
    /// </summary>
    public static readonly VilleAlleySign[] All =
    [
        new(new(8.3f, 3.95f, Center), new(0.09f, 0.4f, ((VilleAlley.ZMax - VilleAlley.ZMin) / 2f) - 0.02f), "PASSAGE", false, 5, 0.31f),
        new(new(16.1f, 3.5f, VilleAlley.ZMax - 0.56f), new(0.06f, 0.24f, 0.5f), "OPEN", false, 3, 0.62f),
        new(new(22.4f, 3.7f, VilleAlley.ZMin + 0.46f), new(0.06f, 0.85f, 0.34f), "カフェ", true, 1, 0.47f),
        new(new(VilleAlley.XEnd - 0.08f, 3.3f, Center), new(0.05f, 0.42f, 0.95f), "BAR", false, 0, 0.88f),
    ];

    // Traits de chaque signe, dans une case de 1 sur 1, y vers le haut : une ligne brisée par trait, comme un tube de néon.
    private static readonly Dictionary<char, float[][]> Glyphs = new()
    {
        ['A'] = [[0, 0, 0.5f, 1, 1, 0], [0.2f, 0.38f, 0.8f, 0.38f]],
        ['B'] = [[0, 0, 0, 1, 0.65f, 1, 0.85f, 0.88f, 0.85f, 0.62f, 0.65f, 0.5f, 0, 0.5f], [0.65f, 0.5f, 0.95f, 0.38f, 0.95f, 0.12f, 0.7f, 0, 0, 0]],
        ['E'] = [[1, 0, 0, 0, 0, 1, 1, 1], [0, 0.5f, 0.75f, 0.5f]],
        ['G'] = [[0.95f, 0.82f, 0.75f, 1, 0.25f, 1, 0.05f, 0.8f, 0.05f, 0.2f, 0.25f, 0, 0.75f, 0, 0.95f, 0.2f, 0.95f, 0.48f, 0.55f, 0.48f]],
        ['N'] = [[0, 0, 0, 1, 1, 0, 1, 1]],
        ['O'] = [[0.25f, 0, 0.05f, 0.2f, 0.05f, 0.8f, 0.25f, 1, 0.75f, 1, 0.95f, 0.8f, 0.95f, 0.2f, 0.75f, 0, 0.25f, 0]],
        ['P'] = [[0, 0, 0, 1, 0.7f, 1, 0.95f, 0.85f, 0.95f, 0.6f, 0.7f, 0.45f, 0, 0.45f]],
        ['R'] = [[0, 0, 0, 1, 0.7f, 1, 0.95f, 0.85f, 0.95f, 0.6f, 0.7f, 0.45f, 0, 0.45f], [0.45f, 0.45f, 0.95f, 0]],
        ['S'] = [[0.95f, 0.82f, 0.75f, 1, 0.25f, 1, 0.05f, 0.82f, 0.05f, 0.62f, 0.25f, 0.5f, 0.75f, 0.5f, 0.95f, 0.38f, 0.95f, 0.18f, 0.75f, 0, 0.25f, 0, 0.05f, 0.18f]],
        ['カ'] = [[0.08f, 0.68f, 0.9f, 0.68f, 0.86f, 0.25f, 0.72f, 0.02f, 0.58f, 0.1f], [0.48f, 0.98f, 0.42f, 0.55f, 0.25f, 0.2f, 0.05f, 0.02f]],
        ['フ'] = [[0.1f, 0.88f, 0.9f, 0.88f, 0.82f, 0.5f, 0.55f, 0.18f, 0.25f, 0]],
        ['ェ'] = [[0.25f, 0.7f, 0.75f, 0.7f], [0.5f, 0.7f, 0.5f, 0.2f], [0.15f, 0.2f, 0.85f, 0.2f]],
    };

    /// <summary>Les traits d'une enseigne, centrés sur (0, 0), en mètres dans le plan de la face : x et y du départ, x et y de l'arrivée.</summary>
    public static IEnumerable<Vector4> Strokes(VilleAlleySign sign)
    {
        const float filled = 0.84f;
        var width = sign.Half.Z * 2f * filled;
        var height = sign.Half.Y * 2f * filled;
        var count = sign.Text.Length;
        var cell = sign.Vertical ? MathF.Min(width, height / count) : MathF.Min(width / count, height);
        var size = cell * 0.74f;
        for (var i = 0; i < count; i++)
        {
            var origin = sign.Vertical
                ? new Vector2(-size / 2f, ((count - 1 - (2 * i)) * cell / 2f) - (size / 2f))
                : new Vector2((((2 * i) - (count - 1)) * cell / 2f) - (size / 2f), -size / 2f);
            foreach (var stroke in Glyphs[sign.Text[i]])
            {
                for (var k = 0; k + 3 < stroke.Length; k += 2)
                {
                    yield return new Vector4(
                        origin.X + (stroke[k] * size),
                        origin.Y + (stroke[k + 1] * size),
                        origin.X + (stroke[k + 2] * size),
                        origin.Y + (stroke[k + 3] * size));
                }
            }
        }
    }
}
