using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Mobilier de la rue : lampadaires, bordures de granit (dessinées aussi dans l'image du sol), câbles tendus d'une façade à l'autre,
/// plaques d'égout, grilles d'avaloir, regards du trottoir, potelets, panneaux, feux de carrefour, distributeurs, poteaux électriques et
/// leurs câbles ; et, à portée de main sur les trottoirs, vélos garés, casiers, plantes en pot, chevalets de menu, cônes, bacs de tri.
/// Ni voiture, ni personnage ; les déchets sont dans VilleDebris : la vie de la rue vient des feux lointains (VilleTraffic). Tout est tiré du plan commun : même rue à chaque lancement. Les textes
/// (prix, menus, lanternes) sont de vrais signes, peints d'après une carte faite au chargement (<see cref="Labels"/>).
/// </summary>
internal sealed class VilleProps : IVilleModule, IVilleOpaque, IVilleMirrored, IVilleShadowCaster, IVilleTraced
{
    private const float Chunk = 24f;

    private VilleKitBatch? _kit;
    private VilleKitPipelines? _pipelines;
    private VilleMaterialBank? _bank;
    private ITexture? _labels;

    /// <summary>Textes de la carte posée en t1 : mêmes numéros que les Label* de ville_props.hlsl.</summary>
    internal static readonly (string Text, bool Vertical)[] Labels =
    [
        ("0123456789", false), ("ホット", false), ("コーヒー", false), ("コーヒー", true), ("酒", true), ("ラーメン", true), ("バー", true),
        ("円", false), ("ケーキ", false), ("8-20", false), ("ラーメン", false),
    ];

    /// <summary>Tirage du mobilier. Les pièces au sol en sont les premières tirées (<see cref="GroundPieces"/>).</summary>
    private const int Seed = 20261105;

    /// <summary>
    /// Plaques d'égout, avaloirs et regards, à leur place dans la rue, en lecture seule : la vapeur de la brume en part
    /// (<see cref="VilleAtmosphere"/>). Les mêmes que celles que ce module dessine, tirées par les mêmes appels.
    /// </summary>
    internal static IReadOnlyList<VilleGroundPiece> Ground { get; } = GroundPieces(new Random(Seed));

    public string Name => "mobilier";

    public IEnumerable<VilleKitBatch> TracedBatches => _kit is null ? [] : [_kit];

    public void Load(VilleLoad load)
    {
        _bank = VilleMaterialBank.Acquire(load);
        _pipelines = new VilleKitPipelines(load, "Ville : mobilier", "ville_props.hlsl");
        _labels = VilleKitLabels.Create(load.Device, Labels, "Ville : mobilier, textes");
        _kit = Build(load.Layout, load.Light);
        _kit.Build(load.Device, "Ville : mobilier");
    }

    /// <summary>Toute la géométrie du mobilier, sans la carte.</summary>
    internal static VilleKitBatch Build(VilleLayout layout, bool light)
    {
        var kit = new VilleKitBatch(light ? 24f : 40f, light ? 90f : 150f);
        new Builder(kit, layout, light).All();
        return kit;
    }

    /// <summary>
    /// Pièces au sol, dans l'ordre où elles sont tirées et dessinées : plaques d'égout sur la chaussée, puis de chaque côté les avaloirs
    /// le long du caniveau et les regards du trottoir. Au carrefour, rien.
    /// </summary>
    internal static List<VilleGroundPiece> GroundPieces(Random random)
    {
        static bool Crossing(float z, float margin) =>
            VilleLayout.CrossStreets.Any(c => MathF.Abs(z - c) < (VilleLayout.CrossStreetWidth / 2f) + margin);

        var pieces = new List<VilleGroundPiece>();
        for (var z = VilleLayout.StreetStart + 9f; z < VilleLayout.StreetEnd; z += 26f + (18f * random.NextSingle()))
        {
            if (Crossing(z, 2f))
            {
                continue;
            }

            var x = (random.NextSingle() < 0.5f ? -1f : 1f) * (1.2f + (1.4f * random.NextSingle()));
            var turn = random.NextSingle() * MathF.Tau;
            pieces.Add(new VilleGroundPiece(VilleGroundKind.Manhole, new Vector3(x, 0f, z), 0f, turn));
        }

        foreach (var side in new[] { -1f, 1f })
        {
            for (var z = VilleLayout.StreetStart + 4f + (side * 6f); z < VilleLayout.StreetEnd; z += 22f + (12f * random.NextSingle()))
            {
                if (!Crossing(z, 3f))
                {
                    pieces.Add(new VilleGroundPiece(VilleGroundKind.Drain, new Vector3(side * (VilleLayout.RoadHalfWidth - 0.24f), 0f, z), side, 0f));
                }
            }

            for (var z = VilleLayout.StreetStart + 15f; z < VilleLayout.StreetEnd; z += 14f + (20f * random.NextSingle()))
            {
                if (Crossing(z, 9f))
                {
                    continue;
                }

                var at = new Vector3(side * (VilleLayout.RoadHalfWidth + 0.9f + (1.6f * random.NextSingle())), VilleLayout.SidewalkHeight, z);
                pieces.Add(new VilleGroundPiece(VilleGroundKind.Cover, at, side, 0f));
            }
        }

        return pieces;
    }

    public void DrawOpaque(VilleFrame frame) => Draw(frame, _pipelines!.Opaque, frame.Constants, VilleKitView.Camera);

    public void DrawMirrored(VilleFrame frame) => Draw(frame, _pipelines!.Mirrored, frame.MirrorConstants, VilleKitView.Mirror);

    public void DrawShadow(VilleFrame frame)
    {
        frame.Commands.SetPipeline(_pipelines!.Shadow);
        _kit!.Draw(frame, frame.Constants, VilleKitView.Shadow);
    }

    public void Dispose()
    {
        if (_kit is { } kit)
        {
            VilleKitStats.Report(Name, kit);
            kit.Dispose();
        }

        _pipelines?.Dispose();
        _bank?.Dispose();
        _labels?.Dispose();
    }

    private void Draw(VilleFrame frame, IPipeline pipeline, in FrameConstants camera, VilleKitView view)
    {
        // Depuis la ruelle, ses murs cachent toute la rue.
        if (VilleAlley.HidesStreet(camera.CameraPos, camera.ViewProjNoJitter))
        {
            return;
        }

        var cmd = frame.Commands;
        cmd.SetPipeline(pipeline);
        frame.SetModuleConstants();
        _bank!.Bind(cmd);
        cmd.SetTexture(1, _labels!);
        _kit!.Draw(frame, camera, view);
    }

    /// <summary>
    /// Dessins de la matière RoadSign, dans Params.z : mêmes numéros que Paint* de ville_props.hlsl. Sur les autres pièces, Params.w entre 0 et 1
    /// est la part d'autocollants qu'elles portent, et Params.z leur rayon si elles sont rondes.
    /// </summary>
    internal static class Face
    {
        public const float Speed = 1f;
        public const float Hours = 2f;
        public const float Menu = 3f;
        public const float Guard = 4f;
        public const float Disc = 5f;
    }

    private sealed class Builder(VilleKitBatch kit, VilleLayout layout, bool light)
    {
        // Le vert-de-gris des lampadaires et des potelets, tous peints au même pot ; c'est l'âge qui les distingue.
        private static readonly Vector3 Paint = new(0.075f, 0.1f, 0.09f);

        // Fonte : du métal nu (famille 2, voir METAL_ dans ville_metals.hlsli), un peu mangé.
        private static readonly Vector4 CastIron = new(0.05f, 0.047f, 0.043f, 2.35f);
        private readonly Dictionary<int, int> _chunks = [];
        private readonly Random _random = new(Seed);
        private readonly List<(float Side, float Z)> _posts = [];
        private int _box;
        private int _lamp;
        private int _manhole;
        private int _drain;
        private int _cover;
        private int _bollard;
        private int _disc;
        private int _ring;
        private int _signal;
        private int _signPost;
        private int _mast;
        private int _guard;

        public void All()
        {
            var box = kit.Mesh(b => b.Box(new Vector3(-0.5f), new Vector3(0.5f), VilleMat.Own));
            _box = kit.Kind(box, box, box);
            _lamp = kit.Kind(kit.Mesh(b => LampMesh(b, true)), kit.Mesh(b => LampMesh(b, false)), kit.Mesh(b => LampMesh(b, false)), casts: true);
            _manhole = kit.Kind(kit.Mesh(b => ManholeMesh(b, true)), kit.Mesh(b => ManholeMesh(b, false)), -1);
            _drain = kit.Kind(kit.Mesh(b => DrainMesh(b, true)), kit.Mesh(b => DrainMesh(b, false)), -1);
            _cover = kit.Kind(kit.Mesh(CoverMesh), -1, -1);
            _bollard = kit.Kind(kit.Mesh(b => BollardMesh(b, 12)), kit.Mesh(b => BollardMesh(b, 6)), -1, casts: true);
            _disc = kit.Kind(kit.Mesh(b =>
            {
                b.Disc(new Vector3(0f, 0f, 0.004f), Vector3.UnitZ, 0.5f, 24, VilleMat.Own);
                b.Disc(Vector3.Zero, -Vector3.UnitZ, 0.5f, 24, VilleMat.Galvanized);
            }), kit.Mesh(b => b.Disc(new Vector3(0f, 0f, 0.004f), Vector3.UnitZ, 0.5f, 10, VilleMat.Own)), -1);
            _ring = kit.Kind(kit.Mesh(b => b.Ring(new Vector3(0f, 0f, 0.006f), Vector3.UnitZ, 0.42f, 0.08f, 24, VilleMat.Own)), -1, -1);
            _signal = kit.Kind(kit.Mesh(SignalMesh), kit.Mesh(SignalMesh), -1, casts: true);
            _signPost = kit.Kind(kit.Mesh(b => SignPostMesh(b, true)), kit.Mesh(b => SignPostMesh(b, false)), -1, casts: true);
            _mast = kit.Kind(kit.Mesh(b => MastMesh(b, true)), kit.Mesh(b => MastMesh(b, false)), -1, casts: true);
            _guard = kit.Kind(kit.Mesh(b => b.Tube(new Vector3(0f, 0.3f, 0f), new Vector3(0f, 1.35f, 0f), 0.176f, 0.174f, light ? 8 : 16, VilleMat.RoadSign)), -1, -1);

            Curbs();
            Lamps();
            Ground();
            Cables();
            Signs();
            TrafficLights();
            Vending();
            Poles();
            Lanterns();
            Clutter();
        }

        private int Group(float z)
        {
            var key = (int)MathF.Floor(z / Chunk);
            if (!_chunks.TryGetValue(key, out var group))
            {
                // Un peu plus large que le tronçon : une pièce posée près du bord y tient entière.
                group = kit.Group(new Vector3(-14f, -0.1f, (key * Chunk) - 2f), new Vector3(14f, 12f, ((key + 1) * Chunk) + 2f));
                _chunks[key] = group;
            }

            return group;
        }

        // Bordures de granit : 18 cm de large, 1,5 cm au-dessus du trottoir ; coupées aux carrefours, qu'elles contournent.
        private void Curbs()
        {
            var stone = new Vector4(0f, VilleMat.Stone, 0f, 0f);
            foreach (var side in new[] { -1f, 1f })
            {
                var x0 = side * (VilleLayout.RoadHalfWidth - 0.005f);
                var x1 = side * (VilleLayout.RoadHalfWidth + 0.175f);
                foreach (var (a, b) in Stretches())
                {
                    for (var z = a; z < b - 0.01f;)
                    {
                        var z1 = MathF.Min(b, (MathF.Floor(z / Chunk) + 1f) * Chunk);
                        AddBox(Group(z), new Vector3(MathF.Min(x0, x1), 0f, z), new Vector3(MathF.Max(x0, x1), VilleLayout.SidewalkHeight + 0.015f, z1), default, stone);
                        z = z1;
                    }
                }
            }

            // Le long des rues transversales, jusqu'au bout des immeubles qui les bordent.
            foreach (var c in VilleLayout.CrossStreets)
            {
                var group = kit.Group(new Vector3(-120f, -0.1f, c - 9f), new Vector3(120f, 12f, c + 9f));
                foreach (var face in new[] { -1f, 1f })
                {
                    var z0 = c + (face * (VilleLayout.RoadHalfWidth - 0.005f));
                    var z1 = c + (face * (VilleLayout.RoadHalfWidth + 0.175f));
                    foreach (var side in new[] { -1f, 1f })
                    {
                        var xa = side * (VilleLayout.RoadHalfWidth - 0.005f);
                        var xb = side * 115f;
                        AddBox(group, new Vector3(MathF.Min(xa, xb), 0f, MathF.Min(z0, z1)), new Vector3(MathF.Max(xa, xb), VilleLayout.SidewalkHeight + 0.015f, MathF.Max(z0, z1)), default, stone);
                    }
                }
            }
        }

        /// <summary>Tronçons de trottoir entre les carrefours (z).</summary>
        public static IEnumerable<(float A, float B)> Stretches()
        {
            var start = VilleLayout.StreetStart;
            foreach (var c in VilleLayout.CrossStreets)
            {
                yield return (start, c - (VilleLayout.CrossStreetWidth / 2f) + VilleLayout.SidewalkWidth);
                start = c + (VilleLayout.CrossStreetWidth / 2f) - VilleLayout.SidewalkWidth;
            }

            yield return (start, VilleLayout.StreetEnd);
        }

        private void AddBox(int group, Vector3 min, Vector3 max, Vector4 color, Vector4 parameters, int kind = -1) =>
            kit.Add(kind < 0 ? _box : kind, group, VilleInstance.Place((min + max) / 2f, Vector3.UnitX * (max.X - min.X), Vector3.UnitY * (max.Y - min.Y), Vector3.UnitZ * (max.Z - min.Z), color, new Vector4(0.3f, 0.3f, 0.3f, 0.5f), parameters));

        // Axes d'une pièce tournée vers la chaussée : X vers l'axe de la rue, Y vers le haut, sans symétrie.
        private static (Vector3 X, Vector3 Z) TowardRoad(float side) => (new Vector3(-side, 0f, 0f), new Vector3(0f, 0f, -side));

        private void Lamps()
        {
            foreach (var lamp in layout.Lamps)
            {
                var side = MathF.Sign(lamp.Foot.X);
                var (x, z) = TowardRoad(side);
                var light = new Vector4(lamp.Color * 34f, 0f);
                var place = lamp.Foot.Z + (side * 7f);
                var paint = new Vector4(Paint * (0.85f + (0.35f * Hash(place, 41))), 0.3f + (0.6f * Hash(place, 42)));
                kit.Add(_lamp, Group(lamp.Foot.Z), VilleInstance.Place(lamp.Foot, x, Vector3.UnitY, z, light, paint, new Vector4(MathF.Round(place * 9f) + 4000f, VilleMat.Trim, 0.08f, 0.3f + (0.45f * Hash(place, 43)))));
            }
        }

        // Plaques d'égout sur la chaussée, avaloirs le long du caniveau, regards sur le trottoir : tirés par GroundPieces, premiers tirages
        // de _random (rien ne le lit avant dans All), dans le même ordre qu'autrefois ; le reste du mobilier ne bouge pas.
        private void Ground()
        {
            // Fonte noire, polie par les roues, qui rouille dans ses creux.
            var iron = new Vector4(0f, VilleMat.Trim, 0f, 0f);
            foreach (var piece in GroundPieces(_random))
            {
                var z = piece.At.Z;
                switch (piece.Kind)
                {
                    case VilleGroundKind.Manhole:
                        var axisX = new Vector3(MathF.Cos(piece.Turn), 0f, MathF.Sin(piece.Turn));
                        kit.Add(_manhole, Group(z), VilleInstance.Place(piece.At, axisX, Vector3.UnitY, Vector3.Cross(axisX, Vector3.UnitY), default, CastIron, iron with { X = z }));
                        break;
                    case VilleGroundKind.Drain:
                        var (x, zAxis) = TowardRoad(piece.Side);
                        kit.Add(_drain, Group(z), VilleInstance.Place(piece.At, x, Vector3.UnitY, zAxis, default, CastIron, iron with { X = z + 0.5f }));
                        break;
                    default:
                        var (coverX, coverZ) = TowardRoad(piece.Side);
                        kit.Add(_cover, Group(z), VilleInstance.Place(piece.At, coverX, Vector3.UnitY, coverZ, default, CastIron with { W = 2.55f }, iron with { X = z }));
                        break;
                }
            }
        }

        private static bool InCrossing(float z, float margin) =>
            VilleLayout.CrossStreets.Any(c => MathF.Abs(z - c) < (VilleLayout.CrossStreetWidth / 2f) + margin);

        // Câbles tendus en travers de la rue, d'une façade à l'autre, par deux ou trois, un peu détendus.
        private void Cables()
        {
            var black = new Vector4(0.018f, 0.018f, 0.02f, 0f);
            var parameters = new Vector4(0f, VilleMat.Plastic, 0f, 0f);
            var near = new List<(Vector3 A, Vector3 B, float Sag, float Radius)>();
            for (var z = VilleLayout.StreetStart + 12f; z < VilleLayout.StreetEnd - 10f; z += 16f + (22f * _random.NextSingle()))
            {
                if (InCrossing(z, 4f) || (z > VilleAlley.ZMin - 2f && z < VilleAlley.ZMax + 2f))
                {
                    continue;
                }

                var count = light ? 1 : 1 + _random.Next(3);
                var y = 6.8f + (3f * _random.NextSingle());
                var skew = (_random.NextSingle() - 0.5f) * 6f;
                for (var k = 0; k < count; k++)
                {
                    var a = new Vector3(VilleLayout.FacadeX - 0.05f, y + (k * 0.22f), z + (k * 0.3f));
                    var b = new Vector3(-VilleLayout.FacadeX + 0.05f, y + (k * 0.25f) + ((_random.NextSingle() - 0.5f) * 1.2f), z + skew + (k * 0.3f));
                    near.Add((a, b, 0.35f + (0.6f * _random.NextSingle()), 0.008f + (0.006f * _random.NextSingle())));
                }
            }

            foreach (var chunk in near.GroupBy(c => (int)MathF.Floor(c.A.Z / Chunk)))
            {
                var cables = chunk.ToArray();
                var min = cables.Aggregate(new Vector3(float.MaxValue), (m, c) => Vector3.Min(m, Vector3.Min(c.A, c.B) - new Vector3(0.2f, c.Sag + 0.2f, 0.2f)));
                var max = cables.Aggregate(new Vector3(float.MinValue), (m, c) => Vector3.Max(m, Vector3.Max(c.A, c.B) + new Vector3(0.2f)));
                var hi = kit.Mesh(b =>
                {
                    foreach (var c in cables)
                    {
                        Catenary(b, c.A, c.B, c.Sag, c.Radius, 14, 5);
                        foreach (var end in new[] { c.A, c.B })
                        {
                            var dx = MathF.Sign(-end.X) * 0.06f;
                            b.Box(end + new Vector3(Math.Min(0f, dx) - 0.03f, -0.03f, -0.03f), end + new Vector3(Math.Max(0f, dx) + 0.03f, 0.03f, 0.03f), VilleMat.Galvanized);
                        }
                    }
                });
                var lo = kit.Mesh(b =>
                {
                    foreach (var c in cables)
                    {
                        Catenary(b, c.A, c.B, c.Sag, c.Radius * 1.4f, 6, 3);
                    }
                });
                var kind = kit.Kind(hi, lo, -1);
                kit.Add(kind, kit.Group(min, max), VilleInstance.World(black, default, parameters));
            }
        }

        private static void Catenary(VilleMeshBuilder b, Vector3 a, Vector3 c, float sag, float radius, int pieces, int sides)
        {
            var previous = a;
            for (var k = 1; k <= pieces; k++)
            {
                var t = k / (float)pieces;
                var next = Vector3.Lerp(a, c, t) - (Vector3.UnitY * (sag * 4f * t * (1f - t)));
                b.Tube(previous, next, radius, radius, sides, VilleMat.Own);
                previous = next;
            }
        }

        // Panneaux au bord du trottoir, jamais deux fois le même de suite d'un même côté : sens interdit (disque rouge, barre blanche),
        // arrêt interdit (disque bleu cerclé de rouge, croix), stationnement interdit (une seule barre), vitesse limitée (blanc cerclé de
        // rouge, chiffres bleus). Un panonceau d'horaires blanc sous certains.
        private void Signs()
        {
            var red = new Vector4(0.42f, 0.03f, 0.03f, 0f);
            foreach (var side in new[] { -1f, 1f })
            {
                var previous = -1;
                for (var z = VilleLayout.StreetStart + 20f + (side * 9f); z < VilleLayout.StreetEnd; z += 30f + (30f * _random.NextSingle()))
                {
                    if (InCrossing(z, 4f) || layout.Lamps.Any(l => MathF.Abs(l.Foot.Z - z) < 1.5f && MathF.Sign(l.Foot.X) == side))
                    {
                        continue;
                    }

                    var group = Group(z);
                    var foot = new Vector3(side * (VilleLayout.RoadHalfWidth + 0.45f), VilleLayout.SidewalkHeight, z);
                    _posts.Add((side, z));

                    // Un poteau planté de travers, ou que les livraisons ont poussé ; chacun son âge.
                    var place = z + (side * 7f);
                    var push = (Hash(place, 31) < 0.22f ? 0.13f : 0.05f) * (Hash(place, 32) - 0.5f);
                    var up = Vector3.Normalize(new Vector3(push, 1f, 0.05f * (Hash(place, 33) - 0.5f)));
                    var beside = Vector3.Normalize(Vector3.Cross(up, Vector3.UnitZ));
                    var age = 0.2f + (0.7f * Hash(place, 34));
                    var worn = new Vector4(0f, 0f, 0f, age);
                    var draw = MathF.Round(place * 9f) + 2000f;
                    var road = new Vector4(draw, VilleMat.RoadSign, 0f, 0f);
                    kit.Add(_signPost, group, VilleInstance.Place(foot, beside, up, Vector3.Cross(beside, up), default, worn, new Vector4(draw, VilleMat.Galvanized, 0.03f, 0.55f)));

                    // Face tournée vers la caméra qui arrive (z décroissant), vers la chaussée, plus ou moins selon ce qui l'a tournée.
                    var face = Vector3.Normalize(new Vector3((-side * 0.25f) + (0.45f * (Hash(place, 35) - 0.5f)), 0f, -1f));
                    var across = Vector3.Cross(Vector3.UnitY, face);
                    var center = foot + (up * 2.45f) + (face * 0.04f);
                    var roll = _random.NextSingle();
                    var type = roll < 0.3f ? 0 : roll < 0.55f ? 1 : roll < 0.8f ? 2 : 3;
                    type = type == previous ? (type + 1 + (int)(MathF.Abs(z) % 3f)) % 4 : type;
                    previous = type;
                    var blue = new Vector4(0.03f, 0.1f, 0.38f, 0f);
                    if (type == 0)
                    {
                        kit.Add(_disc, group, VilleInstance.Place(center, across * 0.6f, Vector3.UnitY * 0.6f, face * 0.6f, red, worn, road with { Z = Face.Disc }));
                        kit.Add(_box, group, VilleInstance.Place(center + (face * 0.006f), across * 0.42f, Vector3.UnitY * 0.09f, face * 0.004f, new Vector4(0.7f, 0.7f, 0.68f, 0f), worn, road));
                        continue;
                    }

                    if (type == 3)
                    {
                        var limit = MathF.Abs(z) % 2f < 1f ? 30f : 40f;
                        kit.Add(_disc, group, VilleInstance.Place(center, across * 0.6f, Vector3.UnitY * 0.6f, face * 0.6f, new Vector4(0.75f, 0.75f, 0.72f, 0f), worn, road with { Z = Face.Speed, W = limit }));
                        kit.Add(_ring, group, VilleInstance.Place(center, across * 0.6f, Vector3.UnitY * 0.6f, face * 0.6f, red, worn, road));
                        continue;
                    }

                    kit.Add(_disc, group, VilleInstance.Place(center, across * 0.6f, Vector3.UnitY * 0.6f, face * 0.6f, blue, worn, road with { Z = Face.Disc }));
                    kit.Add(_ring, group, VilleInstance.Place(center, across * 0.6f, Vector3.UnitY * 0.6f, face * 0.6f, red, worn, road));
                    var d2 = Vector3.Normalize(across - Vector3.UnitY);
                    kit.Add(_box, group, VilleInstance.Place(center + (face * 0.008f), d2 * 0.5f, Vector3.Cross(face, d2) * 0.06f, face * 0.004f, red, worn, road));
                    if (type == 1)
                    {
                        var d1 = Vector3.Normalize(across + Vector3.UnitY);
                        kit.Add(_box, group, VilleInstance.Place(center + (face * 0.008f), d1 * 0.5f, Vector3.Cross(face, d1) * 0.06f, face * 0.004f, red, worn, road));
                    }

                    // Panonceau d'horaires sous un panneau d'arrêt ou de stationnement sur deux.
                    if (MathF.Abs(z) % 2.2f < 1.1f)
                    {
                        kit.Add(_box, group, VilleInstance.Place(center - new Vector3(0f, 0.43f, 0f), across * 0.42f, Vector3.UnitY * 0.16f, face * 0.012f, new Vector4(0.78f, 0.78f, 0.75f, 0f), worn, road with { Z = Face.Hours }));
                    }
                }
            }

            // Potelets aux angles des carrefours.
            var iron = new Vector4(0f, VilleMat.Iron, 0f, 0f);
            foreach (var c in VilleLayout.CrossStreets)
            {
                foreach (var side in new[] { -1f, 1f })
                {
                    foreach (var face in new[] { -1f, 1f })
                    {
                        for (var k = 0; k < 4; k++)
                        {
                            var at = new Vector3(side * (VilleLayout.RoadHalfWidth + 0.35f), VilleLayout.SidewalkHeight, c + (face * ((VilleLayout.CrossStreetWidth / 2f) + 0.8f + (k * 1.3f))));

                            // Un sur quatre a pris une voiture : il penche vers la façade.
                            var place = at.Z + (side * 7f);
                            var hit = Hash(place, 51) < 0.25f ? 0.06f + (0.12f * Hash(place, 52)) : 0.01f;
                            var up = Vector3.Normalize(new Vector3(side * hit, 1f, 0.6f * hit * (Hash(place, 53) - 0.5f)));
                            var beside = Vector3.Normalize(Vector3.Cross(up, Vector3.UnitZ));
                            kit.Add(_bollard, Group(at.Z), VilleInstance.Place(at, beside, up, Vector3.Cross(beside, up), new Vector4(Paint, 0f), new Vector4(0f, 0f, 0f, 0.15f + (0.75f * Hash(place, 54))), iron with { X = MathF.Round(place * 9f), Z = 0.07f, W = 0.3f }));
                        }
                    }
                }
            }
        }

        // Feux du premier carrefour, aux quatre angles : rouge pour la rue, vert pour la transversale. Fixes, sans cycle.
        private void TrafficLights()
        {
            foreach (var fixture in layout.Fixtures.Where(f => f.Kind == 1))
            {
                // Le plan donne le disque allumé : la tête et le mât s'en déduisent. Les têtes regardent la rue qui arrive au carrefour.
                var look = fixture.Normal;
                var head = fixture.Center - new Vector3(0f, 0.7f, 0f) - (look * 0.13f);
                var foot = head - new Vector3(0f, 2.3f, 0f) - (look * 0.12f);
                var group = Group(foot.Z);
                var across = Vector3.Cross(Vector3.UnitY, look);
                var place = foot.Z + foot.X;
                var age = 0.35f + (0.5f * Hash(place, 61));
                kit.Add(_mast, group, VilleInstance.Place(foot, across, Vector3.UnitY, look, default, new Vector4(0.16f, 0.17f, 0.165f, age), new Vector4(MathF.Round(place * 9f) + 500f, VilleMat.Galvanized, 0.05f, 0.6f)));
                kit.Add(_signal, group, VilleInstance.Place(head, across, Vector3.UnitY, look, default, new Vector4(Paint * 0.6f, age), new Vector4(foot.Z, VilleMat.Trim, 0f, 0f)));
                Vector4[] lamps = [new(fixture.Color, 0f), new(0.03f, 0.02f, 0.01f, 0f), new(0.01f, 0.03f, 0.02f, 0f)];
                for (var k = 0; k < 3; k++)
                {
                    var at = head + new Vector3(0f, 0.7f - (k * 0.28f), 0f) + (look * 0.13f);
                    kit.Add(_disc, group, VilleInstance.Place(at, across * 0.2f, Vector3.UnitY * 0.2f, look * 0.2f, lamps[k], default, new Vector4(foot.Z, k == 0 ? VilleMat.Signal : VilleMat.Plastic, 0f, 0f)));
                }
            }
        }

        // Distributeurs de boissons (VillePropMeshes.Vending) : adossés aux façades, ou tournés vers le trottoir qui arrive, dos à un muret
        // de parpaings. Deux bacs de tri à côté de ceux qui sont contre une façade. Sans marque.
        private void Vending()
        {
            var kind = kit.Kind(kit.Mesh(b => VillePropMeshes.Vending(b, true)), kit.Mesh(b => VillePropMeshes.Vending(b, false)), -1, casts: true);
            var wall = kit.Kind(kit.Mesh(VillePropMeshes.BlockWall), kit.Mesh(VillePropMeshes.BlockWall), -1, casts: true);
            var bin = kit.Kind(kit.Mesh(b => VillePropMeshes.RecycleBin(b, true)), kit.Mesh(b => VillePropMeshes.RecycleBin(b, false)), -1, casts: true);
            Vector4[] bodies = [new(0.62f, 0.62f, 0.59f, 0.42f), new(0.42f, 0.032f, 0.028f, 0.78f), new(0.05f, 0.12f, 0.32f, 0.6f), new(0.6f, 0.59f, 0.55f, 0.3f)];
            var k = 0;
            foreach (var fixture in layout.Fixtures.Where(f => f.Kind == 0))
            {
                var outward = fixture.Normal;
                var foot = new Vector3(fixture.Center.X, VilleLayout.SidewalkHeight, fixture.Center.Z) - (outward * 0.715f);
                var along = Vector3.Cross(Vector3.UnitY, outward);
                var group = Group(foot.Z);
                kit.Add(kind, group, VilleInstance.Place(foot, along, Vector3.UnitY, outward, new Vector4(fixture.Color, 0f), bodies[k++ % bodies.Length], new Vector4(MathF.Round(foot.Z * 7f), VilleMat.Trim, 0f, 0f)));
                var side = MathF.Sign(fixture.Center.X);
                if (MathF.Abs(outward.Z) > 0.5f)
                {
                    // Muret : de la façade vers la chaussée, juste derrière le dos de la machine, sans symétrie.
                    var x = new Vector3(-side, 0f, 0f);
                    var z = Vector3.Cross(x, Vector3.UnitY);
                    var back = foot.Z - (outward.Z * 0.01f);
                    var origin = new Vector3(side * VilleLayout.FacadeX, VilleLayout.SidewalkHeight, back + (z.Z < 0f ? 0.15f : 0f));
                    kit.Add(wall, group, VilleInstance.Place(origin, x, Vector3.UnitY, z, new Vector4(0.52f, 0.52f, 0.5f, 2.1f), new Vector4(0f, 0f, 0f, 0.6f), new Vector4(MathF.Round(back * 3f), VilleMat.Concrete, 0f, 0f)));
                    continue;
                }

                // Bacs de tri : bleu à couvercle blanc, contre la façade, côté z croissant.
                foreach (var offset in new[] { 0.73f, 1.12f })
                {
                    // Poussés chaque nuit par celui qui les vide : jamais tout à fait contre le mur, jamais droits.
                    var turn = 0.16f * (Hash(fixture.Center.Z + offset, 71) - 0.5f);
                    var ax = Vector3.Normalize(along + (outward * turn));
                    var at = new Vector3(side * (VilleLayout.FacadeX - 0.05f), VilleLayout.SidewalkHeight, fixture.Center.Z + offset);
                    kit.Add(bin, group, VilleInstance.Place(at, ax, Vector3.UnitY, Vector3.Cross(ax, Vector3.UnitY), new Vector4(0.05f, 0.13f, 0.32f, 0f), new Vector4(0.58f, 0.58f, 0.54f, 0f), new Vector4(MathF.Round(at.Z * 9f), VilleMat.Plastic, 0f, 0.4f)));
                }
            }
        }

        // Désordre du trottoir, à portée de main, devant les vitrines (jamais devant une porte d'immeuble ni sous un distributeur) : chevalet
        // et casiers devant les restaurants et les bars, vélos et plantes devant les boutiques claires, cônes devant un rideau baissé.
        // Rien à moins de 55 cm du trajet de la caméra. Tirage à part, après tout le reste : le mobilier déjà placé ne bouge pas.
        private void Clutter()
        {
            if (light)
            {
                return;
            }

            var random = new Random(20261111);
            var crate = kit.Kind(kit.Mesh(b => VillePropMeshes.Crate(b, true)), kit.Mesh(b => VillePropMeshes.Crate(b, false)), -1, casts: true);
            var pot = kit.Kind(kit.Mesh(b => VillePropMeshes.Pot(b, true)), kit.Mesh(b => VillePropMeshes.Pot(b, false)), -1, casts: true);
            int[] shrubs = [.. Enumerable.Range(0, 3).Select(i => kit.Kind(kit.Mesh(b => VillePropMeshes.Shrub(b, true, 31 + i)), kit.Mesh(b => VillePropMeshes.Shrub(b, false, 31 + i)), -1, casts: true))];
            int[] blades = [.. Enumerable.Range(0, 2).Select(i => kit.Kind(kit.Mesh(b => VillePropMeshes.BladePlant(b, true, 47 + i)), kit.Mesh(b => VillePropMeshes.BladePlant(b, false, 47 + i)), -1, casts: true))];
            var board = kit.Kind(kit.Mesh(b => VillePropMeshes.MenuBoard(b, true)), kit.Mesh(b => VillePropMeshes.MenuBoard(b, false)), -1, casts: true);
            var bike = kit.Kind(kit.Mesh(b => VillePropMeshes.Bicycle(b, true)), kit.Mesh(b => VillePropMeshes.Bicycle(b, false)), -1, casts: true);
            var cone = kit.Kind(kit.Mesh(b => VillePropMeshes.Cone(b, true)), kit.Mesh(b => VillePropMeshes.Cone(b, false)), -1, casts: true);
            Vector3[] crates = [new(0.72f, 0.55f, 0.04f), new(0.5f, 0.05f, 0.04f), new(0.07f, 0.26f, 0.1f), new(0.05f, 0.13f, 0.4f)];
            Vector3[] frames = [new(0.5f, 0.52f, 0.55f), new(0.03f, 0.03f, 0.035f), new(0.75f, 0.75f, 0.72f), new(0.3f, 0.48f, 0.62f), new(0.3f, 0.05f, 0.06f), new(0.25f, 0.27f, 0.18f)];
            Vector3[] pots = [new(0.42f, 0.2f, 0.11f), new(0.1f, 0.1f, 0.11f), new(0.62f, 0.62f, 0.6f)];
            var path = Enumerable.Range(0, 385).Select(i => VilleCamera.At(i * 0.25).Position).ToArray();
            var taken = layout.Fixtures.Where(f => f.Kind == 0).Select(f => (Side: (float)MathF.Sign(f.Center.X), Z0: f.Center.Z - 0.7f, Z1: f.Center.Z + 1.5f)).ToList();

            // Une place libre le long de la façade, loin de la caméra : vrai si l'objet de rayon radius tient en (x, z).
            bool Free(float side, float x, float z, float halfLength, float radius)
            {
                if (taken.Any(t => t.Side == side && z + halfLength > t.Z0 && z - halfLength < t.Z1))
                {
                    return false;
                }

                return path.All(e => new Vector2(e.X - x, e.Z - z).Length() > radius + 0.55f);
            }

            void Take(float side, float z, float halfLength) => taken.Add((side, z - halfLength - 0.15f, z + halfLength + 0.15f));

            static Vector4 Seed(float z) => new(MathF.Round(z * 13f) % 100000f, VilleMat.Plastic, 0f, 0f);

            foreach (var shop in layout.Shops)
            {
                // Toujours le même nombre de tirages par boutique : l'une ne décale pas les suivantes.
                var side = MathF.Sign(shop.Center.X);
                var along = Vector3.Cross(Vector3.UnitY, new Vector3(-side, 0f, 0f));
                var z0 = shop.Center.Z - (shop.Size.X / 2f);
                var z1 = shop.Center.Z + (shop.Size.X / 2f);
                float[] r = [random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle()];
                var end = r[1] < 0.5f;
                if (shop.Size.X < 1.8f)
                {
                    continue;
                }

                if (!shop.Open)
                {
                    // Deux cônes devant un rideau baissé, une fois sur quatre.
                    if (r[0] < 0.25f)
                    {
                        for (var c = 0; c < 2; c++)
                        {
                            var z = shop.Center.Z + ((c - 0.5f) * 0.9f);
                            var x = side * (VilleLayout.FacadeX - 0.45f);
                            if (Free(side, x, z, 0.2f, 0.2f))
                            {
                                kit.Add(cone, Group(z), VilleInstance.Place(new Vector3(x, VilleLayout.SidewalkHeight, z), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector4(0.75f, 0.16f, 0.02f, 0f), new Vector4(0.8f, 0.8f, 0.78f, 0f), Seed(z)));
                                Take(side, z, 0.2f);
                            }
                        }
                    }

                    continue;
                }

                if (shop.Kind is 1 or 3)
                {
                    // Chevalet de menu, un peu de biais, à 55 cm de la façade.
                    if (r[0] < 0.65f)
                    {
                        var z = end ? z1 - 0.5f : z0 + 0.5f;
                        var x = side * (VilleLayout.FacadeX - 0.55f);
                        if (Free(side, x, z, 0.3f, 0.3f))
                        {
                            var yaw = (r[2] - 0.5f) * 0.5f;
                            var ax = new Vector3(MathF.Cos(yaw), 0f, MathF.Sin(yaw));
                            kit.Add(board, Group(z), VilleInstance.Place(new Vector3(x, VilleLayout.SidewalkHeight, z), ax, Vector3.UnitY, Vector3.Cross(ax, Vector3.UnitY), new Vector4(0.2f, 0.11f, 0.05f, 0f), new Vector4(0f, 0f, 0f, 0.25f + (0.6f * Hash(z, 6))), new Vector4(MathF.Round(z * 7f), VilleMat.Wood, Face.Menu, 0f)));
                            Take(side, z, 0.3f);
                        }
                    }

                    // Casiers à bouteilles empilés contre la façade, à l'autre bout de la vitrine.
                    if (r[3] < 0.6f)
                    {
                        var stacks = 1 + (int)(r[4] * 2.99f);
                        for (var st = 0; st < stacks; st++)
                        {
                            var z = (end ? z0 + 0.35f : z1 - 0.35f) + ((end ? 1f : -1f) * st * 0.5f);
                            var x = side * (VilleLayout.FacadeX - 0.2f);
                            if (!Free(side, x, z, 0.25f, 0.25f))
                            {
                                continue;
                            }

                            var height = 1 + ((int)(MathF.Abs(z) * 7f) % 4);
                            var color = crates[(int)(MathF.Abs(z) * 3f) % crates.Length];
                            for (var h = 0; h < height; h++)
                            {
                                var yaw = (Hash(z, h) - 0.5f) * 0.12f;
                                var ax = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
                                var at = new Vector3(x + (side * (Hash(z, h + 9) - 0.5f) * 0.03f), VilleLayout.SidewalkHeight + (h * 0.3f), z);
                                kit.Add(crate, Group(z), VilleInstance.Place(at, ax, Vector3.UnitY, Vector3.Cross(ax, Vector3.UnitY), new Vector4(color, 0f), default, Seed(z + h)));
                            }

                            Take(side, z, 0.25f);
                        }
                    }
                }

                if (shop.Kind is 0 or 2 && r[0] < 0.6f)
                {
                    // Vélos garés le long de la vitrine : parallèles à la façade près du trajet de la caméra, en épi ailleurs.
                    var count = 2 + (int)(r[2] * 2.99f);
                    var nearPath = side > 0f && shop.Center.Z > 55f && shop.Center.Z < 118f;
                    for (var n = 0; n < count; n++)
                    {
                        var z = nearPath ? z0 + 1f + (n * 1.95f) : z0 + 0.5f + (n * 0.62f);
                        if (z > z1 - (nearPath ? 0.9f : 0.3f))
                        {
                            break;
                        }

                        var x = side * (VilleLayout.FacadeX - (nearPath ? 0.42f : 1.0f));
                        if (!Free(side, x, z, nearPath ? 0.95f : 0.35f, nearPath ? 0.4f : 0.9f))
                        {
                            continue;
                        }

                        var yaw = (Hash(z, 3) - 0.5f) * 0.12f;
                        var dir = nearPath ? new Vector3(0f, 0f, n % 2 == 0 ? 1f : -1f) : Vector3.Normalize(new Vector3(-side, 0f, 0.35f));
                        dir = Vector3.Normalize(dir + (along * yaw));
                        var frame = frames[(int)(MathF.Abs(z) * 5f) % frames.Length];
                        kit.Add(bike, Group(z), VilleInstance.Place(new Vector3(x, VilleLayout.SidewalkHeight, z), dir, Vector3.UnitY, Vector3.Cross(dir, Vector3.UnitY), default, new Vector4(frame, 0.12f + (0.8f * Hash(z, 4))), Seed(z)));
                        Take(side, z, nearPath ? 0.95f : 0.35f);
                    }
                }

                // Plantes en pot de part et d'autre de la vitrine.
                if (r[5] < (shop.Kind == 3 ? 0.55f : 0.3f))
                {
                    foreach (var z in new[] { z0 + 0.3f, z1 - 0.3f })
                    {
                        var x = side * (VilleLayout.FacadeX - 0.28f);
                        if (!Free(side, x, z, 0.22f, 0.22f))
                        {
                            continue;
                        }

                        var at = new Vector3(x, VilleLayout.SidewalkHeight, z);
                        var potColor = pots[(int)(MathF.Abs(z) * 3f) % pots.Length];
                        kit.Add(pot, Group(z), VilleInstance.Place(at, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, default, new Vector4(potColor, 0f), Seed(z)));
                        var leaf = new Vector4(0.05f + (0.03f * Hash(z, 1)), 0.11f + (0.04f * Hash(z, 2)), 0.03f, 0f);
                        var plant = Hash(z, 5) < 0.55f ? shrubs[(int)(Hash(z, 6) * 2.99f)] : blades[(int)(Hash(z, 7) * 1.99f)];
                        var turn = Hash(z, 8) * MathF.Tau;
                        var ax = new Vector3(MathF.Cos(turn), 0f, MathF.Sin(turn));
                        kit.Add(plant, Group(z), VilleInstance.Place(at, ax, Vector3.UnitY, Vector3.Cross(ax, Vector3.UnitY), leaf, default, Seed(z) with { Y = VilleMat.Foliage }));
                        Take(side, z, 0.22f);
                    }
                }
            }
        }

        // Tirage fixe d'après une place : le même à chaque lancement, sans toucher aux suites aléatoires.
        private static float Hash(float z, int salt)
        {
            var h = ((uint)(int)MathF.Round(z * 1000f) * 2654435761u) ^ ((uint)salt * 40503u);
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            return (h & 0xFFFFFF) / 16777216f;
        }

        // Poteaux électriques en béton (côté x négatif, où la caméra ne passe jamais) : traverses, isolateurs, un transformateur sur un
        // poteau sur deux, échelons ; six à huit câbles détendus d'un poteau au suivant, et quelques branchements vers les façades.
        // Tirage à part, après tout le reste : le mobilier déjà placé ne bouge pas.
        private void Poles()
        {
            const float Side = -1f;
            const float Height = 11f;
            var random = new Random(20261107);
            var foot = new List<Vector3>();
            for (var z = VilleLayout.StreetStart + 8f; z < VilleLayout.StreetEnd - 6f; z += 27f + (6f * random.NextSingle()))
            {
                var near = InCrossing(z, 5f)
                    || layout.Lamps.Any(l => MathF.Sign(l.Foot.X) == Side && MathF.Abs(l.Foot.Z - z) < 3f)
                    || _posts.Any(p => p.Side == Side && MathF.Abs(p.Z - z) < 2f);
                if (!near)
                {
                    foot.Add(new Vector3(Side * (VilleLayout.RoadHalfWidth + 0.38f), VilleLayout.SidewalkHeight, z));
                }
            }

            var plain = kit.Kind(kit.Mesh(b => PoleMesh(b, true, false)), kit.Mesh(b => PoleMesh(b, false, false)), kit.Mesh(b => PoleMesh(b, false, false)), casts: true);
            var transformer = kit.Kind(kit.Mesh(b => PoleMesh(b, true, true)), kit.Mesh(b => PoleMesh(b, false, true)), kit.Mesh(b => PoleMesh(b, false, true)), casts: true);
            var (x, along) = TowardRoad(Side);
            var concrete = new Vector4(0.5f, 0.5f, 0.48f, Height);
            for (var i = 0; i < foot.Count; i++)
            {
                var dirt = new Vector4(0f, 0f, 0f, 0.35f + (0.4f * random.NextSingle()));
                var parameters = new Vector4(MathF.Round(foot[i].Z * 5f), VilleMat.Concrete, 0.16f, 0.62f);
                kit.Add(i % 2 == 0 ? transformer : plain, Group(foot[i].Z), VilleInstance.Place(foot[i], x, Vector3.UnitY, along, concrete, dirt, parameters));
                if (Hash(foot[i].Z, 81) < 0.6f)
                {
                    kit.Add(_guard, Group(foot[i].Z), VilleInstance.Place(foot[i], x, Vector3.UnitY, along, default, new Vector4(0f, 0f, 0f, 0.4f + (0.5f * Hash(foot[i].Z, 82))), new Vector4(parameters.X + 1f, VilleMat.RoadSign, Face.Guard, 0f)));
                }
            }

            // Câbles : extrémités des traverses (énergie, fins) et deux faisceaux de télécommunication plus bas, plus gros et plus détendus.
            var black = new Vector4(0.02f, 0.02f, 0.022f, 0f);
            var cable = new Vector4(0f, VilleMat.Plastic, 0f, 0f);
            (float Across, float Y, float Radius, float Sag)[] lines = light
                ? [(0.7f, 9.64f, 0.009f, 0.5f), (-0.3f, 7.2f, 0.022f, 0.9f)]
                : [(0.7f, 9.64f, 0.009f, 0.5f), (0.35f, 9.64f, 0.009f, 0.55f), (-0.7f, 9.64f, 0.009f, 0.5f), (0.5f, 10.39f, 0.008f, 0.45f),
                   (-0.5f, 10.39f, 0.008f, 0.45f), (-0.28f, 7.25f, 0.022f, 0.95f), (-0.22f, 6.85f, 0.016f, 1.1f), (-0.3f, 6.6f, 0.012f, 1.25f)];
            for (var i = 0; i + 1 < foot.Count; i++)
            {
                var a = foot[i];
                var c = foot[i + 1];
                var spans = new List<(Vector3 A, Vector3 B, float Sag, float Radius)>();
                foreach (var line in lines)
                {
                    var wobble = 0.85f + (0.3f * random.NextSingle());
                    spans.Add((a + (x * line.Across) + (Vector3.UnitY * (line.Y - VilleLayout.SidewalkHeight)), c + (x * line.Across) + (Vector3.UnitY * (line.Y - VilleLayout.SidewalkHeight)), line.Sag * wobble, line.Radius));
                }

                // Branchement d'un immeuble : un câble du poteau vers la façade voisine, ou en travers de la rue.
                if (!light && random.NextSingle() < 0.7f)
                {
                    var across = random.NextSingle() < 0.4f;
                    var start = a + new Vector3(0f, 7.1f, 0f);
                    var end = across
                        ? new Vector3(VilleLayout.FacadeX - 0.05f, 5.4f + (2f * random.NextSingle()), a.Z + 2f + (6f * random.NextSingle()))
                        : new Vector3(-VilleLayout.FacadeX + 0.05f, 4.6f + (1.8f * random.NextSingle()), a.Z + ((random.NextSingle() - 0.5f) * 8f));
                    spans.Add((start, end, across ? 0.5f : 0.25f, 0.007f));
                }

                var min = spans.Aggregate(new Vector3(float.MaxValue), (m, s) => Vector3.Min(m, Vector3.Min(s.A, s.B) - new Vector3(0.2f, s.Sag + 0.2f, 0.2f)));
                var max = spans.Aggregate(new Vector3(float.MinValue), (m, s) => Vector3.Max(m, Vector3.Max(s.A, s.B) + new Vector3(0.2f)));
                var hi = kit.Mesh(b =>
                {
                    foreach (var s in spans)
                    {
                        Catenary(b, s.A, s.B, s.Sag, s.Radius, 18, 5);
                    }
                });
                var lo = kit.Mesh(b =>
                {
                    foreach (var s in spans)
                    {
                        Catenary(b, s.A, s.B, s.Sag, s.Radius * 1.5f, 8, 3);
                    }
                });
                kit.Add(kit.Kind(hi, lo, -1), kit.Group(min, max), VilleInstance.World(black, default, cable));
            }
        }

        // Lanternes de papier devant les restaurants et les bars (VilleLayout.Lanterns) : papier allumé (matière Signal, Color = lumière),
        // cerclages noirs en haut et en bas, crochet vers la façade. Leur lumière vient du module Lumières.
        private void Lanterns()
        {
            var kind = kit.Kind(kit.Mesh(b => LanternMesh(b, 16, 8)), kit.Mesh(b => LanternMesh(b, 8, 4)), -1);
            foreach (var lantern in layout.Lanterns())
            {
                var along = Vector3.Cross(lantern.Normal, Vector3.UnitY);
                var parameters = new Vector4(MathF.Round(lantern.Center.Z * 11f), VilleMat.Signal, 1f, 0f);
                kit.Add(kind, Group(lantern.Center.Z), VilleInstance.Place(lantern.Center, lantern.Normal, Vector3.UnitY, along, new Vector4(lantern.Color, 0f), default, parameters));
            }
        }

        // Lanterne, centre à l'origine, X vers la rue : corps bombé de 40 cm sur 60, ouvertures cerclées, crochet jusqu'à la façade.
        private static void LanternMesh(VilleMeshBuilder b, int sides, int rings)
        {
            static float Radius(float y) => 0.2f * MathF.Sqrt(MathF.Max(0f, 1f - (y * y / (0.34f * 0.34f))));
            for (var k = 0; k < rings; k++)
            {
                var y0 = -0.3f + (0.6f * k / rings);
                var y1 = -0.3f + (0.6f * (k + 1) / rings);
                b.Tube(new Vector3(0f, y0, 0f), new Vector3(0f, y1, 0f), Radius(y0), Radius(y1), sides, VilleMat.Own);
            }

            b.Tube(new Vector3(0f, 0.3f, 0f), new Vector3(0f, 0.36f, 0f), 0.105f, 0.1f, sides, VilleMat.Void, caps: true);
            b.Tube(new Vector3(0f, -0.36f, 0f), new Vector3(0f, -0.3f, 0f), 0.1f, 0.105f, sides, VilleMat.Void, caps: true);
            b.Bar(new Vector3(0f, 0.36f, 0f), new Vector3(0f, 0.5f, 0f), 0.006f, VilleMat.Void);
            b.Bar(new Vector3(0f, 0.5f, 0f), new Vector3(-0.32f, 0.5f, 0f), 0.008f, VilleMat.Galvanized);
        }

        // Poteau, pied à l'origine : X vers la chaussée, Z le long de la rue. Fût de béton effilé (matière de l'instance : Concrete, Color.a
        // = hauteur), traverses et échelons galvanisés, isolateurs de porcelaine (Plastic, Color.rgb), transformateur côté façade.
        private static void PoleMesh(VilleMeshBuilder b, bool near, bool transformer)
        {
            var sides = near ? 14 : 6;
            b.Tube(Vector3.Zero, new Vector3(0f, 11f, 0f), 0.17f, 0.11f, sides, VilleMat.Concrete, caps: true);
            b.Box(new Vector3(-0.85f, 9.58f, -0.05f), new Vector3(0.85f, 9.7f, 0.05f), VilleMat.Galvanized);
            b.Box(new Vector3(-0.6f, 10.33f, -0.045f), new Vector3(0.6f, 10.43f, 0.045f), VilleMat.Galvanized);
            b.Bar(new Vector3(0.1f, 9.2f, 0f), new Vector3(0.7f, 9.6f, 0f), 0.02f, VilleMat.Galvanized);
            b.Bar(new Vector3(-0.1f, 9.2f, 0f), new Vector3(-0.7f, 9.6f, 0f), 0.02f, VilleMat.Galvanized);

            // Bande de fixation des câbles de télécommunication.
            b.Tube(new Vector3(0f, 7.1f, 0f), new Vector3(0f, 7.35f, 0f), 0.15f, 0.15f, sides, VilleMat.Galvanized);
            if (near)
            {
                // Feuillards d'anciennes plaques, et une gaine qui descend du réseau jusqu'au trottoir.
                foreach (var (y, high) in new[] { (1.72f, 0.02f), (2.06f, 0.02f), (3.4f, 0.035f), (5.2f, 0.035f) })
                {
                    b.Tube(new Vector3(0f, y, 0f), new Vector3(0f, y + high, 0f), 0.1725f - (0.0055f * y), 0.1725f - (0.0055f * y), sides, VilleMat.Galvanized);
                }

                b.Tube(new Vector3(0.06f, 0f, -0.185f), new Vector3(0.05f, 7.1f, -0.15f), 0.024f, 0.024f, 8, VilleMat.Galvanized);
                foreach (var (across, y) in new[] { (0.7f, 9.7f), (0.35f, 9.7f), (-0.7f, 9.7f), (0.5f, 10.43f), (-0.5f, 10.43f) })
                {
                    b.Tube(new Vector3(across, y, 0f), new Vector3(across, y + 0.12f, 0f), 0.035f, 0.03f, 8, VilleMat.Plastic, caps: true);
                }

                // Échelons, de part et d'autre, à partir de 2,2 m (hors de portée des passants).
                for (var k = 0; k < 15; k++)
                {
                    var y = 2.2f + (k * 0.45f);
                    var r = 0.17f - (0.06f * y / 11f);
                    var dir = k % 2 == 0 ? Vector3.UnitZ : -Vector3.UnitZ;
                    b.Bar(new Vector3(0f, y, 0f) + (dir * r * 0.8f), new Vector3(0f, y, 0f) + (dir * (r + 0.2f)), 0.011f, VilleMat.Galvanized);
                }
            }

            if (transformer)
            {
                b.Tube(new Vector3(-0.42f, 7.75f, 0f), new Vector3(-0.42f, 8.75f, 0f), 0.24f, 0.24f, near ? 16 : 8, VilleMat.Galvanized, caps: true);
                b.Box(new Vector3(-0.22f, 7.9f, -0.06f), new Vector3(-0.08f, 8.0f, 0.06f), VilleMat.Galvanized);
                b.Box(new Vector3(-0.22f, 8.5f, -0.06f), new Vector3(-0.08f, 8.6f, 0.06f), VilleMat.Galvanized);
                if (near)
                {
                    b.Tube(new Vector3(-0.42f, 8.75f, 0.1f), new Vector3(-0.42f, 8.95f, 0.1f), 0.03f, 0.025f, 8, VilleMat.Plastic, caps: true);
                    b.Tube(new Vector3(-0.42f, 8.75f, -0.1f), new Vector3(-0.42f, 8.95f, -0.1f), 0.03f, 0.025f, 8, VilleMat.Plastic, caps: true);
                    b.Bar(new Vector3(-0.42f, 8.95f, 0.1f), new Vector3(0.35f, 9.7f, 0f), 0.006f, VilleMat.Void);
                    b.Bar(new Vector3(-0.42f, 8.95f, -0.1f), new Vector3(-0.7f, 9.7f, 0f), 0.006f, VilleMat.Void);
                }
            }
        }

        // Lampadaire, pied à l'origine : X vers la chaussée. Mât effilé, crosse, lanterne plate et sa vasque allumée (Color = lumière).
        // Le mât et la lanterne sont peints de Trim ; la tête est 6,25 m au-dessus du pied, 1,4 m au-dessus de la chaussée.
        private static void LampMesh(VilleMeshBuilder b, bool near)
        {
            var sides = near ? 12 : 6;
            b.Tube(Vector3.Zero, new Vector3(0f, 0.55f, 0f), 0.15f, 0.12f, sides, VilleMat.Trim, caps: true);
            b.Tube(new Vector3(0f, 0.55f, 0f), new Vector3(0f, 5.85f, 0f), 0.085f, 0.058f, sides, VilleMat.Trim);
            if (near)
            {
                b.Tube(new Vector3(0f, 0.5f, 0f), new Vector3(0f, 0.6f, 0f), 0.128f, 0.1f, sides, VilleMat.Trim, caps: true);

                // Platine et ses boulons, portes de visite avec leur serrure, colliers d'anciens panneaux avec leur vis.
                b.Tube(Vector3.Zero, new Vector3(0f, 0.028f, 0f), 0.2f, 0.196f, 16, VilleMat.Trim, caps: true);
                for (var k = 0; k < 4; k++)
                {
                    var a = (MathF.PI / 4f) + (MathF.PI / 2f * k);
                    var at = new Vector3(MathF.Cos(a) * 0.173f, 0.028f, MathF.Sin(a) * 0.173f);
                    b.Tube(at, at + new Vector3(0f, 0.032f, 0f), 0.013f, 0.013f, 6, VilleMat.Galvanized, caps: true);
                }

                static float Mast(float y) => 0.085f - (0.027f * (y - 0.55f) / 5.3f);
                foreach (var s in new[] { -1f, 1f })
                {
                    b.Box(new Vector3(-0.052f, 0.13f, s > 0f ? 0.09f : -0.147f), new Vector3(0.052f, 0.45f, s > 0f ? 0.147f : -0.09f), VilleMat.Trim, s > 0f ? BoxOmit.Back : BoxOmit.Front);
                    b.Tube(new Vector3(0.034f, 0.3f, s * 0.147f), new Vector3(0.034f, 0.3f, s * 0.152f), 0.009f, 0.009f, 8, VilleMat.Galvanized, caps: true);
                    foreach (var y in new[] { 2.08f, 2.62f })
                    {
                        b.Box(new Vector3(-0.014f, y + 0.002f, s > 0f ? Mast(y) : -Mast(y) - 0.026f), new Vector3(0.014f, y + 0.03f, s > 0f ? Mast(y) + 0.026f : -Mast(y)), VilleMat.Galvanized);
                    }
                }

                foreach (var y in new[] { 2.08f, 2.62f })
                {
                    b.Tube(new Vector3(0f, y, 0f), new Vector3(0f, y + 0.032f, 0f), Mast(y) + 0.004f, Mast(y) + 0.004f, sides, VilleMat.Galvanized);
                }

                // Un câble ajouté après coup, tenu par des attaches.
                var dir = new Vector3(-0.5f, 0f, 0.866f);
                b.Tube((dir * (Mast(0.6f) + 0.005f)) + new Vector3(0f, 0.58f, 0f), (dir * (Mast(3.9f) + 0.005f)) + new Vector3(0f, 3.9f, 0f), 0.0065f, 0.0065f, 5, VilleMat.Void);
                foreach (var y in new[] { 0.95f, 1.55f, 2.3f, 3.1f, 3.8f })
                {
                    b.Tube(new Vector3(0f, y, 0f), new Vector3(0f, y + 0.007f, 0f), Mast(y) + 0.009f, Mast(y) + 0.009f, sides, VilleMat.Void);
                }
            }

            var pieces = near ? 8 : 3;
            var previous = new Vector3(0f, 5.85f, 0f);
            for (var k = 1; k <= pieces; k++)
            {
                var t = k / (float)pieces;
                var p0 = new Vector3(0f, 5.85f, 0f);
                var p1 = new Vector3(0f, 6.5f, 0f);
                var p2 = new Vector3(1.12f, 6.36f, 0f);
                var next = (p0 * (1f - t) * (1f - t)) + (p1 * 2f * t * (1f - t)) + (p2 * t * t);
                b.Tube(previous, next, 0.05f, 0.045f, near ? 8 : 4, VilleMat.Trim);
                previous = next;
            }

            // Lanterne : capot en pente, vasque plate dessous.
            b.Box(new Vector3(1.04f, 6.2f, -0.19f), new Vector3(1.78f, 6.3f, 0.19f), VilleMat.Trim);
            b.Quad(new Vector3(1.04f, 6.3f, 0.19f), new Vector3(1.78f, 6.3f, 0.19f), new Vector3(1.7f, 6.37f, 0f), new Vector3(1.1f, 6.38f, 0f), Vector3.Normalize(new Vector3(0f, 1f, 0.9f)), VilleMat.Trim);
            b.Quad(new Vector3(1.78f, 6.3f, -0.19f), new Vector3(1.04f, 6.3f, -0.19f), new Vector3(1.1f, 6.38f, 0f), new Vector3(1.7f, 6.37f, 0f), Vector3.Normalize(new Vector3(0f, 1f, -0.9f)), VilleMat.Trim);
            b.Quad(new Vector3(1.1f, 6.195f, -0.14f), new Vector3(1.72f, 6.195f, -0.14f), new Vector3(1.72f, 6.195f, 0.14f), new Vector3(1.1f, 6.195f, 0.14f), -Vector3.UnitY, VilleMat.Emissive);
        }

        // Plaque d'égout de 66 cm, posée dans son cadre, motif en relief de près.
        private static void ManholeMesh(VilleMeshBuilder b, bool near)
        {
            var sides = near ? 28 : 12;
            b.Tube(new Vector3(0f, 0.002f, 0f), new Vector3(0f, 0.01f, 0f), 0.36f, 0.36f, sides, VilleMat.Own);
            b.Disc(new Vector3(0f, 0.01f, 0f), Vector3.UnitY, 0.36f, sides, VilleMat.Own);
            if (!near)
            {
                return;
            }

            b.Ring(new Vector3(0f, 0.013f, 0f), Vector3.UnitY, 0.3f, 0.015f, sides, VilleMat.Own);
            b.Ring(new Vector3(0f, 0.013f, 0f), Vector3.UnitY, 0.17f, 0.012f, 20, VilleMat.Own);
            for (var k = 0; k < 8; k++)
            {
                var a = MathF.Tau * k / 8f;
                var d = new Vector3(MathF.Cos(a), 0f, MathF.Sin(a));
                var n = new Vector3(-d.Z, 0f, d.X) * 0.012f;
                b.Box(Vector3.Min((d * 0.18f) - n, (d * 0.29f) + n) + new Vector3(0f, 0.01f, 0f), Vector3.Max((d * 0.18f) - n, (d * 0.29f) + n) + new Vector3(0f, 0.014f, 0f), VilleMat.Own, BoxOmit.Bottom);
            }
        }

        // Avaloir contre la bordure : grille de 90 x 36 cm sur un trou noir. X vers la chaussée, z le long du caniveau.
        private static void DrainMesh(VilleMeshBuilder b, bool near)
        {
            b.Quad(new Vector3(-0.18f, 0.001f, -0.45f), new Vector3(0.18f, 0.001f, -0.45f), new Vector3(0.18f, 0.001f, 0.45f), new Vector3(-0.18f, 0.001f, 0.45f), Vector3.UnitY, VilleMat.Void);
            b.Box(new Vector3(-0.2f, 0f, -0.47f), new Vector3(0.2f, 0.008f, -0.43f), VilleMat.Own, BoxOmit.Bottom);
            b.Box(new Vector3(-0.2f, 0f, 0.43f), new Vector3(0.2f, 0.008f, 0.47f), VilleMat.Own, BoxOmit.Bottom);
            b.Box(new Vector3(-0.2f, 0f, -0.43f), new Vector3(-0.16f, 0.008f, 0.43f), VilleMat.Own, BoxOmit.Bottom);
            b.Box(new Vector3(0.16f, 0f, -0.43f), new Vector3(0.2f, 0.008f, 0.43f), VilleMat.Own, BoxOmit.Bottom);
            var bars = near ? 11 : 4;
            for (var k = 1; k < bars; k++)
            {
                var z = -0.43f + (0.86f * k / bars);
                b.Box(new Vector3(-0.16f, 0f, z - 0.012f), new Vector3(0.16f, 0.008f, z + 0.012f), VilleMat.Own, BoxOmit.Bottom | BoxOmit.Sides);
            }
        }

        // Regard carré du trottoir, 60 cm.
        private static void CoverMesh(VilleMeshBuilder b)
        {
            b.Box(new Vector3(-0.3f, 0f, -0.3f), new Vector3(0.3f, 0.006f, 0.3f), VilleMat.Own, BoxOmit.Bottom);
            for (var k = -4; k <= 4; k++)
            {
                b.Box(new Vector3(-0.27f, 0.006f, (k * 0.06f) - 0.008f), new Vector3(0.27f, 0.009f, (k * 0.06f) + 0.008f), VilleMat.Own, BoxOmit.Bottom | BoxOmit.Sides);
            }
        }

        // Poteau de panneau, pied à l'origine : fourreau, tube coiffé, deux colliers et leurs vis derrière le panneau.
        private static void SignPostMesh(VilleMeshBuilder b, bool near)
        {
            b.Tube(Vector3.Zero, new Vector3(0f, 2.75f, 0f), 0.03f, 0.03f, near ? 12 : 4, VilleMat.Own, caps: true);
            if (!near)
            {
                return;
            }

            b.Tube(Vector3.Zero, new Vector3(0f, 0.22f, 0f), 0.038f, 0.038f, 12, VilleMat.Own);
            b.Tube(new Vector3(0f, 0.22f, 0f), new Vector3(0f, 0.226f, 0f), 0.038f, 0.03f, 12, VilleMat.Own);
            b.Tube(new Vector3(0f, 2.75f, 0f), new Vector3(0f, 2.775f, 0f), 0.033f, 0.02f, 12, VilleMat.Void, caps: true);
            foreach (var y in new[] { 2.28f, 2.6f })
            {
                b.Tube(new Vector3(0f, y, 0f), new Vector3(0f, y + 0.03f, 0f), 0.034f, 0.034f, 12, VilleMat.Own);
                b.Box(new Vector3(-0.055f, y + 0.004f, -0.01f), new Vector3(0.055f, y + 0.026f, 0.01f), VilleMat.Own);
            }
        }

        // Mât d'un feu, pied à l'origine, Z vers ce que le feu regarde : platine, tube, coffret de commande et sa porte, gaine, colliers.
        private static void MastMesh(VilleMeshBuilder b, bool near)
        {
            b.Tube(Vector3.Zero, new Vector3(0f, 3.3f, 0f), 0.05f, 0.05f, near ? 14 : 5, VilleMat.Own, caps: true);
            b.Box(new Vector3(-0.12f, 1.15f, -0.21f), new Vector3(0.12f, 1.55f, -0.05f), VilleMat.Trim);
            if (!near)
            {
                return;
            }

            b.Tube(Vector3.Zero, new Vector3(0f, 0.02f, 0f), 0.13f, 0.128f, 14, VilleMat.Own, caps: true);
            b.Tube(new Vector3(0f, 0.02f, 0f), new Vector3(0f, 0.14f, 0f), 0.066f, 0.052f, 14, VilleMat.Own);
            for (var k = 0; k < 4; k++)
            {
                var a = (MathF.PI / 4f) + (MathF.PI / 2f * k);
                var at = new Vector3(MathF.Cos(a) * 0.1f, 0.02f, MathF.Sin(a) * 0.1f);
                b.Tube(at, at + new Vector3(0f, 0.03f, 0f), 0.011f, 0.011f, 6, VilleMat.Own, caps: true);
            }

            // Coffret : un toit qui déborde, une porte, sa serrure, et la gaine qui en descend.
            b.Box(new Vector3(-0.135f, 1.55f, -0.225f), new Vector3(0.135f, 1.565f, -0.045f), VilleMat.Trim);
            foreach (var s in new[] { -1f, 1f })
            {
                b.Box(new Vector3(s > 0f ? 0.12f : -0.124f, 1.17f, -0.195f), new Vector3(s > 0f ? 0.124f : -0.12f, 1.53f, -0.065f), VilleMat.Trim);
                b.Box(new Vector3(-0.07f, s > 0f ? 1.45f : 1.2f, -0.07f), new Vector3(0.07f, s > 0f ? 1.48f : 1.23f, 0.056f), VilleMat.Own);
            }

            b.Tube(new Vector3(0.06f, 0.02f, -0.13f), new Vector3(0.06f, 1.15f, -0.13f), 0.016f, 0.016f, 8, VilleMat.Own);
            foreach (var y in new[] { 2.02f, 2.5f })
            {
                b.Tube(new Vector3(0f, y, 0f), new Vector3(0f, y + 0.035f, 0f), 0.054f, 0.054f, 14, VilleMat.Own);
            }
        }

        private static void BollardMesh(VilleMeshBuilder b, int sides)
        {
            b.Tube(Vector3.Zero, new Vector3(0f, 0.88f, 0f), 0.075f, 0.065f, sides, VilleMat.Own);
            b.Tube(new Vector3(0f, 0.88f, 0f), new Vector3(0f, 0.95f, 0f), 0.065f, 0.02f, sides, VilleMat.Own);
            b.Tube(new Vector3(0f, 0.7f, 0f), new Vector3(0f, 0.76f, 0f), 0.077f, 0.075f, sides, VilleMat.Plastic);
        }

        // Tête de feu : caisson, trois visières ; les disques sont posés à part (allumé ou non).
        private static void SignalMesh(VilleMeshBuilder b)
        {
            b.Box(new Vector3(-0.17f, 0.05f, -0.12f), new Vector3(0.17f, 0.95f, 0.12f), VilleMat.Trim);
            for (var k = 0; k < 3; k++)
            {
                var y = 0.7f - (k * 0.28f);
                b.Box(new Vector3(-0.13f, y + 0.11f, 0.12f), new Vector3(0.13f, y + 0.13f, 0.32f), VilleMat.Trim);
                b.Box(new Vector3(-0.13f, y - 0.06f, 0.12f), new Vector3(-0.115f, y + 0.12f, 0.28f), VilleMat.Trim);
                b.Box(new Vector3(0.115f, y - 0.06f, 0.12f), new Vector3(0.13f, y + 0.12f, 0.28f), VilleMat.Trim);
            }
        }
    }
}

/// <summary>Sorte d'une pièce au sol.</summary>
internal enum VilleGroundKind
{
    /// <summary>Plaque d'égout de 66 cm, sur la chaussée.</summary>
    Manhole,

    /// <summary>Grille d'avaloir de 90 × 36 cm, contre la bordure (le long de z).</summary>
    Drain,

    /// <summary>Regard carré du trottoir.</summary>
    Cover,
}

/// <summary>Une pièce au sol : place (milieu, sur la surface), côté de la rue (avaloirs et regards), rotation (plaques).</summary>
internal readonly record struct VilleGroundPiece(VilleGroundKind Kind, Vector3 At, float Side, float Turn);
