using System.Numerics;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.TrouNoir;

/// <summary>
/// Texture de turbulence du disque, calculée au chargement (procédurale, rien de téléchargé) : bruits de gradient périodiques sur
/// les deux axes, pour faire le tour du disque sans couture. u suit l'azimut (la texture fait deux fois le tour), v le logarithme
/// du rayon. Les structures sont étirées le long de l'orbite, comme le cisaillement du gaz les étire : r = volutes (amas en
/// spirale), g = filaments chauds (crêtes fines, ondulées par les volutes), b = bandes froides (crêtes plus larges, sombres et
/// opaques), a = grain fin. Chaque canal est étalé sur toute la plage des octets (centiles mesurés sur un échantillon).
/// Niveaux de détail moyennés sur le processeur.
/// </summary>
internal static class TrouNoirNoise
{
    public const int Size = 2048;

    public static int Levels => (int)Math.Log2(Size) + 1;

    public static ITexture Create(IGpuDevice device)
    {
        var texture = device.CreateTexture(TextureDesc.Image(Size, Size, PixelFormat.Rgba8Unorm, "Trou noir : turbulence du disque", Levels));
        var level = Build();
        var size = Size;
        for (var mip = 0; mip < Levels; mip++)
        {
            device.UploadTexture(texture, mip, level, size * 4);
            if (size > 1)
            {
                level = Halve(level, size);
                size /= 2;
            }
        }

        return texture;
    }

    private static byte[] Build()
    {
        // Plage de chaque canal, mesurée sur une grille clairsemée : 0,2 et 99,8 centiles.
        const int Probe = 128;
        var samples = new float[4][];
        for (var c = 0; c < 4; c++)
        {
            samples[c] = new float[Probe * Probe];
        }

        for (var y = 0; y < Probe; y++)
        {
            for (var x = 0; x < Probe; x++)
            {
                var value = Channels((x + 0.37f) / Probe, (y + 0.61f) / Probe);
                for (var c = 0; c < 4; c++)
                {
                    samples[c][(y * Probe) + x] = value[c];
                }
            }
        }

        var low = new float[4];
        var scale = new float[4];
        for (var c = 0; c < 4; c++)
        {
            Array.Sort(samples[c]);
            low[c] = samples[c][(int)(0.002f * samples[c].Length)];
            var high = samples[c][(int)(0.998f * samples[c].Length)];
            scale[c] = 1f / MathF.Max(high - low[c], 1e-6f);
        }

        var pixels = new byte[Size * Size * 4];
        Parallel.For(0, Size, y =>
        {
            var v = y / (float)Size;
            for (var x = 0; x < Size; x++)
            {
                var value = Channels(x / (float)Size, v);
                var k = ((y * Size) + x) * 4;
                for (var c = 0; c < 4; c++)
                {
                    pixels[k + c] = Byte((value[c] - low[c]) * scale[c]);
                }
            }
        });
        return pixels;
    }

    // Les quatre bruits en un point. Périodes en cases (azimut, rayon) : une case de u couvre π r / période le long de l'orbite,
    // une case de v environ 3,4 r / période en rayon ; d'où des rapports de 3 à 12 entre longueur et largeur.
    private static Vector4 Channels(float u, float v)
    {
        var volutes = Fbm(u, v, 6, 20, 6, 0.55f, 0x1u);
        var warp = Fbm(u, v, 4, 12, 3, 0.5f, 0x5u);
        var wv = v + (0.018f * volutes) + (0.012f * warp);
        var wu = u + (0.02f * warp);
        var filaments = Ridged(wu, wv, 10, 110, 4, 0.62f, 0x2u);
        var lanes = Ridged(wu, v + (0.03f * warp), 5, 48, 4, 0.5f, 0x3u);
        var fine = Fbm(u, wv, 40, 200, 3, 0.65f, 0x4u);
        return new Vector4(volutes, filaments, lanes, fine);
    }

    private static byte[] Halve(byte[] source, int size)
    {
        var half = size / 2;
        var result = new byte[half * half * 4];
        for (var y = 0; y < half; y++)
        {
            for (var x = 0; x < half; x++)
            {
                for (var c = 0; c < 4; c++)
                {
                    var a = source[((((2 * y) * size) + (2 * x)) * 4) + c];
                    var b = source[((((2 * y) * size) + (2 * x) + 1) * 4) + c];
                    var d = source[(((((2 * y) + 1) * size) + (2 * x)) * 4) + c];
                    var e = source[(((((2 * y) + 1) * size) + (2 * x) + 1) * 4) + c];
                    result[(((y * half) + x) * 4) + c] = (byte)((a + b + d + e + 2) / 4);
                }
            }
        }

        return result;
    }

    private static float Fbm(float u, float v, int periodU, int periodV, int octaves, float gain, uint seed)
    {
        var sum = 0f;
        var amplitude = 0.5f;
        for (var o = 0; o < octaves; o++)
        {
            sum += amplitude * Gradient(u * periodU, v * periodV, periodU, periodV, seed + ((uint)o * 0x9E3779B9u));
            periodU *= 2;
            periodV *= 2;
            amplitude *= gain;
        }

        return sum;
    }

    // Crêtes : 1 − |bruit|, élevé au carré puis à la puissance 4 pour des lignes fines aux bords francs.
    private static float Ridged(float u, float v, int periodU, int periodV, int octaves, float gain, uint seed)
    {
        var sum = 0f;
        var amplitude = 0.55f;
        for (var o = 0; o < octaves; o++)
        {
            var n = 1f - MathF.Abs(Gradient(u * periodU, v * periodV, periodU, periodV, seed + ((uint)o * 0x85EBCA6Bu)) * 1.6f);
            n = MathF.Max(n, 0f);
            n *= n;
            sum += amplitude * n * n;
            periodU *= 2;
            periodV *= 2;
            amplitude *= gain;
        }

        return sum;
    }

    // Bruit de gradient périodique (période entière de cases sur chaque axe) à interpolation quintique.
    private static float Gradient(float x, float y, int periodX, int periodY, uint seed)
    {
        var ix = (int)MathF.Floor(x);
        var iy = (int)MathF.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        var ux = fx * fx * fx * ((fx * ((fx * 6f) - 15f)) + 10f);
        var uy = fy * fy * fy * ((fy * ((fy * 6f) - 15f)) + 10f);
        var a = Corner(ix, iy, periodX, periodY, seed, fx, fy);
        var b = Corner(ix + 1, iy, periodX, periodY, seed, fx - 1f, fy);
        var c = Corner(ix, iy + 1, periodX, periodY, seed, fx, fy - 1f);
        var d = Corner(ix + 1, iy + 1, periodX, periodY, seed, fx - 1f, fy - 1f);
        var top = a + ((b - a) * ux);
        var bottom = c + ((d - c) * ux);
        return (top + ((bottom - top) * uy)) * 1.4f;
    }

    private static float Corner(int ix, int iy, int periodX, int periodY, uint seed, float dx, float dy)
    {
        var h = Hash((uint)(((ix % periodX) + periodX) % periodX) * 0x8DA6B343u ^ (uint)(((iy % periodY) + periodY) % periodY) * 0xD8163841u ^ seed * 0xCB1AB31Fu);
        var angle = h * (2f * MathF.PI / 4294967296f);
        var (s, c) = MathF.SinCos(angle);
        return (c * dx) + (s * dy);
    }

    private static byte Byte(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

    private static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }
}
