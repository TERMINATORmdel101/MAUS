using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Fabrique les textures des matériaux de la ville sur le processeur, au chargement : aucun fichier, mêmes valeurs à chaque
/// lancement. Calculer ici plutôt que dans les shaders donne des niveaux de détail : la route ne scintille pas au loin, et chaque
/// matériau ne coûte qu'une ou deux lectures par pixel. Chaque image est en RVBA 8 bits ; ce que contient chaque composante est
/// décrit dans ville_materials.hlsli. Les bruits bouclent sur le bord de l'image : aucune couture.
/// </summary>
internal static class VilleMaterialBake
{
    /// <summary>Taille réelle d'une répétition (mètres) ; mêmes valeurs dans ville_materials.hlsli.</summary>
    public const float AsphaltTile = 2f;

    public const float ConcreteTile = 3f;

    /// <summary>16 briques de 22,5 cm, 48 rangs de 7,5 cm : joints compris.</summary>
    public const float BrickTile = 3.6f;

    public const float RustTile = 1.5f;

    public const float CrackTile = 12f;

    /// <summary>La rue n'a qu'une seule image, qui ne se répète pas le long de z.</summary>
    public const float StreetWidth = 16f;

    public const float StreetLength = VilleLayout.StreetEnd - VilleLayout.StreetStart;

    private const int BrickColumns = 16;
    private const int BrickCourses = 48;

    /// <summary>Distance couverte par les images de fissures : 0 à cette distance, 1 sur la fissure (mètres).</summary>
    private const float CrackRange = 0.06f;

    /// <summary>Asphalte : RG = normale, B = hauteur, A = part de cailloux clairs.</summary>
    public static byte[] Asphalt(int size)
    {
        const int Stones = 180;
        const int Sand = 430;
        var height = new float[size * size];
        var stone = new float[size * size];
        Parallel.For(0, size, y =>
        {
            for (var x = 0; x < size; x++)
            {
                var u = x / (float)size;
                var v = y / (float)size;
                Worley(u * Stones, v * Stones, Stones, Stones, 11u, out var f1, out var f2, out var id);
                var top = SmoothStep(0.06f, 0.30f, f2 - f1);
                var kind = Random01(id, 1u);
                var isStone = kind > 0.32f ? 1f : 0f;
                var stoneHeight = isStone * top * (0.55f + (0.45f * Random01(id, 2u))) * (1f - (0.4f * f1));

                Worley(u * Sand, v * Sand, Sand, Sand, 12u, out var s1, out var s2, out var sandId);
                var sandTop = SmoothStep(0.05f, 0.35f, s2 - s1);
                var sand = sandTop * 0.22f * Random01(sandId, 3u);

                var matrix = Value(u * 700f, v * 700f, 700, 700, 13u) * 0.12f;

                // Les plus hauts cailloux sont usés à plat par les pneus.
                height[(y * size) + x] = MathF.Min(MathF.Max(stoneHeight, matrix) + sand, 0.85f);
                stone[(y * size) + x] = Math.Clamp((isStone * top * (0.35f + (0.65f * Random01(id, 4u)))) + (sand * 0.9f), 0f, 1f);
            }
        });

        return Pack(height, stone, size, size, AsphaltTile / size, AsphaltTile / size, 0.003f, 0.5f);
    }

    /// <summary>Béton : RG = normale, B = hauteur, A = taches en nuages (sert aussi de grand bruit à tous les matériaux).</summary>
    public static byte[] Concrete(int size)
    {
        var height = new float[size * size];
        var stain = new float[size * size];
        Parallel.For(0, size, y =>
        {
            for (var x = 0; x < size; x++)
            {
                var u = x / (float)size;
                var v = y / (float)size;
                var body = Fbm(u, v, 4, 4, 7, 21u);
                var sand = Fbm(u, v, 128, 128, 3, 22u);
                Worley(u * 200f, v * 200f, 200, 200, 23u, out var f1, out _, out var id);
                var pit = Random01(id, 5u) > 0.72f ? SmoothStep(0.34f, 0.08f, f1) : 0f;
                height[(y * size) + x] = Math.Clamp(0.55f + ((body - 0.5f) * 0.55f) + ((sand - 0.5f) * 0.45f) - (pit * 0.42f), 0f, 1f);

                // Bords francs des coulures : le bruit plié donne des contours, pas un simple flou.
                var warpU = u + ((Fbm(u, v, 3, 3, 3, 24u) - 0.5f) * 0.18f);
                var warpV = v + ((Fbm(u, v, 3, 3, 3, 25u) - 0.5f) * 0.18f);
                var cloud = Fbm(Wrap01(warpU), Wrap01(warpV), 3, 3, 6, 26u);
                stain[(y * size) + x] = SmoothStep(0.26f, 0.74f, cloud);
            }
        });

        return Pack(height, stain, size, size, ConcreteTile / size, ConcreteTile / size, 0.0012f, 0.8f);
    }

    /// <summary>Briques en appareil courant : RG = normale, B = hauteur (joints sous 0,45), A = teinte propre à chaque brique.</summary>
    public static byte[] Brick(int size)
    {
        var height = new float[size * size];
        var tint = new float[size * size];
        Parallel.For(0, size, y =>
        {
            for (var x = 0; x < size; x++)
            {
                var u = x / (float)size;
                var v = y / (float)size;
                var rowPosition = v * BrickCourses;
                var course = (int)MathF.Floor(rowPosition);
                var columnPosition = (u * BrickColumns) + ((course & 1) * 0.5f);
                var column = (int)MathF.Floor(columnPosition);
                var wrapped = ((column % BrickColumns) + BrickColumns) % BrickColumns;
                var id = (uint)((course * BrickColumns) + wrapped + 1);

                // Chaque brique a sa taille, sa place et son relief, à quelques millimètres près.
                var localX = ((columnPosition - column - 0.5f) * 0.225f) - ((Random01(id, 1u) - 0.5f) * 0.003f);
                var localY = ((rowPosition - course - 0.5f) * 0.075f) - ((Random01(id, 2u) - 0.5f) * 0.0024f);
                var halfX = 0.1065f + (Random01(id, 3u) * 0.002f);
                var halfY = 0.0315f + (Random01(id, 4u) * 0.0015f);
                var dx = MathF.Abs(localX) - halfX + 0.003f;
                var dy = MathF.Abs(localY) - halfY + 0.003f;
                var outside = MathF.Sqrt((MathF.Max(dx, 0f) * MathF.Max(dx, 0f)) + (MathF.Max(dy, 0f) * MathF.Max(dy, 0f)));
                var distance = outside + MathF.Min(MathF.Max(dx, dy), 0f) - 0.003f;

                // Arêtes écornées, davantage sur certaines briques.
                var chipped = Random01(id, 5u) > 0.82f ? 0.014f : 0.005f;
                distance += (Fbm(u, v, 96, 96, 3, 31u) - 0.5f) * chipped;
                var mask = SmoothStep(0.0026f, -0.0026f, distance);

                var surface = 0.70f + (0.10f * Random01(id, 6u)) + ((Fbm(u, v, 48, 48, 5, 32u) - 0.5f) * 0.26f);
                var rounded = SmoothStep(0f, -0.009f, distance);
                var brickHeight = surface * (0.86f + (0.14f * rounded));
                var mortarHeight = 0.30f + ((Value(u * 384f, v * 384f, 384, 384, 33u) - 0.5f) * 0.14f);
                height[(y * size) + x] = Math.Clamp(mortarHeight + ((brickHeight - mortarHeight) * mask), 0f, 1f);
                tint[(y * size) + x] = Math.Clamp((Random01(id, 7u) * 0.72f) + ((Fbm(u, v, 24, 24, 3, 34u) - 0.5f) * 0.5f) + 0.14f, 0f, 1f);
            }
        });

        return Pack(height, tint, size, size, BrickTile / size, BrickTile / size, 0.008f, 0.7f);
    }

    /// <summary>Rouille : RG = normale, B = hauteur des écailles, A = ordre d'apparition (plus c'est haut, plus tôt ça rouille).</summary>
    public static byte[] Rust(int size)
    {
        var height = new float[size * size];
        var order = new float[size * size];
        Parallel.For(0, size, y =>
        {
            for (var x = 0; x < size; x++)
            {
                var u = x / (float)size;
                var v = y / (float)size;
                var warpU = Wrap01(u + ((Fbm(u, v, 5, 5, 3, 41u) - 0.5f) * 0.1f));
                var warpV = Wrap01(v + ((Fbm(u, v, 5, 5, 3, 42u) - 0.5f) * 0.1f));
                var blotch = Fbm(warpU, warpV, 6, 6, 7, 43u);
                Worley(u * 120f, v * 120f, 120, 120, 44u, out var f1, out var f2, out var id);
                var scale = SmoothStep(0.02f, 0.24f, f2 - f1) * (0.45f + (0.55f * Random01(id, 6u)));
                Worley(u * 300f, v * 300f, 300, 300, 45u, out var g1, out _, out var pitId);
                var pit = Random01(pitId, 7u) > 0.6f ? SmoothStep(0.34f, 0.05f, g1) : 0f;
                var grain = Fbm(u, v, 96, 96, 3, 46u);
                height[(y * size) + x] = Math.Clamp((scale * 0.55f) + ((grain - 0.5f) * 0.8f) + 0.25f - (pit * 0.3f), 0f, 1f);
                order[(y * size) + x] = SmoothStep(0.30f, 0.70f, blotch + ((grain - 0.5f) * 0.2f));
            }
        });

        return Pack(height, order, size, size, RustTile / size, RustTile / size, 0.0015f, 0.9f);
    }

    /// <summary>
    /// Fissures, en distance : nettes de près malgré la taille des pixels. R = faïençage serré (cases de 30 cm), G = longues fissures
    /// qui s'arrêtent et repartent, B et A = variations de largeur. Le module choisit où elles apparaissent.
    /// </summary>
    public static byte[] Cracks(int size)
    {
        const int Fine = 40;
        const int LongX = 6;
        const int LongY = 4;
        var pixels = new byte[size * size * 4];
        Parallel.For(0, size, y =>
        {
            for (var x = 0; x < size; x++)
            {
                var u = x / (float)size;
                var v = y / (float)size;
                var warpX = Fbm(u, v, 24, 24, 3, 91u) - 0.5f;
                var warpY = Fbm(u, v, 24, 24, 3, 92u) - 0.5f;
                var fineEdge = WorleyEdge((u * Fine) + warpX, (v * Fine) + warpY, Fine, Fine, 93u, out _) * (CrackTile / Fine);

                var bendX = ((Fbm(u, v, 5, 5, 4, 94u) - 0.5f) * 1.4f) + ((Fbm(u, v, 64, 64, 2, 95u) - 0.5f) * 0.1f);
                var bendY = ((Fbm(u, v, 5, 5, 4, 96u) - 0.5f) * 1.4f) + ((Fbm(u, v, 64, 64, 2, 97u) - 0.5f) * 0.1f);
                var longEdge = WorleyEdge((u * LongX) + bendX, (v * LongY) + bendY, LongX, LongY, 98u, out var edgeId) * (CrackTile / LongX);
                var o = ((y * size) + x) * 4;
                pixels[o] = ToByte(1f - (fineEdge / CrackRange));
                pixels[o + 1] = ToByte(Random01(edgeId, 9u) > 0.45f ? 1f - (longEdge / CrackRange) : 0f);
                pixels[o + 2] = ToByte(Fbm(u, v, 40, 40, 3, 99u));
                pixels[o + 3] = ToByte(Fbm(u, v, 160, 160, 2, 100u));
            }
        });

        return pixels;
    }

    /// <summary>
    /// Toute la rue en une seule image, sans répétition le long de z. R = creux du sol, en rang de 0 à 1 parmi ceux de la chaussée :
    /// « R &lt; 0,3 » couvre 30 % de la chaussée, d'où un niveau d'eau qu'on choisit sans tâtonner. G = bords des rapiéçages, en distance.
    /// B = rapiéçages (0 dehors, sinon leur âge). A = usure et saletés.
    /// </summary>
    public static byte[] Street(int width, int length)
    {
        var patches = MakePatches();
        var count = width * length;
        var raw = new float[count];
        var pixels = new byte[count * 4];
        Parallel.For(0, length, y =>
        {
            var worldZ = ((y + 0.5f) / length * StreetLength) + VilleLayout.StreetStart;
            var row = patches.Where(p => worldZ > p.ZMin - 0.2f && worldZ < p.ZMax + 0.2f).ToArray();
            for (var x = 0; x < width; x++)
            {
                var worldX = ((x + 0.5f) / width * StreetWidth) - (StreetWidth / 2f);
                var inside = StreetInside(worldX, worldZ, row, out var patchAge, out var patchEdge);
                raw[(y * width) + x] = StreetHollow(worldX, worldZ, inside);
                var o = ((y * width) + x) * 4;
                pixels[o + 1] = ToByte(1f - (patchEdge / CrackRange));
                pixels[o + 2] = ToByte(inside ? 0.3f + (0.7f * patchAge) : 0f);
                pixels[o + 3] = ToByte(StreetWear(worldX, worldZ));
            }
        });

        Equalize(raw, width, length, pixels);
        return pixels;
    }

    /// <summary>Vrai si <paramref name="pixels"/> se raccordent de part et d'autre du bord : pour vérifier une texture répétée.</summary>
    internal static float WrapError(byte[] pixels, int size, int channel)
    {
        var worst = 0f;
        for (var i = 0; i < size; i++)
        {
            var edge = MathF.Abs(pixels[(((size - 1) * size) + i) * 4 + channel] - pixels[(i * 4) + channel]);
            var inner = MathF.Abs(pixels[(((size - 2) * size) + i) * 4 + channel] - pixels[(((size - 1) * size) + i) * 4 + channel]);
            worst = MathF.Max(worst, edge - inner);
        }

        return worst / 255f;
    }

    private static bool StreetInside(float x, float z, VilleMaterialPatch[] row, out float age, out float edge)
    {
        var inside = false;
        age = 0f;
        edge = float.MaxValue;
        foreach (var patch in row)
        {
            var dx = MathF.Abs(x - ((patch.XMin + patch.XMax) / 2f)) - ((patch.XMax - patch.XMin) / 2f);
            var dz = MathF.Abs(z - ((patch.ZMin + patch.ZMax) / 2f)) - ((patch.ZMax - patch.ZMin) / 2f);
            if (dx < 0f && dz < 0f)
            {
                inside = true;
                age = patch.Age;
            }

            var border = MathF.Abs(MathF.Max(dx, dz));
            edge = MathF.Min(edge, border + ((Noise(x, z, 3f, 58u) - 0.5f) * 0.012f));
        }

        return inside;
    }

    /// <summary>Hauteur du sol, avant le classement : bombé, ornières, ondulations, de quoi faire de vraies flaques et non des taches rondes.</summary>
    private static float StreetHollow(float x, float z, bool patched)
    {
        var distance = MathF.Abs(x);
        var large = (Noise(x, z, 0.09f, 51u) * 0.55f) + (Noise(x, z, 0.19f, 52u) * 0.45f);
        var medium = Noise(x, z, 0.5f, 53u);
        var small = (Noise(x, z, 1.7f, 54u) * 0.65f) + (Noise(x, z, 5.5f, 55u) * 0.35f);
        var relief = ((large - 0.5f) * 1.35f) + ((medium - 0.5f) * 0.5f) + ((small - 0.5f) * 0.24f);
        if (distance >= VilleLayout.RoadHalfWidth)
        {
            return relief + 0.25f;
        }

        var crown = distance / VilleLayout.RoadHalfWidth;
        var gutter = SmoothStep(3.5f, 4.45f, distance);
        var rutDepth = 0.4f + (0.6f * Noise(x, z, 0.04f, 56u));
        var ruts = (Bump(distance, 1.35f, 0.34f) + Bump(distance, 3.15f, 0.34f)) * rutDepth;
        return relief + (crown * crown * -0.25f) - (gutter * 0.42f) - (ruts * 0.3f) + (patched ? 0.06f : 0f);
    }

    /// <summary>Usure : sombre sur les voies (gouttes d'huile, pneus), clair et sale vers les bordures.</summary>
    private static float StreetWear(float x, float z)
    {
        var distance = MathF.Abs(x);
        var patches = (Noise(x, z, 0.6f, 81u) * 0.6f) + (Noise(x, z, 2.1f, 82u) * 0.4f);
        var oil = Bump(distance, 2.25f, 0.42f) * (0.5f + (0.5f * Noise(x, z, 0.3f, 83u)));
        var curb = SmoothStep(3.9f, 4.4f, distance) * (1f - SmoothStep(4.45f, 4.55f, distance));
        return Math.Clamp(0.5f + ((patches - 0.5f) * 0.9f) - (oil * 0.3f) + (curb * 0.28f), 0f, 1f);
    }

    private static VilleMaterialPatch[] MakePatches()
    {
        var random = new Random(20261103);
        var patches = new VilleMaterialPatch[84];
        for (var i = 0; i < patches.Length; i++)
        {
            var trench = i % 7 == 0;
            var width = trench ? 0.8f + random.NextSingle() : 1f + (random.NextSingle() * 2.4f);
            var length = trench ? 10f + (random.NextSingle() * 22f) : 1.5f + (random.NextSingle() * 7f);
            var x = -4.3f + (random.NextSingle() * (8.6f - width));
            var z = VilleLayout.StreetStart + (random.NextSingle() * (StreetLength - length));
            patches[i] = new VilleMaterialPatch(x, x + width, z, z + length, random.NextSingle());
        }

        return patches;
    }

    /// <summary>Remplace les hauteurs par leur rang parmi celles de la chaussée : voir <see cref="Street"/>.</summary>
    private static void Equalize(float[] raw, int width, int length, byte[] pixels)
    {
        const int Bins = 4096;
        var low = float.MaxValue;
        var high = float.MinValue;
        var firstRoad = (int)((StreetWidth / 2f - VilleLayout.RoadHalfWidth) / StreetWidth * width);
        var lastRoad = width - firstRoad;
        for (var y = 0; y < length; y++)
        {
            for (var x = firstRoad; x < lastRoad; x++)
            {
                low = MathF.Min(low, raw[(y * width) + x]);
                high = MathF.Max(high, raw[(y * width) + x]);
            }
        }

        var histogram = new long[Bins];
        var span = MathF.Max(high - low, 1e-5f);
        var total = 0L;
        for (var y = 0; y < length; y++)
        {
            for (var x = firstRoad; x < lastRoad; x++)
            {
                histogram[Math.Clamp((int)((raw[(y * width) + x] - low) / span * Bins), 0, Bins - 1)]++;
                total++;
            }
        }

        var rank = new float[Bins];
        var sum = 0L;
        for (var i = 0; i < Bins; i++)
        {
            sum += histogram[i];
            rank[i] = sum / (float)total;
        }

        Parallel.For(0, length, y =>
        {
            for (var x = 0; x < width; x++)
            {
                var bin = Math.Clamp((int)((raw[(y * width) + x] - low) / span * Bins), 0, Bins - 1);
                pixels[((y * width) + x) * 4] = ToByte(rank[bin]);
            }
        });
    }

    /// <summary>Assemble une image : normale d'après la hauteur (en mètres, donc la vraie pente), hauteur, et une valeur libre.</summary>
    private static byte[] Pack(float[] height, float[] extra, int width, int rows, float texelU, float texelV, float relief, float strength)
    {
        var pixels = new byte[width * rows * 4];
        Parallel.For(0, rows, y =>
        {
            var up = ((y + rows - 1) % rows) * width;
            var down = ((y + 1) % rows) * width;
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                var left = (x + width - 1) % width;
                var right = (x + 1) % width;
                var slopeU = (height[row + right] - height[row + left]) * relief / (2f * texelU) * strength;
                var slopeV = (height[down + x] - height[up + x]) * relief / (2f * texelV) * strength;
                var normal = Vector3.Normalize(new Vector3(-slopeU, -slopeV, 1f));
                var o = (row + x) * 4;
                pixels[o] = ToByte((normal.X * 0.5f) + 0.5f);
                pixels[o + 1] = ToByte((normal.Y * 0.5f) + 0.5f);
                pixels[o + 2] = ToByte(height[row + x]);
                pixels[o + 3] = ToByte(extra[row + x]);
            }
        });

        return pixels;
    }

    private static byte ToByte(float value) => (byte)Math.Clamp((int)((value * 255f) + 0.5f), 0, 255);

    private static float Wrap01(float value) => value - MathF.Floor(value);

    private static float SmoothStep(float from, float to, float value)
    {
        var k = Math.Clamp((value - from) / (to - from), 0f, 1f);
        return k * k * (3f - (2f * k));
    }

    private static float Bump(float value, float center, float width)
    {
        var k = (value - center) / width;
        return MathF.Exp(-k * k);
    }

    private static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }

    private static float Random01(uint id, uint salt) => Hash(id ^ (salt * 2654435761u)) / (float)uint.MaxValue;

    private static float Lattice(int x, int y, int periodX, int periodY, uint seed)
    {
        var wx = ((x % periodX) + periodX) % periodX;
        var wy = ((y % periodY) + periodY) % periodY;
        return Hash(Hash((uint)wx ^ (seed * 16777619u)) ^ (uint)wy) / (float)uint.MaxValue;
    }

    /// <summary>Bruit de valeur qui boucle sur <paramref name="periodX"/> × <paramref name="periodY"/> cases.</summary>
    private static float Value(float x, float y, int periodX, int periodY, uint seed)
    {
        var ix = (int)MathF.Floor(x);
        var iy = (int)MathF.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        var sx = fx * fx * fx * ((fx * ((fx * 6f) - 15f)) + 10f);
        var sy = fy * fy * fy * ((fy * ((fy * 6f) - 15f)) + 10f);
        var a = Lattice(ix, iy, periodX, periodY, seed);
        var b = Lattice(ix + 1, iy, periodX, periodY, seed);
        var c = Lattice(ix, iy + 1, periodX, periodY, seed);
        var d = Lattice(ix + 1, iy + 1, periodX, periodY, seed);
        return a + ((b - a) * sx) + ((c - a) * sy) + ((a - b - c + d) * sx * sy);
    }

    private static float Fbm(float u, float v, int periodX, int periodY, int octaves, uint seed)
    {
        var sum = 0f;
        var weight = 0.5f;
        var total = 0f;
        for (var i = 0; i < octaves; i++)
        {
            sum += weight * Value(u * periodX, v * periodY, periodX, periodY, seed + ((uint)i * 131u));
            total += weight;
            weight *= 0.5f;
            periodX *= 2;
            periodY *= 2;
        }

        return sum / total;
    }

    /// <summary>Bruit à l'échelle de la rue, en mètres, pour <paramref name="frequency"/> cases par mètre ; boucle sur l'image de la rue.</summary>
    private static float Noise(float x, float z, float frequency, uint seed)
    {
        var px = Math.Max(1, (int)MathF.Round(StreetWidth * frequency));
        var pz = Math.Max(1, (int)MathF.Round(StreetLength * frequency));
        return Value((x + (StreetWidth / 2f)) / StreetWidth * px, (z - VilleLayout.StreetStart) / StreetLength * pz, px, pz, seed);
    }

    /// <summary>Bruit cellulaire de S. Worley (1996), qui boucle : distances aux deux points les plus proches, en cases, et numéro du plus proche.</summary>
    private static void Worley(float x, float y, int periodX, int periodY, uint seed, out float f1, out float f2, out uint id)
    {
        var ix = (int)MathF.Floor(x);
        var iy = (int)MathF.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        var d1 = 64f;
        var d2 = 64f;
        id = 0u;
        for (var j = -1; j <= 1; j++)
        {
            for (var i = -1; i <= 1; i++)
            {
                var wx = (((ix + i) % periodX) + periodX) % periodX;
                var wy = (((iy + j) % periodY) + periodY) % periodY;
                var h = Hash(Hash((uint)wx ^ (seed * 16777619u)) ^ (uint)wy);
                var ox = i + ((h & 0xFFFF) / 65535f) - fx;
                var oy = j + ((h >> 16) / 65535f) - fy;
                var d = (ox * ox) + (oy * oy);
                if (d < d1)
                {
                    d2 = d1;
                    d1 = d;
                    id = h;
                }
                else if (d < d2)
                {
                    d2 = d;
                }
            }
        }

        f1 = MathF.Sqrt(d1);
        f2 = MathF.Sqrt(d2);
    }

    /// <summary>Distance à la frontière entre les deux cellules les plus proches (bissectrice : vraie distance, en cases), et numéro de cette frontière.</summary>
    private static float WorleyEdge(float x, float y, int periodX, int periodY, uint seed, out uint edgeId)
    {
        var ix = (int)MathF.Floor(x);
        var iy = (int)MathF.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        var d1 = 64f;
        var d2 = 64f;
        var near = Vector2.Zero;
        var second = Vector2.Zero;
        var id1 = 0u;
        var id2 = 0u;
        for (var j = -1; j <= 1; j++)
        {
            for (var i = -1; i <= 1; i++)
            {
                var wx = (((ix + i) % periodX) + periodX) % periodX;
                var wy = (((iy + j) % periodY) + periodY) % periodY;
                var h = Hash(Hash((uint)wx ^ (seed * 16777619u)) ^ (uint)wy);
                var offset = new Vector2(i + ((h & 0xFFFF) / 65535f) - fx, j + ((h >> 16) / 65535f) - fy);
                var d = offset.LengthSquared();
                if (d < d1)
                {
                    d2 = d1;
                    second = near;
                    id2 = id1;
                    d1 = d;
                    near = offset;
                    id1 = h;
                }
                else if (d < d2)
                {
                    d2 = d;
                    second = offset;
                    id2 = h;
                }
            }
        }

        edgeId = id1 ^ id2;
        var between = second - near;
        return Vector2.Dot((near + second) * 0.5f, between / MathF.Max(between.Length(), 1e-5f));
    }

    private readonly record struct VilleMaterialPatch(float XMin, float XMax, float ZMin, float ZMax, float Age);
}
