using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Champ de dunes procédural. Deux familles de crêtes transverses au vent (grandes dunes et dunes secondaires sur leur dos) et une ondulation
/// de fond (draa). Le profil d'une dune est calculé exactement, à chaque lecture, d'après une phase : pente au vent douce et bombée, crête
/// vive, face d'avalanche plane à l'angle de repos, creux arrondi. Seuls les champs lents (déformation de la phase, hauteur des dunes, fond)
/// sont cuits au chargement, une fois, dans deux grilles : 4 km à 2 m près, et 32 km à 16 m près. La phase n'étant jamais filtrée, les crêtes
/// restent nettes à toute distance, et rien ne se répète : les champs lents ne bouclent pas sur 32 km.
/// Mêmes formules dans desert_common.hlsli (DuneProfile, TerrainHeight) : la caméra et le processeur lisent le même sol que la carte.
/// </summary>
internal static class DesertTerrain
{
    /// <summary>Texels de chaque grille.</summary>
    public const int Texels = 2048;

    /// <summary>Côté de la grille proche (m) et son centre : tout le trajet et le front de la tempête y tiennent.</summary>
    public const float NearSize = 4096f;

    /// <summary>Côté de la grille lointaine (m).</summary>
    public const float FarSize = 32768f;

    public static readonly Vector2 Center = new(0f, 1024f);

    /// <summary>
    /// Longueur d'onde des grandes dunes (m) et sens du transport du sable par le vent dominant qui les a formées (vers x négatif, la droite
    /// de l'image) : les crêtes filent vers le lointain, faces d'avalanche tournées vers le soleil. Le vent de la tempête est un autre
    /// (<see cref="DesertStorm.Wind"/>), venu du mur.
    /// </summary>
    public const float Wavelength = 150f;

    /// <summary>Longueur d'onde des dunes secondaires (m), tournées de 58 degrés.</summary>
    public const float SecondaryWavelength = 41f;

    /// <summary>Pente de la face d'avalanche (tangente de l'angle de repos, environ 32 degrés).</summary>
    public const float ReposeSlope = 0.62f;

    public static readonly Vector2 DuneAxis = Vector2.Normalize(new Vector2(-1f, -0.22f));

    public static readonly Vector2 SecondaryAxis = Rotate(DuneAxis, 58f * MathF.PI / 180f);

    private static readonly Lazy<float[]> NearFields = new(() => Bake(NearSize));

    /// <summary>Grille proche (RVBA flottants, rangée par rangée) : déformation de la phase, hauteur des dunes, déformation secondaire, fond.</summary>
    public static float[] Near => NearFields.Value;

    /// <summary>Hauteur du sol (m), même formule que TerrainHeight de desert_common.hlsli.</summary>
    public static float Height(float x, float z) => HeightFrom(FieldsAt(x, z), x, z);

    /// <summary>Hauteur d'après des champs déjà lus.</summary>
    public static float HeightFrom(Vector4 f, float x, float z)
    {
        var p = new Vector2(x, z);
        var phase = (Vector2.Dot(p, DuneAxis) / Wavelength) + f.X;
        var s = phase - MathF.Floor(phase);
        var amplitude = f.Y;
        var lee = Math.Clamp(amplitude / (ReposeSlope * Wavelength), 0.07f, 0.42f);
        var main = amplitude * DuneProfile(s, lee);

        var phase2 = (Vector2.Dot(p, SecondaryAxis) / SecondaryWavelength) + f.Z;
        var s2 = phase2 - MathF.Floor(phase2);
        var amplitude2 = (0.16f * amplitude) + 0.8f;
        var lee2 = Math.Clamp(amplitude2 / (ReposeSlope * SecondaryWavelength), 0.07f, 0.4f);
        var back = SmoothStep(0.02f, 0.2f, s) * (1f - SmoothStep(1f - lee - 0.16f, 1f - lee - 0.03f, s));
        return f.W + main + (back * amplitude2 * DuneProfile(s2, lee2));
    }

    /// <summary>
    /// Profil d'une dune sur une période (s de 0 à 1, dans le sens du vent) : pente au vent bombée jusqu'à la crête en 1 - lee, face d'avalanche
    /// plane ensuite. Le creux, où la face rejoint la pente suivante, est arrondi ; la crête reste vive.
    /// </summary>
    public static float DuneProfile(float s, float lee)
    {
        var crest = 1f - lee;
        var h = s < crest ? 1f - MathF.Pow(1f - Math.Clamp(s / crest, 0f, 1f), 1.7f) : Math.Clamp((1f - s) / lee, 0f, 1f);
        const float k = 0.07f;
        return (MathF.Sqrt((h * h) + (k * k)) - k) / (MathF.Sqrt(1f + (k * k)) - k);
    }

    /// <summary>Champs lents en un point : lus dans la grille proche (bilinéaire, comme la carte), calculés sinon.</summary>
    public static Vector4 FieldsAt(float x, float z)
    {
        var tx = (((x - Center.X) / NearSize) + 0.5f) * Texels - 0.5f;
        var tz = (((z - Center.Y) / NearSize) + 0.5f) * Texels - 0.5f;
        if (tx < 0f || tz < 0f || tx >= Texels - 1 || tz >= Texels - 1)
        {
            return Fields(x, z);
        }

        var near = Near;
        var ix = (int)tx;
        var iz = (int)tz;
        var fx = tx - ix;
        var fz = tz - iz;
        var a = Texel(near, ix, iz);
        var b = Texel(near, ix + 1, iz);
        var c = Texel(near, ix, iz + 1);
        var d = Texel(near, ix + 1, iz + 1);
        return Vector4.Lerp(Vector4.Lerp(a, b, fx), Vector4.Lerp(c, d, fx), fz);
    }

    /// <summary>
    /// Champs lents calculés : x = déformation de la phase des grandes dunes (en périodes), y = leur hauteur (m), z = déformation de la phase
    /// secondaire, w = fond (m). Plusieurs échelles, aucune ne boucle : crêtes sinueuses, espacements et hauteurs qui varient, cols.
    /// </summary>
    public static Vector4 Fields(float x, float z)
    {
        var p = new Vector2(x, z);
        var warp = (1.5f * Noise(p / 900f, 11)) + (0.5f * Noise(p / 330f, 23)) + (0.18f * Noise(p / 140f, 37));
        var field = (0.65f * Noise(p / 1100f, 41)) + (0.35f * Noise(p / 2700f, 43));
        var height = (4f + (22f * SmoothStep(-0.4f, 0.55f, field))) * (0.72f + (0.28f * Noise(p / 260f, 47)));
        var warp2 = (1.1f * Noise(p / 500f, 53)) + (0.3f * Noise(p / 160f, 59));
        var floor = (14f * Noise(p / 1400f, 61)) + (5f * Noise(p / 480f, 67)) + (1.2f * Noise(p / 120f, 71));
        return new Vector4(warp, height, warp2, floor);
    }

    /// <summary>Crée et remplit une texture des champs (chargement, hors mesure).</summary>
    public static ITexture CreateTexture(IGpuDevice device, bool far)
    {
        var data = far ? Bake(FarSize) : Near;
        var texture = device.CreateTexture(TextureDesc.Image(Texels, Texels, PixelFormat.Rgba32Float, far ? "Désert : champs lointains" : "Désert : champs proches"));
        device.UploadTexture(texture, 0, MemoryMarshal.AsBytes(data.AsSpan()), Texels * 16);
        return texture;
    }

    private static float[] Bake(float size)
    {
        var data = new float[Texels * Texels * 4];
        var cell = size / Texels;
        var x0 = Center.X - (size / 2f);
        var z0 = Center.Y - (size / 2f);

        // Chargement seulement : Parallel.For y est permis (règle commune des scènes 2.0).
        Parallel.For(0, Texels, row =>
        {
            var z = z0 + ((row + 0.5f) * cell);
            for (var col = 0; col < Texels; col++)
            {
                var f = Fields(x0 + ((col + 0.5f) * cell), z);
                var i = ((row * Texels) + col) * 4;
                data[i] = f.X;
                data[i + 1] = f.Y;
                data[i + 2] = f.Z;
                data[i + 3] = f.W;
            }
        });
        return data;
    }

    private static Vector4 Texel(float[] data, int x, int z)
    {
        var i = ((z * Texels) + x) * 4;
        return new Vector4(data[i], data[i + 1], data[i + 2], data[i + 3]);
    }

    /// <summary>Bruit de gradient 2D (interpolation quintique), de -1 à 1 environ ; <paramref name="seed"/> choisit une couche.</summary>
    internal static float Noise(Vector2 p, uint seed)
    {
        var ix = MathF.Floor(p.X);
        var iz = MathF.Floor(p.Y);
        var fx = p.X - ix;
        var fz = p.Y - iz;
        var cx = (int)ix;
        var cz = (int)iz;
        var a = Corner(cx, cz, seed, fx, fz);
        var b = Corner(cx + 1, cz, seed, fx - 1f, fz);
        var c = Corner(cx, cz + 1, seed, fx, fz - 1f);
        var d = Corner(cx + 1, cz + 1, seed, fx - 1f, fz - 1f);
        var ux = fx * fx * fx * ((fx * ((fx * 6f) - 15f)) + 10f);
        var uz = fz * fz * fz * ((fz * ((fz * 6f) - 15f)) + 10f);
        return 1.4f * (a + ((b - a) * ux) + ((c - a) * uz) + ((a - b - c + d) * ux * uz));
    }

    internal static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }

    internal static float SmoothStep(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    private static float Corner(int x, int z, uint seed, float dx, float dz)
    {
        var h = Hash(((uint)x * 1597334677u) ^ Hash(((uint)z * 3812015801u) ^ (seed * 2798796415u)));
        var angle = h * (MathF.Tau / 4294967296f);
        return (MathF.Cos(angle) * dx) + (MathF.Sin(angle) * dz);
    }

    private static Vector2 Rotate(Vector2 v, float angle) => new((v.X * MathF.Cos(angle)) - (v.Y * MathF.Sin(angle)), (v.X * MathF.Sin(angle)) + (v.Y * MathF.Cos(angle)));
}
