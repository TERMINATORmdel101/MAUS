using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Ce que dit le quatrième canal du relief d'une photographie, en rang (0 à 1) : garder ce qui dépasse 0,7 garde exactement 30 % de la
/// surface, au même endroit d'une image à l'autre. C'est lui qui fait vieillir une même photo plus ou moins.
/// </summary>
internal enum VilleScanOrder
{
    /// <summary>0 au plus creux, 1 sur ce qui dépasse : l'eau et la saleté restent dans les creux, l'usure prend les bosses.</summary>
    Relief,

    /// <summary>1 où la photo est la plus rousse : la rouille sous la peinture, la brique sous le plâtre.</summary>
    Warm,

    /// <summary>1 où la photo est la moins rousse : le mur gris sous une peinture rose.</summary>
    Cold,
}

/// <summary>Une matière photographiée : ses trois fichiers, le côté réel de l'image (m), la profondeur de son relief (m), son ordre d'usure.</summary>
internal readonly record struct VilleScan(string Name, float Size, float Depth, VilleScanOrder Order)
{
    public string ColorFile => $"Ville/{Name}_couleur.jpg";

    /// <summary>Rouge et vert : normale (le vert monte). Bleu : hauteur, 1 au plus haut.</summary>
    public string ShapeFile => $"Ville/{Name}_forme.jpg";

    public string RoughnessFile => $"Ville/{Name}_rugosite.jpg";
}

/// <summary>
/// Murs, métaux et sols photographiés (Poly Haven, CC0 : THIRD-PARTY-NOTICES.md), rangés dans deux tableaux de textures que
/// ville_scans.hlsli lit par numéro. Les numéros, les côtés et les profondeurs y sont recopiés ; VilleShaderTests les compare.
/// </summary>
internal static class VilleScans
{
    public const int BrickBroken = 0;
    public const int BrickMixed = 1;
    public const int BrickWorn = 2;
    public const int BrickPlain = 3;
    public const int BrickPatched = 4;
    public const int PlasterFallen = 5;
    public const int ConcreteCracked = 6;
    public const int ConcreteDirty = 7;
    public const int PaintFlaking = 8;
    public const int FacadeTiles = 9;
    public const int AsphaltCracked = 10;
    public const int AsphaltWorn = 11;
    public const int SlabWorn = 12;
    public const int Rubble = 13;
    public const int MetalPeeling = 14;
    public const int ShutterRusted = 15;

    /// <summary>Côté des images dans la mémoire de la carte, en mode normal et en mode léger.</summary>
    public const int Side = 2048;
    public const int LightSide = 512;

    /// <summary>Lectures en même temps au chargement : chacune tient une centaine de Mo.</summary>
    private const int Readers = 6;

    internal static readonly VilleScan[] All =
    [
        new("brique_cassee", 1.8f, 0.055f, VilleScanOrder.Relief),
        new("brique_melangee", 1.7f, 0.02f, VilleScanOrder.Relief),
        new("brique_usee", 2f, 0.03f, VilleScanOrder.Relief),
        new("brique_reguliere", 2.01f, 0.009f, VilleScanOrder.Relief),
        new("brique_rejointoyee", 1.5f, 0.026f, VilleScanOrder.Relief),
        new("platre_tombe", 1.85f, 0.024f, VilleScanOrder.Warm),
        new("beton_fendu", 1f, 0.016f, VilleScanOrder.Relief),
        new("beton_sale", 3f, 0.012f, VilleScanOrder.Relief),
        new("peinture_ecaillee", 1.8f, 0.004f, VilleScanOrder.Cold),
        new("carrelage_facade", 2.11f, 0.005f, VilleScanOrder.Relief),
        new("bitume_fissure", 3f, 0.018f, VilleScanOrder.Relief),
        new("bitume_use", 2f, 0.01f, VilleScanOrder.Relief),
        new("dalle_abimee", 5f, 0.02f, VilleScanOrder.Relief),
        new("gravats", 2f, 0.05f, VilleScanOrder.Relief),
        new("tole_ecaillee", 2f, 0.0025f, VilleScanOrder.Warm),
        new("rideau_rouille", 1.8f, 0.018f, VilleScanOrder.Warm),
    ];

    /// <summary>Fichiers livrés que la scène lit.</summary>
    public static IReadOnlyList<string> Files { get; } = [.. All.SelectMany(s => new[] { s.ColorFile, s.ShapeFile, s.RoughnessFile })];

    /// <summary>
    /// Les deux tableaux. Couleur : sRVB, rugosité dans l'alpha. Forme : normale, hauteur, ordre d'usure. Les fichiers s'ouvrent et
    /// partent à la carte dans l'ordre, sur le fil appelant ; seul le décodage prend plusieurs fils.
    /// </summary>
    public static (ITexture Color, ITexture Shape) Load(IGpuDevice device, bool light)
    {
        var side = light ? LightSide : Side;
        var levels = 1 + int.Log2(side);
        var color = device.CreateTexture(TextureDesc.Array(side, All.Length, levels, PixelFormat.Rgba8UnormSrgb, "Ville : photos, couleur et rugosité"));
        var shape = device.CreateTexture(TextureDesc.Array(side, All.Length, levels, PixelFormat.Rgba8Unorm, "Ville : photos, relief et usure"));
        var files = All.Select(scan => (Scan: scan, Color: SceneFiles.Read(scan.ColorFile), Shape: SceneFiles.Read(scan.ShapeFile), Roughness: SceneFiles.Read(scan.RoughnessFile))).ToList();
        var read = files.AsParallel().AsOrdered()
            .WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount, 1, Readers))
            .WithMergeOptions(ParallelMergeOptions.NotBuffered)
            .Select(file => Decode(file.Scan, file.Color, file.Shape, file.Roughness, side));
        var slice = 0;
        foreach (var (colors, shapes) in read)
        {
            for (var mip = 0; mip < levels; mip++)
            {
                device.UploadTexture(color, mip, colors[mip].Pixels, colors[mip].Width * 4, slice);
                device.UploadTexture(shape, mip, shapes[mip].Pixels, shapes[mip].Width * 4, slice);
            }

            slice++;
        }

        return (color, shape);
    }

    /// <summary>Une matière et tous ses niveaux de détail, du côté voulu jusqu'à un seul point.</summary>
    private static (List<(byte[] Pixels, int Width, int Height)> Color, List<(byte[] Pixels, int Width, int Height)> Shape) Decode(
        VilleScan scan, byte[] colorFile, byte[] shapeFile, byte[] roughnessFile, int side)
    {
        var (color, size) = Square(ImageFile.LoadRgba(new MemoryStream(colorFile)), scan);
        var (shape, shapeSize) = Square(ImageFile.LoadRgba(new MemoryStream(shapeFile)), scan);
        var (rough, roughSize) = Square(ImageFile.LoadGray(new MemoryStream(roughnessFile)), scan);
        if (shapeSize != size || size % roughSize != 0)
        {
            throw new InvalidOperationException("ville : les images de « " + scan.Name + " » n'ont pas des tailles qui vont ensemble");
        }

        for (; roughSize < size; roughSize *= 2)
        {
            rough = Double(rough, roughSize, 1);
        }

        var order = Order(color, shape, size, scan.Order);
        for (var i = 0; i < size * size; i++)
        {
            color[(i * 4) + 3] = rough[i];
            shape[(i * 4) + 3] = order[i];
        }

        for (; size < side; size *= 2)
        {
            color = Double(color, size, 4);
            shape = Double(shape, size, 4);
        }

        return (Levels(color, size, ImageRole.Color, side), Levels(shape, size, ImageRole.Data, side));
    }

    /// <summary>Le rang de chaque point dans l'ordre voulu, à deux échelles : une tache grandit depuis son cœur au lieu d'apparaître en poussière.</summary>
    internal static byte[] Order(byte[] color, byte[] shape, int size, VilleScanOrder kind)
    {
        var value = new float[size * size];
        for (var i = 0; i < value.Length; i++)
        {
            float r = color[i * 4];
            float b = color[(i * 4) + 2];
            value[i] = kind switch
            {
                VilleScanOrder.Relief => shape[(i * 4) + 2] / 255f,
                VilleScanOrder.Warm => (r - b) / (r + b + 12f),
                _ => (b - r) / (r + b + 12f),
            };
        }

        var fine = Blur(value, size, size / 512);
        var wide = Blur(value, size, size / 64);
        for (var i = 0; i < value.Length; i++)
        {
            // Le relief se juge contre ce qui l'entoure : une grande bosse de la photo n'est pas une usure.
            value[i] = kind == VilleScanOrder.Relief ? value[i] + (0.5f * fine[i]) - (1.3f * wide[i]) : value[i] + (0.8f * fine[i]) + (0.7f * wide[i]);
        }

        return Rank(value);
    }

    /// <summary>Remplace chaque valeur par la part des points qui lui sont inférieurs.</summary>
    private static byte[] Rank(float[] values)
    {
        const int Bins = 4096;
        var (low, high) = (values.Min(), values.Max());
        var scale = (Bins - 1) / MathF.Max(high - low, 1e-6f);
        var counts = new long[Bins];
        foreach (var value in values)
        {
            counts[(int)((value - low) * scale)]++;
        }

        var ranks = new byte[Bins];
        long below = 0;
        for (var i = 0; i < Bins; i++)
        {
            ranks[i] = (byte)Math.Clamp((int)MathF.Round((below + (counts[i] * 0.5f)) / values.Length * 255f), 0, 255);
            below += counts[i];
        }

        var result = new byte[values.Length];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = ranks[(int)((values[i] - low) * scale)];
        }

        return result;
    }

    /// <summary>Moyenne par carrés de <paramref name="step"/> points, relue en continu ; l'image boucle.</summary>
    private static float[] Blur(float[] values, int size, int step)
    {
        if (step <= 1)
        {
            return values;
        }

        var cells = size / step;
        var small = new float[cells * cells];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                small[((y / step) * cells) + (x / step)] += values[(y * size) + x] / (step * step);
            }
        }

        var result = new float[values.Length];
        for (var y = 0; y < size; y++)
        {
            var (y0, y1, fy) = Neighbours(y, step, cells);
            for (var x = 0; x < size; x++)
            {
                var (x0, x1, fx) = Neighbours(x, step, cells);
                var top = float.Lerp(small[(y0 * cells) + x0], small[(y0 * cells) + x1], fx);
                var bottom = float.Lerp(small[(y1 * cells) + x0], small[(y1 * cells) + x1], fx);
                result[(y * size) + x] = float.Lerp(top, bottom, fy);
            }
        }

        return result;
    }

    private static (int First, int Second, float Part) Neighbours(int position, int step, int cells)
    {
        var place = ((position + 0.5f) / step) - 0.5f;
        var first = (int)MathF.Floor(place);
        return ((first + cells) % cells, (first + 1) % cells, place - first);
    }

    /// <summary>Deux fois plus de points, en continu ; l'image boucle.</summary>
    private static byte[] Double(byte[] pixels, int size, int channels)
    {
        var result = new byte[pixels.Length * 4];
        var wide = size * 2;
        for (var y = 0; y < wide; y++)
        {
            var (y0, y1, fy) = Neighbours(y, 2, size);
            for (var x = 0; x < wide; x++)
            {
                var (x0, x1, fx) = Neighbours(x, 2, size);
                for (var c = 0; c < channels; c++)
                {
                    float a = pixels[(((y0 * size) + x0) * channels) + c];
                    float b = pixels[(((y0 * size) + x1) * channels) + c];
                    float d = pixels[(((y1 * size) + x0) * channels) + c];
                    float e = pixels[(((y1 * size) + x1) * channels) + c];
                    result[(((y * wide) + x) * channels) + c] = (byte)(float.Lerp(float.Lerp(a, b, fx), float.Lerp(d, e, fx), fy) + 0.5f);
                }
            }
        }

        return result;
    }

    private static List<(byte[] Pixels, int Width, int Height)> Levels(byte[] pixels, int size, ImageRole role, int side)
    {
        var levels = ImageAssets.MipChain(pixels, size, size, role);
        return levels.GetRange(levels.Count - 1 - int.Log2(side), 1 + int.Log2(side));
    }

    private static (byte[] Pixels, int Size) Square((byte[] Pixels, int Width, int Height) image, VilleScan scan) =>
        image.Width == image.Height && int.IsPow2(image.Width) ? (image.Pixels, image.Width) : throw new InvalidOperationException("ville : image carrée attendue, « " + scan.Name + " »");
}
