using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Matières des déchets et des débris, mêmes numéros que DEBRIS_ dans ville_debris.hlsli ; suite de <see cref="VilleMat"/>.</summary>
internal static class VilleDebrisMat
{
    /// <summary>Papier détrempé : journal, prospectus, ticket (coordonnées : place sur la feuille, en mètres).</summary>
    public const float Paper = 30f;

    public const float Card = 31f;

    /// <summary>Tranche d'un carton : la vague entre deux feuilles.</summary>
    public const float CardEdge = 32f;

    /// <summary>Emballage imprimé, motif inventé : canette, gobelet, étiquette, paquet (u = tour, v = mètres).</summary>
    public const float Print = 33f;

    public const float Metal = 34f;
    public const float Plastic = 35f;

    /// <summary>Film noir d'un sac-poubelle.</summary>
    public const float Film = 36f;

    /// <summary>Sac de caisse, mince et pâle.</summary>
    public const float Bag = 37f;

    /// <summary>Plastique transparent d'une bouteille.</summary>
    public const float Clear = 38f;

    public const float Glass = 39f;
    public const float Leaf = 40f;
    public const float Butt = 41f;
    public const float Asphalt = 42f;

    /// <summary>Brique et plâtre cassés, selon la teinte de l'instance.</summary>
    public const float Masonry = 43f;

    public const float Wood = 44f;
    public const float Cloth = 45f;
}

/// <summary>Une pièce posée, pour les essais : sa forme, sa boîte dans le monde, le sol sous elle, et la hauteur de ce qui la porte au-dessus de ce sol.</summary>
internal readonly record struct VilleDebrisPiece(string Shape, int Kind, bool Solid, VilleInstance Instance, Vector3 Min, Vector3 Max, float Floor, float Support)
{
    public Vector2 Center => new((Min.X + Max.X) / 2f, (Min.Z + Max.Z) / 2f);
}

/// <summary>
/// Déchets et débris d'une rue qui a vécu, trempés de pluie : ce que l'eau pousse au caniveau et contre les grilles, ce que le vent laisse au
/// pied des murs, ce que les gens abandonnent près d'un distributeur, d'un vélo, d'un poteau ou de la benne de la ruelle ; mottes et graviers
/// autour des trous. Par amas, jamais semés : des endroits sales, d'autres propres, presque rien au milieu de la chaussée ni du trottoir.
/// Une pièce repose comme elle tomberait, jamais dans un meuble, un mur, une porte ou le trajet de la caméra. Tirages fixes : même rue à
/// chaque lancement. Motifs inventés, aucune marque. En mode léger : trois fois moins de pièces, maillages simples.
/// </summary>
internal sealed class VilleDebris : IVilleModule, IVilleOpaque, IVilleMirrored, IVilleShadowCaster, IVilleTraced
{
    /// <summary>Demi-largeur libre d'un trottoir : du dessus de la bordure au nu du mur, à deux centimètres près.</summary>
    internal const float CurbInside = VilleLayout.RoadHalfWidth + 0.2f;
    internal const float WallFace = VilleLayout.FacadeX - 0.05f;

    /// <summary>Bord utile de la chaussée : le pied de la bordure.</summary>
    internal const float RoadEdge = VilleLayout.RoadHalfWidth - 0.02f;

    /// <summary>Un rideau de fer baissé est en retrait du mur : un carton s'y adosse.</summary>
    internal const float ShutterFace = VilleLayout.FacadeX + 0.045f;

    /// <summary>Sol de la ruelle.</summary>
    internal const float AlleyFloor = 0.002f;

    private VilleKitBatch? _flat;
    private VilleKitBatch? _solid;
    private VilleKitPipelines? _pipelines;
    private VilleMaterialBank? _bank;

    public string Name => "debris";

    /// <summary>
    /// Pour les reflets par rayons, seulement ce qui dépasse du sol : une feuille collée n'ajoute rien à ce qu'un rayon voit.
    /// </summary>
    public IEnumerable<VilleKitBatch> TracedBatches => _solid is { } solid ? [solid] : [];

    public void Load(VilleLoad load)
    {
        _bank = VilleMaterialBank.Acquire(load);
        _pipelines = new VilleKitPipelines(load, "Ville : débris", "ville_debris.hlsl");
        var litter = Build(load.Layout, load.Light);
        _flat = litter.Flat;
        _solid = litter.Solid;
        _flat.Build(load.Device, "Ville : débris, à plat");
        _solid.Build(load.Device, "Ville : débris");
    }

    /// <summary>Toute la géométrie des débris, sans la carte : ce qui est à plat, ce qui a du volume, et la fiche de chaque pièce.</summary>
    internal static (VilleKitBatch Flat, VilleKitBatch Solid, IReadOnlyList<VilleDebrisPiece> Pieces) Build(VilleLayout layout, bool light)
    {
        // Ce qui est à plat ne change pas l'image d'ensemble : ses maillages se simplifient plus tôt.
        var flat = new VilleKitBatch(light ? 6f : 13f, light ? 20f : 34f);
        // En mode léger aussi, un sac vu à six mètres garde une silhouette ronde.
        var solid = new VilleKitBatch(light ? 14f : 24f, light ? 30f : 55f);
        var pieces = new VilleDebrisPlacer(layout, light, flat, solid).All();
        return (flat, solid, pieces);
    }

    public void DrawOpaque(VilleFrame frame)
    {
        Begin(frame, _pipelines!.Opaque);
        _solid!.Draw(frame, frame.Constants, VilleKitView.Camera);
        _flat!.Draw(frame, frame.Constants, VilleKitView.Camera);
    }

    /// <summary>L'image dans le sol : les volumes seulement ; une feuille à plat y cacherait son propre reflet.</summary>
    public void DrawMirrored(VilleFrame frame)
    {
        Begin(frame, _pipelines!.Mirrored);
        _solid!.Draw(frame, frame.MirrorConstants, VilleKitView.Mirror);
    }

    public void DrawShadow(VilleFrame frame)
    {
        frame.Commands.SetPipeline(_pipelines!.Shadow);
        _solid!.Draw(frame, frame.Constants, VilleKitView.Shadow);
    }

    public void Dispose()
    {
        if (_flat is { } flat && _solid is { } solid)
        {
            VilleKitStats.Report(Name + ", à plat", flat);
            VilleKitStats.Report(Name + ", volumes", solid);
        }

        _flat?.Dispose();
        _solid?.Dispose();
        _pipelines?.Dispose();
        _bank?.Dispose();
    }

    private void Begin(VilleFrame frame, IPipeline pipeline)
    {
        var cmd = frame.Commands;
        cmd.SetPipeline(pipeline);
        frame.SetModuleConstants();
        _bank!.Bind(cmd);
    }
}

/// <summary>
/// Où une pièce peut aller : le sol et sa hauteur, les murs, le mobilier déjà posé, les portes, les vitrines ouvertes, les trous et le trajet
/// de la caméra. Tout est lu du plan et des autres modules : un vélo déplacé déplace ce qui traîne autour.
/// </summary>
internal sealed class VilleDebrisGround
{
    /// <summary>Un meuble au sol : rectangle tourné. Low : seulement ce qui touche le sol (les roues d'un vélo, pas son cadre).</summary>
    internal readonly record struct Block(Vector2 Center, Vector2 Along, Vector2 Half, bool Low)
    {
        /// <summary>Distance d'un point au rectangle, 0 dedans.</summary>
        public float Distance(Vector2 p)
        {
            var d = p - Center;
            var u = MathF.Max(MathF.Abs(Vector2.Dot(d, Along)) - Half.X, 0f);
            var v = MathF.Max(MathF.Abs((d.X * Along.Y) - (d.Y * Along.X)) - Half.Y, 0f);
            return MathF.Sqrt((u * u) + (v * v));
        }
    }

    private const float CrossingStart = 156.5f;
    private readonly List<Block> _blocks = [];
    private readonly List<Vector2> _path = [];
    private readonly List<(float Side, float A, float B)> _open = [];

    public VilleDebrisGround(VilleLayout layout, bool light)
    {
        for (var k = 0; k <= 960; k++)
        {
            var p = VilleCamera.At(k * 0.1).Position;
            _path.Add(new Vector2(p.X, p.Z));
        }

        ReadFronts(layout, light);
        ReadProps(layout, light);

        // Une descente d'eau tient à 14 cm d'un des deux bouts de chaque façade ; VilleBuildings tire lequel, aucun des deux n'est libre.
        foreach (var lot in layout.Lots)
        {
            foreach (var z in new[] { lot.ZMin + 0.14f, lot.ZMax - 0.14f })
            {
                AddBox((lot.Side * 7.9f) - 0.1f, (lot.Side * 7.9f) + 0.1f, z - 0.1f, z + 0.1f);
            }
        }

        // La ruelle publie ce qu'elle pose au sol : benne, casiers, fûts, palettes, seuils, pieds des descentes d'eau.
        foreach (var (min, max) in VilleAlley.Clutter)
        {
            AddBox(min.X, max.X, min.Z, max.Z);
        }
    }

    /// <summary>Poteaux, lampadaires et panneaux : pied, dans le plan du sol.</summary>
    public List<Vector2> Posts { get; } = [];

    /// <summary>Vélos garés : milieu et direction.</summary>
    public List<Block> Bikes { get; } = [];

    /// <summary>Rideaux baissés de la rue : côté, début et fin en z.</summary>
    public List<(float Side, float A, float B)> Shutters { get; } = [];

    /// <summary>Portes d'immeuble : côté et milieu en z.</summary>
    public List<(float Side, float Z)> Doors { get; } = [];

    public IReadOnlyList<Block> Blocks => _blocks;

    /// <summary>Vrai dans la ruelle ; le pied d'un rideau baissé, en retrait de la façade, est encore du trottoir.</summary>
    public static bool IsAlley(float x, float z) => x > VilleLayout.FacadeX && z > VilleAlley.ZMin && z < VilleAlley.ZMax;

    /// <summary>Hauteur du sol sous un point (x, z).</summary>
    public static float FloorAt(Vector2 p) => MathF.Abs(p.X) < VilleLayout.RoadHalfWidth ? 0f : IsAlley(p.X, p.Y) ? VilleDebris.AlleyFloor : VilleLayout.SidewalkHeight;

    /// <summary>Distance du trajet de la caméra (mètres, dans le plan du sol).</summary>
    public float PathDistance(Vector2 p) => MathF.Sqrt(_path.Min(q => Vector2.DistanceSquared(p, q)));

    /// <summary>Vrai devant une vitrine ouverte : le commerçant balaie.</summary>
    public bool IsSwept(float side, float z) => _open.Any(s => s.Side == side && z > s.A && z < s.B);

    /// <summary>Boîte d'une pièce : entière sur une même surface, hors des murs. wall : jusqu'où elle peut aller vers la façade.</summary>
    public static bool Fits(Vector3 min, Vector3 max, float wall)
    {
        if (min.X > VilleLayout.FacadeX)
        {
            return min.X > VilleLayout.FacadeX + 0.05f && max.X < VilleAlley.XEnd - 0.1f && min.Z > VilleAlley.ZMin + 0.012f && max.Z < VilleAlley.ZMax - 0.012f;
        }

        if (min.Z < VilleLayout.StreetStart || max.Z > CrossingStart)
        {
            return false;
        }

        var road = min.X > -VilleDebris.RoadEdge && max.X < VilleDebris.RoadEdge;
        var left = min.X > VilleDebris.CurbInside && max.X < wall;
        var right = max.X < -VilleDebris.CurbInside && min.X > -wall;
        return road || left || right;
    }

    /// <summary>Rien au même endroit : ni meuble, ni porte, ni trou, ni caméra. radius : demi-largeur de la pièce ; rim : elle peut mordre sur le bord d'un trou.</summary>
    public bool IsFree(Vector2 center, float radius, float height, bool rim)
    {
        if (PathDistance(center) - radius < (height > 0.25f ? 0.78f : 0.5f))
        {
            return false;
        }

        // Un objet mince se glisse sous un vélo ; un volume, non.
        var thin = height < 0.03f;
        foreach (var block in _blocks)
        {
            if ((block.Low || !thin) && block.Distance(center) < radius * 0.94f)
            {
                return false;
            }
        }

        if (MathF.Abs(center.X) > 6.6f && center.X < VilleLayout.FacadeX && height > 0.012f)
        {
            var side = MathF.Sign(center.X);
            if (Doors.Any(d => d.Side == side && MathF.Abs(d.Z - center.Y) < 0.85f + radius) || (height > 0.24f && _open.Any(s => s.Side == side && center.Y > s.A - radius && center.Y < s.B + radius)))
            {
                return false;
            }
        }

        // Une feuille couvre un éclat ; rien ne se pose au-dessus d'un vrai trou.
        return !VilleGroundDamage.Holes.Any(hole => !(thin && IsChip(hole)) && HoleDistance(hole, center) < 1.04f + (rim ? 0f : radius / MathF.Min(hole.Half.X, hole.Half.Y)));
    }

    /// <summary>Une pièce adossée est longue et mince : c'est toute sa bande qui doit être libre, pas un rond autour de son milieu.</summary>
    public bool IsCut(Vector3 min, Vector3 max) =>
        _blocks.Any(b => b.Low && b.Distance(Vector2.Clamp(b.Center, new Vector2(min.X, min.Z), new Vector2(max.X, max.Z))) <= 0f);

    /// <summary>
    /// La vraie emprise, après le rond d'IsFree d'où sortent les coins d'une pièce carrée : sa boîte à distance du trajet, et aucun de ses points
    /// au-dessus d'un vrai trou. rim : un morceau arraché mord sur le bord, d'où il vient.
    /// </summary>
    public bool IsClear(Vector3 min, Vector3 max, float height, bool rim, IEnumerable<Vector2> points)
    {
        var (low, high) = (new Vector2(min.X, min.Z), new Vector2(max.X, max.Z));
        var apart = height > 0.25f ? 0.76f : 0.36f;
        if (_path.Any(p => Vector2.DistanceSquared(p, Vector2.Clamp(p, low, high)) < apart * apart))
        {
            return false;
        }

        var holes = rim ? [] : VilleGroundDamage.Holes.Where(hole => !IsChip(hole) && Vector2.Distance(hole.Center, Vector2.Clamp(hole.Center, low, high)) < hole.Half.Length()).ToArray();
        return holes.Length == 0 || !points.Any(p => holes.Any(hole => HoleDistance(hole, p) < 1f));
    }

    /// <summary>Un éclat grand comme la main, pas un trou.</summary>
    public static bool IsChip(in VilleHole hole) => MathF.Max(hole.Half.X, hole.Half.Y) < 0.15f;

    /// <summary>Place d'un point par rapport au bord d'un trou : 0 au centre, 1 au bord. Une dalle manquante est carrée.</summary>
    public static float HoleDistance(in VilleHole hole, Vector2 p)
    {
        var d = p - hole.Center;
        var (sin, cos) = MathF.SinCos(hole.Turn);
        return Reach(hole, new Vector2(((d.X * cos) + (d.Y * sin)) / hole.Half.X, ((d.Y * cos) - (d.X * sin)) / hole.Half.Y));
    }

    /// <summary>Le point du bord d'un trou dans la direction <paramref name="angle"/>, éloigné du centre de <paramref name="reach"/> fois.</summary>
    public static Vector2 HoleRim(in VilleHole hole, float angle, float reach)
    {
        var way = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var p = way * hole.Half * (reach / Reach(hole, way));
        var (sin, cos) = MathF.SinCos(hole.Turn);
        return hole.Center + new Vector2((p.X * cos) - (p.Y * sin), (p.X * sin) + (p.Y * cos));
    }

    private static float Reach(in VilleHole hole, Vector2 q) => hole.Kind == VilleHoleKind.Slab ? MathF.Max(MathF.Abs(q.X), MathF.Abs(q.Y)) : q.Length();

    private void AddBox(float x0, float x1, float z0, float z1) =>
        _blocks.Add(new Block(new Vector2((x0 + x1) / 2f, (z0 + z1) / 2f), Vector2.UnitX, new Vector2((x1 - x0) / 2f, (z1 - z0) / 2f), true));

    private void ReadFronts(VilleLayout layout, bool light)
    {
        for (var i = 0; i < layout.Lots.Count; i++)
        {
            var lot = layout.Lots[i];
            var shops = layout.Shops.Where(s => s.Lot == i).Select(s => (A: s.Center.Z - (s.Size.X / 2f), B: s.Center.Z + (s.Size.X / 2f), s.Open)).OrderBy(s => s.A).ToArray();
            foreach (var (a, b, open) in shops)
            {
                // Une vitrine ouverte d'office en mode léger garde les déchets que son rideau baissé retenait : ils ne suivent que les tirages.
                var forced = light && lot.Side > 0f && VilleLayout.AlwaysOpenLight.Any(o => o.Z > a && o.Z < b);
                (open && !forced ? _open : Shutters).Add((lot.Side, a, b));
            }

            // La porte d'immeuble est au milieu du plus large des deux bouts de la façade, s'il dépasse 1,7 m (VilleBuildings).
            var first = shops.Length == 0 ? lot.ZMax : shops[0].A;
            var last = shops.Length == 0 ? lot.ZMin : shops[^1].B;
            var (from, to) = first - lot.ZMin >= lot.ZMax - last ? (lot.ZMin, first) : (last, lot.ZMax);
            if (to - from > 1.7f)
            {
                Doors.Add((lot.Side, (from + to) / 2f));
            }
        }
    }

    // Le mobilier de la rue, lu de ses propres pièces : leur emprise sous 75 cm, et celle de ce qui touche le sol.
    private void ReadProps(VilleLayout layout, bool light)
    {
        var kit = VilleProps.Build(layout, light);
        var known = new Dictionary<int, Vector3[]>();
        foreach (var (kind, _, i) in kit.Pending())
        {
            if (!known.TryGetValue(kind, out var points))
            {
                points = [.. kit.Positions(kind, 0)];
                known[kind] = points;
            }

            var x = new Vector2(i.AxisX.X, i.AxisX.Z);
            var z = new Vector2(i.AxisZ.X, i.AxisZ.Z);
            var along = x.LengthSquared() > 1e-6f ? Vector2.Normalize(x) : z.LengthSquared() > 1e-6f ? Vector2.Normalize(z) : Vector2.UnitX;
            var origin = new Vector2(i.AxisX.W, i.AxisZ.W);
            if (MathF.Abs(origin.X) > VilleLayout.FacadeX + 1f || origin.Y < -10f || origin.Y > CrossingStart + 6f)
            {
                continue;
            }

            var top = 0f;
            var body = new Extent();
            var foot = new Extent();
            foreach (var p in points)
            {
                var y = (p.X * i.AxisX.Y) + (p.Y * i.AxisY.Y) + (p.Z * i.AxisZ.Y) + i.AxisY.W;
                var at = (x * p.X) + (new Vector2(i.AxisY.X, i.AxisY.Z) * p.Y) + (z * p.Z);
                var local = new Vector2(Vector2.Dot(at, along), (at.X * along.Y) - (at.Y * along.X));
                top = MathF.Max(top, y);
                if (y < 0.75f)
                {
                    body.Add(local);
                }

                if (y < VilleLayout.SidewalkHeight + 0.06f)
                {
                    foot.Add(local);
                }
            }

            // Bordures et plaques : du sol. Câbles et enseignes : trop hauts.
            if (top < 0.2f || body.IsEmpty)
            {
                continue;
            }

            var block = body.ToBlock(origin, along, false);
            _blocks.Add(block);
            if (!foot.IsEmpty)
            {
                _blocks.Add(foot.ToBlock(origin, along, true));
            }

            if (top > 2f && block.Half.X < 0.3f && block.Half.Y < 0.3f)
            {
                Posts.Add(block.Center);
            }
            else if (block.Half.X > 0.6f && block.Half.Y < 0.45f && top is > 0.9f and < 1.4f)
            {
                Bikes.Add(block);
            }
        }
    }

    private struct Extent()
    {
        private Vector2 _min = new(float.MaxValue);
        private Vector2 _max = new(float.MinValue);

        public readonly bool IsEmpty => _min.X > _max.X;

        public void Add(Vector2 p)
        {
            _min = Vector2.Min(_min, p);
            _max = Vector2.Max(_max, p);
        }

        public readonly Block ToBlock(Vector2 origin, Vector2 along, bool low)
        {
            var middle = (_min + _max) / 2f;
            return new Block(origin + (along * middle.X) + (new Vector2(along.Y, -along.X) * middle.Y), along, (_max - _min) / 2f, low);
        }
    }
}

/// <summary>Tire, tourne et pose chaque pièce, amas par amas. Chaque amas a son propre tirage : en changer un ne déplace pas les autres.</summary>
internal sealed class VilleDebrisPlacer
{
    private const float Last = 155f;
    private const float First = 6f;

    private const string BagName = "sac-poubelle";

    /// <summary>Un volume s'enfonce d'un rien : le sol a du grain, un objet mouillé y colle. Une feuille, elle, reste dessus.</summary>
    private const float Sink = 0.002f;
    private const float Lift = 0.0008f;

    /// <summary>Au-dessus, le col et les oreilles d'un sac-poubelle (dans son repère) : trop mous pour porter ou pour caler quoi que ce soit.</summary>
    private const float SoftNeck = 0.315f;

    private sealed record Model(string Name, int Kind, bool Solid, Vector3[] Points, Vector3[] Hull, Vector3 Middle);

    private readonly record struct Look(Vector3 Tint, int Style, int Draw);

    // Une forme tournée et à sa taille, avec sa boîte, avant de savoir où elle ira.
    private readonly record struct Pose(Model Model, Look Look, Quaternion Turn, float Scale, Vector3 Min, Vector3 Max);

    private readonly record struct Pending(Model Model, VilleInstance Instance, Vector3 Min, Vector3 Max);

    // Teintes des emballages : ni rouge vif à vague blanche, ni accord d'une boisson connue.
    private static readonly Vector3[] Prints =
    [
        new(0.02f, 0.2f, 0.19f), new(0.022f, 0.045f, 0.17f), new(0.46f, 0.17f, 0.02f), new(0.17f, 0.025f, 0.13f), new(0.15f, 0.18f, 0.03f),
        new(0.44f, 0.4f, 0.3f), new(0.31f, 0.32f, 0.335f), new(0.26f, 0.055f, 0.025f), new(0.018f, 0.018f, 0.02f), new(0.17f, 0.36f, 0.27f), new(0.38f, 0.25f, 0.05f),
    ];

    // Un gobelet ou une barquette : blanc ou brun le plus souvent.
    private static readonly Vector3[] Cups = [new(0.52f, 0.5f, 0.45f), new(0.5f, 0.485f, 0.45f), new(0.33f, 0.22f, 0.13f), new(0.17f, 0.36f, 0.27f), new(0.46f, 0.17f, 0.02f), new(0.02f, 0.2f, 0.19f)];

    private static readonly Vector3[] Glasses = [new(0.05f, 0.17f, 0.06f), new(0.2f, 0.085f, 0.025f), new(0.16f, 0.19f, 0.19f)];

    private static readonly Vector3[] Bricks = [new(0.2f, 0.078f, 0.047f), new(0.165f, 0.07f, 0.05f), new(0.235f, 0.11f, 0.065f)];

    private readonly VilleKitBatch _flat;
    private readonly VilleKitBatch _solid;
    private readonly VilleLayout _layout;
    private readonly VilleDebrisGround _ground;
    private readonly bool _light;
    private readonly List<Pending> _pending = [];
    private readonly List<VilleDebrisPiece> _pieces = [];
    private readonly Dictionary<Model, List<Vector2>> _used = [];
    private int _asked;

    private readonly Model[] _bag;
    private readonly Model[] _lyingBag;
    private readonly Model[] _flatBox;
    private readonly Model[] _leaning;
    private readonly Model[] _openBox;
    private readonly Model[] _can;
    private readonly Model[] _crushed;
    private readonly Model[] _stamped;
    private readonly Model[] _flattened;
    private readonly Model[] _cup;
    private readonly Model[] _crushedCup;
    private readonly Model[] _lid;
    private readonly Model[] _bottle;
    private readonly Model[] _glass;
    private readonly Model[] _brokenGlass;
    private readonly Model[] _carrier;
    private readonly Model[] _tied;
    private readonly Model[] _tray;
    private readonly Model[] _ball;
    private readonly Model[] _wad;
    private readonly Model[] _pack;
    private readonly Model[] _lump;
    private readonly Model[] _brick;
    private readonly Model[] _slab;
    private readonly Model[] _plank;
    private readonly Model[] _pallet;
    private readonly Model[] _umbrella;
    private readonly Model[] _paper;
    private readonly Model[] _news;
    private readonly Model[] _leaf;
    private readonly Model[] _leaves;
    private readonly Model[] _drift;
    private readonly Model[] _butts;
    private readonly Model[] _scraps;
    private readonly Model[] _shards;
    private readonly Model[] _grit;
    private readonly Model[] _sand;
    private readonly Model[] _crumbs;

    public VilleDebrisPlacer(VilleLayout layout, bool light, VilleKitBatch flat, VilleKitBatch solid)
    {
        _layout = layout;
        _light = light;
        _flat = flat;
        _solid = solid;
        _ground = new VilleDebrisGround(layout, light);

        _bag = Solid(BagName, 5, (b, d, k) => VilleDebrisMeshes.TrashBag(b, d, 11 + k), casts: true);
        _lyingBag = Solid(BagName + " couché", 3, (b, d, k) => VilleDebrisMeshes.TrashBag(b, d, 17 + k, lying: true), casts: true);
        _flatBox = Solid("carton aplati", 4, (b, d, k) => VilleDebrisMeshes.FlatBox(b, d, 21 + k), casts: true);
        _leaning = Solid("cartons adossés", 3, (b, d, k) => VilleDebrisMeshes.LeaningBoxes(b, d, 31 + k), casts: true);
        _openBox = Solid("carton éventré", 3, (b, d, k) => VilleDebrisMeshes.OpenBox(b, d, 41 + k), casts: true);
        _can = Solid("canette", 2, (b, d, k) => VilleDebrisMeshes.Can(b, d, k == 1));
        _crushed = Solid("canette pliée", 3, (b, d, k) => VilleDebrisMeshes.CrushedCan(b, d, 51 + k, 0));
        _stamped = Solid("canette tassée", 2, (b, d, k) => VilleDebrisMeshes.CrushedCan(b, d, 61 + k, 1));
        _flattened = Solid("canette aplatie", 3, (b, d, k) => VilleDebrisMeshes.CrushedCan(b, d, 65 + k, 2));
        _cup = Solid("gobelet", 2, (b, d, k) => VilleDebrisMeshes.Cup(b, d, k == 0));
        _crushedCup = Solid("gobelet écrasé", 3, (b, d, k) => VilleDebrisMeshes.CrushedCup(b, d, 71 + k));
        _lid = Solid("couvercle", 1, (b, d, _) => VilleDebrisMeshes.FallenLid(b, d));
        _bottle = Solid("bouteille", 3, (b, d, k) => VilleDebrisMeshes.PlasticBottle(b, d, k == 0 ? 0 : 80 + k));
        _glass = Solid("bouteille de verre", 1, (b, d, _) => VilleDebrisMeshes.GlassBottle(b, d, false));
        _brokenGlass = Solid("bouteille cassée", 1, (b, d, _) => VilleDebrisMeshes.GlassBottle(b, d, true));
        _carrier = Solid("sac de caisse", 4, (b, d, k) => VilleDebrisMeshes.CarrierBag(b, d, 91 + k));
        _tied = Solid("sac noué", 3, (b, d, k) => VilleDebrisMeshes.TrashBag(b, d, 311 + k, mat: VilleDebrisMat.Bag), casts: true);
        _tray = Solid("barquette", 2, (b, d, k) => VilleDebrisMeshes.Tray(b, d, 101 + k));
        _ball = Solid("boule de papier", 3, (b, d, k) => VilleDebrisMeshes.PaperBall(b, d, 111 + k));
        _wad = Solid("journal froissé", 3, (b, d, k) => VilleDebrisMeshes.Wad(b, d, 115 + k));
        _pack = Solid("paquet", 2, (b, d, k) => VilleDebrisMeshes.Pack(b, d, 121 + k));
        _lump = Solid("motte", 5, (b, d, k) => VilleDebrisMeshes.Chunk(b, d, 131 + k, 0.1f, VilleDebrisMat.Asphalt, small: true));
        _brick = Solid("brique cassée", 4, (b, d, k) => VilleDebrisMeshes.Chunk(b, d, 141 + k, 0.1f, VilleDebrisMat.Masonry));
        _slab = Solid("éclat de béton", 3, (b, d, k) => VilleDebrisMeshes.Chunk(b, d, 145 + k, 0.1f, VilleDebrisMat.Masonry, small: true));
        _plank = Solid("planche", 3, (b, d, k) => VilleDebrisMeshes.Plank(b, d, 151 + k, new Vector3(0.62f + (0.24f * k), 0.019f, 0.095f), k != 1), casts: true);
        _pallet = Solid("palette", 1, (b, d, _) => VilleDebrisMeshes.Pallet(b, d, 161), casts: true);
        _umbrella = Solid("parapluie", 1, (b, d, _) => VilleDebrisMeshes.Umbrella(b, d, 171), casts: true);

        _paper = Flat("feuille", 4, (b, d, k) => VilleDebrisMeshes.PaperSheet(b, d, 201 + k, k == 3 ? new Vector2(0.1f, 0.21f) : new Vector2(0.21f, 0.297f), k == 1));
        _news = Flat("journal", 3, (b, d, k) => VilleDebrisMeshes.PaperSheet(b, d, 211 + k, k == 0 ? new Vector2(0.4f, 0.54f) : new Vector2(0.54f, 0.4f), k != 0));
        _leaf = Flat("feuille morte", 3, (b, d, k) => VilleDebrisMeshes.Leaves(b, d, 221 + k, 1 + (2 * k), new Vector2(0.05f + (0.05f * k)), 0f));
        _leaves = Flat("feuilles mortes", 4, (b, d, k) => VilleDebrisMeshes.Leaves(b, d, 231 + k, 12 + (6 * k), new Vector2(0.24f + (0.04f * k), 0.09f + (0.02f * k)), 0.1f));
        _drift = Flat("tas de feuilles", 3, (b, d, k) => VilleDebrisMeshes.Leaves(b, d, 241 + k, 46 + (10 * k), new Vector2(0.34f, 0.12f), 1f));
        _butts = Flat("mégots", 4, (b, d, k) => VilleDebrisMeshes.Butts(b, d, 251 + k, 1 + (3 * k), 0.05f + (0.05f * k)), far: false);
        _scraps = Flat("miettes de papier", 4, (b, d, k) => VilleDebrisMeshes.Scraps(b, d, 261 + k, 4 + (5 * k), 0.09f + (0.05f * k)));
        _shards = Flat("éclats de verre", 3, (b, d, k) => VilleDebrisMeshes.Shards(b, d, 271 + k, 14 + (14 * k), 0.07f + (0.04f * k)), far: false);
        _grit = Flat("gravier", 4, (b, d, k) => VilleDebrisMeshes.Rubble(b, d, 281 + k, 24 + (10 * k), new Vector2(0.14f + (0.05f * k), 0.1f + (0.03f * k)), 0.03f, VilleDebrisMat.Asphalt));
        _sand = Flat("gravillons", 3, (b, d, k) => VilleDebrisMeshes.Rubble(b, d, 285 + k, 28 + (10 * k), new Vector2(0.15f + (0.05f * k), 0.12f + (0.03f * k)), 0.026f, VilleDebrisMat.Masonry));
        _crumbs = Flat("miettes de mur", 5, (b, d, k) => VilleDebrisMeshes.Rubble(b, d, 291 + k, 26 + (7 * k), new Vector2(0.24f + (0.06f * k), 0.11f + (0.03f * k)), 0.034f, VilleDebrisMat.Masonry, wall: true));
    }

    public IReadOnlyList<VilleDebrisPiece> All()
    {
        // Ce qui se voit d'abord, puis ce qui se glisse autour.
        Collections();
        Fronts();
        Passage();
        Machines();
        Alley();
        Holes();
        Gutters();
        Walls();
        Posts();
        Bikes();
        Strays();
        Opening();
        Send();
        return _pieces;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Les amas.
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Points de collecte : des sacs contre un poteau, un carton plié, ce qui en est tombé.</summary>
    private void Collections()
    {
        foreach (var (side, z, bags) in new[] { (-1f, 44f, 4), (1f, 57f, 3), (-1f, 96f, 5), (1f, 31f, 2), (-1f, 70f, 2), (1f, 109f, 5), (-1f, 148f, 4) })
        {
            var r = Draws((uint)(z * 10f) + 1u);
            var post = _ground.Posts.Where(p => MathF.Sign(p.X) == side).OrderBy(p => MathF.Abs(p.Y - z)).FirstOrDefault(new Vector2(side * 5.1f, z));
            Pile(post, new Vector2(-side, 0f), bags, r);
            var inside = post + new Vector2(side * 0.62f, 0f);
            Drop(_flatBox, inside + (Around(r) * 0.25f), r, Quaternion.Identity, scale: 0.95f, keep: true, tilt: 0.02f);
            Scatter(r, inside, 0.85f, 6, "canette", "gobelet", "papier", "miettes", "mégots", "sac", "feuilles");
        }
    }

    // Des sacs serrés contre un pied, debout ou couchés ; le dernier tient sur les autres. away : le côté à laisser libre.
    private void Pile(Vector2 foot, Vector2 away, int count, Random r)
    {
        var placed = new List<Vector2>();
        for (var k = 0; k < count * 6 && placed.Count < Math.Max(2, count - 1); k++)
        {
            var d = Around(r);
            if (Vector2.Dot(d, away) > 0.35f)
            {
                continue;
            }

            var at = foot + (d * (0.34f + (0.22f * r.NextSingle())));
            if (placed.Any(p => Vector2.Distance(p, at) < 0.36f))
            {
                continue;
            }

            if (Bag(at, r, 0.8f + (0.24f * r.NextSingle()), r.NextSingle() < 0.36f, false))
            {
                placed.Add(at);
            }
        }

        // À cheval sur deux autres, là où il ne glisserait pas.
        for (var k = 0; k < 120 && count > 2 && placed.Count > 1; k++)
        {
            var first = r.Next(placed.Count);
            var second = (first + 1 + r.Next(placed.Count - 1)) % placed.Count;
            var at = Vector2.Lerp(placed[first], placed[second], 0.3f + (0.4f * r.NextSingle())) + (Around(r) * (0.07f * r.NextSingle()));
            if (Bag(at, r, 0.72f + (0.12f * r.NextSingle()), r.NextSingle() < 0.75f, true))
            {
                break;
            }
        }
    }

    private bool Bag(Vector2 at, Random r, float scale, bool lying, bool onTop)
    {
        // Couché : son haut revient à la verticale, puis il tourne comme les autres.
        var axis = Vector3.Normalize(Vector3.Cross(VilleDebrisMeshes.LyingUp, Vector3.UnitY));
        var turn = lying ? Quaternion.CreateFromAxisAngle(axis, MathF.Acos(VilleDebrisMeshes.LyingUp.Y)) : Quaternion.Identity;
        return Drop(lying ? _lyingBag : _bag, at, r, turn, scale, keep: true, squeeze: true, tilt: onTop ? 0.2f : 0.05f, onTop: onTop);
    }

    /// <summary>Rideaux baissés : cartons adossés ou éventrés, et le parapluie qu'une rafale a cassé.</summary>
    private void Fronts()
    {
        // Du côté filmé, au bout du rideau que la vitrine voisine éclaire : au milieu, ils seraient dans le noir.
        foreach (var (side, z, box) in new[] { (1f, 26.2f, 0f), (-1f, 62.6f, 0.85f), (1f, 72.6f, -0.95f), (-1f, 81.4f, 0f), (-1f, 133.6f, -0.85f) })
        {
            var r = Draws((uint)(z * 10f) + 2u);

            // Le rideau est en retrait du mur : les cartons tiennent entiers devant lui, sinon contre le mur.
            const float half = 0.56f;
            var shutter = _ground.Shutters.FirstOrDefault(s => s.Side == side && z > s.A && z < s.B && s.B - s.A > 2f * half);
            var at = shutter.Side == 0f
                ? new Vector2(side * VilleDebris.WallFace, z)
                : new Vector2(side * VilleDebris.ShutterFace, Math.Clamp(z, shutter.A + half, shutter.B - half));
            Drop(_leaning, at, r, Facing(side), 0.92f + (0.14f * r.NextSingle()), keep: true, wall: true, yaw: 0f);
            if (box != 0f)
            {
                Drop(_openBox, new Vector2(side * 7.2f, z + box), r, Quaternion.Identity, 0.85f + (0.15f * r.NextSingle()), keep: true);
            }

            Scatter(r, new Vector2(side * 7.5f, z), 1.1f, 4, "papier", "miettes", "feuilles", "boule", "barquette");
        }

        var lost = Draws(900u);
        foreach (var z in new[] { 61.6f, 62.8f, 56.1f, 24.6f })
        {
            if (Drop(_umbrella, new Vector2(7.35f, z), lost, Quaternion.Identity, 0.92f, keep: true, yaw: 1.2f))
            {
                break;
            }
        }
    }

    /// <summary>Autour des distributeurs : ce qu'on y a bu.</summary>
    private void Machines()
    {
        foreach (var machine in _layout.Fixtures.Where(f => f.Kind == 0 && f.Center.Z is > 8f and < Last))
        {
            var r = Draws((uint)(machine.Center.Z * 10f) + 3u);
            var side = MathF.Sign(machine.Center.X);
            for (var k = 0; k < 9; k++)
            {
                var reach = 0.75f + (1.1f * r.NextSingle());
                var at = new Vector2(side * (7.86f - (0.9f * r.NextSingle() * r.NextSingle())), machine.Center.Z + (r.NextSingle() < 0.5f ? -reach : reach + 0.5f));
                Throw(at, r, Of(r, "canette", "canette", "debout", "pliée", "pliée", "pliée", "tassée", "bouteille", "bouteille", "gobelet", "mégots", "miettes"));
            }
        }
    }

    /// <summary>La ruelle : sacs contre la benne, palette et planches, cartons, verre cassé, et ce que l'eau pousse le long des murs.</summary>
    private void Alley()
    {
        // Les murs ont des pans en avancée de cinq centimètres, et l'entrée est en pente : rien contre l'enduit, rien avant dix mètres.
        const float south = VilleAlley.ZMin + 0.07f;
        const float north = VilleAlley.ZMax - 0.07f;
        var r = Draws(1200u);
        var bin = VilleAlley.Bin.X;
        Pile(new Vector2(bin - 1.45f, 119.35f), new Vector2(0.9f, 0f), 5, r);
        Pile(new Vector2(bin + 1.6f, 119.4f), new Vector2(-0.9f, 0f), 3, r);
        Drop(_flatBox, new Vector2(bin - 2.2f, 120.15f), r, Quaternion.Identity, 1f, keep: true);
        Scatter(r, new Vector2(bin - 2.2f, 120.1f), 0.9f, 8, "canette", "bouteille", "papier", "boule", "miettes", "gobelet", "sac");

        // La palette dressée contre le mur sud, en face de la lampe ; des planches tombées de l'autre côté.
        var fromNorth = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        Drop(_pallet, new Vector2(21.05f, south), r, Quaternion.Identity, 1f, keep: true, wall: true, yaw: 0f);
        Drop(_openBox, new Vector2(19.1f, 122.8f), r, Quaternion.Identity, 0.95f, keep: true, yaw: 0.5f);
        Drop(_plank, new Vector2(17.6f, 122.95f), r, Quaternion.Identity, 1f, keep: true, yaw: 0.35f);
        Drop(_plank, new Vector2(16.0f, 122.75f), r, Quaternion.Identity, 1f, keep: true, yaw: 2.5f);
        Drop(_leaning, new Vector2(22.6f, south), r, Quaternion.Identity, 1.02f, keep: true, wall: true, yaw: 0f);
        Drop(_flatBox, new Vector2(21.0f, 122.75f), r, Quaternion.Identity, 0.95f, keep: true);
        Drop(_brokenGlass, new Vector2(15.3f, 123.2f), r, Lying(r), 1f, keep: true);
        Drop(_shards, new Vector2(15.1f, 123.0f), r, Quaternion.Identity, 1f, keep: true);
        Drop(_glass, new Vector2(14.4f, 123.3f), r, Quaternion.Identity, 1f, keep: true);
        Drop(_glass, new Vector2(12.4f, 119.3f), r, Lying(r), 1f, keep: true);
        for (var k = 0; k < 34; k++)
        {
            var x = 10.1f + (20.5f * r.NextSingle());
            var low = r.NextSingle() < 0.5f;
            var off = 0.08f + (0.42f * r.NextSingle() * r.NextSingle());
            var at = new Vector2(x, low ? south + off : north - off);
            if (k % 3 == 0)
            {
                Drop(_crumbs, new Vector2(x, low ? south : north), r, low ? Quaternion.Identity : fromNorth, 0.9f + (0.3f * r.NextSingle()), wall: true, yaw: 0f);
            }
            else
            {
                Throw(at, r, Of(r, "feuilles", "feuilles", "miettes", "mégots", "papier", "boule", "canette", "pliée", "gobelet", "bouteille", "journal", "brique"));
            }
        }
    }

    /// <summary>Autour des trous : les morceaux que les roues et les pas ont arrachés, bitume sur la chaussée, béton ailleurs.</summary>
    private void Holes()
    {
        foreach (var hole in VilleGroundDamage.Holes)
        {
            var r = new Random((int)(hole.Seed & 0x7FFFFFFF));
            var road = hole.Kind == VilleHoleKind.Road;
            var size = MathF.Max(hole.Half.X, hole.Half.Y);

            // Un éclat ne laisse que des grains. Un trou : deux à quatre morceaux contre son bord, du même côté, là où les roues les poussent, et
            // surtout du gravier.
            var small = VilleDebrisGround.IsChip(hole);
            var lumps = small ? 0 : 2 + r.Next(size > 0.3f ? 3 : 2);
            var pushed = r.NextSingle() * MathF.Tau;
            for (var k = 0; k < lumps; k++)
            {
                var at = VilleDebrisGround.HoleRim(hole, pushed + ((r.NextSingle() - 0.5f) * 2.4f), 1.07f + (0.22f * r.NextSingle() * r.NextSingle()));
                var scale = 0.3f + (0.55f * r.NextSingle() * r.NextSingle());
                Drop(road ? _lump : _slab, at, r, Tumbled(r), scale, rim: true);
            }

            for (var k = 0; k < (small ? 1 : 2); k++)
            {
                if (r.NextSingle() < (small ? 0.3f : 0.9f))
                {
                    var angle = pushed + ((r.NextSingle() - 0.5f) * (k == 0 ? 1.2f : 5f));
                    Drop(road ? _grit : _sand, VilleDebrisGround.HoleRim(hole, angle, 1.2f), r, Quaternion.Identity, 0.8f + (0.4f * r.NextSingle()), rim: true);
                }
            }
        }
    }

    /// <summary>Le caniveau : l'eau y porte tout, et le coince contre la bordure et les grilles.</summary>
    private void Gutters()
    {
        foreach (var side in new[] { -1f, 1f })
        {
            var drains = VilleProps.Ground.Where(p => p.Kind == VilleGroundKind.Drain && p.Side == side).Select(p => p.At.Z).ToArray();
            for (var z = First; z < Last; z += 0.62f)
            {
                var r = Draws((uint)(z * 100f) + (side > 0f ? 40000u : 60000u));
                var dirt = Dirt(side, z, 0f);
                var drain = drains.Length == 0 ? 99f : drains.Min(d => MathF.Abs(d - z));
                if (r.NextSingle() > (0.06f + (0.62f * dirt)) + (0.55f * MathF.Exp(-drain * drain * 0.5f)))
                {
                    continue;
                }

                var x = side * (4.44f - (0.17f * r.NextSingle() * r.NextSingle()));
                var along = z + (0.5f * r.NextSingle());
                if (drain < 0.7f && r.NextSingle() < 0.75f)
                {
                    Drop(_drift, new Vector2(side * 4.33f, along), r, Quaternion.Identity, 0.8f + (0.3f * r.NextSingle()), yaw: (MathF.PI / 2f) + (0.24f * (r.NextSingle() - 0.5f)));
                    continue;
                }

                var what = Of(r, "feuilles", "feuilles", "feuilles", "feuille", "mégots", "miettes", "papier", "pliée", "aplatie", "gobelet", "canette", "bouteille", "gravier", "gravier", "paquet", "sac", "journal", "boule");
                Throw(new Vector2(x, along), r, what, hug: side * 4.47f);
            }
        }
    }

    /// <summary>Le pied des murs : miettes de brique et de plâtre, feuilles poussées dans les coins, papiers.</summary>
    private void Walls()
    {
        // Les coins : bords de parcelle et bords de rideau, où la poussière s'arrête.
        var corners = _layout.Lots.SelectMany(l => new[] { (l.Side, Z: l.ZMin), (l.Side, Z: l.ZMax) }).Concat(_ground.Shutters.SelectMany(s => new[] { (s.Side, Z: s.A), (s.Side, Z: s.B) })).ToArray();
        foreach (var side in new[] { -1f, 1f })
        {
            for (var z = First; z < Last; z += 0.7f)
            {
                var r = Draws((uint)(z * 100f) + (side > 0f ? 80000u : 100000u));
                var near = corners.Where(c => c.Side == side).Select(c => MathF.Abs(c.Z - z)).DefaultIfEmpty(9f).Min();
                var chance = 0.05f + (0.5f * Dirt(side, z, 5f)) + (0.3f * MathF.Exp(-near * near * 2f));
                if (r.NextSingle() > chance * (_ground.IsSwept(side, z) ? 0.7f : 1f))
                {
                    continue;
                }

                var along = z + (0.6f * r.NextSingle());
                if (r.NextSingle() < 0.34f)
                {
                    Drop(_crumbs, new Vector2(side * (VilleDebris.WallFace - 0.005f), along), r, Facing(side), 0.75f + (0.45f * r.NextSingle()), wall: true, yaw: 0f);
                    continue;
                }

                var off = 0.5f * r.NextSingle() * r.NextSingle();
                Throw(new Vector2(side * (VilleDebris.WallFace - off), along), r, Of(r, "feuilles", "feuilles", "feuille", "miettes", "miettes", "mégots", "papier", "boule", "gobelet", "pliée", "paquet", "brique", "journal", "sac"), hug: side * (VilleDebris.WallFace - 0.01f));
            }
        }
    }

    /// <summary>Au pied des poteaux : mégots, feuilles, un gobelet laissé là.</summary>
    private void Posts()
    {
        foreach (var post in _ground.Posts.Where(p => p.Y is > 8f and < Last))
        {
            var r = Draws((uint)((post.Y * 10f) + (post.X * 100f) + 5000f));
            Scatter(r, post, 0.42f, 2 + r.Next(3), "mégots", "mégots", "feuille", "miettes", "gobelet", "feuilles");
        }
    }

    /// <summary>Sous et contre les vélos : ce que le vent y arrête.</summary>
    private void Bikes()
    {
        foreach (var bike in _ground.Bikes.Where(b => b.Center.Y is > 8f and < Last))
        {
            var r = Draws((uint)(bike.Center.Y * 10f) + 9000u);
            for (var k = 0; k < 4; k++)
            {
                var t = (r.NextSingle() - 0.5f) * 2f * bike.Half.X;
                var s = (r.NextSingle() - 0.5f) * 0.9f;
                var at = bike.Center + (bike.Along * t) + (new Vector2(bike.Along.Y, -bike.Along.X) * s);
                Throw(at, r, Of(r, "feuilles", "feuille", "papier", "miettes", "sac", "journal"));
            }
        }
    }

    /// <summary>
    /// Le trottoir que longe la caméra, du dernier rideau baissé au coin de la ruelle : quarante-cinq mètres vus de près, donc posés à la main, là où
    /// une vitrine ou une lampe éclaire. Un groupe tous les quatre à huit mètres, autour d'au moins une chose qui se reconnaît à douze mètres ; les
    /// menus déchets viennent s'y coller.
    /// </summary>
    private void Passage()
    {
        var r = Draws(1700u);
        string[] small = ["canette", "pliée", "gobelet", "couvercle", "boule", "mégots", "miettes", "papier"];

        // Au bout du rideau, avec les cartons.
        Bag(new Vector2(7.42f, 73.1f), r, 0.92f, false, false);
        Bag(new Vector2(6.98f, 72.72f), r, 0.86f, true, false);
        Scatter(r, new Vector2(7.1f, 72.2f), 0.9f, 4, small);

        // Sous la vitrine.
        Put(r, _wad, 7.3f, 76.2f);
        Put(r, _can, 7.55f, 76.75f, turn: Lying(r), keep: false);
        Put(r, _crushedCup, 7.05f, 76.9f, keep: false);
        Put(r, _tied, 7.45f, 78.8f, 0.5f, tilt: 0.06f);
        Put(r, _news, 7.2f, 78.1f, 0.96f, keep: false);

        // Des sacs contre la bordure, de part et d'autre du lampadaire.
        Bag(new Vector2(4.99f, 82.5f), r, 0.84f, false, false);
        Bag(new Vector2(4.98f, 83.44f), r, 0.88f, false, false);
        Bag(new Vector2(5.0f, 83.9f), r, 0.8f, true, false);
        Put(r, _carrier, 5.1f, 81.9f, keep: false);
        Scatter(r, new Vector2(5.1f, 83.2f), 0.75f, 4, small);

        // Le long du restaurant.
        Put(r, _flatBox, 7.05f, 88.3f, 0.95f, yaw: 0.6f, tilt: 0.02f);
        Put(r, _tied, 7.42f, 88.95f, 0.47f, tilt: 0.06f);
        Put(r, _bottle, 6.75f, 88.75f, turn: Lying(r), keep: false);
        Put(r, _wad, 6.95f, 84.1f, 0.9f, keep: false);
        Put(r, _leaves, 6.95f, 92.3f, keep: false);

        // Devant le distributeur : on y boit, on y mange, on y casse une bouteille.
        Put(r, _wad, 7.15f, 94.9f, 1.05f);
        Put(r, _brokenGlass, 7.35f, 96.35f, turn: Lying(r));
        Put(r, _shards, 7.1f, 96.0f, 1.15f);
        Put(r, _tied, 7.3f, 97.35f, 0.52f, tilt: 0.06f);
        Put(r, _cup, 6.72f, 96.75f, turn: Lying(r), keep: false);
        Put(r, _lid, 6.85f, 96.95f, keep: false);
        Put(r, _tray, 6.95f, 97.75f, keep: false);

        // Entre deux vitrines.
        Put(r, _news, 6.25f, 102.1f, 0.96f, yaw: 0.5f);
        Put(r, _crushedCup, 6.85f, 100.9f, keep: false);
        Put(r, _flatBox, 7.1f, 104.9f, 0.9f, yaw: 2.3f, tilt: 0.02f);
        Put(r, _wad, 7.4f, 104.1f, 0.95f);
        Put(r, _cup, 6.65f, 105.3f, keep: false);
        Put(r, _leaves, 4.36f, 99.8f, yaw: 1.5f, keep: false);

        // À côté du tas du lampadaire (Collections).
        Put(r, _carrier, 6.45f, 109.3f, keep: false);

        // Sous les lanternes, jusqu'aux pots.
        Put(r, _tied, 7.4f, 112.3f, 0.5f, tilt: 0.06f);
        Put(r, _wad, 6.85f, 111.5f);
        Put(r, _can, 7.2f, 111.9f, turn: Lying(r), keep: false);
        Put(r, _tray, 6.55f, 113.1f, keep: false);
        Put(r, _paper, 6.2f, 114.6f, yaw: 0.9f, keep: false);
        Put(r, _leaves, 7.1f, 115.4f, keep: false);

        // Le coin de la ruelle : ce que l'immeuble y descend.
        Bag(new Vector2(7.6f, 123.42f), r, 0.95f, false, false);
        Bag(new Vector2(7.14f, 123.35f), r, 0.88f, false, false);
        Bag(new Vector2(7.52f, 122.92f), r, 0.84f, true, false);
        Put(r, _can, 7.0f, 124.3f, turn: Lying(r), keep: false);
        Put(r, _paper, 6.35f, 123.4f, yaw: 2.2f);
        Put(r, _wad, 6.9f, 125.3f);
        Put(r, _flatBox, 6.3f, 126.9f, yaw: 1.1f, tilt: 0.02f);
        Put(r, _tied, 7.3f, 127.6f, 0.5f, tilt: 0.06f);
        Scatter(r, new Vector2(7.1f, 123.9f), 0.9f, 5, small);
        Scatter(r, new Vector2(6.8f, 127.2f), 1.1f, 4, small);
    }

    /// <summary>
    /// Le début du trajet, vu de la chaussée, et le trottoir des pots : quelques groupes posés à la main là où les amas, tirés au sort, laisseraient
    /// une vitrine éclairer un trottoir vide. Posés en dernier, ils ne déplacent personne.
    /// </summary>
    private void Opening()
    {
        var r = Draws(1900u);

        // Devant le premier rideau, puis avant la vitrine blanche.
        Put(r, _news, 6.2f, 22.6f, 0.96f, yaw: 0.6f);
        Put(r, _carrier, 5.4f, 23.5f, keep: false);
        Put(r, _flatBox, 5.9f, 27.6f, 0.95f, yaw: 0.35f, tilt: 0.02f);
        Put(r, _news, 6.9f, 27.4f, 0.96f, yaw: 1.9f, keep: false);
        Put(r, _carrier, 5.4f, 28.8f, keep: false);

        // Sous les lanternes.
        Put(r, _openBox, 6.4f, 37.2f, 0.92f);
        Put(r, _carrier, 5.6f, 36.6f);
        Put(r, _wad, 5.8f, 38.2f, 1.05f, keep: false);
        Put(r, _can, 6.1f, 36.3f, turn: Lying(r), keep: false);
        Put(r, _news, 6.3f, 44.4f, 0.96f, yaw: 2.9f, keep: false);

        // Devant le rideau qu'une lampe éclaire, jusqu'aux cônes.
        Put(r, _flatBox, 6.3f, 48.9f, yaw: 2f, tilt: 0.02f);
        Put(r, _tied, 5.7f, 49.6f, 0.52f, tilt: 0.06f);
        Put(r, _wad, 7f, 49.8f, keep: false);
        Put(r, _openBox, 7.1f, 53.2f, 0.95f);
        Put(r, _news, 6f, 54.1f, 0.96f, yaw: 2.4f);
        Put(r, _carrier, 5.4f, 52.5f, keep: false);

        // Au pied du rideau sombre, avant la vitrine rose.
        Put(r, _flatBox, 6.1f, 64.9f, 0.95f, yaw: 1.3f, tilt: 0.02f);
        Put(r, _tied, 5.4f, 65.9f, 0.5f, tilt: 0.06f);
        Put(r, _wad, 6.9f, 66.3f, keep: false);

        // Devant le distributeur, et à côté des pots.
        Put(r, _news, 6.3f, 94.2f, 0.96f, yaw: 0.8f, keep: false);
        Put(r, _flatBox, 6.7f, 117.5f, 0.9f, yaw: 0.9f, tilt: 0.02f);
        Put(r, _wad, 6f, 118.2f);
        Put(r, _can, 7.1f, 118.3f, turn: Lying(r), keep: false);
    }

    /// <summary>De rares pièces seules, loin des bords : une rue balayée par le vent n'est jamais tout à fait vide.</summary>
    private void Strays()
    {
        var r = Draws(1500u);
        for (var k = 0; k < 40; k++)
        {
            var side = r.NextSingle() < 0.5f ? -1f : 1f;
            var road = r.NextSingle() < 0.4f;
            var x = road ? (r.NextSingle() - 0.5f) * 7.6f : side * (4.85f + (2.7f * r.NextSingle() * r.NextSingle()));
            Throw(new Vector2(x, First + ((Last - First) * r.NextSingle())), r, road ? Of(r, "feuille", "feuille", "feuille", "aplatie", "gravier", "papier") : Of(r, "feuille", "feuilles", "miettes", "mégots", "papier"));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Tirer et poser.
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Saleté d'un endroit (0 à 1) : des tronçons sales de quelques mètres entre des tronçons propres.</summary>
    private static float Dirt(float side, float z, float salt)
    {
        var wide = VilleCpuNoise.Value(z / 9.5f, (side * 3.3f) + salt, 71u);
        var close = VilleCpuNoise.Value(z / 2.7f, (side * 5.1f) + salt, 72u);
        var t = Math.Clamp((((0.62f * wide) + (0.38f * close)) - 0.4f) / 0.32f, 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    // Une pièce choisie, à cet endroit ou juste à côté.
    private void Put(Random r, Model[] what, float x, float z, float scale = 1f, float? yaw = null, Quaternion? turn = null, bool keep = true, float tilt = 0f) =>
        Drop(what, new Vector2(x, z), r, turn ?? Quaternion.Identity, scale, keep: keep, near: true, yaw: yaw, tilt: tilt);

    private void Scatter(Random r, Vector2 center, float reach, int count, params string[] what)
    {
        for (var k = 0; k < count; k++)
        {
            Throw(center + (Around(r) * (reach * MathF.Sqrt(r.NextSingle()))), r, what[r.Next(what.Length)]);
        }
    }

    // Une petite pièce d'après son nom, dans la pose qu'elle prend en tombant. hug : la bordure ou le mur qu'elle touche, en x.
    private void Throw(Vector2 at, Random r, string what, float hug = 0f)
    {
        var (models, turn) = what switch
        {
            "canette" => (_can, Lying(r)),
            "debout" => (_can, Quaternion.Identity),
            "pliée" => (_crushed, Lying(r)),
            "tassée" => (_stamped, Quaternion.Identity),
            "aplatie" => (_flattened, Flattened(r)),
            "gobelet" => (r.NextSingle() < 0.4f ? _cup : _crushedCup, Quaternion.Identity),
            "couvercle" => (_lid, Quaternion.Identity),
            "bouteille" => (r.NextSingle() < 0.75f ? _bottle : _glass, Lying(r)),
            "sac" => (_carrier, Quaternion.Identity),
            "barquette" => (_tray, Quaternion.Identity),
            "boule" => (_ball, Tumbled(r)),
            "paquet" => (_pack, Quaternion.Identity),
            "brique" => (_brick, Tumbled(r)),
            "papier" => (_paper, Quaternion.Identity),
            "journal" => (_news, Quaternion.Identity),
            "feuille" => (_leaf, Quaternion.Identity),
            "feuilles" => (_leaves, Quaternion.Identity),
            "mégots" => (_butts, Quaternion.Identity),
            "gravier" => (_grit, Quaternion.Identity),
            _ => (_scraps, Quaternion.Identity),
        };
        if (models == _cup && r.NextSingle() < 0.9f)
        {
            turn = Lying(r);
        }

        var scale = models == _brick ? 0.25f + (0.5f * r.NextSingle() * r.NextSingle()) : 0.93f + (0.14f * r.NextSingle());

        // Une nappe de feuilles s'étire le long de la bordure ; le reste tombe comme il veut.
        float? yaw = hug != 0f && models == _leaves ? (MathF.PI / 2f) + (0.5f * (r.NextSingle() - 0.5f)) : null;
        Drop(models, at, r, turn, scale, yaw: yaw, hug: hug);
    }

    /// <summary>
    /// Pose une pièce ou renonce. Le modèle le moins vu alentour l'emporte ; un volume bascule jusqu'à son repos ; puis tout ce qui gênerait est
    /// vérifié. near : posée à côté si un trou ou un meuble a pris sa place ; keep : de même, et gardée en mode léger ; wall : l'origine de la forme
    /// est au mur ; squeeze : peut s'écraser contre ses voisines ; onTop : posée sur les volumes déjà là.
    /// </summary>
    private bool Drop(Model[] models, Vector2 at, Random r, Quaternion turn, float scale, bool keep = false, bool near = false, bool wall = false, bool rim = false, bool squeeze = false, float? yaw = null, float tilt = 0f, bool onTop = false, float hug = 0f)
    {
        var model = Pick(models, at, r);
        var heading = yaw ?? (r.NextSingle() * MathF.Tau);
        var lean = Quaternion.CreateFromAxisAngle(Horizontal(r), tilt * r.NextSingle());
        var look = Choose(models, r);
        if (!keep && _light && _asked++ % 5 != 0)
        {
            return false;
        }

        if (model.Solid && !wall && tilt == 0f)
        {
            turn = Rest(model, turn, r);
        }

        // La même forme tout près, déjà tournée ainsi : celle-ci tourne encore, ou s'en va si son sens est imposé (contre un mur).
        var set = Quaternion.Concatenate(turn, lean);
        turn = Headed(set, heading);
        if (_pieces.Any(p => p.Kind == model.Kind && p.Solid == model.Solid && Vector2.Distance(p.Center, at) < 4f && MathF.Abs(Vector4.Dot(p.Instance.Trim, new Vector4(turn.X, turn.Y, turn.Z, turn.W))) > 0.9999f))
        {
            if (yaw is not null)
            {
                return false;
            }

            turn = Headed(set, heading + 1f);
        }

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in model.Points)
        {
            var q = Vector3.Transform(p * scale, turn);
            min = Vector3.Min(min, q);
            max = Vector3.Max(max, q);
        }

        var pose = new Pose(model, look, turn, scale, min, max);
        return ((keep || near) && !squeeze ? Nearby(at, wall) : [at]).Any(spot => Settle(pose, spot, wall, rim, squeeze, onTop, hug));
    }

    // Les places à essayer autour de celle qu'on voulait : en cercles jusqu'à un mètre, ou le long du mur de la ruelle.
    private static IEnumerable<Vector2> Nearby(Vector2 at, bool wall)
    {
        yield return at;
        for (var k = 1; k <= 40; k++)
        {
            if (!wall)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * k * 0.382f);
                yield return at + (new Vector2(cos, sin) * (0.16f * MathF.Sqrt(k)));
            }
            else if (VilleDebrisGround.IsAlley(at.X, at.Y))
            {
                yield return at + new Vector2(0.06f * (k % 2 == 0 ? k : -k), 0f);
            }
        }
    }

    // Une pièce tournée, à cette place : posée si rien ne gêne.
    private bool Settle(in Pose pose, Vector2 at, bool wall, bool rim, bool squeeze, bool onTop, float hug)
    {
        var (model, look, turn, scale, min, max) = pose;

        // Au milieu de sa place, ou l'origine contre le mur.
        var shift = wall ? Vector2.Zero : new Vector2((min.X + max.X) / 2f, (min.Z + max.Z) / 2f);
        var floor = VilleDebrisGround.FloorAt(at);
        var support = 0f;
        if (onTop)
        {
            // À quelques centimètres du sol, elle serait plantée entre les autres, pas posée dessus.
            if (Bearing(model, turn, scale, at - shift, min.Y) is not { } top || top - floor is < 0.1f or > 0.45f)
            {
                return false;
            }

            support = top - floor;
        }

        var origin = new Vector3(at.X - shift.X, floor + support - min.Y - (model.Solid ? Sink : -Lift), at.Y - shift.Y);
        if (hug != 0f)
        {
            // Contre la bordure ou le mur, sans y entrer.
            var over = hug > 0f ? MathF.Max(0f, origin.X + max.X - hug) : MathF.Min(0f, origin.X + min.X - hug);
            origin.X -= over;
        }

        min += origin;
        max += origin;
        var center = new Vector2((min.X + max.X) / 2f, (min.Z + max.Z) / 2f);
        var radius = MathF.Max(max.X - min.X, max.Z - min.Z) / 2f;
        var height = max.Y - floor;
        if (!VilleDebrisGround.Fits(min, max, wall ? VilleDebris.ShutterFace + 0.01f : VilleDebris.WallFace) || !_ground.IsFree(center, wall ? MathF.Min(radius, 0.3f) : radius, height, rim) || (wall && _ground.IsCut(min, max)))
        {
            return false;
        }

        foreach (var other in _pieces)
        {
            // Un volume ne traverse pas un volume, une feuille n'en recouvre pas une autre ; des feuilles sous une canette, oui.
            if (other.Solid != model.Solid || other.Support > 0f || onTop)
            {
                continue;
            }

            var apart = Vector2.Distance(center, other.Center);
            var sum = radius + (MathF.Max(other.Max.X - other.Min.X, other.Max.Z - other.Min.Z) / 2f);
            if (apart < sum * (squeeze && other.Kind != model.Kind && other.Shape.StartsWith(BagName, StringComparison.Ordinal) ? 0.62f : model.Solid ? 0.9f : 0.5f))
            {
                return false;
            }
        }

        if (!_ground.IsClear(min, max, height, rim, model.Points.Select(p => Vector3.Transform(p * scale, turn) + origin).Select(p => new Vector2(p.X, p.Z))))
        {
            return false;
        }

        var instance = VilleInstance.Place(origin, Vector3.Transform(Vector3.UnitX, turn) * scale, Vector3.Transform(Vector3.UnitY, turn) * scale, Vector3.Transform(Vector3.UnitZ, turn) * scale,
            new Vector4(look.Tint, origin.Y), new Vector4(turn.X, turn.Y, turn.Z, turn.W), new Vector4((look.Style * 1024f) + look.Draw, VilleDebrisMat.Paper, origin.X, origin.Z));
        _pending.Add(new Pending(model, instance, min, max));
        _pieces.Add(new VilleDebrisPiece(model.Name, model.Kind, model.Solid, instance, min, max, floor, support));
        _used[model].Add(center);
        return true;
    }

    /// <summary>
    /// Hauteur du point le plus bas d'une pièce qui repose sur les volumes déjà posés : ses dessous contre leurs dessus, écrasés de sept
    /// centimètres (du mou sur du mou). Rien si elle glisserait : il lui faut des appuis tout autour de son milieu.
    /// </summary>
    private float? Bearing(Model model, Quaternion turn, float scale, Vector2 origin, float lowest)
    {
        const float cell = 0.045f;
        const float squash = 0.07f;
        var tops = new Dictionary<(int, int), float>();
        foreach (var below in _pending.Where(p => p.Model.Solid && Vector2.Distance(new Vector2(p.Instance.AxisX.W, p.Instance.AxisZ.W), origin) < 1f))
        {
            var i = below.Instance;
            foreach (var p in below.Model.Points.Where(p => p.Y < SoftNeck))
            {
                var x = (p.X * i.AxisX.X) + (p.Y * i.AxisY.X) + (p.Z * i.AxisZ.X) + i.AxisX.W;
                var y = (p.X * i.AxisX.Y) + (p.Y * i.AxisY.Y) + (p.Z * i.AxisZ.Y) + i.AxisY.W;
                var z = (p.X * i.AxisX.Z) + (p.Y * i.AxisY.Z) + (p.Z * i.AxisZ.Z) + i.AxisZ.W;
                var key = ((int)MathF.Floor(x / cell), (int)MathF.Floor(z / cell));
                tops[key] = MathF.Max(tops.GetValueOrDefault(key, float.MinValue), y);
            }
        }

        var bottoms = new Dictionary<(int X, int Z), float>();
        var middle = Vector2.Zero;
        var body = model.Points.Where(p => p.Y < SoftNeck).ToArray();
        foreach (var p in body)
        {
            var q = Vector3.Transform(p * scale, turn);
            var at = new Vector2(q.X, q.Z) + origin;
            middle += at / body.Length;
            var key = ((int)MathF.Floor(at.X / cell), (int)MathF.Floor(at.Y / cell));
            bottoms[key] = MathF.Min(bottoms.GetValueOrDefault(key, float.MaxValue), q.Y - lowest);
        }

        var touching = bottoms.Where(b => tops.ContainsKey(b.Key)).Select(b => (b.Key, Y: tops[b.Key] - b.Value)).ToArray();
        if (touching.Length == 0)
        {
            return null;
        }

        var height = touching.Max(t => t.Y);
        var sides = touching.Where(t => t.Y > height - squash).Select(t => new Vector2((t.Key.X + 0.5f) * cell, (t.Key.Z + 0.5f) * cell) - middle).Select(d => MathF.Atan2(d.Y, d.X)).Order().ToArray();
        var gap = sides[0] + MathF.Tau - sides[^1];
        for (var k = 1; k < sides.Length; k++)
        {
            gap = MathF.Max(gap, sides[k] - sides[k - 1]);
        }

        return gap < 3.3f ? height - squash : null;
    }

    // La forme la moins vue alentour : jamais deux pièces identiques côte à côte.
    private Model Pick(Model[] models, Vector2 at, Random r)
    {
        var first = r.Next(models.Length);
        var best = models[first];
        var far = -1f;
        for (var k = 0; k < models.Length; k++)
        {
            var model = models[(first + k) % models.Length];
            var seen = _used[model].Count == 0 ? 1e6f : _used[model].Min(p => Vector2.Distance(p, at));
            seen = MathF.Min(seen, 7f);
            if (seen > far)
            {
                far = seen;
                best = model;
            }
        }

        return best;
    }

    private Look Choose(Model[] models, Random r)
    {
        var draw = r.Next(1024);
        var tint = Prints[r.Next(Prints.Length)];
        var style = r.Next(4);
        if (models == _news)
        {
            style = 0;
        }
        else if (models == _paper)
        {
            // Prospectus, page imprimée, feuille brune ou blanche.
            style = r.NextSingle() is var pick && pick < 0.35f ? 1 : pick < 0.62f ? 0 : pick < 0.8f ? 2 : 3;
        }
        else if (models == _wad || models == _ball)
        {
            // Un prospectus en boule n'a plus de mise en page : du journal, ou un sac brun ; une petite boule est parfois blanche.
            style = style == 2 || (style == 3 && models == _ball) ? style : 0;
        }
        else if (models == _cup || models == _crushedCup)
        {
            tint = Cups[r.Next(Cups.Length)];
            style = style == 0 && tint.X > 0.4f && tint.Y < 0.2f ? 3 : style;
        }
        else if (models == _glass || models == _brokenGlass || models == _shards)
        {
            tint = Glasses[r.Next(Glasses.Length)];
        }
        else if (models == _crumbs || models == _brick)
        {
            tint = Bricks[r.Next(Bricks.Length)];
            style = r.Next(2);
        }
        else if (models == _slab || models == _sand)
        {
            (tint, style) = (new Vector3(0.21f, 0.2f, 0.18f), 1);
        }
        else if (tint.X > 2.4f * MathF.Max(tint.Y, tint.Z))
        {
            // Une vague pâle sur du rouge, ou du rouge sur une bouteille sombre, rappellerait une marque.
            style = style == 0 ? 3 : style;
            tint = models == _bottle ? Prints[0] : tint;
        }

        if (models == _umbrella)
        {
            tint = new Vector3(0.02f, 0.025f, 0.043f);
        }

        return new Look(tint, style, draw);
    }

    /// <summary>
    /// Le repos d'un volume : il bascule par petits pas tant que son centre descend, comme un objet lâché, et s'arrête sur une face, une arête ou
    /// son flanc. Rend sa rotation.
    /// </summary>
    private static Quaternion Rest(Model model, Quaternion start, Random r)
    {
        float Height(Quaternion q)
        {
            var up = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(q));
            var low = float.MaxValue;
            foreach (var p in model.Hull)
            {
                low = MathF.Min(low, Vector3.Dot(p, up));
            }

            return Vector3.Dot(model.Middle, up) - low;
        }

        var turn = start;
        var best = Height(turn);
        var step = 0.12f;
        for (var k = 0; k < 160 && step > 0.0015f; k++)
        {
            var trial = Quaternion.Normalize(Quaternion.Concatenate(turn, Quaternion.CreateFromAxisAngle(Horizontal(r), step)));
            var height = Height(trial);
            if (height < best - 1e-7f)
            {
                best = height;
                turn = trial;
            }
            else
            {
                step *= 0.955f;
            }
        }

        return turn;
    }

    // Une pose tournée autour de la verticale.
    private static Quaternion Headed(Quaternion set, float heading) => Quaternion.Normalize(Quaternion.Concatenate(set, Quaternion.CreateFromAxisAngle(Vector3.UnitY, heading)));

    private static Vector3 Horizontal(Random r)
    {
        var (sin, cos) = MathF.SinCos(r.NextSingle() * MathF.Tau);
        return new Vector3(cos, 0f, sin);
    }

    private static Vector2 Around(Random r)
    {
        var (sin, cos) = MathF.SinCos(r.NextSingle() * MathF.Tau);
        return new Vector2(cos, sin);
    }

    // Couché : l'axe de la forme à l'horizontale, roulé au hasard.
    private static Quaternion Lying(Random r) =>
        Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, r.NextSingle() * MathF.Tau), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f));

    // Sur sa face plate : une canette roulée par une voiture ne tient plus debout.
    private static Quaternion Flattened(Random r) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, r.NextSingle() < 0.5f ? MathF.PI / 2f : -MathF.PI / 2f);

    // N'importe comment.
    private static Quaternion Tumbled(Random r) => Quaternion.CreateFromYawPitchRoll(r.NextSingle() * MathF.Tau, r.NextSingle() * MathF.Tau, r.NextSingle() * MathF.Tau);

    // Une forme dont le mur est en z = 0, tournée vers la rue depuis la façade de ce côté.
    private static Quaternion Facing(float side) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, -side * MathF.PI / 2f);

    private static string Of(Random r, params string[] names) => names[r.Next(names.Length)];

    private static Random Draws(uint salt) => new((int)(VilleCpuNoise.Hash(salt ^ 0x44454252u) & 0x7FFFFFFF));

    private Model[] Solid(string name, int count, Action<VilleMeshBuilder, int, int> mesh, bool casts = false) => Models(_solid, name, count, mesh, casts, true);

    private Model[] Flat(string name, int count, Action<VilleMeshBuilder, int, int> mesh, bool far = true) => Models(_flat, name, count, mesh, false, far);

    private Model[] Models(VilleKitBatch kit, string name, int count, Action<VilleMeshBuilder, int, int> mesh, bool casts, bool far)
    {
        var models = new Model[count];
        for (var k = 0; k < count; k++)
        {
            var variant = k;
            int Level(int detail) => kit.Mesh(b => mesh(b, detail, variant));
            var near = Level(_light ? 1 : 0);
            var mid = Level(_light ? 2 : 1);
            var kind = kit.Kind(near, mid, !far ? -1 : _light ? mid : Level(2), casts);
            var points = kit.Positions(kind, 0).Distinct().ToArray();
            var middle = points.Aggregate(Vector3.Zero, (sum, p) => sum + p) / points.Length;
            models[k] = new Model(name, kind, kit == _solid, points, kit == _solid ? Hull(points) : [], middle);
            _used[models[k]] = [];
        }

        return models;
    }

    // Les points les plus avancés dans 200 directions : assez pour savoir sur quoi la forme repose.
    private static Vector3[] Hull(Vector3[] points)
    {
        var kept = new HashSet<Vector3>();
        for (var k = 0; k < 200; k++)
        {
            var y = 1f - (2f * (k + 0.5f) / 200f);
            var (sin, cos) = MathF.SinCos(k * 2.399963f);
            var d = new Vector3(cos * MathF.Sqrt(1f - (y * y)), y, sin * MathF.Sqrt(1f - (y * y)));
            var (best, far) = (points[0], Vector3.Dot(points[0], d));
            foreach (var p in points)
            {
                // Une boucle simple : MaxBy prenait à lui seul un tiers du temps de pose.
                var reach = Vector3.Dot(p, d);
                if (reach > far)
                {
                    (best, far) = (p, reach);
                }
            }

            kept.Add(best);
        }

        return [.. kept];
    }

    // Groupes de pièces voisines, avec leur vraie boîte : un côté de la rue par tronçon de 8 m, la ruelle par morceaux de 8 m.
    private void Send()
    {
        static (bool Solid, int Strip, int Chunk) Key(Pending p)
        {
            var (x, z) = (p.Instance.AxisX.W, p.Instance.AxisZ.W);
            return VilleDebrisGround.IsAlley(x, z) ? (p.Model.Solid, 2, (int)MathF.Floor(x / 8f)) : (p.Model.Solid, x < 0f ? 0 : 1, (int)MathF.Floor(z / 8f));
        }

        foreach (var group in _pending.GroupBy(Key).OrderBy(g => g.Key))
        {
            var kit = group.Key.Solid ? _solid : _flat;
            var min = group.Aggregate(new Vector3(float.MaxValue), (m, p) => Vector3.Min(m, p.Min));
            var max = group.Aggregate(new Vector3(float.MinValue), (m, p) => Vector3.Max(m, p.Max));
            var id = kit.Group(min, max);
            foreach (var piece in group)
            {
                kit.Add(piece.Model.Kind, id, piece.Instance);
            }
        }
    }
}
