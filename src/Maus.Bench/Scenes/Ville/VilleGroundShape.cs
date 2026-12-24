using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Le sol abîmé en un point, en mètres sous le plan de la chaussée ou du trottoir.</summary>
/// <param name="Depth">Profondeur du sol.</param>
/// <param name="Level">Profondeur de l'eau quand le trou est plein ; <see cref="VilleGroundShape.Dry"/> là où le sol ne retient rien.</param>
/// <param name="Edge">Distance à la fissure la plus proche ; 0 dans son ouverture.</param>
/// <param name="Dirt">Chaussée : sable et gravillons (0 à 1), ou filet de trop-plein qui lave le sol (0 à -1). Trottoir : sable, ou mousse des joints.</param>
internal readonly record struct VilleGroundPoint(float Depth, float Level, float Edge, float Dirt);

/// <summary>Ce qui est arrivé à une dalle du trottoir. L'ordre compte : le shader lit ce numéro (WALK_ de ville_ground_walk.hlsli).</summary>
internal enum VilleSlabState
{
    Whole,

    /// <summary>Remplacée : une autre teinte, des arêtes vives.</summary>
    Fresh,

    /// <summary>Fendue en deux à quatre morceaux, qui ont bougé.</summary>
    Split,

    /// <summary>Un coin cassé, enfoncé d'un doigt.</summary>
    Corner,

    /// <summary>Un coin parti : il reste un trou.</summary>
    Fallen,

    /// <summary>Affaissée : elle garde de l'eau à son coin bas.</summary>
    Sunken,

    /// <summary>Rebouchée au bitume.</summary>
    Asphalt,

    /// <summary>Manquante, remplie d'eau.</summary>
    Missing,

    /// <summary>Manquante, comblée de sable qui s'est tassé.</summary>
    Sand,
}

/// <summary>
/// La forme du sol abîmé : trous, plaques parties, faïençage qui se délite, fissures, dalles fendues, terre. Une seule fonction pour deux
/// lecteurs : la carte des dégâts que creuse le shader (<see cref="VilleMaterialBake.Damage"/>) et le sol du processeur, qui y rassemble
/// l'eau. Rien ne dépasse le plan dessiné : tout se creuse dessous. Mêmes valeurs à chaque lancement.
/// </summary>
internal static class VilleGroundShape
{
    /// <summary>Place de la carte dans le monde et portée de chaque valeur (m) : recopiées dans ville_ground_damage.hlsli (VilleSolTests).</summary>
    public const float MapMinX = -8f;
    public const float MapWidth = 16f;
    public const float MapMinZ = -2f;
    public const float MapLength = 152f;
    public const float DepthRange = 0.1f;
    public const float LevelRange = 0.05f;
    public const float EdgeRange = 0.36f;

    /// <summary>Niveau le plus bas : au-delà de la portée du canal, la carte dirait « pas d'eau » et le trou serait sec à l'image.</summary>
    public const float LevelMax = 0.9f * LevelRange;

    /// <summary>Niveau d'un endroit qui ne retient pas d'eau.</summary>
    public const float Dry = 1f;

    /// <summary>Écart entre deux numéros d'état dans l'image de la rue (<see cref="VilleMaterialBake.Street"/>, canal rouge du trottoir).</summary>
    public const int StateStep = 28;

    /// <summary>Rangées de dalles abîmées ; les autres sont entières.</summary>
    public const int SlabFirstRow = 3;
    public const int SlabLastRow = 121;

    // Les dalles que la caméra regarde de près, choisies à la main : les vides seulement là où rien ne se pose (VilleSolTests).
    private static readonly Dictionary<(int Column, int Row), VilleSlabState> Chosen = new()
    {
        [(-5, 13)] = VilleSlabState.Sunken, [(-5, 15)] = VilleSlabState.Whole, [(-5, 16)] = VilleSlabState.Split, [(-5, 17)] = VilleSlabState.Fallen,
        [(-5, 19)] = VilleSlabState.Missing, [(-5, 20)] = VilleSlabState.Split, [(-5, 23)] = VilleSlabState.Sunken, [(-6, 24)] = VilleSlabState.Sand,
        [(-5, 28)] = VilleSlabState.Split, [(-5, 29)] = VilleSlabState.Fallen, [(-5, 35)] = VilleSlabState.Sunken, [(-6, 38)] = VilleSlabState.Missing,
        [(4, 39)] = VilleSlabState.Split, [(5, 40)] = VilleSlabState.Missing, [(4, 41)] = VilleSlabState.Sunken, [(-5, 45)] = VilleSlabState.Asphalt,
        [(4, 45)] = VilleSlabState.Split, [(4, 46)] = VilleSlabState.Sunken, [(5, 48)] = VilleSlabState.Sand, [(4, 48)] = VilleSlabState.Fallen,
        [(5, 50)] = VilleSlabState.Split, [(4, 51)] = VilleSlabState.Sunken, [(5, 52)] = VilleSlabState.Split, [(4, 52)] = VilleSlabState.Corner,
        [(5, 54)] = VilleSlabState.Missing, [(-5, 56)] = VilleSlabState.Missing, [(4, 57)] = VilleSlabState.Sunken, [(5, 57)] = VilleSlabState.Fallen,
        [(6, 57)] = VilleSlabState.Split, [(4, 58)] = VilleSlabState.Whole, [(5, 58)] = VilleSlabState.Corner, [(5, 59)] = VilleSlabState.Split,
        [(4, 60)] = VilleSlabState.Split, [(5, 60)] = VilleSlabState.Missing, [(5, 61)] = VilleSlabState.Sunken, [(4, 62)] = VilleSlabState.Fresh, [(4, 63)] = VilleSlabState.Fallen,
        [(5, 63)] = VilleSlabState.Split, [(5, 64)] = VilleSlabState.Whole, [(4, 65)] = VilleSlabState.Sunken, [(5, 65)] = VilleSlabState.Split,
        [(6, 65)] = VilleSlabState.Whole, [(4, 66)] = VilleSlabState.Whole, [(5, 67)] = VilleSlabState.Whole, [(6, 67)] = VilleSlabState.Asphalt,
        [(4, 68)] = VilleSlabState.Split, [(5, 68)] = VilleSlabState.Sunken, [(6, 68)] = VilleSlabState.Whole, [(5, 69)] = VilleSlabState.Split,
        [(6, 69)] = VilleSlabState.Whole, [(4, 70)] = VilleSlabState.Corner, [(5, 70)] = VilleSlabState.Whole, [(4, 71)] = VilleSlabState.Missing,
        [(5, 71)] = VilleSlabState.Split, [(4, 72)] = VilleSlabState.Whole, [(5, 73)] = VilleSlabState.Fresh, [(4, 74)] = VilleSlabState.Split,
        [(6, 74)] = VilleSlabState.Sunken, [(4, 75)] = VilleSlabState.Fallen, [(5, 75)] = VilleSlabState.Split, [(5, 77)] = VilleSlabState.Missing,
        [(6, 77)] = VilleSlabState.Split, [(4, 78)] = VilleSlabState.Whole, [(5, 79)] = VilleSlabState.Asphalt, [(4, 81)] = VilleSlabState.Sunken,
        [(5, 81)] = VilleSlabState.Split, [(5, 82)] = VilleSlabState.Whole, [(4, 83)] = VilleSlabState.Split, [(5, 84)] = VilleSlabState.Missing,
        [(4, 85)] = VilleSlabState.Whole, [(4, 86)] = VilleSlabState.Fallen, [(5, 86)] = VilleSlabState.Split, [(5, 87)] = VilleSlabState.Sunken,
        [(4, 88)] = VilleSlabState.Whole, [(5, 89)] = VilleSlabState.Split, [(4, 90)] = VilleSlabState.Whole, [(4, 91)] = VilleSlabState.Split,
        [(5, 91)] = VilleSlabState.Sand, [(5, 92)] = VilleSlabState.Split, [(4, 93)] = VilleSlabState.Sunken, [(5, 94)] = VilleSlabState.Missing,
        [(4, 95)] = VilleSlabState.Whole, [(4, 96)] = VilleSlabState.Fallen, [(5, 96)] = VilleSlabState.Split, [(4, 97)] = VilleSlabState.Split,
        [(5, 97)] = VilleSlabState.Asphalt, [(4, 99)] = VilleSlabState.Missing, [(5, 99)] = VilleSlabState.Split, [(6, 100)] = VilleSlabState.Split,
        [(5, 101)] = VilleSlabState.Missing, [(4, 101)] = VilleSlabState.Sunken, [(6, 101)] = VilleSlabState.Whole, [(4, 102)] = VilleSlabState.Fallen,
        [(5, 102)] = VilleSlabState.Split, [(5, 104)] = VilleSlabState.Split, [(-5, 77)] = VilleSlabState.Missing, [(-6, 96)] = VilleSlabState.Missing,
    };

    // De combien un niveau d'eau dépasse la place qu'il remplit (m) : deux cases de la carte.
    private const float LevelMargin = 0.018f;

    private const float SlabSize = VilleCpuGround.SlabSize;
    private const float Half = SlabSize / 2f;
    private const int SlabColumns = 14;
    private const int SlabFirstColumn = -7;
    private const int Metres = (int)MapLength;

    /// <summary>Taille de la carte, en cases de 8 mm, quatre fois plus grosses en mode léger : le shader la connaît par GroundTexel.</summary>
    public static int MapColumns(bool light) => light ? 512 : 2048;

    public static int MapRows(bool light) => light ? 4096 : 16384;

    /// <summary>Les trois tirages de Hash33 (common.hlsli) pour une case : le shader et le processeur voient les mêmes dalles.</summary>
    public static Vector3 Hash33(int x, int y, int z)
    {
        const float unit = 1f / 4294967296f;
        var h = VilleCpuNoise.Hash(((uint)x * 1597334677u) ^ VilleCpuNoise.Hash(((uint)y * 3812015801u) ^ VilleCpuNoise.Hash((uint)z * 2798796415u)));
        return new Vector3(h * unit, VilleCpuNoise.Hash(h) * unit, VilleCpuNoise.Hash(h ^ 0x68E31DA4u) * unit);
    }

    /// <summary>État d'une dalle : choisi, ou tiré. Celles que la bordure recouvre, et tout ce qui est loin de la caméra, restent entières.</summary>
    public static VilleSlabState StateOf(int column, int row)
    {
        if (row is < SlabFirstRow or > SlabLastRow || column is > -5 and < 4)
        {
            return VilleSlabState.Whole;
        }

        // Un tirage ne donne jamais un vide : un lampadaire ou un vélo pourrait se tenir dessus.
        return Chosen.TryGetValue((column, row), out var state) ? state : Hash33(column, row, 6).X switch
        {
            >= 0.94f => VilleSlabState.Asphalt,
            >= 0.85f => VilleSlabState.Sunken,
            >= 0.76f => VilleSlabState.Corner,
            >= 0.53f => VilleSlabState.Split,
            >= 0.45f => VilleSlabState.Fresh,
            _ => VilleSlabState.Whole,
        };
    }

    /// <summary>État de la dalle où tombe un point du trottoir.</summary>
    public static VilleSlabState StateAt(float x, float z) => StateOf((int)MathF.Floor(x / SlabSize), (int)MathF.Floor(z / SlabSize));

    /// <summary>Les trous du trottoir, pour <see cref="VilleGroundDamage.Holes"/> : dalles manquantes et coins tombés.</summary>
    public static IEnumerable<VilleHole> SlabHoles() => Slabs.All.Select(slab => slab.Hole).OfType<VilleHole>();

    /// <summary>Vrai si un trou de ce rayon toucherait une plaque d'égout, un avaloir ou une grille.</summary>
    public static bool OnCover(Vector2 center, float reach) =>
        Covers.All.Any(cover => Vector2.Distance(cover, center) < reach + 0.62f)
        || Covers.Drains.Any(drain => MathF.Abs(drain.X - center.X) < reach + 0.3f && MathF.Abs(drain.Y - center.Y) < reach + 0.6f);

    /// <summary>Le sol en un point : chaussée jusqu'à la bordure, trottoir au-delà.</summary>
    public static VilleGroundPoint At(float x, float z)
    {
        // Bouts neutres : au-delà, la lecture de la carte répète sa dernière ligne.
        if (z is < MapMinZ + 0.5f or > MapMinZ + MapLength - 1f)
        {
            return new VilleGroundPoint(0f, Dry, EdgeRange, 0f);
        }

        var metre = (int)MathF.Floor(z - MapMinZ);

        return MathF.Abs(x) < VilleLayout.RoadHalfWidth ? Road(x, z, metre) : Walk(x, z);
    }

    // ------------------------------------------------------------------------------------------------------------
    // La chaussée.
    // ------------------------------------------------------------------------------------------------------------

    private static VilleGroundPoint Road(float x, float z, int metre)
    {
        var ax = MathF.Abs(x);
        var depth = 0f;
        var edge = MathF.Min(Across(x, z), Along(x, z));
        foreach (var patch in Rows.Patches[metre])
        {
            depth = MathF.Max(depth, Settled(patch, x, z));
        }

        foreach (var cover in Rows.Covers[metre])
        {
            Collar(cover, x, z, ref depth, ref edge);
        }

        var rot = 0f;
        foreach (var zone in Rows.Rotten[metre])
        {
            rot = MathF.Max(rot, zone.At(x, z));
        }

        var level = Dry;
        var nearest = 0.3f;
        var mud = 1f;
        var gravel = 0f;
        var wash = 0f;
        foreach (var hole in Rows.Holes[metre])
        {
            var p = new Vector2(x, z) - hole.Hole.Center;
            wash = MathF.Max(wash, hole.Wash(x, z));
            if (p.LengthSquared() > hole.Reach * hole.Reach)
            {
                continue;
            }

            var outside = hole.Outside(p, x, z);
            if (outside < nearest)
            {
                nearest = outside;
                level = hole.Level;
                mud = hole.Mud;
            }

            if (outside < 0f)
            {
                depth = MathF.Max(depth, hole.DepthAt(p, x, z, -outside));
            }

            // Le bitume se fend et s'émiette autour d'un trou, puis les roues étalent les éclats, surtout le long de la rue.
            rot = MathF.Max(rot, hole.Rot * (1f - Smooth(0.02f, 0.42f, outside + (0.75f * Noise(x, z, 0.5f, 301u)) + (0.2f * Noise(x, z, 0.13f, 302u)))));
            var trail = MathF.Max(outside, 0f) * (1f + (0.9f * MathF.Abs(p.X) / (MathF.Abs(p.X) + MathF.Abs(p.Y) + 0.01f)));
            gravel = MathF.Max(gravel, MathF.Exp(-trail / 0.24f));
        }

        if (rot > 0.03f)
        {
            Crazing(x, z, rot, ref depth, ref level, ref edge);
        }

        // Sable et gravillons : en traînées contre le caniveau, en tas autour des trous, dans les creux.
        var streak = Blotch(x / 0.24f, z / 1.7f, 311u);
        var verge = Smooth(3.45f, 4.3f, ax);
        var sand = verge * Smooth(0.6f - (0.26f * verge), 0.8f - (0.26f * verge), streak);
        var clump = Blotch(x / 0.17f, z / 0.21f, 314u);
        sand = MathF.Max(sand, gravel * (0.45f + (0.55f * mud)) * Smooth(0.36f, 0.68f, clump));
        sand = MathF.Max(sand, 0.6f * mud * Smooth(0.01f, 0.024f, depth) * Smooth(0.36f, 0.62f, clump));
        return new VilleGroundPoint(MathF.Min(depth, DepthRange), level, edge, sand - ((1f - sand) * wash));
    }

    // Fissure de retrait en travers, de loin en loin : elle ondule, s'ouvre et se referme ; une sur deux s'arrête en route.
    private static float Across(float x, float z)
    {
        const float spacing = 9.5f;
        var seed = VilleCpuNoise.Hash((uint)(int)MathF.Floor(z / spacing) ^ 0xA3C5u);
        if (VilleCpuNoise.Unit(seed) > 0.72f)
        {
            return EdgeRange;
        }

        var place = (MathF.Floor(z / spacing) + 0.22f + (0.56f * VilleCpuNoise.Unit(seed + 1u))) * spacing;
        var from = VilleCpuNoise.Unit(seed + 2u) < 0.5f ? -5f : -2.5f + (3f * VilleCpuNoise.Unit(seed + 3u));
        return Wander(z - place - (0.12f * x * (VilleCpuNoise.Unit(seed + 4u) - 0.5f)), VilleCpuNoise.Unit(seed + 5u) < 0.5f ? x : -x, from, 5f, seed);
    }

    // Fissure en long, au bord d'une trace de roue ou contre la couture : quelques mètres, puis plus rien.
    private static float Along(float x, float z)
    {
        const float spacing = 13f;
        var side = x < 0f ? 0u : 1u;
        var seed = VilleCpuNoise.Hash((uint)(int)MathF.Floor(z / spacing) ^ (side * 0x9E37u) ^ 0x51A7u);
        if (VilleCpuNoise.Unit(seed) > 0.62f)
        {
            return EdgeRange;
        }

        var length = 3.5f + (6.5f * VilleCpuNoise.Unit(seed + 1u));
        var from = (MathF.Floor(z / spacing) * spacing) + ((spacing - length) * VilleCpuNoise.Unit(seed + 2u));
        var place = (side == 0u ? -1f : 1f) * (VilleCpuNoise.Unit(seed + 3u) < 0.5f ? 0.85f + (0.3f * VilleCpuNoise.Unit(seed + 4u)) : 2.3f + (0.5f * VilleCpuNoise.Unit(seed + 4u)));
        return Wander(x - place, z, from, from + length, seed);
    }

    // Distance à une fissure qui suit un axe : off = écart à cet axe, along = place le long de lui, entre from et to.
    private static float Wander(float off, float along, float from, float to, uint seed)
    {
        var beyond = MathF.Max(MathF.Max(from - along, along - to), 0f);
        if (MathF.Abs(off) > 0.75f || beyond > 0.4f)
        {
            return EdgeRange;
        }

        off -= (0.5f * Noise(along, 0f, 1.35f, seed)) + (0.2f * Noise(along, 1f, 0.33f, seed)) + (0.07f * Noise(along, 2f, 0.085f, seed)) + (0.025f * Noise(along, 3f, 0.027f, seed));
        var ends = MathF.Min(Smooth(0f, 0.9f, along - from), Smooth(0f, 0.9f, to - along));
        var open = (0.0065f * ends * VilleCpuNoise.Value(along / 0.7f, 4f, seed)) - (0.004f * (1f - ends)) - (0.5f * beyond);
        return Math.Clamp(MathF.Abs(off) - open, 0f, EdgeRange);
    }

    // Rapiéçage ou tranchée : le remblai s'est tassé, de quelques millimètres à plus d'un centimètre au milieu d'une tranchée, bien moins contre
    // la vieille chaussée qui la borde. Ce bord est une marche par endroits, une pente ailleurs.
    private static float Settled(VilleMaterialPatch patch, float x, float z)
    {
        var u = (x - patch.XMin) / (patch.XMax - patch.XMin);
        var v = (z - patch.ZMin) / (patch.ZMax - patch.ZMin);
        if (u is <= 0f or >= 1f || v is <= 0f or >= 1f)
        {
            return 0f;
        }

        var insideX = MathF.Min(x - patch.XMin, patch.XMax - x);
        var insideZ = MathF.Min(z - patch.ZMin, patch.ZMax - z);
        var inside = MathF.Min(insideX, insideZ);
        var (across, end) = patch.XMax - patch.XMin < patch.ZMax - patch.ZMin ? (u, insideZ) : (v, insideX);
        var middle = (1f - (((2f * across) - 1f) * ((2f * across) - 1f))) * Smooth(0f, 0.8f, end);
        var edge = Smooth(0f, 0.015f + (0.2f * Smooth(0.3f, 0.6f, VilleCpuNoise.Value(x / 0.45f, z / 0.45f, 322u))), inside);
        return edge * (patch.Trench
            ? 0.003f + (middle * (0.002f + (0.007f * VilleCpuNoise.Value(x / 1.1f, z / 2.7f, 321u))))
            : patch.Age > 0.45f ? 0.0025f + (0.004f * patch.Age * middle) : 0f);
    }

    // Collet d'une plaque d'égout : le bitume recoupé en carré autour d'elle, ouvert le long de sa coupe. Il s'est tassé à une main de la fonte ;
    // contre elle, il affleure, sinon la plaque a l'air posée sur la rue.
    private static void Collar(Vector3 cover, float x, float z, ref float depth, ref float edge)
    {
        var (sin, cos) = MathF.SinCos(cover.Z);
        var dx = x - cover.X;
        var dz = z - cover.Y;
        var square = MathF.Max(MathF.Abs((dx * cos) + (dz * sin)), MathF.Abs((dz * cos) - (dx * sin))) - 0.6f + (0.02f * Noise(x, z, 0.12f, 331u));
        var ring = MathF.Sqrt((dx * dx) + (dz * dz)) - 0.36f;
        if (square < 0f && ring > 0f)
        {
            depth = MathF.Max(depth, 0.0095f * Smooth(0.015f, 0.13f, ring) * (1f - (0.6f * Smooth(0.13f, 0.28f, ring))));
        }

        edge = MathF.Min(edge, MathF.Abs(square) + 0.0008f + (0.006f * Smooth(0.45f, 0.7f, VilleCpuNoise.Value(x / 0.4f, z / 0.4f, 332u))));
    }

    // Faïençage : des pavés de bitume de 13 cm, fendus de toutes parts ; au cœur, certains sont partis et laissent leur trou à cinq côtés.
    private static void Crazing(float x, float z, float rot, ref float depth, ref float level, ref float edge)
    {
        // Le repère se tord lentement : des pavés de 8 cm ici, de 20 cm un mètre plus loin.
        const float cell = 0.13f;
        var bend = 0.045f * Noise(x, z, 0.09f, 341u);
        var wideX = 0.34f * Noise(x, z, 0.9f, 345u);
        var wideZ = 0.34f * Noise(x, z, 0.9f, 346u);
        var border = Cells((x + wideX + bend) / cell, (z + wideZ - bend) / (cell * 1.2f), 342u, out var id) * cell;
        var open = 0.0004f + (0.0044f * rot * VilleCpuNoise.Value(x / 0.2f, z / 0.2f, 343u)) - (0.03f * (1f - Smooth(0.05f, 0.4f, rot)));
        edge = MathF.Min(edge, Math.Clamp(border - open, 0f, EdgeRange));
        if (rot < 0.45f)
        {
            return;
        }

        // Chaque trou du faïençage a son niveau : le même partout, ils avaient l'air de fenêtres sur une seule nappe.
        if (level > 0.5f)
        {
            level = 0.004f + (0.011f * VilleCpuNoise.Value(x / 0.45f, z / 0.45f, 347u));
        }

        if (VilleCpuNoise.Unit(id ^ 0x77u) < (rot - 0.45f) * 0.62f)
        {
            depth = MathF.Max(depth, (0.012f + (0.015f * VilleCpuNoise.Unit(id ^ 0x3u)) + (0.008f * Noise(x, z, 0.05f, 344u))) * Smooth(0.001f, 0.009f, border));
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Le trottoir.
    // ------------------------------------------------------------------------------------------------------------

    private static VilleGroundPoint Walk(float x, float z)
    {
        var column = (int)MathF.Floor(x / SlabSize);
        var row = (int)MathF.Floor(z / SlabSize);
        if (Slabs.Get(column, row) is not { } slab)
        {
            return new VilleGroundPoint(0f, Dry, EdgeRange, 0f);
        }

        var u = new Vector2(x, z) - slab.Center;
        var inset = Half - MathF.Max(MathF.Abs(u.X), MathF.Abs(u.Y));
        var depth = slab.DepthAt(u, x, z, inset, out var edge);
        var level = slab.LevelAt(u, x, z);
        if (level >= Dry && inset < 0.05f)
        {
            // Le niveau d'une dalle voisine déborde un peu sur celle-ci : la carte se lit en continu, il ne doit pas changer juste au bord de l'eau.
            var beside = MathF.Abs(u.X) > MathF.Abs(u.Y) ? Slabs.Get(column + MathF.Sign(u.X), row) : Slabs.Get(column, row + MathF.Sign(u.Y));
            level = inset < LevelMargin && beside is not null ? beside.LevelAt(new Vector2(x, z) - beside.Center, x, z) : Dry;
            if (beside?.Hole is not null)
            {
                depth = MathF.Max(depth, Broken(x, z, inset));
            }
        }

        // Sable poussé dans les joints, contre la bordure et au pied des façades ; mousse dans les joints que personne ne foule.
        var ax = MathF.Abs(x);
        var joint = 1f - Smooth(0f, 0.075f, inset);
        var broad = Blotch(x / 0.5f, z / 0.7f, 361u);
        var margin = MathF.Max(1f - Smooth(4.68f, 5.05f, ax), Smooth(7.45f, 7.95f, ax));
        var sand = MathF.Max(MathF.Max(joint * 0.8f * Smooth(0.5f, 0.66f, broad), margin * Smooth(0.62f - (0.22f * margin), 0.8f - (0.22f * margin), broad)), slab.Sand);
        var quiet = MathF.Max(Smooth(6.7f, 7.8f, ax), 0.8f * (1f - Smooth(4.7f, 5.2f, ax)));
        var seam = 1f - Smooth(0f, 0.042f, inset - (0.02f * Noise(x, z, 0.17f, 365u)));
        var moss = seam * Smooth(0.62f - (0.3f * quiet), 0.8f - (0.3f * quiet), VilleCpuNoise.Value(x / 1.3f, z / 1.9f, 363u)) * (0.4f + (0.6f * Smooth(0.25f, 0.6f, VilleCpuNoise.Value(x / 0.14f, z / 0.14f, 364u))));
        return new VilleGroundPoint(Math.Clamp(depth, 0f, DepthRange), level, edge, sand >= moss ? sand : -moss);
    }

    // Une arête de béton sans rien pour la tenir s'écorne : des éclats de quelques centimètres, sans eux une cassure est un trait de règle.
    private static float Broken(float x, float z, float away) =>
        0.017f * Smooth(0.46f, 0.7f, VilleCpuNoise.Value(x / 0.062f, z / 0.062f, 371u)) * (1f - Smooth(0.004f, 0.03f, away - (0.03f * Noise(x, z, 0.19f, 372u))));

    // ------------------------------------------------------------------------------------------------------------
    // Outils.
    // ------------------------------------------------------------------------------------------------------------

    private static float Smooth(float from, float to, float value)
    {
        var k = Math.Clamp((value - from) / (to - from), 0f, 1f);
        return k * k * (3f - (2f * k));
    }

    /// <summary>Bruit de -0,5 à 0,5 ; <paramref name="size"/> : taille de ses bosses (m).</summary>
    private static float Noise(float x, float z, float size, uint seed) => VilleCpuNoise.Value(x / size, z / size, seed) - 0.5f;

    /// <summary>Taches de 0 à 1 à bords déchiquetés : quatre octaves, chacune un peu tournée pour ne pas laisser voir le quadrillage du bruit.</summary>
    private static float Blotch(float x, float z, uint seed)
    {
        var (sum, weight) = (0f, 0.5f);
        for (var k = 0u; k < 4u; k++)
        {
            sum += weight * VilleCpuNoise.Value(x, z, seed + k);
            (x, z) = ((1.6f * x) - (1.3f * z), (1.3f * x) + (1.6f * z));
            weight *= 0.5f;
        }

        return sum / 0.9375f;
    }

    /// <summary>Distance signée au bord d'un contour, négative dedans (I. Quilez, « 2D distance functions »).</summary>
    private static float Polygon(Vector2[] corners, Vector2 p)
    {
        var best = Vector2.DistanceSquared(p, corners[0]);
        var inside = false;
        for (int i = 0, j = corners.Length - 1; i < corners.Length; j = i, i++)
        {
            var e = corners[j] - corners[i];
            var w = p - corners[i];
            var b = w - (e * Math.Clamp(Vector2.Dot(w, e) / Vector2.Dot(e, e), 0f, 1f));
            best = MathF.Min(best, b.LengthSquared());
            if ((corners[i].Y > p.Y) != (corners[j].Y > p.Y) && p.X < ((corners[j].X - corners[i].X) * (p.Y - corners[i].Y) / (corners[j].Y - corners[i].Y)) + corners[i].X)
            {
                inside = !inside;
            }
        }

        return MathF.Sqrt(best) * (inside ? -1f : 1f);
    }

    /// <summary>Distance, en cases, à la frontière de deux cellules (S. Worley, 1996), et tirage de la cellule où l'on est.</summary>
    private static float Cells(float x, float z, uint seed, out uint id)
    {
        var fx = MathF.Floor(x);
        var fz = MathF.Floor(z);
        var near = new Vector2(9f);
        var second = new Vector2(9f);
        id = 0u;
        for (var j = -1; j <= 1; j++)
        {
            for (var i = -1; i <= 1; i++)
            {
                var h = VilleCpuNoise.Hash(((uint)((int)fx + i) * 1597334677u) ^ VilleCpuNoise.Hash(((uint)((int)fz + j) * 3812015801u) ^ seed));
                var offset = new Vector2(fx + i + ((h & 0xFFFF) / 65535f) - x, fz + j + ((h >> 16) / 65535f) - z);
                if (offset.LengthSquared() < near.LengthSquared())
                {
                    second = near;
                    near = offset;
                    id = h;
                }
                else if (offset.LengthSquared() < second.LengthSquared())
                {
                    second = offset;
                }
            }
        }

        var between = second - near;
        return Vector2.Dot((near + second) * 0.5f, between / MathF.Max(between.Length(), 1e-5f));
    }

    /// <summary>Un trou de la chaussée, prêt à être lu : contours anguleux, niveau de son eau, filet de son trop-plein.</summary>
    private sealed class Pothole
    {
        private readonly Vector2[] _rim;
        private readonly Vector2[]? _core;
        private readonly float _lip;
        private readonly bool _plate;
        private readonly bool _spills;
        private readonly Vector2 _from;

        public Pothole(VilleHole hole)
        {
            Hole = hole;
            var size = MathF.Max(hole.Half.X, hole.Half.Y);
            _plate = hole.Depth < VilleGroundDamage.PlateDepth && size > 0.2f;
            _rim = Outline(hole, 1f, 100u, _plate ? 14 : 10, _plate ? 0.42f : 0.32f);
            var full = Draw(20u);
            if (hole.Depth >= VilleGroundDamage.PlateDepth)
            {
                // Deux marches : la couche de surface casse plus large que ce qui la porte.
                _lip = 0.013f + (0.011f * Draw(21u));
                _core = Outline(hole, 0.74f, 200u, 9, 0.3f);

                // Un à deux centimètres de paroi sortent de l'eau : plein à ras, un trou profond a l'air d'une flaque posée sur la rue. Un sur
                // cinq l'est quand même, et déborde.
                Level = hole.Level > 0f ? hole.Level : full < 0.8f ? 0.012f + (0.012f * Draw(22u)) : 0.006f + (0.005f * Draw(22u));
                Rot = 0.45f + (0.5f * Draw(24u));
            }
            else
            {
                Level = _plate ? hole.Depth * (0.28f + (0.36f * full)) : full < 0.25f ? hole.Depth : hole.Depth * 0.45f;
                Rot = 0.2f + (0.5f * Draw(24u));
            }

            // Dans une tranchée tassée, le bord est déjà plus bas que la rue : l'eau aussi, sinon elle dessinerait un second contour autour.
            // Jamais plus bas que ce que la carte sait écrire : au-delà, elle dirait « pas d'eau ».
            Level = MathF.Min(Level + VilleMaterialBake.Patches.Max(patch => Settled(patch, hole.Center.X, hole.Center.Y)), LevelMax);

            // Le trop-plein sort par le bord le plus bas, du côté du caniveau.
            var side = hole.Center.X < 0f ? -1f : 1f;
            var exit = _rim.MaxBy(corner => corner.X * side);
            _from = hole.Center + (exit * 0.97f);
            _spills = Level < 0.013f && size > 0.17f && MathF.Abs(_from.X) < 3.95f && Draw(23u) < 0.8f;
            Reach = size + 0.95f;
            Mud = Smooth(0.25f, 0.6f, Draw(25u));
        }

        public VilleHole Hole { get; }

        public float Reach { get; }

        public float Level { get; }

        /// <summary>Force du faïençage et des éclats autour de lui.</summary>
        public float Rot { get; }

        /// <summary>Part de terre : certains trous en sont pleins, d'autres, lavés par la pluie, montrent le bitume cassé.</summary>
        public float Mud { get; }

        /// <summary>Ce que ce trou change le long de z, trop-plein compris.</summary>
        public (float From, float To) Span => (Hole.Center.Y - Reach - (_spills ? 0.5f : 0f), Hole.Center.Y + Reach);

        /// <summary>Distance au bord, négative dedans ; <paramref name="p"/> part du centre.</summary>
        public float Outside(Vector2 p, float x, float z)
        {
            var distance = Polygon(_rim, p);
            if (_plate)
            {
                distance += 0.13f * Noise(x, z, 0.31f, Hole.Seed);
            }

            return MathF.Abs(distance) > 0.12f ? distance : distance + (0.024f * Noise(x, z, 0.08f, Hole.Seed + 1u)) + (0.013f * Noise(x, z, 0.027f, Hole.Seed + 2u));
        }

        public float DepthAt(Vector2 p, float x, float z, float inside)
        {
            if (_core is null)
            {
                var flat = Hole.Depth * Smooth(0f, 0.011f, inside);
                flat += ((0.013f * Noise(x, z, 0.21f, Hole.Seed + 3u)) + (0.007f * Noise(x, z, 0.055f, Hole.Seed + 4u))) * Smooth(0.01f, 0.05f, inside) * (_plate ? 1f : 0.5f);
                if (_plate)
                {
                    // Des îlots de l'ancienne couche tiennent encore.
                    flat *= 1f - Smooth(0.255f, 0.275f, Noise(x, z, 0.31f, Hole.Seed + 5u) + (0.22f * Noise(x, z, 0.07f, Hole.Seed + 6u)));
                }

                return MathF.Max(flat, 0f);
            }

            var core = (0.022f * Noise(x, z, 0.07f, Hole.Seed + 7u)) + (0.012f * Noise(x, z, 0.025f, Hole.Seed + 8u)) - Polygon(_core, p);
            var depth = _lip * Smooth(0f, 0.01f, inside);
            depth += (Hole.Depth - _lip) * Smooth(0f, 0.015f, core) * (0.8f + (0.2f * Smooth(0f, 0.16f, core)));
            depth += ((0.012f * Noise(x, z, 0.11f, Hole.Seed + 9u)) + (0.007f * Noise(x, z, 0.038f, Hole.Seed + 10u))) * Smooth(0f, 0.04f, inside);
            return MathF.Max(depth, 0f);
        }

        /// <summary>Le filet du trop-plein, du bord jusqu'au caniveau : il suit le bombé, et un peu la pente de la rue.</summary>
        public float Wash(float x, float z)
        {
            if (!_spills)
            {
                return 0f;
            }

            var run = MathF.Abs(x) - MathF.Abs(_from.X);
            if (run < -0.02f || x * _from.X < 0f || MathF.Abs(z - _from.Y + (0.14f * run)) > 0.3f)
            {
                return 0f;
            }

            var bends = (0.34f * Noise(run, 0f, 0.62f, Hole.Seed + 11u)) + (0.09f * Noise(run, 1f, 0.15f, Hole.Seed + 12u));
            var path = _from.Y - (0.14f * run) + (bends * Smooth(0f, 0.35f, run));
            var half = 0.016f + (0.026f * VilleCpuNoise.Value(run / 0.33f, 2f, Hole.Seed + 13u));
            return 1f - Smooth(half * 0.55f, half * 1.6f, MathF.Abs(z - path) + (0.012f * Noise(x, z, 0.04f, Hole.Seed + 14u)));
        }

        private static Vector2[] Outline(VilleHole hole, float scale, uint salt, int count, float rough)
        {
            var corners = new Vector2[count];
            var (sin, cos) = MathF.SinCos(hole.Turn);
            for (var k = 0; k < count; k++)
            {
                var angle = (k + (0.75f * (VilleGroundDamage.Draw(hole.Seed, salt + (uint)k) - 0.5f))) * MathF.Tau / count;
                var radius = scale * (1f - (rough * VilleGroundDamage.Draw(hole.Seed, salt + 40u + (uint)k)));
                var local = new Vector2(MathF.Cos(angle) * hole.Half.X, MathF.Sin(angle) * hole.Half.Y) * radius;
                corners[k] = new Vector2((local.X * cos) - (local.Y * sin), (local.X * sin) + (local.Y * cos));
            }

            return corners;
        }

        private float Draw(uint salt) => VilleGroundDamage.Draw(Hole.Seed, salt);
    }

    /// <summary>Une zone où le bitume se faïence, dans une trace de roue.</summary>
    private readonly record struct Rotten(Vector2 Center, Vector2 Size, float Strength, uint Seed)
    {
        public float At(float x, float z)
        {
            var away = new Vector2(x - Center.X, z - Center.Y) / Size;
            return Strength * (1f - Smooth(0.5f, 1.05f, away.Length() + (0.7f * Noise(x, z, 0.4f, Seed))));
        }
    }

    /// <summary>Une dalle du trottoir : sa pente, ses cassures, la place de chaque morceau.</summary>
    private sealed class Slab
    {
        private readonly VilleSlabState _state;
        private readonly uint _seed;
        private readonly float _drop;
        private readonly Vector2 _tilt;
        private readonly (Vector2 Normal, float Offset)[] _cracks = [];
        private readonly (float Drop, Vector2 Tilt)[] _pieces = [];

        public Slab(int column, int row)
        {
            Center = new Vector2((column + 0.5f) * SlabSize, (row + 0.5f) * SlabSize);
            _seed = VilleCpuNoise.Hash(((uint)column * 73856093u) ^ ((uint)row * 19349663u) ^ 0x51Au);
            _state = StateOf(column, row);

            // Aucune n'est tout à fait de niveau avec ses voisines.
            var r = Hash33(column, row, 5);
            _tilt = (new Vector2(r.X, r.Y) - new Vector2(0.5f)) * 0.009f;
            _drop = r.Z * r.Z * 0.005f;
            Level = Dry;
            switch (_state)
            {
                case VilleSlabState.Fresh:
                    _tilt *= 0.3f;
                    _drop = 0f;
                    break;
                case VilleSlabState.Split:
                    var angle = MathF.Tau * Draw(1u);
                    var branch = angle + ((Draw(2u) < 0.5f ? 1f : -1f) * (0.9f + (0.9f * Draw(3u))));
                    var other = angle - (0.9f + (1.2f * Draw(4u)));
                    _cracks =
                    [
                        Line(angle, 0.3f * (Draw(5u) - 0.5f)),
                        Draw(6u) < 0.75f ? Line(branch, 0.44f * (Draw(7u) - 0.5f)) : (Vector2.Zero, -1f),
                        Draw(8u) < 0.5f ? Line(other, 0.44f * (Draw(9u) - 0.5f)) : (Vector2.Zero, -1f),
                    ];

                    // Chaque morceau s'enfonce et penche à sa façon : son reflet se décale de celui du voisin.
                    _pieces = [.. Enumerable.Range(0, 4).Select(k => (0.015f * Draw(20u + (uint)k) * Draw(30u + (uint)k), (new Vector2(Draw(40u + (uint)k), Draw(50u + (uint)k)) - new Vector2(0.5f)) * 0.034f))];

                    // L'eau reste dans les morceaux les plus bas, sous le bord des dalles voisines. Sans niveau à elle, le processeur la dessinait au
                    // ras du trottoir, et la cassure disparaissait dessous.
                    Level = 0.012f + (0.009f * Draw(60u));
                    break;
                case VilleSlabState.Corner or VilleSlabState.Fallen:
                    var way = new Vector2(Draw(1u) < 0.5f ? -1f : 1f, Draw(2u) < 0.5f ? -1f : 1f);
                    var normal = Vector2.Normalize(way * new Vector2(0.6f + (0.8f * Draw(3u)), 1f));
                    var cut = 0.17f + (0.2f * Draw(4u));
                    _cracks = [(normal, (Half * (MathF.Abs(normal.X) + MathF.Abs(normal.Y))) - cut)];
                    if (_state == VilleSlabState.Corner)
                    {
                        _pieces = [(0f, Vector2.Zero), (0.012f + (0.009f * Draw(6u)), normal * 0.03f)];
                        Level = MathF.Min(_pieces[1].Drop + 0.012f + (0.004f * Draw(7u)), LevelMax);
                        break;
                    }

                    _pieces = [(0f, Vector2.Zero), (0.042f, Vector2.Zero)];
                    Level = 0.016f + (0.008f * Draw(7u));
                    Hole = new VilleHole(Center + (way * (Half - (cut * 0.5f))), new Vector2(cut * 0.75f), 0f, 0.042f, _seed, VilleHoleKind.Slab);
                    break;
                case VilleSlabState.Sunken:
                    var low = new Vector2(Draw(1u) < 0.5f ? -1f : 1f, Draw(2u) < 0.5f ? -1f : 1f);
                    _tilt = low * new Vector2(0.004f + (0.006f * Draw(3u)), 0.004f + (0.006f * Draw(4u)));
                    Level = (SlabSize * (MathF.Abs(_tilt.X) + MathF.Abs(_tilt.Y))) - (0.0055f + (0.004f * Draw(5u)));
                    break;
                case VilleSlabState.Missing or VilleSlabState.Sand:
                    var filled = _state == VilleSlabState.Sand;
                    Sand = filled ? 1f : 0.45f;
                    Level = filled ? 0.0125f : 0.02f + (0.008f * Draw(2u));
                    Hole = new VilleHole(Center, new Vector2(Half - 0.006f), 0f, filled ? 0.02f : 0.056f, _seed, VilleHoleKind.Slab);
                    break;
            }

            // Son coin le plus haut affleure le plan.
            _drop += Half * (MathF.Abs(_tilt.X) + MathF.Abs(_tilt.Y));
        }

        public Vector2 Center { get; }

        public float Sand { get; }

        public VilleHole? Hole { get; }

        // Niveau de l'eau que garde la dalle ; Dry si elle n'en garde pas.
        private float Level { get; }

        /// <summary>Niveau de l'eau en un point : partout sur une dalle qui a bougé, mais dans son seul coin tombé s'il lui en manque un.</summary>
        public float LevelAt(Vector2 u, float x, float z) => _state != VilleSlabState.Fallen || Across(u, Bend(x, z)) > -LevelMargin ? Level : Dry;

        /// <summary>Profondeur en un point de la dalle (<paramref name="u"/> depuis son centre) et distance à sa cassure la plus proche.</summary>
        public float DepthAt(Vector2 u, float x, float z, float inset, out float edge)
        {
            edge = EdgeRange;
            switch (_state)
            {
                case VilleSlabState.Asphalt:
                    return 0.0045f + (0.008f * Noise(x, z, 0.31f, _seed)) + (0.0012f * Noise(x, z, 0.06f, _seed + 1u));
                case VilleSlabState.Missing or VilleSlabState.Sand:
                    // Des morceaux de l'ancienne dalle tiennent encore aux voisines : le bord du vide n'est pas un carré tiré à la règle.
                    var bed = Hole!.Value.Depth + (0.013f * Noise(x, z, 0.33f, _seed)) + (0.007f * Noise(x, z, 0.075f, _seed + 1u));
                    var shard = 0.07f * Smooth(0.08f, 0.42f, Noise(x, z, 0.26f, _seed + 3u));
                    return bed * Smooth(0.002f, 0.012f, inset - shard + (0.014f * Noise(x, z, 0.06f, _seed + 2u)));
            }

            // Une dalle n'est jamais plane : un millimètre de creux suffit à découper la rive d'une flaque.
            var depth = MathF.Max(_drop + Vector2.Dot(_tilt, u) + (0.0042f * Noise(x, z, 0.37f, _seed + 5u)) + (0.002f * Noise(x, z, 0.09f, _seed + 6u)), 0f);
            if (_cracks.Length == 0)
            {
                return depth;
            }

            var bend = Bend(x, z);
            var across = Across(u, bend);
            var piece = across > 0f ? 1 : 0;
            var near = MathF.Abs(across);
            if (_cracks.Length > 1 && _cracks[1 + piece] is { Offset: > -1f } second)
            {
                var beside = Vector2.Dot(u, second.Normal) - second.Offset + bend;
                near = MathF.Min(near, MathF.Abs(beside));
                piece += beside > 0f ? 2 : 0;
            }

            edge = Math.Clamp(near - (0.0016f + (0.0062f * VilleCpuNoise.Value(x / 0.21f, z / 0.21f, _seed + 3u))), 0f, EdgeRange);
            var (drop, tilt) = _pieces[piece];
            if (_state == VilleSlabState.Fallen && piece == 1)
            {
                return (drop + (0.012f * Noise(x, z, 0.07f, _seed + 4u))) * Smooth(0f, 0.012f, near);
            }

            return MathF.Max(depth + MathF.Max(drop + Vector2.Dot(tilt, u), 0f), Broken(x, z, near));
        }

        // Écart à la première cassure, positif du côté du morceau qui a bougé.
        private float Across(Vector2 u, float bend) => Vector2.Dot(u, _cracks[0].Normal) - _cracks[0].Offset + bend;

        private float Bend(float x, float z) =>
            (0.05f * Noise(x, z, 0.16f, _seed)) + (0.016f * Noise(x, z, 0.045f, _seed + 1u)) + (0.007f * Noise(x, z, 0.018f, _seed + 2u));

        private static (Vector2 Normal, float Offset) Line(float angle, float offset) => (new Vector2(MathF.Cos(angle), MathF.Sin(angle)), offset);

        private float Draw(uint salt) => VilleGroundDamage.Draw(_seed, salt);
    }

    // Classes à part : la liste des trous a besoin des plaques et des dalles, et les rangées ont besoin de la liste des trous. Chacune se
    // prépare à son premier emploi, dans cet ordre.
    private static class Covers
    {
        /// <summary>Plaques d'égout de la chaussée : celles du shader (StreetFixtures) et celles du mobilier.</summary>
        public static readonly Vector2[] All =
        [
            .. Enumerable.Range(0, 20).Select(cell => (Cell: cell, H: Hash33(cell, 61, 2))).Where(c => c.H.Z >= 0.15f)
                .Select(c => new Vector2((c.H.X < 0.5f ? -1f : 1f) * (1.9f + (0.7f * c.H.Y)), -40f + (c.Cell * 29f) + 6f + (c.H.Z * 17f))),
            .. VilleProps.Ground.Where(piece => piece.Kind == VilleGroundKind.Manhole).Select(piece => new Vector2(piece.At.X, piece.At.Z)),
        ];

        /// <summary>Avaloirs et grilles, au pied des bordures.</summary>
        public static readonly Vector2[] Drains =
        [
            .. VilleProps.Ground.Where(piece => piece.Kind == VilleGroundKind.Drain).Select(piece => new Vector2(piece.At.X, piece.At.Z)),
            .. Enumerable.Range(0, 8).SelectMany(k => new[] { -1f, 1f }.Select(side => new Vector2(side * VilleCpuGround.GrateX, VilleCpuGround.GrateStart + (k * VilleCpuGround.GrateSpacing)))),
        ];
    }

    private static class Slabs
    {
        private const int First = -2;
        private const int Count = SlabLastRow + 4 - First;

        public static readonly Slab[] All = [.. Enumerable.Range(0, SlabColumns * Count).Select(i => new Slab(SlabFirstColumn + (i % SlabColumns), First + (i / SlabColumns)))];

        public static Slab? Get(int column, int row) =>
            (uint)(column - SlabFirstColumn) < SlabColumns && (uint)(row - First) < Count ? All[((row - First) * SlabColumns) + column - SlabFirstColumn] : null;
    }

    /// <summary>Ce qui touche chaque mètre de rue : un point ne regarde que ses voisins.</summary>
    private static class Rows
    {
        public static readonly Pothole[][] Holes = By(VilleGroundDamage.Holes.Where(hole => hole.Kind == VilleHoleKind.Road).Select(hole => new Pothole(hole)), hole => hole.Span);

        public static readonly VilleMaterialPatch[][] Patches = By(VilleMaterialBake.Patches, patch => (patch.ZMin, patch.ZMax));

        public static readonly Vector3[][] Covers = By(
            VilleGroundShape.Covers.All.Select(cover => new Vector3(cover, 0.5f * Noise(cover.X, cover.Y, 0.37f, 351u))), cover => (cover.Y - 1.2f, cover.Y + 1.2f));

        public static readonly Rotten[][] Rotten = By(
            Enumerable.Range(0, 21).Select(k =>
            {
                var seed = VilleCpuNoise.Hash((uint)k + 0xFA1Eu);
                var side = VilleGroundDamage.Draw(seed, 1u) < 0.5f ? -1f : 1f;
                var size = new Vector2(0.4f + (0.4f * VilleGroundDamage.Draw(seed, 2u)), 1f + (1.7f * VilleGroundDamage.Draw(seed, 3u)));
                var center = new Vector2(side * (VilleGroundDamage.Draw(seed, 4u) < 0.5f ? 1.35f : 3.1f), 5f + (k * 6.6f) + (3f * VilleGroundDamage.Draw(seed, 5u)));
                return new Rotten(center, size, 0.55f + (0.4f * VilleGroundDamage.Draw(seed, 6u)), seed);
            }),
            zone => (zone.Center.Y - (zone.Size.Y * 1.5f), zone.Center.Y + (zone.Size.Y * 1.5f)));

        private static T[][] By<T>(IEnumerable<T> items, Func<T, (float From, float To)> span)
        {
            var list = items.ToList();
            return [.. Enumerable.Range(0, Metres).Select(metre => list.Where(item => span(item) is var (from, to) && to > MapMinZ + metre && from < MapMinZ + metre + 1f).ToArray())];
        }
    }
}
