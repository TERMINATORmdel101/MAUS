using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Montagne;

/// <summary>
/// Relief réel d'un massif de haute montagne : 2048 × 2048 altitudes (SRTM et GMTED, domaine public, par les tuiles « Terrarium » du
/// registre AWS Open Data, voir THIRD-PARTY-NOTICES.md), au quart de mètre, compressées (gzip). Monde en mètres : x vers l'est, z vers
/// le nord, y l'altitude ; le centre de la carte est à l'origine. Lu une fois, partagé par la carte, le processeur et la caméra.
/// </summary>
internal sealed class MontagneRelief
{
    public const int Size = 2048;

    /// <summary>Côté d'un pixel, en mètres (tuiles de niveau 13 à 27,9° de latitude).</summary>
    public const float Cell = 16.886f;

    public const float HalfExtent = Size * Cell * 0.5f;

    /// <summary>Le relief livré à côté de MAUS.exe, dans Assets/Montagne.</summary>
    public const string FileName = "Montagne/montagne_relief.r16.gz";

    private static readonly Lazy<MontagneRelief> Shared = new(Load);

    private MontagneRelief(float[] heights) => Heights = heights;

    public static MontagneRelief Instance => Shared.Value;

    /// <summary>Altitudes en mètres, ligne par ligne du nord au sud.</summary>
    public float[] Heights { get; }

    /// <summary>Altitude bilinéaire au point (x, z) du monde ; au-delà du bord, la carte est repliée en miroir (même règle que le shader).</summary>
    public float HeightAt(float x, float z)
    {
        var px = Mirror((x / Cell) + (Size * 0.5f) - 0.5f);
        var py = Mirror((Size * 0.5f) - (z / Cell) - 0.5f);
        var x0 = Math.Clamp((int)MathF.Floor(px), 0, Size - 1);
        var y0 = Math.Clamp((int)MathF.Floor(py), 0, Size - 1);
        var x1 = Math.Min(x0 + 1, Size - 1);
        var y1 = Math.Min(y0 + 1, Size - 1);
        var fx = Math.Clamp(px - x0, 0f, 1f);
        var fy = Math.Clamp(py - y0, 0f, 1f);
        var h = Heights;
        var top = h[(y0 * Size) + x0] + ((h[(y0 * Size) + x1] - h[(y0 * Size) + x0]) * fx);
        var bottom = h[(y1 * Size) + x0] + ((h[(y1 * Size) + x1] - h[(y1 * Size) + x0]) * fx);
        return top + ((bottom - top) * fy);
    }

    /// <summary>Plus haute altitude dans un disque de <paramref name="radius"/> mètres (caméra : marge au-dessus du relief).</summary>
    public float MaxAround(Vector3 p, float radius)
    {
        var best = float.MinValue;
        for (var j = -4; j <= 4; j++)
        {
            for (var i = -4; i <= 4; i++)
            {
                best = MathF.Max(best, HeightAt(p.X + (i * radius / 4f), p.Z + (j * radius / 4f)));
            }
        }

        return best;
    }

    /// <summary>Texture R32 des altitudes, avec ses niveaux de détail (moyenne 2 × 2) pour la marche lointaine.</summary>
    public ITexture CreateTexture(IGpuDevice device)
    {
        var levels = 1 + (int)Math.Log2(Size);
        var texture = device.CreateTexture(TextureDesc.Image(Size, Size, PixelFormat.R32Float, "Montagne : relief", levels));
        var level = Heights;
        var side = Size;
        for (var mip = 0; mip < levels; mip++)
        {
            device.UploadTexture(texture, mip, MemoryMarshal.AsBytes(level.AsSpan()), side * 4);
            if (side == 1)
            {
                break;
            }

            var next = new float[(side / 2) * (side / 2)];
            var source = level;
            var s = side;
            Parallel.For(0, s / 2, y =>
            {
                for (var x = 0; x < s / 2; x++)
                {
                    var o = (y * 2 * s) + (x * 2);
                    next[(y * (s / 2)) + x] = (source[o] + source[o + 1] + source[o + s] + source[o + s + 1]) * 0.25f;
                }
            });
            level = next;
            side /= 2;
        }

        return texture;
    }

    /// <summary>Repli en miroir d'une coordonnée en pixels : la carte se prolonge sans marche au-delà de son bord.</summary>
    internal static float Mirror(float p)
    {
        var period = 2f * (Size - 1);
        var m = p - (period * MathF.Floor(p / period));
        return m <= Size - 1 ? m : period - m;
    }

    private static MontagneRelief Load()
    {
        using var stream = SceneFiles.Open(FileName);
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        var raw = new byte[Size * Size * 2];
        gzip.ReadExactly(raw);
        var heights = new float[Size * Size];
        var quarters = MemoryMarshal.Cast<byte, ushort>(raw);
        for (var i = 0; i < heights.Length; i++)
        {
            heights[i] = quarters[i] * 0.25f;
        }

        return new MontagneRelief(heights);
    }
}
