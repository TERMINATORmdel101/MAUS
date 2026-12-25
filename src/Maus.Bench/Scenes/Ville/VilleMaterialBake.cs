using System.Numerics;
using System.Runtime.CompilerServices;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Fabrique les textures des matériaux de la ville sur le processeur, au chargement : aucun fichier, mêmes valeurs à chaque
/// lancement. Calculer ici plutôt que dans les shaders donne des niveaux de détail : la route ne scintille pas au loin, et chaque
/// matériau ne coûte qu'une ou deux lectures par pixel. Chaque image est en RVBA 8 bits ; ce que contient chaque composante est
/// décrit dans ville_materials.hlsli. Les bruits bouclent sur le bord de l'image : aucune couture.
/// Le joueur attend devant ce calcul. Deux règles le gardent court, sans changer un octet : une case de bruit est tirée une fois, pas à
/// chaque point qu'elle couvre (<see cref="Clouds"/>, <see cref="Cells"/>) ; les boucles sont optimisées dès leur premier tour
/// (AggressiveOptimization), car .NET ne le fait sinon qu'après un dixième de seconde, la moitié de leur durée.
/// </summary>
internal static class VilleMaterialBake
{
    /// <summary>Taille réelle d'une répétition (mètres) ; mêmes valeurs dans ville_materials.hlsli.</summary>
    public const float ConcreteTile = 3f;

    public const float CrackTile = 12f;

    /// <summary>La rue n'a qu'une seule image, qui ne se répète pas le long de z.</summary>
    public const float StreetWidth = 16f;

    public const float StreetLength = VilleLayout.StreetEnd - VilleLayout.StreetStart;

    /// <summary>Distance couverte par les images de fissures : 0 à cette distance, 1 sur la fissure (mètres).</summary>
    private const float CrackRange = 0.06f;

    /// <summary>Rapiéçages de la chaussée : une seule liste pour l'image de la rue et pour le sol abîmé (<see cref="VilleGroundShape"/>).</summary>
    internal static VilleMaterialPatch[] Patches { get; } = MakePatches();

    /// <summary>Béton : RG = normale, B = hauteur, A = taches en nuages (sert aussi de grand bruit à tous les matériaux).</summary>
    public static byte[] Concrete(int size, ParallelOptions loops)
    {
        var height = new float[size * size];
        var stain = new float[size * size];
        var columns = Columns(size);
        var bodies = new Clouds(4, 4, 7, 21u);
        var sands = new Clouds(128, 128, 3, 22u);
        var pits = new Cells(200, 200, 23u);
        var warpsU = new Clouds(3, 3, 3, 24u);
        var warpsV = new Clouds(3, 3, 3, 25u);
        var clouds = new Clouds(3, 3, 6, 26u);
        Parallel.For(0, size, loops, Row);
        return Pack(height, stain, size, size, ConcreteTile / size, ConcreteTile / size, 0.0012f, 0.8f, loops);

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void Row(int y)
        {
            Span<float> body = stackalloc float[size];
            Span<float> sand = stackalloc float[size];
            Span<float> bendU = stackalloc float[size];
            Span<float> bendV = stackalloc float[size];
            var v = y / (float)size;
            bodies.Line(columns, v, body);
            sands.Line(columns, v, sand);
            warpsU.Line(columns, v, bendU);
            warpsV.Line(columns, v, bendV);
            for (var x = 0; x < size; x++)
            {
                var u = columns[x];
                var f1 = pits.Nearest(u * 200f, v * 200f, out var id);
                var pit = Random01(id, 5u) > 0.72f ? SmoothStep(0.34f, 0.08f, f1) : 0f;
                height[(y * size) + x] = Math.Clamp(0.55f + ((body[x] - 0.5f) * 0.55f) + ((sand[x] - 0.5f) * 0.45f) - (pit * 0.42f), 0f, 1f);

                // Bords francs des coulures : le bruit plié donne des contours, pas un simple flou.
                var warpU = u + ((bendU[x] - 0.5f) * 0.18f);
                var warpV = v + ((bendV[x] - 0.5f) * 0.18f);
                stain[(y * size) + x] = SmoothStep(0.26f, 0.74f, clouds.At(Wrap01(warpU), Wrap01(warpV)));
            }
        }
    }

    /// <summary>
    /// Fissures, en distance : nettes de près malgré la taille des pixels. R = faïençage serré (cases de 30 cm), G = longues fissures
    /// qui s'arrêtent et repartent, B et A = variations de largeur. Le module choisit où elles apparaissent.
    /// </summary>
    public static byte[] Cracks(int size, ParallelOptions loops)
    {
        const int Fine = 40;
        const int LongX = 6;
        const int LongY = 4;
        var pixels = new byte[size * size * 4];
        var columns = Columns(size);
        var warpsX = new Clouds(24, 24, 3, 91u);
        var warpsY = new Clouds(24, 24, 3, 92u);
        var fine = new Cells(Fine, Fine, 93u);
        var bendsX = new Clouds(5, 5, 4, 94u);
        var ripplesX = new Clouds(64, 64, 2, 95u);
        var bendsY = new Clouds(5, 5, 4, 96u);
        var ripplesY = new Clouds(64, 64, 2, 97u);
        var large = new Cells(LongX, LongY, 98u);
        var widths = new Clouds(40, 40, 3, 99u);
        var grains = new Clouds(160, 160, 2, 100u);
        Parallel.For(0, size, loops, Row);
        return pixels;

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void Row(int y)
        {
            Span<float> warpX = stackalloc float[size];
            Span<float> warpY = stackalloc float[size];
            Span<float> wideX = stackalloc float[size];
            Span<float> wideY = stackalloc float[size];
            Span<float> tightX = stackalloc float[size];
            Span<float> tightY = stackalloc float[size];
            Span<float> width = stackalloc float[size];
            Span<float> grain = stackalloc float[size];
            var v = y / (float)size;
            warpsX.Line(columns, v, warpX);
            warpsY.Line(columns, v, warpY);
            bendsX.Line(columns, v, wideX);
            bendsY.Line(columns, v, wideY);
            ripplesX.Line(columns, v, tightX);
            ripplesY.Line(columns, v, tightY);
            widths.Line(columns, v, width);
            grains.Line(columns, v, grain);
            for (var x = 0; x < size; x++)
            {
                var u = columns[x];
                var fineEdge = fine.Edge((u * Fine) + (warpX[x] - 0.5f), (v * Fine) + (warpY[x] - 0.5f), out _) * (CrackTile / Fine);

                var bendX = ((wideX[x] - 0.5f) * 1.4f) + ((tightX[x] - 0.5f) * 0.1f);
                var bendY = ((wideY[x] - 0.5f) * 1.4f) + ((tightY[x] - 0.5f) * 0.1f);
                var longEdge = large.Edge((u * LongX) + bendX, (v * LongY) + bendY, out var edgeId) * (CrackTile / LongX);
                var o = ((y * size) + x) * 4;
                pixels[o] = ToByte(1f - (fineEdge / CrackRange));
                pixels[o + 1] = ToByte(Random01(edgeId, 9u) > 0.45f ? 1f - (longEdge / CrackRange) : 0f);
                pixels[o + 2] = ToByte(width[x]);
                pixels[o + 3] = ToByte(grain[x]);
            }
        }
    }

    /// <summary>
    /// Toute la rue en une seule image, sans répétition le long de z. R = petits nuages de la chaussée ; sur le trottoir, état de la dalle
    /// (<see cref="VilleSlabState"/>), le même sur toute sa surface. G = bords des rapiéçages, en distance. B = rapiéçages (0 dehors, sinon
    /// leur âge). A = usure et saletés.
    /// </summary>
    public static byte[] Street(int width, int length, ParallelOptions loops)
    {
        var pixels = new byte[width * length * 4];
        var columns = new StreetColumn[width];
        var places = new float[width];
        for (var x = 0; x < width; x++)
        {
            columns[x] = new StreetColumn(((x + 0.5f) / width * StreetWidth) - (StreetWidth / 2f));
            places[x] = (columns[x].X + (StreetWidth / 2f)) / StreetWidth;
        }

        var ragged = StreetNoise(3f, 58u);
        var stains = StreetNoise(0.6f, 81u);
        var spots = StreetNoise(2.1f, 82u);
        var oils = StreetNoise(0.3f, 83u);
        Parallel.For(0, length, loops, Row);
        return pixels;

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void Row(int y)
        {
            Span<float> border = stackalloc float[width];
            Span<float> stain = stackalloc float[width];
            Span<float> spot = stackalloc float[width];
            Span<float> oil = stackalloc float[width];
            var worldZ = ((y + 0.5f) / length * StreetLength) + VilleLayout.StreetStart;
            var v = (worldZ - VilleLayout.StreetStart) / StreetLength;
            stains.Line(places, v, stain);
            spots.Line(places, v, spot);
            oils.Line(places, v, oil);
            var row = Patches.Where(p => worldZ > p.ZMin - 0.2f && worldZ < p.ZMax + 0.2f).ToArray();
            if (row.Length > 0)
            {
                ragged.Line(places, v, border);
            }

            var clouds = new StreetClouds();
            var slab = int.MinValue;
            byte state = 0;
            for (var x = 0; x < width; x++)
            {
                var column = columns[x];
                var inside = StreetInside(column.X, worldZ, row, border[x], out var patchAge, out var patchEdge);
                var o = ((y * width) + x) * 4;
                if (MathF.Abs(column.X) > VilleLayout.RoadHalfWidth)
                {
                    // Une dalle a le même état d'un bord à l'autre.
                    var here = (int)MathF.Floor(column.X / VilleCpuGround.SlabSize);
                    if (here != slab)
                    {
                        slab = here;
                        state = (byte)((int)VilleGroundShape.StateAt(column.X, worldZ) * VilleGroundShape.StateStep);
                    }

                    pixels[o] = state;
                }
                else
                {
                    pixels[o] = ToByte(clouds.At(column.X, worldZ));
                }

                pixels[o + 1] = ToByte(1f - (patchEdge / CrackRange));
                pixels[o + 2] = ToByte(inside ? 0.3f + (0.7f * patchAge) : 0f);
                pixels[o + 3] = ToByte(column.Wear((stain[x] * 0.6f) + (spot[x] * 0.4f), oil[x]));
            }
        }
    }

    /// <summary>
    /// Dégâts du sol (<see cref="VilleGroundShape"/>), une seule image de façade à façade, sur toute la rue que la caméra voit de près. R =
    /// profondeur, en racine : fine là où le sol affleure. G = niveau de l'eau, 1 au ras du plan, 0 sans eau. B = distance à la fissure la plus
    /// proche, en racine, 1 dans la fissure. A = saleté, 0,5 = rien. Un grain d'arrondi évite les marches d'un huitième de degré que le reflet
    /// d'un sol mouillé montrerait.
    /// </summary>
    /// <param name="width">Points en travers de la rue.</param>
    /// <param name="length">Points le long de la rue.</param>
    /// <param name="loops">Où tournent ses boucles, et leur arrêt ; sans précision, sur les fils partagés.</param>
    public static byte[] Damage(int width, int length, ParallelOptions? loops = null)
    {
        // Mode léger : une case couvre quatre points, sinon le bord d'un trou de 3 cm par pixel se crénelle.
        var side = width < 1024 ? 2 : 1;
        var pixels = new byte[width * length * 4];
        Parallel.For(0, length, loops ?? new ParallelOptions(), Row);
        return pixels;

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void Row(int y)
        {
            for (var x = 0; x < width; x++)
            {
                var sum = Vector4.Zero;
                for (var k = 0; k < side * side; k++)
                {
                    var worldX = VilleGroundShape.MapMinX + ((x + (((k % side) + 0.5f) / side)) / width * VilleGroundShape.MapWidth);
                    var worldZ = VilleGroundShape.MapMinZ + ((y + (((k / side) + 0.5f) / side)) / length * VilleGroundShape.MapLength);
                    var point = VilleGroundShape.At(worldX, worldZ);
                    sum += new Vector4(
                        MathF.Sqrt(point.Depth / VilleGroundShape.DepthRange),
                        MathF.Max(1f - (point.Level / VilleGroundShape.LevelRange), 0f),
                        1f - MathF.Sqrt(point.Edge / VilleGroundShape.EdgeRange),
                        0.5f + (0.5f * point.Dirt));
                }

                sum /= side * side;
                var o = ((y * width) + x) * 4;
                var grain = sum.X > 0f ? (Random01((uint)o, 7u) - 0.5f) / 255f : 0f;
                pixels[o] = ToByte(sum.X + grain);
                pixels[o + 1] = ToByte(sum.Y);
                pixels[o + 2] = ToByte(sum.Z);
                pixels[o + 3] = ToByte(sum.W);
            }
        }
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

    /// <param name="ragged">Bruit fin en ce point : le bord d'un rapiéçage n'est jamais tout à fait droit.</param>
    private static bool StreetInside(float x, float z, VilleMaterialPatch[] row, float ragged, out float age, out float edge)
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
            edge = MathF.Min(edge, border + ((ragged - 0.5f) * 0.012f));
        }

        return inside;
    }

    /// <summary>Bruit à l'échelle de la rue, pour <paramref name="frequency"/> cases par mètre ; boucle sur l'image de la rue.</summary>
    private static Clouds StreetNoise(float frequency, uint seed) =>
        new(Math.Max(1, (int)MathF.Round(StreetWidth * frequency)), Math.Max(1, (int)MathF.Round(StreetLength * frequency)), 1, seed);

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
            patches[i] = new VilleMaterialPatch(x, x + width, z, z + length, random.NextSingle(), trench);
        }

        // Ceux que la caméra regarde de près, posés à la main : des branchements qui coupent la rue, une longue tranchée, des reprises.
        return
        [
            .. patches,
            new VilleMaterialPatch(0.7f, 1.6f, 15.5f, 40.8f, 0.45f, true),
            new VilleMaterialPatch(-4.1f, 4.1f, 28.4f, 29.3f, 0.2f, true),
            new VilleMaterialPatch(-4.0f, -2.3f, 22.2f, 26.4f, 0.12f, false),
            new VilleMaterialPatch(-3.9f, -1.7f, 34.2f, 37.6f, 0.65f, false),
            new VilleMaterialPatch(-4.1f, 4.1f, 66.2f, 67.0f, 0.55f, true),
            new VilleMaterialPatch(-1.6f, 1.2f, 87.6f, 92.8f, 0.1f, false),
            new VilleMaterialPatch(-4.1f, 4.1f, 96.1f, 97.1f, 0.35f, true),
            new VilleMaterialPatch(-2.6f, -1.6f, 99.5f, 129.0f, 0.5f, true),
            new VilleMaterialPatch(0.4f, 2.4f, 108.2f, 113.0f, 0.16f, false),
            new VilleMaterialPatch(1.3f, 4.0f, 119.6f, 125.4f, 0.4f, false),
        ];
    }

    /// <summary>Assemble une image : normale d'après la hauteur (en mètres, donc la vraie pente), hauteur, et une valeur libre.</summary>
    private static byte[] Pack(float[] height, float[] extra, int width, int rows, float texelU, float texelV, float relief, float strength, ParallelOptions loops)
    {
        var pixels = new byte[width * rows * 4];
        Parallel.For(0, rows, loops, y =>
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

    /// <summary>Le tirage d'une case.</summary>
    internal static uint Draw(int x, int y, uint seed) => Hash(Hash((uint)x ^ (seed * 16777619u)) ^ (uint)y);

    /// <summary>Le numéro de la case, ramené dans la répétition.</summary>
    private static int Wrap(int cell, int period) => (uint)cell < (uint)period ? cell : ((cell % period) + period) % period;

    private static float Smooth(float f) => f * f * f * ((f * ((f * 6f) - 15f)) + 10f);

    /// <summary>La place de chaque colonne d'une image carrée, de 0 compris à 1 exclu.</summary>
    private static float[] Columns(int size)
    {
        var columns = new float[size];
        for (var x = 0; x < size; x++)
        {
            columns[x] = x / (float)size;
        }

        return columns;
    }

    /// <summary>
    /// Bruit de valeur à plusieurs tailles, chacune deux fois plus fine et deux fois plus faible que la précédente ; la première boucle sur
    /// <c>periodX</c> × <c>periodY</c> cases.
    /// </summary>
    internal sealed class Clouds
    {
        /// <summary>Pour chaque taille, les coins de ses cases ; la première colonne et la première ligne y sont répétées à la fin.</summary>
        private readonly (int PeriodX, int PeriodY, float[] Corners)[] _sizes;

        public Clouds(int periodX, int periodY, int octaves, uint seed)
        {
            _sizes = new (int, int, float[])[octaves];
            for (var i = 0; i < octaves; i++)
            {
                var corners = new float[(periodX + 1) * (periodY + 1)];
                for (var y = 0; y <= periodY; y++)
                {
                    for (var x = 0; x <= periodX; x++)
                    {
                        corners[(y * (periodX + 1)) + x] = Draw(x % periodX, y % periodY, seed + ((uint)i * 131u)) / (float)uint.MaxValue;
                    }
                }

                _sizes[i] = (periodX, periodY, corners);
                periodX *= 2;
                periodY *= 2;
            }
        }

        /// <summary>Une ligne entière d'image, à <paramref name="v"/> fixé : un résultat par place de <paramref name="us"/> (de 0 compris à 1 exclu).</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Line(ReadOnlySpan<float> us, float v, Span<float> result)
        {
            result.Clear();
            var weight = 0.5f;
            var total = 0f;
            foreach (var (periodX, periodY, corners) in _sizes)
            {
                var y = v * periodY;
                var iy = (int)MathF.Floor(y);
                var sy = Smooth(y - iy);
                var top = corners.AsSpan(iy * (periodX + 1), periodX + 1);
                var bottom = corners.AsSpan((iy + 1) * (periodX + 1), periodX + 1);
                for (var i = 0; i < us.Length; i++)
                {
                    var x = us[i] * periodX;
                    var ix = (int)MathF.Floor(x);
                    result[i] += weight * Between(top[ix], top[ix + 1], bottom[ix], bottom[ix + 1], Smooth(x - ix), sy);
                }

                total += weight;
                weight *= 0.5f;
            }

            foreach (ref var value in result)
            {
                value /= total;
            }
        }

        /// <summary>Un point quelconque.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public float At(float u, float v)
        {
            var sum = 0f;
            var weight = 0.5f;
            var total = 0f;
            foreach (var (periodX, periodY, corners) in _sizes)
            {
                var x = u * periodX;
                var y = v * periodY;
                var ix = (int)MathF.Floor(x);
                var iy = (int)MathF.Floor(y);
                var top = (Wrap(iy, periodY) * (periodX + 1)) + Wrap(ix, periodX);
                var bottom = top + periodX + 1;
                sum += weight * Between(corners[top], corners[top + 1], corners[bottom], corners[bottom + 1], Smooth(x - ix), Smooth(y - iy));
                total += weight;
                weight *= 0.5f;
            }

            return sum / total;
        }

        private static float Between(float a, float b, float c, float d, float sx, float sy) =>
            a + ((b - a) * sx) + ((c - a) * sy) + ((a - b - c + d) * sx * sy);
    }

    /// <summary>Bruit cellulaire de S. Worley (1996), qui boucle sur <c>periodX</c> × <c>periodY</c> cases : un point tiré dans chacune.</summary>
    internal sealed class Cells
    {
        private readonly int _periodX;
        private readonly int _periodY;

        /// <summary>Les points, avec une case de plus de chaque côté : les voisines d'une case se lisent sans tester le bord.</summary>
        private readonly (float X, float Y, uint Id)[] _points;

        public Cells(int periodX, int periodY, uint seed)
        {
            _periodX = periodX;
            _periodY = periodY;
            _points = new (float, float, uint)[(periodX + 2) * (periodY + 2)];
            for (var i = 0; i < _points.Length; i++)
            {
                var h = Draw(Wrap((i % (periodX + 2)) - 1, periodX), Wrap((i / (periodX + 2)) - 1, periodY), seed);
                _points[i] = ((h & 0xFFFF) / 65535f, (h >> 16) / 65535f, h);
            }
        }

        /// <summary>Distance au point le plus proche, en cases, et son numéro.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public float Nearest(float x, float y, out uint id)
        {
            var at = Find(x, y, out var fx, out var fy);
            var nearest = 64f;
            id = 0u;
            for (var j = -1; j <= 1; j++)
            {
                for (var i = -1; i <= 1; i++)
                {
                    ref readonly var point = ref _points[at + (j * (_periodX + 2)) + i];
                    var ox = i + point.X - fx;
                    var oy = j + point.Y - fy;
                    var d = (ox * ox) + (oy * oy);
                    if (d < nearest)
                    {
                        nearest = d;
                        id = point.Id;
                    }
                }
            }

            return MathF.Sqrt(nearest);
        }

        /// <summary>Distance à la frontière entre les deux cellules les plus proches (bissectrice : vraie distance, en cases), et numéro de cette frontière.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public float Edge(float x, float y, out uint edgeId)
        {
            var at = Find(x, y, out var fx, out var fy);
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
                    ref readonly var point = ref _points[at + (j * (_periodX + 2)) + i];
                    var offset = new Vector2(i + point.X - fx, j + point.Y - fy);
                    var d = offset.LengthSquared();
                    if (d < d1)
                    {
                        d2 = d1;
                        second = near;
                        id2 = id1;
                        d1 = d;
                        near = offset;
                        id1 = point.Id;
                    }
                    else if (d < d2)
                    {
                        d2 = d;
                        second = offset;
                        id2 = point.Id;
                    }
                }
            }

            edgeId = id1 ^ id2;
            var between = second - near;
            return Vector2.Dot((near + second) * 0.5f, between / MathF.Max(between.Length(), 1e-5f));
        }

        /// <summary>La case où tombe un point, et sa place dedans (0 à 1).</summary>
        private int Find(float x, float y, out float fx, out float fy)
        {
            var ix = (int)MathF.Floor(x);
            var iy = (int)MathF.Floor(y);
            fx = x - ix;
            fy = y - iy;
            return ((Wrap(iy, _periodY) + 1) * (_periodX + 2)) + Wrap(ix, _periodX) + 1;
        }
    }

    /// <summary>Ce qui, dans l'usure de la rue, ne dépend que de la distance à l'axe.</summary>
    private readonly struct StreetColumn
    {
        private readonly float _oil;
        private readonly float _curb;

        public StreetColumn(float x)
        {
            X = x;
            var distance = MathF.Abs(x);
            _oil = Bump(distance, 2.25f, 0.42f);
            _curb = SmoothStep(3.9f, 4.4f, distance) * (1f - SmoothStep(4.45f, 4.55f, distance));
        }

        /// <summary>Distance à l'axe de la rue, négative à gauche (m).</summary>
        public float X { get; }

        /// <summary>Usure : sombre sur les voies (gouttes d'huile, pneus), clair et sale vers les bordures.</summary>
        /// <param name="patches">Grandes taches.</param>
        /// <param name="spots">Bruit des gouttes d'huile.</param>
        public float Wear(float patches, float spots)
        {
            var oil = _oil * (0.5f + (0.5f * spots));
            return Math.Clamp(0.5f + ((patches - 0.5f) * 0.9f) - (oil * 0.3f) + (_curb * 0.28f), 0f, 1f);
        }
    }

    /// <summary>
    /// Nuages de 90 à 15 cm, jamais deux fois les mêmes. Le film d'eau les suit : avec un carreau répété tous les mètres, le regard rasant
    /// en faisait des rangées régulières dans les reflets lointains. Chaque taille est tournée à sa façon : ses cases ne s'alignent pas.
    /// </summary>
    private struct StreetClouds()
    {
        private Trail _large = new(51u);
        private Trail _middle = new(52u);
        private Trail _small = new(53u);

        /// <summary>À lire de proche en proche : une case de bruit sert à tous les points qui s'y suivent.</summary>
        public float At(float x, float z)
        {
            var sum = (_large.Value((x * 0.88f) - (z * 0.66f), (x * 0.66f) + (z * 0.88f)) * 0.48f)
                + (_middle.Value((x * 1.1f) + (z * 2.5f), (z * 1.1f) - (x * 2.5f)) * 0.32f)
                + (_small.Value((x * 5.9f) - (z * 2.4f), (x * 2.4f) + (z * 5.9f)) * 0.2f);
            return SmoothStep(0.2f, 0.8f, sum);
        }
    }

    /// <summary><see cref="VilleCpuNoise.Value"/> le long d'un trajet : les coins d'une case sont gardés tant qu'on n'en sort pas.</summary>
    internal struct Trail(uint seed)
    {
        private float _x = float.NaN;
        private float _y;
        private float _a;
        private float _b;
        private float _c;
        private float _d;

        public float Value(float x, float y)
        {
            var fx = MathF.Floor(x);
            var fy = MathF.Floor(y);
            if (fx != _x || fy != _y)
            {
                // À un coin de case, le bruit vaut le tirage de ce coin.
                (_x, _y) = (fx, fy);
                _a = VilleCpuNoise.Value(fx, fy, seed);
                _b = VilleCpuNoise.Value(fx + 1f, fy, seed);
                _c = VilleCpuNoise.Value(fx, fy + 1f, seed);
                _d = VilleCpuNoise.Value(fx + 1f, fy + 1f, seed);
            }

            var tx = x - fx;
            var ty = y - fy;
            tx = tx * tx * (3f - (2f * tx));
            ty = ty * ty * (3f - (2f * ty));
            return _a + ((_b - _a) * tx) + ((_c - _a) * ty) + ((_a - _b - _c + _d) * tx * ty);
        }
    }
}

/// <summary>Un rapiéçage de la chaussée, en mètres. Age : 0 neuf et noir, 1 vieux et gris. Trench : une tranchée, longue et droite.</summary>
internal readonly record struct VilleMaterialPatch(float XMin, float XMax, float ZMin, float ZMax, float Age, bool Trench);
