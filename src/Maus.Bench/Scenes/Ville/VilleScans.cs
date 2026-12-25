using System.Runtime.CompilerServices;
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
/// Soixante-dix millions de points passent par ces boucles pendant que le joueur attend : elles sont optimisées dès leur premier tour
/// (AggressiveOptimization), comme celles de <see cref="VilleMaterialBake"/>.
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
    /// Les deux tableaux. Couleur : sRVB, rugosité dans l'alpha. Forme : normale, hauteur, ordre d'usure. Les fichiers s'ouvrent dans l'ordre,
    /// sur le fil appelant ; <paramref name="queue"/> les décode à côté, et les envoie.
    /// </summary>
    public static (ITexture Color, ITexture Shape) Load(IGpuDevice device, bool light, VilleLoadQueue queue)
    {
        var side = light ? LightSide : Side;
        var levels = 1 + int.Log2(side);
        var color = device.CreateTexture(TextureDesc.Array(side, All.Length, levels, PixelFormat.Rgba8UnormSrgb, "Ville : photos, couleur et rugosité"));
        var shape = device.CreateTexture(TextureDesc.Array(side, All.Length, levels, PixelFormat.Rgba8Unorm, "Ville : photos, relief et usure"));
        var files = All.Select(scan => (Scan: scan, Color: SceneFiles.Read(scan.ColorFile), Shape: SceneFiles.Read(scan.ShapeFile), Roughness: SceneFiles.Read(scan.RoughnessFile))).ToList();
        for (var i = 0; i < files.Count; i++)
        {
            var (file, slice) = (files[i], i);
            queue.Add(_ =>
            {
                var (colors, shapes) = Decode(file.Scan, file.Color, file.Shape, file.Roughness, side);
                return () =>
                {
                    for (var mip = 0; mip < levels; mip++)
                    {
                        device.UploadTexture(color, mip, colors[mip], (side >> mip) * 4, slice);
                        device.UploadTexture(shape, mip, shapes[mip], (side >> mip) * 4, slice);
                    }
                };
            });
        }

        return (color, shape);
    }

    /// <summary>Une matière et tous ses niveaux de détail, du côté voulu jusqu'à un seul point.</summary>
    private static (List<byte[]> Color, List<byte[]> Shape) Decode(VilleScan scan, byte[] colorFile, byte[] shapeFile, byte[] roughnessFile, int side)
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
        SetAlpha(color, rough);
        SetAlpha(shape, order);
        for (; size < side; size *= 2)
        {
            color = Double(color, size, 4);
            shape = Double(shape, size, 4);
        }

        return (Levels(color, size, side, isColor: true), Levels(shape, size, side, isColor: false));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void SetAlpha(byte[] pixels, byte[] alpha)
    {
        for (var i = 0; i < alpha.Length; i++)
        {
            pixels[(i * 4) + 3] = alpha[i];
        }
    }

    /// <summary>Le rang de chaque point dans l'ordre voulu, à deux échelles : une tache grandit depuis son cœur au lieu d'apparaître en poussière.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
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

        var fine = new Blur(value, size, size / 512);
        var wide = new Blur(value, size, size / 64);
        var fineLine = new float[size];
        var wideLine = new float[size];
        for (var y = 0; y < size; y++)
        {
            var line = value.AsSpan(y * size, size);
            fine.Read(y, line, fineLine);
            wide.Read(y, line, wideLine);
            for (var x = 0; x < line.Length; x++)
            {
                // Le relief se juge contre ce qui l'entoure : une grande bosse de la photo n'est pas une usure.
                line[x] = kind == VilleScanOrder.Relief ? line[x] + (0.5f * fineLine[x]) - (1.3f * wideLine[x]) : line[x] + (0.8f * fineLine[x]) + (0.7f * wideLine[x]);
            }
        }

        return Rank(value);
    }

    /// <summary>Remplace chaque valeur par la part des points qui lui sont inférieurs.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static byte[] Rank(float[] values)
    {
        const int Bins = 4096;
        var (low, high) = (values[0], values[0]);
        foreach (var value in values)
        {
            low = MathF.Min(low, value);
            high = MathF.Max(high, value);
        }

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

    /// <summary>Deux fois plus de points, en continu ; l'image boucle. Un point neuf tombe à un quart de case : 9, 3, 3 et 1 seizièmes des quatre anciens.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static byte[] Double(byte[] pixels, int size, int channels)
    {
        var wide = size * 2;
        var result = new byte[pixels.Length * 4];
        for (var y = 0; y < wide; y++)
        {
            var near = pixels.AsSpan(y / 2 * size * channels, size * channels);
            var far = pixels.AsSpan(Beside(y, size) * size * channels, size * channels);
            var line = result.AsSpan(y * wide * channels, wide * channels);
            for (var x = 0; x < wide; x++)
            {
                var a = x / 2 * channels;
                var b = Beside(x, size) * channels;
                for (var c = 0; c < channels; c++)
                {
                    line[(x * channels) + c] = (byte)(((9 * near[a + c]) + (3 * (near[b + c] + far[a + c])) + far[b + c] + 8) >> 4);
                }
            }
        }

        return result;
    }

    /// <summary>L'autre ancien point dont dépend un point neuf : celui d'avant, ou celui d'après. <paramref name="size"/> est une puissance de deux.</summary>
    private static int Beside(int position, int size) => ((position / 2) + ((position & 1) * 2) - 1) & (size - 1);

    /// <summary>
    /// Les niveaux de détail d'<see cref="ImageAssets.MipChain"/>, au point près, du côté voulu jusqu'à un seul point. Refaits ici parce qu'une
    /// photo tient déjà un fil, et que l'autre calcule une puissance par couleur : <see cref="Srgb"/> ne la calcule qu'à la préparation.
    /// </summary>
    internal static List<byte[]> Levels(byte[] pixels, int size, int side, bool isColor)
    {
        var levels = new List<byte[]>();
        while (true)
        {
            if (size <= side)
            {
                levels.Add(pixels);
            }

            if (size == 1)
            {
                return levels;
            }

            size /= 2;
            pixels = Half(pixels, size, isColor);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static byte[] Half(byte[] pixels, int size, bool isColor)
    {
        var result = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            var top = pixels.AsSpan(y * size * 16, size * 8);
            var bottom = pixels.AsSpan(((y * 2) + 1) * size * 8, size * 8);
            var line = result.AsSpan(y * size * 4, size * 4);
            for (var i = 0; i < line.Length; i++)
            {
                // Deux points de large dans l'image d'avant : le canal i en occupe deux, à quatre octets l'un de l'autre.
                var at = (i * 2) - (i & 3);
                line[i] = isColor && (i & 3) != 3
                    ? Srgb.Average(top[at], top[at + 4], bottom[at], bottom[at + 4])
                    : (byte)((top[at] + top[at + 4] + bottom[at] + bottom[at + 4] + 2) / 4);
            }
        }

        return result;
    }

    private static (byte[] Pixels, int Size) Square((byte[] Pixels, int Width, int Height) image, VilleScan scan) =>
        image.Width == image.Height && int.IsPow2(image.Width) ? (image.Pixels, image.Width) : throw new InvalidOperationException("ville : image carrée attendue, « " + scan.Name + " »");

    /// <summary>Moyenne par carrés de <c>step</c> points, relue en continu, une ligne à la fois ; l'image boucle.</summary>
    private sealed class Blur
    {
        private readonly int _step;
        private readonly int _cells;
        private readonly (int First, int Second, float Part)[] _places;

        /// <summary>Une ligne par rangée de carrés, déjà étalée dans le sens de la largeur.</summary>
        private readonly float[] _rows;

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public Blur(float[] values, int size, int step)
        {
            _step = step;
            _cells = step > 1 ? size / step : 0;
            _places = new (int, int, float)[step > 1 ? size : 0];
            _rows = new float[_cells * size];
            for (var i = 0; i < _places.Length; i++)
            {
                var place = ((i + 0.5f) / step) - 0.5f;
                var first = (int)MathF.Floor(place);
                _places[i] = ((first + _cells) % _cells, (first + 1) % _cells, place - first);
            }

            var cells = new float[_cells];
            var share = 1f / (step * step);
            for (var row = 0; row < _cells; row++)
            {
                Array.Clear(cells);
                for (var y = row * step; y < (row + 1) * step; y++)
                {
                    for (var cell = 0; cell < cells.Length; cell++)
                    {
                        var sum = cells[cell];
                        foreach (var value in values.AsSpan((y * size) + (cell * step), step))
                        {
                            sum += value * share;
                        }

                        cells[cell] = sum;
                    }
                }

                for (var x = 0; x < size; x++)
                {
                    var (first, second, part) = _places[x];
                    _rows[(row * size) + x] = float.Lerp(cells[first], cells[second], part);
                }
            }
        }

        /// <summary>La ligne <paramref name="y"/> ; <paramref name="sharp"/>, la même dans l'image nette, si l'image est trop petite pour être adoucie.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Read(int y, ReadOnlySpan<float> sharp, Span<float> result)
        {
            if (_step <= 1)
            {
                sharp.CopyTo(result);
                return;
            }

            var (first, second, part) = _places[y];
            var top = _rows.AsSpan(first * result.Length, result.Length);
            var bottom = _rows.AsSpan(second * result.Length, result.Length);
            for (var x = 0; x < result.Length; x++)
            {
                result[x] = float.Lerp(top[x], bottom[x], part);
            }
        }
    }

    /// <summary>
    /// La moyenne de quatre valeurs sRVB, faite en lumière. La lumière à partir de laquelle chaque octet commence est cherchée une fois ; il ne
    /// reste par point qu'une ou deux comparaisons.
    /// </summary>
    private static class Srgb
    {
        private const int Parts = 4096;
        private static readonly float[] Light = [.. Enumerable.Range(0, 256).Select(value => ToLight(value / 255f))];

        /// <summary>Lumière la plus faible que chaque octet peut dire ; une dernière, hors d'atteinte, arrête la recherche.</summary>
        private static readonly float[] From = [.. Enumerable.Range(0, 256).Select(Lowest), float.MaxValue];

        /// <summary>L'octet où commence chaque part de lumière.</summary>
        private static readonly byte[] Start = [.. Enumerable.Range(0, Parts + 2).Select(part => (byte)ToByte(part / (float)Parts))];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Average(byte a, byte b, byte c, byte d)
        {
            var light = (Light[a] + Light[b] + Light[c] + Light[d]) * 0.25f;
            int value = Start[(int)(light * Parts)];
            while (light >= From[value + 1])
            {
                value++;
            }

            return (byte)value;
        }

        private static float Lowest(int value)
        {
            // Entre deux lumières positives, l'ordre des nombres est celui de leurs bits.
            var (below, reached) = (-1, BitConverter.SingleToInt32Bits(2f));
            while (reached - below > 1)
            {
                var middle = below + ((reached - below) / 2);
                (below, reached) = ToByte(BitConverter.Int32BitsToSingle(middle)) >= value ? (below, middle) : (middle, reached);
            }

            return BitConverter.Int32BitsToSingle(reached);
        }

        private static float ToLight(float value) => value <= 0.04045f ? value / 12.92f : MathF.Pow((value + 0.055f) / 1.055f, 2.4f);

        private static int ToByte(float light) =>
            Math.Clamp((int)MathF.Round((light <= 0.0031308f ? light * 12.92f : (1.055f * MathF.Pow(light, 1f / 2.4f)) - 0.055f) * 255f), 0, 255);
    }
}
