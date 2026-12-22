using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Terre;

/// <summary>
/// Images de la Terre embarquées dans Maus.Bench.dll (NASA, domaine public, liste et sources : THIRD-PARTY-NOTICES.md), en
/// projection équirectangulaire (longitude −180° à gauche, pôle nord en haut) : surface de juillet (Blue Marble Next Generation),
/// relief (GEBCO : 0 à 40 = profondeur de la mer, 72 à 255 = altitude des terres), lumières de nuit (Black Marble 2016), nuages
/// (Blue Marble). Décodées par WIC, réduites en niveaux de détail sur le processeur, puis envoyées à la carte. Mode léger : les
/// deux niveaux les plus fins sont sautés. Plus une texture de détail calculée (bruits périodiques), qui casse le flou des images
/// de près.
/// </summary>
internal static class TerreTextures
{
    public const string Surface = "terre_surface.jpg";
    public const string Relief = "terre_relief.jpg";
    public const string Lights = "terre_lumieres.jpg";
    public const string Clouds = "terre_nuages.jpg";
    public const int DetailSize = 1024;

    /// <summary>Valeur du relief au-dessous de laquelle c'est la mer (sur 255).</summary>
    public const float SeaBelow = 56f;

    public static Stream Open(string name) =>
        typeof(TerreTextures).Assembly.GetManifestResourceStream("Maus.Bench.Terre." + name)
        ?? throw new InvalidOperationException("image de la Terre absente de Maus.Bench.dll : " + name);

    /// <summary>Image en niveaux de gris (premier canal), octet par pixel.</summary>
    public static (byte[] Pixels, int Width, int Height) LoadGray(string name)
    {
        using var stream = Open(name);
        var (rgba, width, height) = ImageFile.LoadRgba(stream);
        var gray = new byte[width * height];
        for (var i = 0; i < gray.Length; i++)
        {
            gray[i] = rgba[i * 4];
        }

        return (gray, width, height);
    }

    public static ITexture LoadColor(IGpuDevice device, string name, int skip)
    {
        using var stream = Open(name);
        var (pixels, width, height) = ImageFile.LoadRgba(stream);
        var levels = ImageAssets.MipChain(pixels, width, height, ImageRole.Color);
        return Upload(device, levels, 4, PixelFormat.Rgba8UnormSrgb, "Terre : " + name, skip);
    }

    public static ITexture LoadGrayTexture(IGpuDevice device, string name, int skip)
    {
        var (pixels, width, height) = LoadGray(name);
        var levels = new List<(byte[] Pixels, int Width, int Height)> { (pixels, width, height) };
        while (width > 1 || height > 1)
        {
            (pixels, width, height) = Halve(pixels, width, height);
            levels.Add((pixels, width, height));
        }

        return Upload(device, levels, 1, PixelFormat.R8Unorm, "Terre : " + name, skip);
    }

    /// <summary>
    /// Détail calculé, périodique sur 1024 texels : r = amas (période 4), g = moutonnement (16), b = grain (64), a = cellules
    /// (bords nets, pour les champs, les rues et les bords des nuages). Chaque canal étalé sur toute la plage des octets.
    /// </summary>
    public static ITexture CreateDetail(IGpuDevice device)
    {
        var pixels = BuildDetail();
        var levels = ImageAssets.MipChain(pixels, DetailSize, DetailSize, ImageRole.Data);
        return Upload(device, levels, 4, PixelFormat.Rgba8Unorm, "Terre : détail calculé", 0);
    }

    internal static byte[] BuildDetail()
    {
        const int Size = DetailSize;
        var values = new float[4][];
        for (var c = 0; c < 4; c++)
        {
            values[c] = new float[Size * Size];
        }

        Parallel.For(0, Size, y =>
        {
            for (var x = 0; x < Size; x++)
            {
                var u = x / (float)Size;
                var v = y / (float)Size;
                var k = (y * Size) + x;
                values[0][k] = Fbm(u, v, 4, 5, 0x11u);
                values[1][k] = Fbm(u, v, 16, 4, 0x22u);
                values[2][k] = Fbm(u, v, 64, 3, 0x33u);
                values[3][k] = Cells(u, v, 48, 0x44u);
            }
        });

        var pixels = new byte[Size * Size * 4];
        for (var c = 0; c < 4; c++)
        {
            var sorted = (float[])values[c].Clone();
            Array.Sort(sorted);
            var low = sorted[(int)(0.005f * sorted.Length)];
            var high = sorted[(int)(0.995f * sorted.Length)];
            var scale = 1f / MathF.Max(high - low, 1e-6f);
            for (var k = 0; k < values[c].Length; k++)
            {
                pixels[(k * 4) + c] = (byte)Math.Clamp((int)MathF.Round((values[c][k] - low) * scale * 255f), 0, 255);
            }
        }

        return pixels;
    }

    private static ITexture Upload(IGpuDevice device, List<(byte[] Pixels, int Width, int Height)> levels, int bytesPerPixel, PixelFormat format, string name, int skip)
    {
        skip = Math.Clamp(skip, 0, levels.Count - 1);
        var first = levels[skip];
        var texture = device.CreateTexture(TextureDesc.Image(first.Width, first.Height, format, name, levels.Count - skip));
        for (var i = skip; i < levels.Count; i++)
        {
            device.UploadTexture(texture, i - skip, levels[i].Pixels, levels[i].Width * bytesPerPixel);
        }

        return texture;
    }

    private static (byte[] Pixels, int Width, int Height) Halve(byte[] source, int width, int height)
    {
        var w = Math.Max(1, width / 2);
        var h = Math.Max(1, height / 2);
        var result = new byte[w * h];
        Parallel.For(0, h, y =>
        {
            var y0 = Math.Min(2 * y, height - 1) * width;
            var y1 = Math.Min((2 * y) + 1, height - 1) * width;
            for (var x = 0; x < w; x++)
            {
                var x0 = Math.Min(2 * x, width - 1);
                var x1 = Math.Min((2 * x) + 1, width - 1);
                result[(y * w) + x] = (byte)((source[y0 + x0] + source[y0 + x1] + source[y1 + x0] + source[y1 + x1] + 2) / 4);
            }
        });
        return (result, w, h);
    }

    private static float Fbm(float u, float v, int period, int octaves, uint seed)
    {
        var sum = 0f;
        var amplitude = 0.5f;
        for (var o = 0; o < octaves; o++)
        {
            sum += amplitude * Gradient(u * period, v * period, period, seed + ((uint)o * 0x9E3779B9u));
            period *= 2;
            amplitude *= 0.55f;
        }

        return sum;
    }

    // Cellules de Worley périodiques : distance au point le plus proche moins distance au second (bords nets entre cellules).
    private static float Cells(float u, float v, int period, uint seed)
    {
        var x = u * period;
        var y = v * period;
        var ix = (int)MathF.Floor(x);
        var iy = (int)MathF.Floor(y);
        var first = 9f;
        var second = 9f;
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var cx = ix + dx;
                var cy = iy + dy;
                var h = Hash((uint)(((cx % period) + period) % period) * 0x8DA6B343u ^ (uint)(((cy % period) + period) % period) * 0xD8163841u ^ seed);
                var px = cx + ((h & 0xFFFF) / 65536f);
                var py = cy + ((h >> 16) / 65536f);
                var d = ((px - x) * (px - x)) + ((py - y) * (py - y));
                if (d < first)
                {
                    second = first;
                    first = d;
                }
                else if (d < second)
                {
                    second = d;
                }
            }
        }

        return MathF.Sqrt(second) - MathF.Sqrt(first);
    }

    private static float Gradient(float x, float y, int period, uint seed)
    {
        var ix = (int)MathF.Floor(x);
        var iy = (int)MathF.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        var ux = fx * fx * fx * ((fx * ((fx * 6f) - 15f)) + 10f);
        var uy = fy * fy * fy * ((fy * ((fy * 6f) - 15f)) + 10f);
        var a = Corner(ix, iy, period, seed, fx, fy);
        var b = Corner(ix + 1, iy, period, seed, fx - 1f, fy);
        var c = Corner(ix, iy + 1, period, seed, fx, fy - 1f);
        var d = Corner(ix + 1, iy + 1, period, seed, fx - 1f, fy - 1f);
        var top = a + ((b - a) * ux);
        var bottom = c + ((d - c) * ux);
        return top + ((bottom - top) * uy);
    }

    private static float Corner(int ix, int iy, int period, uint seed, float dx, float dy)
    {
        var h = Hash((uint)(((ix % period) + period) % period) * 0x8DA6B343u ^ (uint)(((iy % period) + period) % period) * 0xD8163841u ^ seed * 0xCB1AB31Fu);
        var (s, c) = MathF.SinCos(h * (2f * MathF.PI / 4294967296f));
        return (c * dx) + (s * dy);
    }

    private static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }
}
