namespace Maus.Bench.Scenes.Montagne.Cpu;

/// <summary>
/// Ce que le processeur sait du sol, d'après les mêmes formules que les shaders (montagne.hlsl et montagne_matieres.hlsl) : bruit de
/// gradient, détail du relief sous 17 m, relief lissé, neige, paroi qui domine le point, ravine. Sert à ne planter un arbre que là
/// où la carte dessinera de la pelouse : ni neige, ni paroi, ni coulée d'éboulis, ni lit de torrent, et jamais sur une pente raide,
/// bosses du détail comprises. Opérations exactes seulement (sinus et cosinus par série, pas ceux de la bibliothèque) : le même
/// résultat sur tous les PC. Les photographies et les stries de la pente ne sont pas portées : une marge en tient lieu.
/// </summary>
internal sealed class MontagneSoil
{
    /// <summary>Ligne de la neige et sa pente limite : mêmes valeurs que montagne_matieres.hlsl (SnowLineBase, SnowSteepCap).</summary>
    public const float SnowLineBase = 5650f;

    public const float SnowSteepCap = 0.40f;

    private const int Size = MontagneRelief.Size;
    private const float Cell = MontagneRelief.Cell;
    private const float Tau = 6.28318530718f;

    private readonly float[][] _levels;

    public MontagneSoil(MontagneRelief relief)
    {
        ArgumentNullException.ThrowIfNull(relief);

        // Niveaux du relief (moyenne 2 × 2), comme la texture de la carte : 17, 34, 68, 135 et 270 m par point.
        _levels = new float[5][];
        _levels[0] = relief.Heights;
        var side = Size;
        for (var level = 1; level < _levels.Length; level++)
        {
            var source = _levels[level - 1];
            var half = side / 2;
            var next = new float[half * half];
            for (var y = 0; y < half; y++)
            {
                for (var x = 0; x < half; x++)
                {
                    var o = (y * 2 * side) + (x * 2);
                    next[(y * half) + x] = (source[o] + source[o + 1] + source[o + side] + source[o + side + 1]) * 0.25f;
                }
            }

            _levels[level] = next;
            side = half;
        }
    }

    /// <summary>Champs lents du sol en un point : ceux de la carte du sol (GroundBakePS) dont la règle des arbres a besoin.</summary>
    public readonly record struct Fields(float Steep, float Wall, float Channel, float Snow);

    /// <summary>Altitude du relief lissé (MapHeight du shader à un niveau entier), bilinéaire, repliée en miroir au-delà du bord.</summary>
    public float Height(float x, float z, int level)
    {
        var side = Size >> level;
        const float extent = 2f * MontagneRelief.HalfExtent;
        var px = (MirrorUnit((x / extent) + 0.5f) * side) - 0.5f;
        var py = (MirrorUnit(0.5f - (z / extent)) * side) - 0.5f;
        var x0 = Math.Clamp((int)MathF.Floor(px), 0, side - 1);
        var y0 = Math.Clamp((int)MathF.Floor(py), 0, side - 1);
        var x1 = Math.Min(x0 + 1, side - 1);
        var y1 = Math.Min(y0 + 1, side - 1);
        var fx = Math.Clamp(px - x0, 0f, 1f);
        var fy = Math.Clamp(py - y0, 0f, 1f);
        var h = _levels[level];
        var top = h[(y0 * side) + x0] + ((h[(y0 * side) + x1] - h[(y0 * side) + x0]) * fx);
        var bottom = h[(y1 * side) + x0] + ((h[(y1 * side) + x1] - h[(y1 * side) + x0]) * fx);
        return top + ((bottom - top) * fy);
    }

    /// <summary>Le sol tel que la carte le dessine de près : relief et détail (DetailHeight du shader, sans son extinction au loin).</summary>
    public float Surface(float x, float z) => Height(x, z, 0) + Detail(x, z);

    /// <summary>Carré de la pente du sol dessiné (bosses du détail comprises), mesurée sur 2 × <paramref name="e"/> mètres.</summary>
    public float SurfaceSlopeSquared(float x, float z, float e)
    {
        var sx = (Surface(x + e, z) - Surface(x - e, z)) / (2f * e);
        var sz = (Surface(x, z + e) - Surface(x, z - e)) / (2f * e);
        return (sx * sx) + (sz * sz);
    }

    /// <summary>
    /// Raideur du relief lissé (1 − cosinus de la pente), paroi qui domine le point (0 à 1), fond de ravine (0 à 1), et tenue de
    /// la neige : positive là où la carte en dessine à coup sûr, à comparer à une marge négative (le grain des photographies et
    /// les stries de la pente, qui déchirent ses bords, ne sont pas connus ici). <paramref name="bump"/> : hauteur du détail au
    /// point (les creux gardent la neige près de sa ligne).
    /// </summary>
    public Fields At(float x, float z, float bump)
    {
        const float e = Cell * 2f;
        var sx = Height(x - e, z, 1) - Height(x + e, z, 1);
        var sz = Height(x, z - e, 1) - Height(x, z + e, 1);
        var flat = MathF.Sqrt((sx * sx) + (sz * sz));
        var length = MathF.Sqrt((sx * sx) + (4f * e * e) + (sz * sz));
        var steep = 1f - (2f * e / length);
        var down = MathF.Max(flat, 1e-3f);
        var dx = sx / down;
        var dz = sz / down;

        var here1 = Height(x, z, 1);
        var here2 = Height(x, z, 2);
        var above = MathF.Max(
            (Height(x - (dx * 160f), z - (dz * 160f), 2) - here2) / 160f,
            (Height(x - (dx * 420f), z - (dz * 420f), 3) - Height(x, z, 3)) / 420f);
        var wall = Smooth(0.7f, 1.1f, above);

        // Ravine : le relief se creuse en travers de la pente (à 34 m et à 68 m).
        var ax = -dz;
        var az = dx;
        var hollow1 = (Height(x + (ax * e), z + (az * e), 1) + Height(x - (ax * e), z - (az * e), 1) - (2f * here1)) / e;
        var hollow2 = (Height(x + (ax * e * 2f), z + (az * e * 2f), 2) + Height(x - (ax * e * 2f), z - (az * e * 2f), 2) - (2f * here2)) / (e * 2f);
        var channel = Smooth(0.06f, 0.30f, MathF.Max(hollow1, hollow2));

        // Neige, comme dans Material : ligne vers 5 650 m, plus basse sur les faces nord et à l'ombre (estimée ici d'après
        // l'exposition : la carte du sol la mesure par trois soleils), tenue sur les replats et dans les creux près de la ligne.
        var big = Math.Clamp(Fbm(x / 2600f, z / 2600f, 4), -0.83f, 0.83f);
        var mid = Math.Clamp(Fbm(x / 380f, z / 380f, 3), -0.83f, 0.83f);
        var patch = Math.Clamp(Fbm((x / 150f) + 7f, (z / 150f) + 7f, 3), -0.83f, 0.83f);
        var crest = Math.Clamp(Height(x, z, 0) - Height(x, z, 4), -100f, 100f);
        var north = sz / length;
        var shade = 0.15f + (0.6f * Smooth(0.05f, 0.5f, north));
        var altitude = Height(x, z, 0) + bump;
        var line = SnowLineBase + (big * 550f) - (north * 300f) - (shade * 220f);
        var snow = (2f * e / length) - 0.74f + MathF.Min((altitude - line) / 2200f, SnowSteepCap) + (mid * 0.07f) + (patch * 0.10f)
            - ((Math.Clamp(crest / 600f, -0.10f, 0.10f) + (bump * 0.004f)) * Math.Clamp(1f - ((line - altitude) / 600f), 0f, 1f));
        return new Fields(steep, wall, channel, snow);
    }

    /// <summary>Détail du relief sous la résolution des données, vu de près (DetailHeight du shader à distance nulle).</summary>
    public static float Detail(float x, float z)
    {
        var ridged = 1f - MathF.Abs(Noise(x / 46f, z / 46f));
        return (Fbm(x / 140f, z / 140f, 3) * 22f) + (ridged * ridged * 7f) + (Noise(x / 9f, z / 9f) * 1.6f);
    }

    /// <summary>Bruit de gradient 2D du shader (Noise2).</summary>
    public static float Noise(float x, float y)
    {
        var fx0 = MathF.Floor(x);
        var fy0 = MathF.Floor(y);
        var ix = (int)fx0;
        var iy = (int)fy0;
        var fx = x - fx0;
        var fy = y - fy0;
        var ux = fx * fx * fx * ((fx * ((fx * 6f) - 15f)) + 10f);
        var uy = fy * fy * fy * ((fy * ((fy * 6f) - 15f)) + 10f);
        var a = Corner(ix, iy, fx, fy);
        var b = Corner(ix + 1, iy, fx - 1f, fy);
        var c = Corner(ix, iy + 1, fx, fy - 1f);
        var d = Corner(ix + 1, iy + 1, fx - 1f, fy - 1f);
        var top = a + ((b - a) * ux);
        var bottom = c + ((d - c) * ux);
        return (top + ((bottom - top) * uy)) * 1.4f;
    }

    /// <summary>Somme d'octaves du shader (Fbm2).</summary>
    public static float Fbm(float x, float y, int octaves)
    {
        var sum = 0f;
        var amplitude = 0.5f;
        for (var o = 0; o < octaves; o++)
        {
            sum += amplitude * Noise(x, y);
            var nx = (x * 1.6f) - (y * 1.2f);
            y = (x * 1.2f) + (y * 1.6f);
            x = nx;
            amplitude *= 0.5f;
        }

        return sum;
    }

    /// <summary>Produit du gradient d'un coin de case (Gradient2 du shader) par l'écart au coin.</summary>
    private static float Corner(int cx, int cy, float fx, float fy)
    {
        var h = Hash(((uint)cx * 1597334677u) ^ Hash((uint)cy * 3812015801u));
        SinCos(h * (Tau / 4294967296f), out var sin, out var cos);
        return (cos * fx) + (sin * fy);
    }

    /// <summary>Sinus et cosinus d'un angle de 0 à un tour, par série en double : exacts à 1e-9 près, les mêmes partout.</summary>
    private static void SinCos(float angle, out float sin, out float cos)
    {
        const double quarter = Math.PI / 2.0;
        double a = angle;
        var k = (int)(a / quarter);
        var x = a - (k * quarter);
        var x2 = x * x;
        var s = x * (1.0 - (x2 / 6.0 * (1.0 - (x2 / 20.0 * (1.0 - (x2 / 42.0 * (1.0 - (x2 / 72.0 * (1.0 - (x2 / 110.0 * (1.0 - (x2 / 156.0))))))))))));
        var c = 1.0 - (x2 / 2.0 * (1.0 - (x2 / 12.0 * (1.0 - (x2 / 30.0 * (1.0 - (x2 / 56.0 * (1.0 - (x2 / 90.0 * (1.0 - (x2 / 132.0 * (1.0 - (x2 / 182.0)))))))))))));
        switch (k & 3)
        {
            case 0:
                sin = (float)s;
                cos = (float)c;
                break;
            case 1:
                sin = (float)c;
                cos = (float)-s;
                break;
            case 2:
                sin = (float)-s;
                cos = (float)-c;
                break;
            default:
                sin = (float)-c;
                cos = (float)s;
                break;
        }
    }

    private static float MirrorUnit(float u)
    {
        var m = (u * 0.5f) - MathF.Floor(u * 0.5f);
        m *= 2f;
        return m > 1f ? 2f - m : m;
    }

    private static float Smooth(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    /// <summary>Mélange d'entiers de type « PCG » (le même que HashU des shaders).</summary>
    private static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }
}
