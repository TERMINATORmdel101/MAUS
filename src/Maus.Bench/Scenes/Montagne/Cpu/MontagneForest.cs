using System.Runtime.InteropServices;

namespace Maus.Bench.Scenes.Montagne.Cpu;

/// <summary>
/// La forêt de la vallée, placée une fois par le processeur au chargement, arbre par arbre, d'après le relief réel (le Khumbu) :
/// sapins de l'Himalaya en majorité (faces nord, humides), pins bleus (faces sud sèches, plus bas), genévriers (faces sud et limite
/// des arbres) et bouleaux sans feuilles (lisière des faces nord, fin novembre). Forêt fermée sous 4 000 m environ (plus haut sur les
/// faces nord, plus bas et plus clair sur les faces sud), îlots d'arbres rabougris jusqu'à 250 m au-dessus, puis landes de
/// rhododendrons et de genévriers nains ; jamais sur les pentes de plus de 42°, dans les couloirs d'avalanche, les lits de torrent ni
/// les alpages ; bosquets et clairières à plusieurs échelles. Au-dessus de la forêt, jusque vers 5 150 m, des arbres épars que
/// le survol voit de près (choix d'image : des arbres, plutôt que l'écologie exacte du massif) : bosquets des
/// creux abrités et des versants frais, arbres isolés autour, de plus en plus rares et petits vers le haut ; jamais au-delà de 40°
/// au pied (bosses du détail comprises), ni près de la neige, sous une paroi ou dans une ravine (<see cref="MontagneSoil"/>).
/// Hasards entiers et opérations exactes seulement : le même résultat sur tous les PC et à tout nombre de fils. La carte graphique
/// lance ses rayons dans ces arbres (cases de 8 m rangées en pages de 128 m) ; au-delà de 12 km, la carte de couverture
/// (2048 × 2048, une case par pixel du relief) les remplace.
/// </summary>
internal sealed class MontagneForest
{
    /// <summary>Grille de placement : au plus un arbre par case de 4 m (décalé dans sa case).</summary>
    public const float CellMeters = 4f;

    /// <summary>Case de recherche des rayons (un arbre est rangé dans toutes les cases que touche sa couronne).</summary>
    public const float BucketMeters = 8f;

    /// <summary>Côté d'une page, en cases : seules les pages qui portent des arbres existent.</summary>
    public const int PageBuckets = 16;

    public const float MaxRadius = 4f;

    /// <summary>Rayon de couronne le plus grand d'un arbre épars, en mètres.</summary>
    public const float SparseMaxRadius = 5.5f;

    /// <summary>Hauteur, au-dessus du bas de la bande des arbres épars, sur laquelle leur taille remplace celle de la forêt.</summary>
    public const float SparseGrowth = 160f;

    public const float MaxHeight = 42f;

    /// <summary>Rayon de la région gardée autour du trajet de la caméra (au-delà, la carte de couverture suffit).</summary>
    public const float KeepDistance = 16000f;

    /// <summary>Le même rayon pour les arbres épars d'altitude : au-delà de la portée des rayons, rien ne les remplace.</summary>
    public const float SparseKeepDistance = 12500f;

    /// <summary>Les arbres épars commencent à cette hauteur au-dessus de la limite de la forêt fermée.</summary>
    public const float SparseStart = 20f;

    /// <summary>Altitude des derniers arbres épars sur un adret (plus bas à l'ubac, où la neige descend ; ± 60 m selon le lieu).</summary>
    public const float SparseTop = 5200f;

    /// <summary>Hauteur sous cette altitude où les arbres épars retrouvent leur taille et leur nombre (plus haut : plus petits, plus rares).</summary>
    public const float SparseDepth = 600f;

    /// <summary>Pente au pied d'un arbre de la forêt (carré de la tangente de 42°) et d'un arbre épars (40°).</summary>
    public const float ForestSlopeSquared = 0.81f;

    public const float SparseSlopeSquared = 0.704f;

    /// <summary>Demi-base de la mesure de la pente du sol dessiné, bosses du détail comprises (m).</summary>
    public const float SparseSlopeBase = 8f;

    /// <summary>Tenue de la neige au-dessus de laquelle aucun arbre épars n'est planté (voir <see cref="MontagneSoil.At"/>).</summary>
    public const float SparseSnow = -0.10f;

    /// <summary>Paroi qui domine le point et fond de ravine au-dessus desquels aucun arbre épars n'est planté.</summary>
    public const float SparseWall = 0.35f;

    public const float SparseChannel = 0.6f;

    /// <summary>Table des pages envoyée à la carte (<see cref="PageFlags"/>) : rang de la page + 1 dans ces bits (0 : page sans arbre).</summary>
    public const uint PageIndexMask = 0xffffu;

    /// <summary>Puis l'altitude qu'aucun arbre de la page ne dépasse, par pas de 0,5 m : un rayon qui passe plus haut saute la page.</summary>
    public const int PageTopShift = 16;

    public const uint PageTopMask = 0x3fffu;

    public const float PageTopStep = 0.5f;

    /// <summary>Marge de cette altitude (m) : le pied d'un arbre suit le sol dessiné par la carte, à quelques décimètres du calcul d'ici.</summary>
    public const float PageTopMargin = 6f;

    /// <summary>Altitude qu'aucun arbre ne dépasse nulle part (vérifié par les tests).</summary>
    public const float Ceiling = 5400f;

    /// <summary>Ce bit dit que la page ou une de ses huit voisines porte des arbres.</summary>
    public const uint PageNear = 0x80000000u;

    /// <summary>Ce bit dit que ni la page ni aucune autre de son bloc de 8 × 8 pages (1 024 m) ne porte d'arbre : un rayon saute le bloc.</summary>
    public const uint PageBlockEmpty = 0x40000000u;

    /// <summary>Côté d'un bloc de pages, en pages.</summary>
    public const int PageBlock = 8;

    public const int Fir = 0;
    public const int Pine = 1;
    public const int Juniper = 2;
    public const int Birch = 3;

    public static readonly int BucketsPerSide = (int)MathF.Ceiling(2f * MontagneRelief.HalfExtent / BucketMeters);

    public static readonly int PagesPerSide = (BucketsPerSide + PageBuckets - 1) / PageBuckets;

    private const int Size = MontagneRelief.Size;
    private const uint Seed = 0x4B48554Du;

    private static readonly Lazy<MontagneForest> Shared = new(() => new MontagneForest(MontagneRelief.Instance, Environment.ProcessorCount));

    public MontagneForest(MontagneRelief relief, int workers)
    {
        ArgumentNullException.ThrowIfNull(relief);
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, workers) };
        var density = new float[Size * Size];
        var treeLine = new float[Size * Size];
        var north = new float[Size * Size];
        var top = new float[Size * Size];
        var soil = new MontagneSoil(relief);
        Cover = new byte[Size * Size * 4];
        Ecology(relief, soil, options, density, treeLine, north, top, Cover);
        (Trees, Sparse) = Place(relief, soil, options, density, treeLine, north, top);
        (PageTable, Buckets, Refs) = Index(Trees);
    }

    /// <summary>La forêt du relief de la scène, calculée une fois (tous les cœurs).</summary>
    public static MontagneForest Instance => Shared.Value;

    /// <summary>Un arbre : x, z (m), altitude du relief au pied (m), puis hauteur, rayon, essence, teinte et graine tassées (voir <see cref="Pack"/>).</summary>
    public uint[] Trees { get; }

    public int Count => Trees.Length / 4;

    /// <summary>Par arbre : vrai s'il est épars, au-dessus de la forêt (règle plus stricte au pied, grande taille).</summary>
    public bool[] Sparse { get; }

    /// <summary>Pages de 16 × 16 cases : 0 si vide, sinon rang de la page + 1 (ligne z, colonne x).</summary>
    public uint[] PageTable { get; }

    /// <summary>Par case de chaque page : début dans <see cref="Refs"/> (24 bits hauts) et nombre d'arbres (8 bits bas).</summary>
    public uint[] Buckets { get; }

    /// <summary>Numéros des arbres de chaque case, à la suite.</summary>
    public uint[] Refs { get; }

    /// <summary>
    /// Carte de couverture, une case par pixel du relief (RGBA 8 bits, ligne par ligne du nord au sud) : couverture des couronnes,
    /// hauteur moyenne (sur 50 m), part des bouleaux, lande d'arbustes au-dessus de la forêt.
    /// </summary>
    public byte[] Cover { get; }

    /// <summary>Somme de contrôle (tests de reproductibilité).</summary>
    public ulong Checksum
    {
        get
        {
            var sum = 1469598103934665603UL;
            foreach (var v in Trees)
            {
                sum = (sum ^ v) * 1099511628211UL;
            }

            foreach (var v in Refs)
            {
                sum = (sum ^ v) * 1099511628211UL;
            }

            for (var i = 0; i < Cover.Length; i += 7)
            {
                sum = (sum ^ Cover[i]) * 1099511628211UL;
            }

            return sum;
        }
    }

    public float X(int tree) => BitConverter.UInt32BitsToSingle(Trees[tree * 4]);

    public float Z(int tree) => BitConverter.UInt32BitsToSingle(Trees[(tree * 4) + 1]);

    public float BaseY(int tree) => BitConverter.UInt32BitsToSingle(Trees[(tree * 4) + 2]);

    public float Height(int tree) => (Trees[(tree * 4) + 3] & 511u) * 0.1f;

    public float Radius(int tree) => ((Trees[(tree * 4) + 3] >> 9) & 127u) * 0.05f;

    public int Species(int tree) => (int)((Trees[(tree * 4) + 3] >> 16) & 3u);

    /// <summary>Hauteur (0,1 m, 9 bits), rayon de la couronne (0,05 m, 7 bits), essence (2 bits), teinte (6 bits), graine (8 bits).</summary>
    internal static uint Pack(float height, float radius, int species, uint tint, uint seed) =>
        (uint)Math.Clamp((int)((height * 10f) + 0.5f), 1, 511)
        | ((uint)Math.Clamp((int)((radius * 20f) + 0.5f), 1, 127) << 9)
        | ((uint)species << 16)
        | ((tint & 63u) << 18)
        | ((seed & 255u) << 24);

    /// <summary>
    /// Table des pages pour la carte : rang de la page + 1, l'altitude qu'aucun de ses arbres ne dépasse (pied sur le sol dessiné,
    /// bosses du détail comprises, plus la hauteur et une marge), le bit <see cref="PageNear"/> si la page ou une de ses huit
    /// voisines porte des arbres (ombre portée d'un arbre : rien à chercher ailleurs), le bit <see cref="PageBlockEmpty"/> si tout
    /// son bloc de 8 × 8 pages est vide (un rayon le saute d'un pas).
    /// </summary>
    public uint[] PageFlags()
    {
        var side = PagesPerSide;
        var tops = new float[side * side];
        for (var t = 0; t < Count; t++)
        {
            var top = BaseY(t) + MathF.Max(MontagneSoil.Detail(X(t), Z(t)), 0f) + Height(t) + PageTopMargin;
            Footprint(Trees, t, out var x0, out var x1, out var z0, out var z1);
            for (var pz = z0 / PageBuckets; pz <= z1 / PageBuckets; pz++)
            {
                for (var px = x0 / PageBuckets; px <= x1 / PageBuckets; px++)
                {
                    tops[(pz * side) + px] = MathF.Max(tops[(pz * side) + px], top);
                }
            }
        }

        var blocks = (side + PageBlock - 1) / PageBlock;
        var used = new bool[blocks * blocks];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                if (PageTable[(y * side) + x] != 0u)
                {
                    used[((y / PageBlock) * blocks) + (x / PageBlock)] = true;
                }
            }
        }

        var flags = new uint[side * side];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var near = false;
                for (var j = Math.Max(y - 1, 0); j <= Math.Min(y + 1, side - 1) && !near; j++)
                {
                    for (var i = Math.Max(x - 1, 0); i <= Math.Min(x + 1, side - 1) && !near; i++)
                    {
                        near = PageTable[(j * side) + i] != 0u;
                    }
                }

                var page = PageTable[(y * side) + x];
                var top = page == 0u ? 0u : Math.Min((uint)MathF.Ceiling(tops[(y * side) + x] / PageTopStep), PageTopMask);
                flags[(y * side) + x] = page | (top << PageTopShift) | (near ? PageNear : 0u) | (used[((y / PageBlock) * blocks) + (x / PageBlock)] ? 0u : PageBlockEmpty);
            }
        }

        return flags;
    }

    /// <summary>Niveaux de la carte de couverture (moyenne 2 × 2), du plus fin au plus grossier.</summary>
    public List<(byte[] Pixels, int Side)> CoverLevels()
    {
        var levels = new List<(byte[] Pixels, int Side)> { (Cover, Size) };
        var side = Size;
        var level = Cover;
        while (side > 1)
        {
            var half = side / 2;
            var next = new byte[half * half * 4];
            var source = level;
            var s = side;
            Parallel.For(0, half, y =>
            {
                for (var x = 0; x < half; x++)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        var o = (((y * 2) * s) + (x * 2)) * 4;
                        var sum = source[o + c] + source[o + 4 + c] + source[o + (s * 4) + c] + source[o + (s * 4) + 4 + c];
                        next[(((y * half) + x) * 4) + c] = (byte)((sum + 2) / 4);
                    }
                }
            });
            levels.Add((next, half));
            level = next;
            side = half;
        }

        return levels;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Écologie, par pixel du relief (16,9 m)
    // ---------------------------------------------------------------------------------------------------------------

    private static void Ecology(MontagneRelief relief, MontagneSoil soil, ParallelOptions options, float[] density, float[] treeLine, float[] north, float[] top, byte[] cover)
    {
        var h = relief.Heights;
        const float cell = MontagneRelief.Cell;
        Parallel.For(0, Size, options, y =>
        {
            for (var x = 0; x < Size; x++)
            {
                var here = h[(y * Size) + x];
                var gx = (At(h, x + 1, y) - At(h, x - 1, y)) / (2f * cell);
                var gz = (At(h, x, y - 1) - At(h, x, y + 1)) / (2f * cell);
                var length = MathF.Sqrt(1f + (gx * gx) + (gz * gz));
                var ny = 1f / length;
                var nx = -gx / length;
                var nz = -gz / length;
                var horizontal = MathF.Sqrt((nx * nx) + (nz * nz));

                // Exposition : +1 face au nord (ombre, humidité), −1 face au sud ; sans objet sur le plat.
                var facing = horizontal > 1e-4f ? nz / horizontal * Smooth(0.999f, 0.97f, ny) : 0f;

                // Position dans le relief : creux (torrent, couloir) ou bosse (crête) par rapport aux alentours (70 et 150 m).
                var near = Ring(h, x, y, 4) - here;
                var wide = Ring(h, x, y, 9) - here;
                var wx = (x - (Size * 0.5f) + 0.5f) * cell;
                var wz = ((Size * 0.5f) - y - 0.5f) * cell;

                // Limite des arbres : vers 4 030 m, plus haute sur les faces nord, ondulée à deux échelles.
                var line = 4030f + (90f * facing) + (120f * Noise(wx / 1300f, wz / 1300f, Seed + 1)) + (45f * Noise(wx / 330f, wz / 330f, Seed + 2));
                var closed = Smooth(line + 40f, line - 170f, here);
                var islands = Smooth(line + 270f, line + 10f, here) * Smooth(0.05f, 0.45f, Noise(wx / 150f, wz / 150f, Seed + 3)) * 0.6f;
                var forest = MathF.Max(closed, islands);

                var slope = Smooth(0.743f, 0.866f, ny);
                var dry = 0.6f + (0.4f * Smooth(-0.8f, 0.6f, facing));
                var gully = Smooth(4f, 14f, near) * Smooth(0.95f, 0.85f, ny);
                var river = Smooth(18f, 40f, wide) * Smooth(0.94f, 0.985f, ny);
                var meadow = Smooth(0.2f, 0.5f, Noise(wx / 700f, wz / 700f, Seed + 4)) * Smooth(0.88f, 0.96f, ny);
                var ridge = 1f - (0.4f * Smooth(10f, 32f, -wide));
                var clumps = Math.Clamp(0.5f + (1.8f * Fbm(wx / 210f, wz / 210f, Seed + 5)), 0f, 1f);
                var d = forest * slope * dry * (1f - gully) * (1f - river) * (1f - (0.9f * meadow)) * ridge * clumps;

                // Arbres épars au-dessus de la forêt : bosquets là où un bruit lent dépasse un seuil, plus bas dans les creux
                // abrités et à l'ubac, plus haut vers le sommet de la bande ; arbres isolés autour des bosquets, et quelques-uns
                // par endroits. Rien sur le raide, près de la neige, sous une paroi (éboulis), dans un couloir ni dans une ravine.
                var last = SparseTop - (110f * MathF.Max(facing, 0f)) + (60f * Noise(wx / 1100f, wz / 1100f, Seed + 10));
                var first = line + SparseStart;
                if (here > first && here < last)
                {
                    var gentle = Smooth(0.766f, 0.857f, ny);
                    if (gentle > 0f)
                    {
                        var low = Smooth(0f, SparseDepth, last - here);
                        var ground = soil.At(wx, wz, 0f);
                        var free = (1f - gully) * (1f - river) * (1f - ground.Channel) * Smooth(SparseWall, 0.05f, ground.Wall)
                            * Smooth(SparseSnow, SparseSnow - 0.14f, ground.Snow) * Smooth(0.235f, 0.17f, ground.Steep);
                        var shelter = (0.45f * Smooth(-6f, 10f, near)) + (0.25f * Smooth(-25f, 15f, wide)) + (0.30f * Smooth(-0.6f, 0.7f, facing));
                        var grain = Fbm(wx / 230f, wz / 230f, Seed + 11) + (0.3f * Noise(wx / 70f, wz / 70f, Seed + 14));
                        var high = Smooth(300f, 0f, last - here);
                        var threshold = 0.20f + (0.14f * high) - (0.36f * (shelter - 0.5f));
                        var grove = Smooth(threshold, threshold + 0.14f, grain) * (0.15f - (0.045f * high));
                        var patchy = Smooth(-0.25f, 0.2f, Noise(wx / 520f, wz / 520f, Seed + 15));
                        var lone = (0.0025f + (0.007f * patchy) + (0.028f * Smooth(threshold - 0.3f, threshold, grain))) * (0.6f + (0.4f * low));
                        d = MathF.Max(d, free * gentle * (grove + lone) * Smooth(0f, 110f, last - here));
                    }
                }

                d = Math.Clamp(d, 0f, 0.95f);

                // Lande au-dessus de la forêt : rhododendrons et genévriers nains (1 à 2 m), par plaques.
                var heath = Smooth(line - 60f, line + 120f, here) * Smooth(line + 620f, line + 330f, here) * Smooth(0.72f, 0.85f, ny)
                    * (1f - gully) * Smooth(-0.15f, 0.35f, Noise(wx / 120f, wz / 120f, Seed + 6) + (0.25f * facing));

                var i = (y * Size) + x;
                density[i] = d;
                treeLine[i] = line;
                north[i] = facing;
                top[i] = last;
                var vigor = Smooth(220f, -260f, here - line);
                var birch = (0.06f + (0.34f * Smooth(-320f, -60f, here - line))) * Smooth(-0.3f, 0.5f, facing);
                cover[(i * 4) + 0] = Byte(d * 1.35f);
                cover[(i * 4) + 1] = Byte((9f + (21f * vigor)) / 50f);
                cover[(i * 4) + 2] = Byte(birch);
                cover[(i * 4) + 3] = Byte(heath);
            }
        });
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Placement, case de 4 m par case de 4 m
    // ---------------------------------------------------------------------------------------------------------------

    private static (uint[] Trees, bool[] Sparse) Place(MontagneRelief relief, MontagneSoil soil, ParallelOptions options, float[] density, float[] treeLine, float[] north, float[] top)
    {
        // Pixels du relief qui portent de la forêt (eux ou un voisin) : le reste de la carte est sauté sans calcul.
        var any = new bool[Size * Size];
        Parallel.For(0, Size, options, y =>
        {
            for (var x = 0; x < Size; x++)
            {
                any[(y * Size) + x] = density[(y * Size) + x] > 0f || At(density, x + 1, y) > 0f || At(density, x, y + 1) > 0f || At(density, x + 1, y + 1) > 0f;
            }
        });

        var views = Views();
        var cells = (int)MathF.Ceiling(2f * MontagneRelief.HalfExtent / CellMeters);
        var rows = new List<uint>?[cells];
        Parallel.For(0, cells, options, j =>
        {
            var z = -MontagneRelief.HalfExtent + ((j + 0.5f) * CellMeters);
            List<uint>? row = null;
            for (var i = 0; i < cells; i++)
            {
                var x = -MontagneRelief.HalfExtent + ((i + 0.5f) * CellMeters);
                var px = (x / MontagneRelief.Cell) + (Size * 0.5f) - 0.5f;
                var py = (Size * 0.5f) - (z / MontagneRelief.Cell) - 0.5f;
                var ix = Math.Clamp((int)MathF.Floor(px), 0, Size - 1);
                var iy = Math.Clamp((int)MathF.Floor(py), 0, Size - 1);
                if (!any[(iy * Size) + ix])
                {
                    continue;
                }

                var d = Bilinear(density, px, py);
                var hash = Hash((uint)i * 1597334677u ^ Hash(((uint)j * 3812015801u) ^ Seed));
                var local = 0.6f + (0.8f * ((Noise(x / 31f, z / 31f, Seed + 7) * 0.5f) + 0.5f));
                if (Unit(hash) >= d * local)
                {
                    continue;
                }

                var h1 = Hash(hash ^ 0x68E31DA4u);
                var h2 = Hash(h1 ^ 0xB5297A4Du);
                var h3 = Hash(h2 ^ 0x1B56C4E9u);
                var h4 = Hash(h3 ^ 0x7F4A7C15u);
                var h5 = Hash(h4 ^ 0x2545F491u);
                var tx = x + ((Unit(h1) - 0.5f) * 3.4f);
                var tz = z + ((Unit(h2) - 0.5f) * 3.4f);
                if (!InView(views, tx, tz, KeepDistance))
                {
                    continue;
                }

                // Pente au pied même de l'arbre (la densité, lissée entre pixels, déborde un peu sur les ressauts) : jamais au-delà de 42°.
                const float e = MontagneRelief.Cell;
                var sx = (relief.HeightAt(tx + e, tz) - relief.HeightAt(tx - e, tz)) / (2f * e);
                var sz = (relief.HeightAt(tx, tz + e) - relief.HeightAt(tx, tz - e)) / (2f * e);
                var steepness = (sx * sx) + (sz * sz);
                if (steepness > ForestSlopeSquared)
                {
                    continue;
                }

                var baseY = relief.HeightAt(tx, tz);
                var line = Bilinear(treeLine, px, py);
                var facing = Bilinear(north, px, py);
                var rel = baseY - line;

                // Arbre épars, au-dessus de la forêt : vu de près, sa règle est plus stricte. Au pied même : 40° au plus sur le
                // relief comme sur le sol dessiné (bosses du détail comprises), loin de la neige, pas sous une paroi ni dans une
                // ravine ; et seulement à portée des rayons.
                var sparse = rel > SparseStart;
                if (sparse)
                {
                    if (steepness > SparseSlopeSquared || !InView(views, tx, tz, SparseKeepDistance) || soil.SurfaceSlopeSquared(tx, tz, SparseSlopeBase) > SparseSlopeSquared)
                    {
                        continue;
                    }

                    var ground = soil.At(tx, tz, MontagneSoil.Detail(tx, tz));
                    if (ground.Snow > SparseSnow || ground.Wall > SparseWall || ground.Channel > SparseChannel)
                    {
                        continue;
                    }
                }

                // Essence d'après l'exposition et la hauteur sous la limite des arbres.
                var pBirch = (0.06f + (0.34f * Smooth(-320f, -60f, rel))) * Smooth(-0.3f, 0.5f, facing);
                var pJuniper = (0.45f * Smooth(0.2f, -0.6f, facing) * Smooth(-450f, -50f, rel)) + (0.5f * Smooth(-40f, 120f, rel));
                var pPine = 0.55f * Smooth(0.1f, -0.5f, facing) * Smooth(-250f, -650f, rel);
                var u = Unit(h3);
                var species = u < pBirch ? Birch : u < pBirch + pJuniper ? Juniper : u < pBirch + pJuniper + pPine ? Pine : Fir;

                // Taille : rabougris près de la limite, plus grands sur les sols riches, par peuplements d'âges différents ; chaque arbre
                // a sa forme.
                var vigor = Smooth(220f, -260f, rel);
                var fertile = 0.85f + (0.3f * ((Noise(x / 90f, z / 90f, Seed + 8) * 0.5f) + 0.5f));
                var stand = 0.6f + (0.5f * ((Noise(x / 140f, z / 140f, Seed + 9) * 0.5f) + 0.5f));
                var r1 = (0.62f + (0.62f * Unit(h4))) * stand;
                var r2 = Unit(h5);
                var (height, ratio) = species switch
                {
                    Fir => ((11f + (23f * vigor)) * fertile * r1, 0.15f + (0.06f * r2)),
                    Pine => ((10f + (18f * vigor)) * fertile * r1, 0.22f + (0.08f * r2)),
                    Juniper => ((4f + (8f * vigor)) * r1, 0.26f + (0.1f * r2)),
                    _ => ((6f + (10f * vigor)) * r1, 0.28f + (0.08f * r2)),
                };
                if (sparse)
                {
                    // Essences et tailles des arbres épars : sapins dans les creux frais, genévriers arborescents à l'adret et
                    // vers le haut, quelques pins et bouleaux en bas ; ils rapetissent avec l'altitude (low : 0 en haut, 1 en bas).
                    // Ce sont de grands arbres, plus grands que ne le voudrait l'altitude : la caméra passe à plus d'un kilomètre,
                    // où un arbre de dix mètres n'est qu'un point. Juste au-dessus de la forêt, la taille passe de l'une à l'autre.
                    var low = Smooth(0f, SparseDepth, Bilinear(top, px, py) - baseY);
                    var cool = Smooth(-0.3f, 0.5f, facing);
                    var birch = 0.10f * cool * low;
                    var pine = 0.16f * (1f - cool) * low;
                    var juniper = 0.16f + (0.22f * (1f - cool)) + (0.12f * (1f - low));
                    species = u < birch ? Birch : u < birch + pine ? Pine : u < birch + pine + juniper ? Juniper : Fir;
                    var size = (0.72f + (0.56f * Unit(h4))) * (0.88f + (0.24f * ((Noise(x / 140f, z / 140f, Seed + 9) * 0.5f) + 0.5f)));
                    var tall = species switch
                    {
                        Fir => 21f + (13f * low),
                        Pine => 16f + (9f * low),
                        Juniper => 9f + (5f * low),
                        _ => 11f + (6f * low),
                    } * size;
                    height += (tall - height) * Smooth(SparseStart, SparseStart + SparseGrowth, rel);
                }
                height = Math.Clamp(height, 3f, MaxHeight);
                var radius = Math.Clamp(height * ratio, 0.8f, sparse ? SparseMaxRadius : MaxRadius);

                // Teinte : les arbres épars, vus un à un sur la pelouse, sont pris dans la moitié claire.
                var tint = sparse ? 20u + (((h4 >> 7) & 63u) * 43u / 63u) : h4 >> 7;
                row ??= [];
                row.Add(BitConverter.SingleToUInt32Bits(tx));
                row.Add(BitConverter.SingleToUInt32Bits(tz));
                row.Add(BitConverter.SingleToUInt32Bits(baseY));
                row.Add(Pack(height, radius, species, tint, h5 >> 3));
                row.Add(sparse ? 1u : 0u);
            }

            rows[j] = row;
        });

        var total = 0;
        foreach (var row in rows)
        {
            total += row?.Count ?? 0;
        }

        // Chaque rangée porte cinq mots par arbre : les quatre de l'arbre, puis 1 s'il est épars.
        var trees = new uint[total / 5 * 4];
        var flags = new bool[total / 5];
        var at = 0;
        foreach (var row in rows)
        {
            if (row is not null)
            {
                for (var k = 0; k < row.Count; k += 5)
                {
                    trees[at * 4] = row[k];
                    trees[(at * 4) + 1] = row[k + 1];
                    trees[(at * 4) + 2] = row[k + 2];
                    trees[(at * 4) + 3] = row[k + 3];
                    flags[at++] = row[k + 4] != 0u;
                }
            }
        }

        return (trees, flags);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Rangement pour les rayons : pages de 16 × 16 cases de 8 m, chaque arbre dans toutes les cases que touche sa couronne
    // ---------------------------------------------------------------------------------------------------------------

    private static (uint[] Pages, uint[] Buckets, uint[] Refs) Index(uint[] trees)
    {
        var count = trees.Length / 4;
        var pageSlot = new int[PagesPerSide * PagesPerSide];
        Array.Fill(pageSlot, -1);
        for (var t = 0; t < count; t++)
        {
            Footprint(trees, t, out var x0, out var x1, out var z0, out var z1);
            for (var bz = z0; bz <= z1; bz++)
            {
                for (var bx = x0; bx <= x1; bx++)
                {
                    pageSlot[((bz / PageBuckets) * PagesPerSide) + (bx / PageBuckets)] = -2;
                }
            }
        }

        var pages = new uint[pageSlot.Length];
        var slots = 0;
        for (var p = 0; p < pageSlot.Length; p++)
        {
            if (pageSlot[p] == -2)
            {
                pageSlot[p] = slots;
                pages[p] = (uint)slots + 1;
                slots++;
            }
        }

        if (slots >= PageIndexMask)
        {
            throw new InvalidOperationException("montagne : trop de pages pour l'index de la forêt.");
        }

        const int perPage = PageBuckets * PageBuckets;
        var counts = new int[Math.Max(1, slots * perPage)];
        for (var t = 0; t < count; t++)
        {
            Footprint(trees, t, out var x0, out var x1, out var z0, out var z1);
            for (var bz = z0; bz <= z1; bz++)
            {
                for (var bx = x0; bx <= x1; bx++)
                {
                    counts[BucketIndex(pageSlot, bx, bz)]++;
                }
            }
        }

        var starts = new int[counts.Length];
        var total = 0;
        for (var b = 0; b < counts.Length; b++)
        {
            starts[b] = total;
            total += counts[b];
        }

        if (total >= 1 << 24)
        {
            throw new InvalidOperationException("montagne : trop d'arbres pour l'index de la forêt.");
        }

        var refs = new uint[Math.Max(1, total)];
        var filled = new int[counts.Length];
        for (var t = 0; t < count; t++)
        {
            Footprint(trees, t, out var x0, out var x1, out var z0, out var z1);
            for (var bz = z0; bz <= z1; bz++)
            {
                for (var bx = x0; bx <= x1; bx++)
                {
                    var b = BucketIndex(pageSlot, bx, bz);
                    refs[starts[b] + filled[b]++] = (uint)t;
                }
            }
        }

        var buckets = new uint[counts.Length];
        for (var b = 0; b < counts.Length; b++)
        {
            buckets[b] = ((uint)starts[b] << 8) | (uint)Math.Min(counts[b], 255);
        }

        return (pages, buckets, refs);
    }

    private static int BucketIndex(int[] pageSlot, int bx, int bz) =>
        (pageSlot[((bz / PageBuckets) * PagesPerSide) + (bx / PageBuckets)] * PageBuckets * PageBuckets) + ((bz % PageBuckets) * PageBuckets) + (bx % PageBuckets);

    private static void Footprint(uint[] trees, int t, out int x0, out int x1, out int z0, out int z1)
    {
        var x = BitConverter.UInt32BitsToSingle(trees[t * 4]) + MontagneRelief.HalfExtent;
        var z = BitConverter.UInt32BitsToSingle(trees[(t * 4) + 1]) + MontagneRelief.HalfExtent;
        var r = ((trees[(t * 4) + 3] >> 9) & 127u) * 0.05f;
        x0 = Math.Clamp((int)MathF.Floor((x - r) / BucketMeters), 0, BucketsPerSide - 1);
        x1 = Math.Clamp((int)MathF.Floor((x + r) / BucketMeters), 0, BucketsPerSide - 1);
        z0 = Math.Clamp((int)MathF.Floor((z - r) / BucketMeters), 0, BucketsPerSide - 1);
        z1 = Math.Clamp((int)MathF.Floor((z + r) / BucketMeters), 0, BucketsPerSide - 1);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Région vue pendant les 96 s : un arbre est gardé s'il est à moins de 16 km d'une position de la caméra et à moins de 55°
    // de sa visée (le cadre en couvre 37 de chaque côté). Calcul en opérations exactes, sans normalisation.
    // ---------------------------------------------------------------------------------------------------------------

    private static float[] Views()
    {
        var views = new List<float>();
        for (var time = 0.0; time <= 96.0; time += 2.0)
        {
            var pose = MontagneScene.Path.Evaluate(time * MontagneScene.Path.Duration / 96.0);
            views.Add(pose.Position.X);
            views.Add(pose.Position.Z);
            views.Add(pose.Target.X - pose.Position.X);
            views.Add(pose.Target.Z - pose.Position.Z);
        }

        return [.. views];
    }

    private static bool InView(float[] views, float x, float z, float distance)
    {
        const float cos2 = 0.574f * 0.574f;
        for (var k = 0; k < views.Length; k += 4)
        {
            var vx = x - views[k];
            var vz = z - views[k + 1];
            var d2 = (vx * vx) + (vz * vz);
            if (d2 > distance * distance)
            {
                continue;
            }

            var dot = (vx * views[k + 2]) + (vz * views[k + 3]);
            var f2 = (views[k + 2] * views[k + 2]) + (views[k + 3] * views[k + 3]);
            if (dot > 0f && dot * dot > cos2 * d2 * f2)
            {
                return true;
            }
        }

        return false;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Outils exacts : hasard entier, bruit de valeur, lissage
    // ---------------------------------------------------------------------------------------------------------------

    private static float At(float[] a, int x, int y) => a[(Math.Clamp(y, 0, Size - 1) * Size) + Math.Clamp(x, 0, Size - 1)];

    private static float Ring(float[] h, int x, int y, int r)
    {
        var sum = At(h, x + r, y) + At(h, x - r, y) + At(h, x, y + r) + At(h, x, y - r);
        var d = (int)((r * 0.7071f) + 0.5f);
        sum += At(h, x + d, y + d) + At(h, x - d, y + d) + At(h, x + d, y - d) + At(h, x - d, y - d);
        return sum * 0.125f;
    }

    private static float Bilinear(float[] a, float px, float py)
    {
        var x0 = Math.Clamp((int)MathF.Floor(px), 0, Size - 1);
        var y0 = Math.Clamp((int)MathF.Floor(py), 0, Size - 1);
        var x1 = Math.Min(x0 + 1, Size - 1);
        var y1 = Math.Min(y0 + 1, Size - 1);
        var fx = Math.Clamp(px - x0, 0f, 1f);
        var fy = Math.Clamp(py - y0, 0f, 1f);
        var top = a[(y0 * Size) + x0] + ((a[(y0 * Size) + x1] - a[(y0 * Size) + x0]) * fx);
        var bottom = a[(y1 * Size) + x0] + ((a[(y1 * Size) + x1] - a[(y1 * Size) + x0]) * fx);
        return top + ((bottom - top) * fy);
    }

    private static float Smooth(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    private static byte Byte(float v) => (byte)Math.Clamp((int)((v * 255f) + 0.5f), 0, 255);

    /// <summary>Mélange d'entiers de type « PCG » (le même que HashU des shaders).</summary>
    private static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }

    private static float Unit(uint h) => (h >> 8) * (1f / 16777216f);

    /// <summary>Bruit de valeur 2D, de −1 à 1, interpolation lissée.</summary>
    private static float Noise(float x, float y, uint seed)
    {
        var fx0 = MathF.Floor(x);
        var fy0 = MathF.Floor(y);
        var ix = (int)fx0;
        var iy = (int)fy0;
        var fx = x - fx0;
        var fy = y - fy0;
        var ux = fx * fx * (3f - (2f * fx));
        var uy = fy * fy * (3f - (2f * fy));
        var a = Lattice(ix, iy, seed);
        var b = Lattice(ix + 1, iy, seed);
        var c = Lattice(ix, iy + 1, seed);
        var d = Lattice(ix + 1, iy + 1, seed);
        var top = a + ((b - a) * ux);
        var bottom = c + ((d - c) * ux);
        return ((top + ((bottom - top) * uy)) * 2f) - 1f;
    }

    private static float Lattice(int x, int y, uint seed) => Unit(Hash(((uint)x * 1597334677u) ^ Hash(((uint)y * 3812015801u) ^ seed)));

    private static float Fbm(float x, float y, uint seed)
    {
        var sum = 0f;
        var amplitude = 0.5f;
        for (var o = 0; o < 3; o++)
        {
            sum += amplitude * Noise(x, y, seed + (uint)o);
            var nx = (x * 1.6f) - (y * 1.2f);
            y = (x * 1.2f) + (y * 1.6f);
            x = nx;
            amplitude *= 0.5f;
        }

        return sum;
    }

    /// <summary>Octets d'un tableau d'entiers (envoi à la carte).</summary>
    internal static ReadOnlySpan<byte> Bytes(uint[] values) => MemoryMarshal.AsBytes(values.AsSpan());
}
