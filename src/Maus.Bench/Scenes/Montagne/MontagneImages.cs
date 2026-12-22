using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Montagne;

/// <summary>
/// Photographies de la montagne, rangées dans les six emplacements de texture que la scène leur laisse (t1 à t6). Neuf images pour
/// six emplacements : la roche et les éboulis ne donnent que leur grain (une texture pour les deux), et les images de normales vont
/// par deux (seules leurs deux pentes servent). Les fichiers ne sont pas modifiés : le regroupement se fait en mémoire, au chargement.
/// </summary>
internal static class MontagneImages
{
    /// <summary>Les images embarquées, pour les tests.</summary>
    internal static readonly string[] Files =
    [
        "roche_couleur.jpg", "roche_normale.jpg", "eboulis_couleur.jpg", "eboulis_normale.jpg", "neige_normale.jpg",
        "pelouse_couleur.jpg", "affleurements_couleur.jpg", "affleurements_normale.jpg", "pre_couleur.jpg",
    ];

    private static readonly float[] SrgbToLinear = [.. Enumerable.Range(0, 256).Select(i => Linear(i / 255f))];

    /// <summary>Les six textures, dans l'ordre des emplacements t1 à t6 de montagne.hlsl.</summary>
    public static List<ITexture> Load(IGpuDevice device, int skip)
    {
        return
        [
            Upload(device, Grains(Levels("roche_couleur.jpg", ImageRole.Color), Levels("eboulis_couleur.jpg", ImageRole.Color)), PixelFormat.Rgba8Unorm, "grain de la roche et des éboulis", skip),
            Upload(device, Slopes(Levels("roche_normale.jpg", ImageRole.Normal), false, Levels("eboulis_normale.jpg", ImageRole.Normal), false), PixelFormat.Rgba8Unorm, "pentes de la roche et des éboulis", skip),
            Upload(device, Levels("pelouse_couleur.jpg", ImageRole.Color), PixelFormat.Rgba8UnormSrgb, "pelouse sèche", skip),
            Upload(device, Levels("affleurements_couleur.jpg", ImageRole.Color), PixelFormat.Rgba8UnormSrgb, "pelouse à affleurements", skip),
            Upload(device, Levels("pre_couleur.jpg", ImageRole.Color), PixelFormat.Rgba8UnormSrgb, "pré à cailloux", skip),
            Upload(device, Slopes(Levels("neige_normale.jpg", ImageRole.Normal), false, Levels("affleurements_normale.jpg", ImageRole.Normal), true), PixelFormat.Rgba8Unorm, "pentes de la neige et des affleurements", skip),
        ];
    }

    /// <summary>
    /// Grain de la roche et des éboulis, niveau par niveau (les niveaux de détail sont déjà moyennés en lumière linéaire).
    /// Rouge : clarté de la roche rapportée à sa moyenne (racine du quart : 0,5 vaut la moyenne). Vert : chaleur de la roche (rouge
    /// moins bleu, rapportés à leur moyenne ; 0,5 vaut zéro). Bleu : racine de la clarté des éboulis. Alpha : part d'herbe et de
    /// mousse des éboulis (vert moins bleu sur leur somme).
    /// </summary>
    internal static List<(byte[] Pixels, int Width, int Height)> Grains(
        List<(byte[] Pixels, int Width, int Height)> rock, List<(byte[] Pixels, int Width, int Height)> scree)
    {
        Same(rock, scree);
        var last = rock[^1].Pixels;
        var (mr, mg, mb) = (MathF.Max(SrgbToLinear[last[0]], 1e-3f), MathF.Max(SrgbToLinear[last[1]], 1e-3f), MathF.Max(SrgbToLinear[last[2]], 1e-3f));
        var levels = new List<(byte[] Pixels, int Width, int Height)>(rock.Count);
        for (var i = 0; i < rock.Count; i++)
        {
            var (a, b) = (rock[i].Pixels, scree[i].Pixels);
            var packed = new byte[a.Length];
            for (var k = 0; k < a.Length; k += 4)
            {
                var (r, g, bl) = (SrgbToLinear[a[k]] / mr, SrgbToLinear[a[k + 1]] / mg, SrgbToLinear[a[k + 2]] / mb);
                packed[k] = Unorm(MathF.Sqrt(((0.3f * r) + (0.5f * g) + (0.2f * bl)) / 4f));
                packed[k + 1] = Unorm(0.5f + ((r - bl) / 4f));
                var (sr, sg, sb) = (SrgbToLinear[b[k]], SrgbToLinear[b[k + 1]], SrgbToLinear[b[k + 2]]);
                packed[k + 2] = Unorm(MathF.Sqrt((0.3f * sr) + (0.5f * sg) + (0.2f * sb)));
                packed[k + 3] = Unorm((sg - sb) / (sg + sb + 0.02f));
            }

            levels.Add((packed, rock[i].Width, rock[i].Height));
        }

        return levels;
    }

    /// <summary>
    /// Deux images de normales en une : rouge et vert de la première, puis rouge et vert de la seconde en bleu et alpha. Tout est
    /// ramené à la convention OpenGL (vert vers le haut de l'image) : le vert d'une image à la convention DirectX est inversé.
    /// </summary>
    internal static List<(byte[] Pixels, int Width, int Height)> Slopes(
        List<(byte[] Pixels, int Width, int Height)> first, bool firstIsDirectX, List<(byte[] Pixels, int Width, int Height)> second, bool secondIsDirectX)
    {
        Same(first, second);
        var levels = new List<(byte[] Pixels, int Width, int Height)>(first.Count);
        for (var i = 0; i < first.Count; i++)
        {
            var (a, b) = (first[i].Pixels, second[i].Pixels);
            var packed = new byte[a.Length];
            for (var k = 0; k < a.Length; k += 4)
            {
                packed[k] = a[k];
                packed[k + 1] = firstIsDirectX ? (byte)(255 - a[k + 1]) : a[k + 1];
                packed[k + 2] = b[k];
                packed[k + 3] = secondIsDirectX ? (byte)(255 - b[k + 1]) : b[k + 1];
            }

            levels.Add((packed, first[i].Width, first[i].Height));
        }

        return levels;
    }

    /// <summary>Une image embarquée et tous ses niveaux de détail.</summary>
    internal static List<(byte[] Pixels, int Width, int Height)> Levels(string file, ImageRole role)
    {
        using var stream = typeof(MontagneImages).Assembly.GetManifestResourceStream("Maus.Bench.Montagne." + file)
            ?? throw new InvalidOperationException("montagne : image absente de Maus.Bench.dll : " + file);
        var (pixels, width, height) = ImageFile.LoadRgba(stream);
        return ImageAssets.MipChain(pixels, width, height, role);
    }

    private static ITexture Upload(IGpuDevice device, List<(byte[] Pixels, int Width, int Height)> levels, PixelFormat format, string name, int skip)
    {
        skip = Math.Clamp(skip, 0, levels.Count - 1);
        var first = levels[skip];
        var texture = device.CreateTexture(TextureDesc.Image(first.Width, first.Height, format, "Montagne : " + name, levels.Count - skip));
        for (var i = skip; i < levels.Count; i++)
        {
            device.UploadTexture(texture, i - skip, levels[i].Pixels, levels[i].Width * 4);
        }

        return texture;
    }

    private static void Same(List<(byte[] Pixels, int Width, int Height)> a, List<(byte[] Pixels, int Width, int Height)> b)
    {
        if (a.Count != b.Count || a[0].Width != b[0].Width || a[0].Height != b[0].Height)
        {
            throw new InvalidOperationException("montagne : deux images à réunir n'ont pas la même taille");
        }
    }

    private static byte Unorm(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

    private static float Linear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
}
