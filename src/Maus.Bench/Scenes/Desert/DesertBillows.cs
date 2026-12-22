using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Volutes du mur de sable, cuites au chargement : une tuile de 1024 × 1024 qui boucle sur elle-même, où chaque texel dit de combien la
/// surface du mur avance (en texels, moyenne nulle). Des boules empilées sur quatre échelles (40 à 100 texels, puis 13 à 34, 4,5 à 11 et
/// 1,6 à 4), chaque échelle posée sur la précédente : le chou-fleur d'un front de haboob, aux creux vifs entre les bourgeons. Le shader
/// (desert_air.hlsl) la lit à deux tailles, tournées l'une sur l'autre et qui montent à des vitesses différentes : rien ne se répète.
/// </summary>
internal static class DesertBillows
{
    public const int Texels = 1024;

    // Échelles : rayon le plus petit et le plus grand (texels), nombre de boules.
    private static readonly (float Min, float Max, int Count)[] Levels =
    [
        (40f, 100f, 300),
        (13f, 34f, 1700),
        (4.5f, 11f, 12000),
        (1.6f, 4f, 64000),
    ];

    /// <summary>Crée et remplit la texture (chargement, hors mesure).</summary>
    public static ITexture CreateTexture(IGpuDevice device)
    {
        var data = Bake();
        var texture = device.CreateTexture(TextureDesc.Image(Texels, Texels, PixelFormat.R32Float, "Désert : volutes du mur"));
        device.UploadTexture(texture, 0, MemoryMarshal.AsBytes(data.AsSpan()), Texels * 4);
        return texture;
    }

    internal static float[] Bake()
    {
        var height = new float[Texels * Texels];
        var level = new float[Texels * Texels];
        for (var k = 0; k < Levels.Length; k++)
        {
            Array.Clear(level);
            var (min, max, count) = Levels[k];
            for (var n = 0; n < count; n++)
            {
                var h = DesertTerrain.Hash(((uint)n * 0x9E3779B1u) ^ ((uint)(k + 1) * 0x85EBCA77u));
                var cx = Unit(h) * Texels;
                var cy = Unit(DesertTerrain.Hash(h ^ 0x27D4EB2Fu)) * Texels;

                // Plus de petites boules que de grandes, dans chaque échelle.
                var u = Unit(DesertTerrain.Hash(h ^ 0x165667B1u));
                Stamp(level, cx, cy, min + ((max - min) * u * u));
            }

            for (var i = 0; i < height.Length; i++)
            {
                height[i] += level[i];
            }
        }

        var mean = 0.0;
        foreach (var v in height)
        {
            mean += v;
        }

        var m = (float)(mean / height.Length);
        for (var i = 0; i < height.Length; i++)
        {
            height[i] -= m;
        }

        return height;
    }

    // Une boule un peu aplatie dans le sens de l'avancée : la plus haute l'emporte dans son échelle.
    private static void Stamp(float[] level, float cx, float cy, float radius)
    {
        var r2 = radius * radius;
        var x0 = (int)MathF.Floor(cx - radius);
        var y0 = (int)MathF.Floor(cy - radius);
        var x1 = (int)MathF.Ceiling(cx + radius);
        var y1 = (int)MathF.Ceiling(cy + radius);
        for (var y = y0; y <= y1; y++)
        {
            var dy = y + 0.5f - cy;
            var row = (y & (Texels - 1)) * Texels;
            for (var x = x0; x <= x1; x++)
            {
                var dx = x + 0.5f - cx;
                var d2 = (dx * dx) + (dy * dy);
                if (d2 >= r2)
                {
                    continue;
                }

                var i = row + (x & (Texels - 1));
                var v = 0.85f * MathF.Sqrt(r2 - d2);
                if (v > level[i])
                {
                    level[i] = v;
                }
            }
        }
    }

    private static float Unit(uint h) => (h >> 8) * (1f / 16777216f);
}
