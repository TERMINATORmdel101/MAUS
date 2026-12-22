namespace Maus.Bench.Scenes.Ville;

/// <summary>Bruit et tirages : mêmes valeurs à chaque lancement et sur tout PC, sans état, utilisables depuis tous les fils.</summary>
internal static class VilleCpuNoise
{
    public static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }

    /// <summary>Tirage de 0 (compris) à 1 (exclu).</summary>
    public static float Unit(uint x) => (Hash(x) >> 8) * (1f / 16777216f);

    /// <summary>Bruit de valeur en deux dimensions, de 0 à 1, à interpolation douce.</summary>
    public static float Value(float x, float y, uint seed)
    {
        var fx = MathF.Floor(x);
        var fy = MathF.Floor(y);
        var ix = (uint)(int)fx;
        var iy = (uint)(int)fy;
        var tx = x - fx;
        var ty = y - fy;
        tx = tx * tx * (3f - (2f * tx));
        ty = ty * ty * (3f - (2f * ty));
        var a = Corner(ix, iy, seed);
        var b = Corner(ix + 1u, iy, seed);
        var c = Corner(ix, iy + 1u, seed);
        var d = Corner(ix + 1u, iy + 1u, seed);
        return a + ((b - a) * tx) + ((c - a) * ty) + ((a - b - c + d) * tx * ty);
    }

    private static float Corner(uint x, uint y, uint seed) => Unit((x * 1597334677u) ^ Hash((y * 3812015801u) ^ seed));
}
