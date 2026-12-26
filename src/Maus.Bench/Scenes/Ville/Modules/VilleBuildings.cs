using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Gabarit d'un immeuble : il décide de la matière, des fenêtres, de ce qui sort de la façade et de ce qu'il y a sur le toit.</summary>
internal enum VilleBuildingStyle
{
    /// <summary>Immeuble de rapport en brique : fenêtres à guillotine, linteaux de pierre, escalier de secours, corniche, réservoir d'eau.</summary>
    Tenement,

    /// <summary>Enduit clair : portes-fenêtres et garde-corps de fer, bandeaux, toit à la Mansart quand l'immeuble est bas.</summary>
    Stucco,

    /// <summary>Béton des années soixante-dix : coulissants, balcons, climatiseurs.</summary>
    Modern,

    /// <summary>Façade carrelée : grandes baies, climatiseurs au mur, toit technique.</summary>
    Tiled,
}

/// <summary>Ce qui couvre encore un mur : mêmes numéros que WALL_COAT_ dans ville_walls.hlsli.</summary>
internal enum VilleWallCoat
{
    None = 0,

    /// <summary>Rez-de-chaussée peint, jusqu'au bandeau des boutiques.</summary>
    Ground = 1,

    /// <summary>Vieil enduit sur les briques, tombé par plaques.</summary>
    Render = 2,

    /// <summary>Façade peinte en entier.</summary>
    Paint = 3,
}

/// <summary>
/// De quoi est fait le mur d'un immeuble et ce qui lui est arrivé : la matière, la photo (ou le coffrage, ou le format des carreaux), celle
/// des morceaux rapportés, ce qui le couvre encore, son âge. Choisie ici, une fois, pour que deux voisins ne se ressemblent jamais ; le shader
/// la relit dans Trim.a (WallReadRecipe, ville_walls.hlsli).
/// </summary>
/// <param name="Skin">0 à 4 : photo des briques, coffrage du béton ; 0 à 2 : enduit ; 0 à 7 : format des carreaux.</param>
/// <param name="Other">Photo des briques rapportées, ou dessin du carrelage.</param>
/// <param name="Paint">Peinture (WallPaints du shader), 0 à 7.</param>
/// <param name="Wear">1 presque sain, 7 en ruine. Jamais 0 : c'est lui qui dit au shader qu'il y a une recette.</param>
internal readonly record struct VilleWallRecipe(float Material, int Skin, int Other, VilleWallCoat Coat, int Paint, int Wear, Vector3 Tint)
{
    /// <summary>Descente d'eau à la fin de la façade (sinon au début) : l'eau et la mousse la suivent.</summary>
    public bool PipeAtEnd { get; init; }

    /// <summary>Restes d'affiches au rez-de-chaussée.</summary>
    public bool Posters { get; init; }

    /// <summary>Pied du mur refait au ciment.</summary>
    public bool Base { get; init; }

    /// <summary>Façade d'une rue transversale : son mur regarde z.</summary>
    public bool FacesZ { get; init; }

    /// <summary>
    /// La recette et la saleté en un seul nombre : dix-huit bits entiers, puis la saleté en soixante-quatrièmes. Un nombre à virgule simple
    /// n'en perd rien.
    /// </summary>
    public float Code(float dirt)
    {
        var bits = Skin | (Other << 3) | ((int)Coat << 6) | (Wear << 8) | (Paint << 11)
            | (PipeAtEnd ? 1 << 14 : 0) | (Posters ? 1 << 15 : 0) | (Base ? 1 << 16 : 0) | (FacesZ ? 1 << 17 : 0);
        return bits + (MathF.Floor(Math.Clamp(dirt, 0f, 0.999f) * 64f) / 64f);
    }

    /// <summary>Vrai si les deux murs se liraient comme le même : même matière et même photo.</summary>
    public bool SameWall(VilleWallRecipe other) => Material == other.Material && Skin == other.Skin;

    /// <summary>Vrai si l'œil ne sépare pas leurs teintes.</summary>
    public bool SameTint(VilleWallRecipe other) => (Tint - other.Tint).Length() < 0.06f;

    /// <summary>
    /// Vrai si ce mur peut suivre une rangée : ni la photo ni la teinte des trois derniers, un âge loin de celui du voisin, et nulle part dans la
    /// rangée un mur de même photo et de même teinte.
    /// </summary>
    public bool Follows(IReadOnlyList<VilleWallRecipe> row)
    {
        for (var i = 0; i < row.Count; i++)
        {
            var (skin, tint) = (SameWall(row[i]), SameTint(row[i]));
            if ((skin && tint) || (i >= row.Count - 3 && (skin || tint)))
            {
                return false;
            }
        }

        return row.Count == 0 || Math.Abs(row[^1].Wear - Wear) >= 2;
    }
}

/// <summary>Repère d'une façade : origine au pied du mur, à son début ; Along le long du mur, Out vers la rue, Along × haut = Out.</summary>
internal readonly record struct VilleFacadeFrame(Vector3 Origin, Vector3 Along, Vector3 Out)
{
    /// <summary>Façade tournée vers <paramref name="outward"/> : le sens de Along s'en déduit, sans symétrie.</summary>
    public static VilleFacadeFrame Facing(Vector3 origin, Vector3 outward) => new(origin, Vector3.Cross(Vector3.UnitY, outward), outward);

    /// <summary>Point du monde : u le long du mur, y en hauteur, d vers la rue (négatif : dans l'immeuble).</summary>
    public Vector3 At(float u, float y, float d) => Origin + (Along * u) + (Vector3.UnitY * y) + (Out * d);

    /// <summary>Pièce du catalogue posée au point (u, y, d), dans les axes de la façade, avec une échelle par axe.</summary>
    public VilleInstance Place(float u, float y, float d, Vector3 scale, Vector4 color, Vector4 trim, Vector4 parameters) =>
        VilleInstance.Place(At(u, y, d), Along * scale.X, Vector3.UnitY * scale.Y, Out * scale.Z, color, trim, parameters);

    /// <summary>Boîte unité étirée de (u0, y0, d0) à (u1, y1, d1) ; chaque borne basse sous la haute.</summary>
    public VilleInstance Box(float u0, float u1, float y0, float y1, float d0, float d1, Vector4 color, Vector4 trim, Vector4 parameters) =>
        Place((u0 + u1) / 2f, (y0 + y1) / 2f, (d0 + d1) / 2f, new Vector3(u1 - u0, y1 - y0, d1 - d0), color, trim, parameters);

    /// <summary>Boîte du monde qui enveloppe une boîte de la façade.</summary>
    public (Vector3 Min, Vector3 Max) Bounds(float u0, float u1, float y0, float y1, float d0, float d1)
    {
        var a = At(u0, y0, d0);
        var b = At(u1, y1, d1);
        return (Vector3.Min(a, b), Vector3.Max(a, b));
    }
}

/// <summary>
/// Immeubles : façades à vrais renfoncements (piles et allèges autour de chaque baie), fenêtres avec leur pièce derrière, vitrines,
/// rideaux métalliques, portes, stores, corniches, balcons, escaliers de secours, climatiseurs, toits ; rues transversales et fond de ville.
/// Tout est tiré du plan commun, sans fichier repris : même ville à chaque lancement. Trois niveaux de détail par immeuble ; au loin,
/// la façade est une boîte peinte par le shader, avec les mêmes fenêtres allumées que de près.
/// </summary>
internal sealed class VilleBuildings : IVilleModule, IVilleOpaque, IVilleMirrored, IVilleShadowCaster, IVilleTraced
{
    /// <summary>Jusqu'où un immeuble garde ses pièces de près (mètres).</summary>
    public const float NearDistance = 48f;

    /// <summary>Jusqu'où il garde ses vraies baies ; au-delà, façade peinte.</summary>
    public const float MidDistance = 165f;

    /// <summary>Bas du premier étage de bureaux ou de logements au-dessus des boutiques : les rez-de-chaussée vont jusque-là.</summary>
    private const float ShopGlassBottom = 0.42f;

    /// <summary>Hauteur du linteau des vitrines.</summary>
    private const float ShopHead = 0.3f;

    /// <summary>Fond du renfoncement des portes et de la boîte basse : tout le rez-de-chaussée est en retrait de cette distance.</summary>
    private const float GroundRecess = 0.95f;

    /// <summary>Recul du volume d'un immeuble derrière les murs de la ruelle : plus que ses baies les plus profondes.</summary>
    internal const float AlleyInset = 0.35f;

    private static readonly Vector3[] FrameTones =
    [
        new(0.035f, 0.038f, 0.036f), new(0.55f, 0.54f, 0.5f), new(0.06f, 0.1f, 0.075f), new(0.16f, 0.06f, 0.04f), new(0.4f, 0.41f, 0.42f),
        new(0.09f, 0.08f, 0.07f), new(0.2f, 0.12f, 0.06f),
    ];

    private static readonly Vector3[] StuccoTints =
    [
        new(1f, 0.93f, 0.8f), new(0.98f, 0.76f, 0.5f), new(0.84f, 0.82f, 0.78f), new(0.92f, 0.66f, 0.56f), new(0.68f, 0.76f, 0.72f), new(0.62f, 0.7f, 0.8f),
        new(0.78f, 0.6f, 0.42f),
    ];

    private static readonly Vector3[] TileTints =
    [
        new(0.62f, 0.6f, 0.55f), new(0.34f, 0.42f, 0.38f), new(0.68f, 0.63f, 0.52f), new(0.24f, 0.14f, 0.095f), new(0.5f, 0.53f, 0.6f), new(0.36f, 0.33f, 0.3f),
        new(0.3f, 0.11f, 0.075f), new(0.12f, 0.17f, 0.22f), new(0.46f, 0.32f, 0.2f),
    ];

    /// <summary>Cuisson des briques et teinte du ciment : multiplient la photo.</summary>
    private static readonly Vector3[] BrickTints =
    [
        new(1f, 1f, 1f), new(0.74f, 0.72f, 0.72f), new(1.08f, 0.98f, 0.86f), new(0.86f, 0.8f, 0.78f), new(0.6f, 0.56f, 0.55f),
    ];

    private static readonly Vector3[] ConcreteTints =
    [
        new(1f, 1f, 1f), new(0.86f, 0.92f, 1f), new(1.08f, 0.99f, 0.84f), new(0.7f, 0.69f, 0.66f), new(1.16f, 1.14f, 1.08f), new(0.84f, 0.76f, 0.66f),
    ];

    private static readonly Vector3[] Paints =
    [
        new(0.05f, 0.09f, 0.07f), new(0.03f, 0.03f, 0.035f), new(0.18f, 0.05f, 0.04f), new(0.06f, 0.07f, 0.12f), new(0.22f, 0.14f, 0.07f), new(0.3f, 0.3f, 0.28f),
    ];

    private static readonly Vector3[] Fabrics =
    [
        new(0.32f, 0.05f, 0.04f), new(0.05f, 0.18f, 0.1f), new(0.04f, 0.06f, 0.14f), new(0.42f, 0.4f, 0.36f), new(0.4f, 0.28f, 0.1f), new(0.25f, 0.25f, 0.24f),
    ];

    private VilleKitBatch? _kit;
    private VilleAlleyBacking? _backing;
    private VilleKitPipelines? _pipelines;
    private VilleMaterialBank? _bank;

    public string Name => "immeubles";

    public IEnumerable<VilleKitBatch> TracedBatches => _kit is null ? [] : [_kit];

    /// <summary>Nombre d'immeubles détaillés (rue et rues transversales), pour les tests et les notes.</summary>
    public int BuildingCount { get; private set; }

    public void Load(VilleLoad load)
    {
        _bank = VilleMaterialBank.Acquire(load);
        _pipelines = new VilleKitPipelines(load, "Ville : immeubles", "ville_buildings.hlsl");
        _kit = Build(load.Layout, load.Light, out var count, out _);
        _kit.Build(load.Device, "Ville : immeubles");
        _backing = new VilleAlleyBacking(load);
        BuildingCount = count;
    }

    /// <summary>Toute la géométrie des immeubles, sans la carte : la même à chaque appel (vérifié par un test).</summary>
    internal static VilleKitBatch Build(VilleLayout layout, bool light, out int buildings, out VilleBuildingParts parts)
    {
        var kit = new VilleKitBatch(light ? NearDistance * 0.6f : NearDistance, light ? MidDistance * 0.7f : MidDistance);
        parts = new VilleBuildingParts(kit, light);
        var city = new Builder(kit, parts, layout, light);
        city.StreetLots();
        city.CrossStreets();
        city.Skyline();
        city.Volumes();
        buildings = city.Count;
        return kit;
    }

    /// <summary>Les murs choisis le long de la rue, dans l'ordre : (côté, début, fin, recette).</summary>
    internal static IReadOnlyList<(float Side, float ZMin, float ZMax, VilleWallRecipe Wall)> StreetWalls(VilleLayout layout)
    {
        var kit = new VilleKitBatch(NearDistance, MidDistance);
        var city = new Builder(kit, new VilleBuildingParts(kit, true), layout, true);
        city.StreetLots();
        return city.Walls;
    }

    /// <summary>Les murs de chaque rangée, dans l'ordre où elle est bâtie : les deux côtés de la rue, puis les rues transversales.</summary>
    internal static IReadOnlyList<IReadOnlyList<VilleWallRecipe>> WallRows(VilleLayout layout)
    {
        var kit = new VilleKitBatch(NearDistance, MidDistance);
        var city = new Builder(kit, new VilleBuildingParts(kit, true), layout, true);
        city.StreetLots();
        city.CrossStreets();
        return city.Rows;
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
        _backing?.Dispose();
        _bank?.Dispose();
    }

    private void Draw(VilleFrame frame, IPipeline pipeline, in FrameConstants camera, VilleKitView view)
    {
        // Depuis la ruelle, ses murs cachent toute la rue.
        if (VilleAlley.HidesStreet(camera.CameraPos, camera.ViewProjNoJitter))
        {
            return;
        }

        _backing!.Draw(frame, camera, view);
        var cmd = frame.Commands;
        cmd.SetPipeline(pipeline);
        frame.SetModuleConstants();
        _bank!.Bind(cmd);
        _kit!.Draw(frame, camera, view);
    }

    /// <summary>Une vitrine du rez-de-chaussée, en mètres le long de la façade.</summary>
    private readonly record struct ShopFront(float U0, float U1, bool Open, int Kind, Vector3 Light, int Seed);

    /// <summary>Un immeuble à bâtir : sa façade, ses dimensions, ses boutiques.</summary>
    /// <param name="FlankStart">Le flanc du début (u = 0) se voit : il reçoit des fenêtres.</param>
    /// <param name="FlankEnd">Le flanc de la fin (u = Width) se voit.</param>
    /// <param name="Neighbours">Les murs déjà bâtis de la même rangée, dans l'ordre de la rue ; celui-ci s'y ajoute.</param>
    /// <param name="AlleyStart">Le flanc du début borde la ruelle, dont le mur a ses baies : le volume de l'immeuble recule derrière elles.</param>
    /// <param name="AlleyEnd">Le flanc de la fin borde la ruelle.</param>
    private sealed record Plot(VilleFacadeFrame Frame, float Width, float Depth, float Height, int Seed, ShopFront[] Shops,
        List<VilleWallRecipe> Neighbours, bool FlankStart = false, bool FlankEnd = false, bool AlleyStart = false, bool AlleyEnd = false);

    /// <summary>Le fabricant : une passe sur le plan, tout tiré d'un hasard propre à chaque parcelle.</summary>
    private sealed class Builder(VilleKitBatch kit, VilleBuildingParts parts, VilleLayout layout, bool light)
    {
        private readonly List<(Vector3 Min, Vector3 Max)> _signs = [.. layout.Signs.Select(s => (s.Center - s.HalfExtents(0.3f) - new Vector3(0.15f), s.Center + s.HalfExtents(0.3f) + new Vector3(0.15f)))];

        // Volumes pleins des immeubles (Volumes les pose en dernier).
        private readonly List<(int Group, VilleInstance Box)> _volumes = [];

        public int Count { get; private set; }

        /// <summary>Murs choisis, dans l'ordre de la rue : (côté, début, fin, recette). Pour les tests.</summary>
        public List<(float Side, float ZMin, float ZMax, VilleWallRecipe Wall)> Walls { get; } = [];

        /// <summary>Les mêmes par rangée, rues transversales comprises, chacune dans l'ordre où elle est bâtie. Pour les tests.</summary>
        public List<List<VilleWallRecipe>> Rows { get; } = [];

        /// <summary>
        /// Le volume de chaque immeuble, en retrait derrière ses baies. Sa sorte est la dernière créée, donc la dernière dessinée : la façade et les
        /// voisins le cachent déjà, la carte n'en calcule la matière que là où il se voit (flancs, toits).
        /// </summary>
        public void Volumes()
        {
            var kind = kit.Kind(parts.UnitBox, parts.UnitBox, -1, casts: true);
            foreach (var (group, box) in _volumes)
            {
                kit.Add(kind, group, box);
            }
        }

        /// <summary>Les parcelles du plan commun, des deux côtés de la rue.</summary>
        public void StreetLots()
        {
            var rows = new Dictionary<float, List<VilleWallRecipe>>();
            for (var i = 0; i < layout.Lots.Count; i++)
            {
                var lot = layout.Lots[i];
                if (!rows.TryGetValue(lot.Side, out var row))
                {
                    rows[lot.Side] = row = [];
                    Rows.Add(row);
                }

                var outward = new Vector3(-lot.Side, 0f, 0f);
                var origin = new Vector3(lot.Side * VilleLayout.FacadeX, 0f, lot.Side > 0f ? lot.ZMin : lot.ZMax);
                var frame = VilleFacadeFrame.Facing(origin, outward);
                var shops = layout.Shops.Where(s => s.Lot == i).Select(s =>
                {
                    var a = Vector3.Dot(s.Center - origin, frame.Along);
                    return new ShopFront(a - (s.Size.X / 2f), a + (s.Size.X / 2f), s.Open, s.Kind, s.Color, s.Seed);
                }).OrderBy(s => s.U0).ToArray();
                var width = lot.ZMax - lot.ZMin;

                // Flanc d'un immeuble d'angle, vu depuis la rue transversale ou le bout de la rue : il a ses fenêtres.
                bool Free(float end)
                {
                    var z = lot.Side > 0f ? lot.ZMin + end : lot.ZMax - end;
                    var alone = !layout.Lots.Any(o => o.Side == lot.Side && o != lot && (MathF.Abs(o.ZMin - z) < 0.2f || MathF.Abs(o.ZMax - z) < 0.2f));
                    var alley = lot.Side > 0f && z > VilleAlley.ZMin - 1f && z < VilleAlley.ZMax + 1f;
                    return alone && !alley;
                }

                var alleyStart = lot.Side > 0f && MathF.Abs(lot.ZMin - VilleAlley.ZMax) < 0.2f;
                var alleyEnd = lot.Side > 0f && MathF.Abs(lot.ZMax - VilleAlley.ZMin) < 0.2f;
                Building(new Plot(frame, width, lot.Depth, lot.Height, lot.Seed, shops, row, Free(0f), Free(width), alleyStart, alleyEnd));
                Walls.Add((lot.Side, lot.ZMin, lot.ZMax, row[^1]));
            }
        }

        /// <summary>Immeubles des deux rues transversales, de part et d'autre, jusqu'à 110 m de l'axe.</summary>
        public void CrossStreets()
        {
            foreach (var c in VilleLayout.CrossStreets)
            {
                foreach (var face in new[] { -1f, 1f })
                {
                    // face = -1 : rangée côté z petit, façades tournées vers z croissant.
                    var facadeZ = c + (face * VilleLayout.CrossStreetWidth / 2f);
                    foreach (var side in new[] { -1f, 1f })
                    {
                        var corner = layout.Lots.Where(l => l.Side == side && (face < 0f ? MathF.Abs(l.ZMax - facadeZ) < 0.2f : MathF.Abs(l.ZMin - facadeZ) < 0.2f)).ToArray();
                        var start = VilleLayout.FacadeX + (corner.Length > 0 ? corner[0].Depth : 16f);
                        var random = new Random((int)(Mix((uint)c, (uint)(face + 2f), (uint)(side + 2f), 20261103u) & 0x7FFFFFFF));
                        var x = start;
                        var row = new List<VilleWallRecipe>();
                        Rows.Add(row);
                        while (x < 110f)
                        {
                            var width = 8f + (10f * random.NextSingle());
                            var depth = 12f + (8f * random.NextSingle());
                            var height = 11f + (34f * MathF.Pow(random.NextSingle(), 1.4f));
                            var outward = new Vector3(0f, 0f, -face);
                            var x0 = side * x;
                            var x1 = side * (x + width);
                            var frame = VilleFacadeFrame.Facing(new Vector3(0f, 0f, facadeZ), outward);
                            var u0 = Vector3.Dot(new Vector3(x0, 0f, facadeZ), frame.Along);
                            var u1 = Vector3.Dot(new Vector3(x1, 0f, facadeZ), frame.Along);
                            frame = frame with { Origin = new Vector3(0f, 0f, facadeZ) + (frame.Along * MathF.Min(u0, u1)) };
                            var seed = random.Next() & VilleLayout.SeedMask;
                            Building(new Plot(frame, width, depth, height, seed, Shops(width, new Random(seed ^ 0x5A17)), row));
                            x += width;
                        }
                    }
                }
            }
        }

        /// <summary>Fond de ville : la rue qui continue dans la brume, et des tours plus loin, peintes, sans détail.</summary>
        public void Skyline()
        {
            var random = new Random(20261104);
            var group = -1;
            var groupZ = float.NaN;

            // La rue au-delà de son bout : deux rangs de façades peintes.
            foreach (var side in new[] { -1f, 1f })
            {
                var z = VilleLayout.StreetEnd;
                while (z < 900f)
                {
                    var width = 9f + (12f * random.NextSingle());
                    var height = 14f + (40f * MathF.Pow(random.NextSingle(), 1.3f));
                    var depth = 16f;
                    if (float.IsNaN(groupZ) || MathF.Abs(z - groupZ) > 90f)
                    {
                        groupZ = z;
                        group = kit.Group(new Vector3(side > 0f ? 7f : -30f, 0f, z - 1f), new Vector3(side > 0f ? 30f : -7f, 60f, z + 120f));
                    }

                    var frame = VilleFacadeFrame.Facing(new Vector3(side * VilleLayout.FacadeX, 0f, side > 0f ? z : z + width), new Vector3(-side, 0f, 0f));
                    PaintedBox(group, frame, width, depth, height, random.Next() & VilleLayout.SeedMask, random, 2.6f + random.NextSingle(), true);
                    z += width;
                }

                groupZ = float.NaN;
            }

            // Tours, plus hautes et plus rares en s'éloignant : elles dépassent des toits de la rue.
            var count = light ? 90 : 220;
            var towers = 0;
            var guard = 0;
            var tiles = new Dictionary<(int, int), int>();
            while (towers < count && guard++ < count * 20)
            {
                var side = random.NextSingle() < 0.5f ? -1f : 1f;
                var away = 36f + (380f * MathF.Pow(random.NextSingle(), 1.5f));
                var z = -150f + (1150f * random.NextSingle());
                var width = 14f + (26f * random.NextSingle());
                var depth = 14f + (22f * random.NextSingle());
                var near = away < 130f && VilleLayout.CrossStreets.Any(c => MathF.Abs(z - c) < 40f);
                if (near || (away < 60f && z > VilleLayout.StreetEnd - 20f))
                {
                    continue;
                }

                var height = 24f + (away * 0.12f) + (90f * MathF.Pow(random.NextSingle(), 2.2f));
                var x = side * (away + (width / 2f));
                var key = ((int)MathF.Floor(x / 120f), (int)MathF.Floor(z / 120f));
                if (!tiles.TryGetValue(key, out var tile))
                {
                    tile = kit.Group(new Vector3(key.Item1 * 120f, 0f, key.Item2 * 120f) - new Vector3(30f, 0f, 30f), new Vector3((key.Item1 + 1) * 120f, 220f, (key.Item2 + 1) * 120f) + new Vector3(30f, 0f, 30f));
                    tiles[key] = tile;
                }

                var frame = VilleFacadeFrame.Facing(new Vector3(x - (side * width / 2f), 0f, z - (side * depth / 2f)), new Vector3(-side, 0f, 0f));
                var seed = random.Next() & VilleLayout.SeedMask;
                PaintedBox(tile, frame, depth, width, height, seed, random, 3.1f + (0.6f * random.NextSingle()), false);

                // Feu de balisage rouge en haut des plus hautes.
                if (height > 75f)
                {
                    var top = new Vector3(x, height + 0.4f, z);
                    kit.Add(parts.Far, tile, VilleInstance.Place(top, Vector3.UnitX * 0.35f, Vector3.UnitY * 0.35f, Vector3.UnitZ * 0.35f, new Vector4(9f, 0.25f, 0.12f, 0f), default, new Vector4(seed, VilleMat.Emissive, 0f, 0f)));
                }

                towers++;
            }
        }

        // Boîte peinte : toutes ses faces verticales ont des fenêtres du shader, rien d'autre. frame : l'une de ses faces.
        private void PaintedBox(int group, VilleFacadeFrame frame, float width, float depth, float height, int seed, Random random, float floor, bool shops)
        {
            var modern = random.NextSingle() < 0.6f;
            var material = modern ? (random.NextSingle() < 0.5f ? VilleMat.Concrete : VilleMat.Tile) : VilleMat.Brick;
            var tint = material == VilleMat.Tile ? TileTints[random.Next(TileTints.Length)] : Vector3.One;
            var pitch = modern ? 3f + (1.4f * random.NextSingle()) : 2.4f + (0.7f * random.NextSingle());
            var w = VilleBuildingParts.SnapWindow(pitch * (modern ? 0.62f : 0.45f));
            var h = VilleBuildingParts.SnapWindow(floor * (modern ? 0.5f : 0.56f));
            var ground = shops ? 4.2f : floor + 1f;
            var dirt = 0.2f + (0.6f * random.NextSingle());
            var box = frame.Box(0f, width, 0f, height, -depth, 0f, new Vector4(tint, height), new Vector4(Painted(pitch, floor, ground, 0), dirt), new Vector4(seed, material, 0f, Encode(w, h)));
            kit.Add(parts.Far, group, box);
            Count++;
        }

        // Le flanc d'un immeuble d'angle : une plaque peinte devant le mur, du trottoir au toit, avec de vraies fenêtres de près, posées sur
        // la même grille que la peinture ; mêmes étages et même dessin de baie que la façade.
        private void Flank(Plot plot, int group, bool atEnd, Vector4 wall, VilleWallRecipe recipe, float dirt, float ground, float floorHeight, float pitch, VilleWindowStyle style, float w, float h, Vector3 frameTone, float sillMaterial)
        {
            var frame = plot.Frame;
            var outward = atEnd ? frame.Along : -frame.Along;
            var corner = frame.At(atEnd ? plot.Width + 0.02f : -0.02f, 0f, 0f);
            var side = VilleFacadeFrame.Facing(corner, outward);

            // Le long du flanc, de la façade au fond de la parcelle ; u = 0 au bout le plus petit.
            var u0 = Vector3.Dot(frame.At(0f, 0f, -plot.Depth) - frame.At(0f, 0f, 0f), side.Along);
            side = side with { Origin = corner + (side.Along * MathF.Min(u0, 0f)) };
            var depth = plot.Depth;
            var seed = (plot.Seed ^ (atEnd ? 0x3F1A7 : 0x51C3B)) & VilleLayout.SeedMask;
            var bays = Math.Max(0, (int)((depth - 2.4f) / pitch));
            var margin = (depth - (bays * pitch)) / 2f;
            var floors = Math.Max(0, (int)((plot.Height - ground - 1.2f) / floorHeight));
            var sill = SillRise(floorHeight, h);
            var plate = side.Place(depth / 2f, plot.Height / 2f, 0f, new Vector3(depth, plot.Height, 1f), wall,
                new Vector4(Painted(-pitch, floorHeight, ground, bays), (recipe with { FacesZ = !recipe.FacesZ, Posters = false }).Code(dirt)),
                new Vector4(seed, recipe.Material, PaintOrigin(side, margin), Encode(w, h, 0f, style)));
            kit.Add(parts.Plate, group, plate);
            var window = parts.Window(style, w, h, 0.03f);
            for (var k = 0; k < floors; k++)
            {
                for (var j = 0; j < bays; j++)
                {
                    var room = 3f + (2f * Hash01(seed, k, j, 3));
                    kit.Add(window, group, side.Place(margin + (pitch * (j + 0.5f)), ground + (k * floorHeight) + sill + (h / 2f), 0.012f, Vector3.One, new Vector4(w, h, room, plot.Height), new Vector4(frameTone, dirt), new Vector4(seed, sillMaterial, k, j)));
                }
            }
        }

        // Le découpage d'un rez-de-chaussée en boutiques, pour les rues transversales (même règle que VilleLayout.AddShops).
        private static ShopFront[] Shops(float width, Random random)
        {
            var doorAtStart = random.NextSingle() < 0.5f;
            var from = doorAtStart ? 1.9f : 0.45f;
            var to = width - (doorAtStart ? 0.45f : 1.9f);
            var units = width < 9.5f ? 1 : 1 + random.Next(2);
            Vector3[] tones = [new(0.92f, 0.96f, 1f), new(1f, 0.62f, 0.3f), new(0.68f, 0.86f, 1f), new(1f, 0.72f, 0.42f)];
            var shops = new ShopFront[units];
            for (var k = 0; k < units; k++)
            {
                var a = from + ((to - from) * k / units) + (k > 0 ? 0.2f : 0f);
                var b = from + ((to - from) * (k + 1) / units) - (k < units - 1 ? 0.2f : 0f);
                var open = random.NextSingle() < 0.6f;
                var kind = random.Next(tones.Length);
                shops[k] = new ShopFront(a, b, open, kind, open ? tones[kind] : Vector3.Zero, random.Next() & VilleLayout.SeedMask);
            }

            return shops;
        }

        private bool Blocked(VilleFacadeFrame frame, float u0, float u1, float y0, float y1, float d0, float d1)
        {
            var (min, max) = frame.Bounds(u0, u1, y0, y1, d0, d1);
            foreach (var (smin, smax) in _signs)
            {
                if (min.X < smax.X && max.X > smin.X && min.Y < smax.Y && max.Y > smin.Y && min.Z < smax.Z && max.Z > smin.Z)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Un immeuble entier.</summary>
        private void Building(Plot plot)
        {
            Count++;
            var r = new Random(plot.Seed ^ 0x2C1B3C6D);
            var f = plot.Frame;
            var (gMin, gMax) = f.Bounds(-0.4f, plot.Width + 0.4f, 0f, plot.Height + 7f, -plot.Depth, 1.7f);
            var group = kit.Group(gMin, gMax);

            var style = plot.Height > 36f
                ? (r.NextSingle() < 0.6f ? VilleBuildingStyle.Modern : VilleBuildingStyle.Tiled)
                : Pick(r, (VilleBuildingStyle.Tenement, 0.42f), (VilleBuildingStyle.Stucco, 0.24f), (VilleBuildingStyle.Modern, 0.2f), (VilleBuildingStyle.Tiled, 0.14f));
            if (style is VilleBuildingStyle.Stucco or VilleBuildingStyle.Tiled)
            {
                // L'ancien tirage de la teinte : gardé pour que le reste de l'immeuble ne bouge pas.
                r.Next(6);
            }

            var dirt = 0.15f + (0.7f * r.NextSingle());
            var recipe = ChooseWall(style, plot) with { FacesZ = MathF.Abs(f.Out.Z) > 0.5f };
            plot.Neighbours.Add(recipe);
            var material = recipe.Material;
            var seed = (float)(plot.Seed & VilleLayout.SeedMask);
            var wall = new Vector4(recipe.Tint, plot.Height);
            var frameTone = style is VilleBuildingStyle.Modern or VilleBuildingStyle.Tiled
                ? FrameTones[r.NextSingle() < 0.6f ? 4 : 5]
                : FrameTones[r.Next(4)];

            // Gabarit : étages, travées, baies.
            var (floorTarget, pitchTarget, wFrac, hFrac, revealRange) = style switch
            {
                VilleBuildingStyle.Tenement => (3.05f + (0.3f * r.NextSingle()), 2.3f + (0.6f * r.NextSingle()), 0.42f + (0.08f * r.NextSingle()), 0.52f + (0.07f * r.NextSingle()), (0.17f, 0.24f)),
                VilleBuildingStyle.Stucco => (3.15f + (0.35f * r.NextSingle()), 2.6f + (0.6f * r.NextSingle()), 0.4f + (0.06f * r.NextSingle()), 0.6f + (0.07f * r.NextSingle()), (0.16f, 0.22f)),
                VilleBuildingStyle.Modern => (2.8f + (0.2f * r.NextSingle()), 2.9f + (0.9f * r.NextSingle()), 0.5f + (0.16f * r.NextSingle()), 0.44f + (0.1f * r.NextSingle()), (0.08f, 0.13f)),
                _ => (2.9f + (0.3f * r.NextSingle()), 2.7f + (0.8f * r.NextSingle()), 0.48f + (0.14f * r.NextSingle()), 0.48f + (0.1f * r.NextSingle()), (0.06f, 0.11f)),
            };
            var windowStyle = style switch
            {
                VilleBuildingStyle.Tenement => r.NextSingle() < 0.75f ? VilleWindowStyle.Sash : VilleWindowStyle.Transom,
                VilleBuildingStyle.Stucco => r.NextSingle() < 0.75f ? VilleWindowStyle.French : VilleWindowStyle.Transom,
                _ => r.NextSingle() < 0.6f ? VilleWindowStyle.Sliding : VilleWindowStyle.Picture,
            };
            var reveal = revealRange.Item1 + ((revealRange.Item2 - revealRange.Item1) * r.NextSingle());
            var ground = MathF.Max(VilleLayout.ShopTop + 0.75f, (plot.Height > 36f ? 4.6f : 3.9f) + (0.6f * r.NextSingle()));
            var mansard = style == VilleBuildingStyle.Stucco && plot.Height < 27f && plot.Height > 13f && r.NextSingle() < 0.6f;
            var facadeTop = mansard ? plot.Height - 3.2f : plot.Height;
            var topBand = style switch
            {
                VilleBuildingStyle.Tenement or VilleBuildingStyle.Stucco => 1.1f + (0.4f * r.NextSingle()),
                _ => 0.9f + (0.3f * r.NextSingle()),
            };
            var available = facadeTop - ground - topBand;
            var floors = Math.Max(1, (int)MathF.Round(available / floorTarget));
            var floorHeight = Math.Clamp(available / floors, floorTarget * 0.92f, floorTarget * 1.1f);
            while (floors > 1 && ground + (floors * floorHeight) > facadeTop - 0.8f)
            {
                floors--;
            }

            var bays = Math.Max(1, (int)((plot.Width - 1.2f) / pitchTarget));
            var pitch = (plot.Width - 1.2f) / bays;
            var margin = (plot.Width - (bays * pitch)) / 2f;
            var w = VilleBuildingParts.SnapWindow(MathF.Min(pitch * wFrac * 2f, pitch - 0.7f));
            var h = VilleBuildingParts.SnapWindow(floorHeight * hFrac);
            w = MathF.Max(w, 0.7f);
            var sill = SillRise(floorHeight, h);
            var roomDepth = 3f + (2f * r.NextSingle());
            var faceBack = -(reveal + 0.05f);

            float Center(int j) => margin + (pitch * (j + 0.5f));
            float Base(int k) => ground + (k * floorHeight);

            // Descente d'eau, à un bout de la façade : le mur doit le savoir pour ses coulures et sa mousse.
            recipe = recipe with { PipeAtEnd = Hash01(plot.Seed, 1, 0, 21) < 0.5f };

            // Chaque pièce de mur porte la grille des baies de sa façade (Extra.y négatif : sans peinture) et la recette : le shader y place ses
            // coulures sous les appuis, son abri sous les bandeaux, son usure aux coins.
            var painted = new Vector4(Painted(pitch, floorHeight, ground, bays), recipe.Code(dirt));
            var paintOrigin = PaintOrigin(f, margin);
            var grid = new Vector4(seed, material, paintOrigin, -Encode(w, h));
            var wallTrim = painted;
            var own = grid;

            // Volume : en retrait derrière les baies ; le rez-de-chaussée encore plus, pour les vitrines et les portes.
            var from = plot.AlleyStart ? AlleyInset : 0f;
            var to = plot.Width - (plot.AlleyEnd ? AlleyInset : 0f);
            _volumes.Add((group, f.Box(from, to, VilleLayout.ShopTop, facadeTop, -plot.Depth, faceBack + 0.01f, wall, wallTrim, own)));
            _volumes.Add((group, f.Box(from, to, 0f, VilleLayout.ShopTop, -plot.Depth, -GroundRecess, wall, wallTrim, own)));
            if (mansard)
            {
                _volumes.Add((group, f.Box(from, to, facadeTop, plot.Height, -plot.Depth, -2.3f, wall, wallTrim, own)));
            }

            // Au loin : la même façade, peinte sur une boîte.
            kit.Add(parts.Proxy, group, f.Box(0f, plot.Width, 0f, plot.Height, -plot.Depth, 0f, wall, painted,
                new Vector4(seed, material, paintOrigin, Encode(w, h, reveal, windowStyle))));

            // Piles entre les baies et allèges entre les étages, du plan du mur jusqu'au fond du tableau.
            var upperFrom = ground - 0.02f;
            kit.Add(parts.Facade, group, f.Box(0f, Center(0) - (w / 2f), upperFrom, facadeTop, faceBack, 0f, wall, painted, grid));
            for (var j = 0; j < bays - 1; j++)
            {
                kit.Add(parts.Facade, group, f.Box(Center(j) + (w / 2f), Center(j + 1) - (w / 2f), upperFrom, facadeTop, faceBack, 0f, wall, painted, grid));
            }

            kit.Add(parts.Facade, group, f.Box(Center(bays - 1) + (w / 2f), plot.Width, upperFrom, facadeTop, faceBack, 0f, wall, painted, grid));
            var below = upperFrom;
            for (var k = 0; k < floors; k++)
            {
                var wb = Base(k) + sill;
                kit.Add(parts.Facade, group, f.Box(0f, plot.Width, below, wb, faceBack, 0f, wall, painted, grid));
                below = wb + h;
            }

            kit.Add(parts.Facade, group, f.Box(0f, plot.Width, below, facadeTop, faceBack, 0f, wall, painted, grid));

            // Les baies.
            var sillMaterial = style switch
            {
                VilleBuildingStyle.Modern => VilleMat.Concrete,
                VilleBuildingStyle.Tiled => VilleMat.Trim,
                _ => VilleMat.Stone,
            };
            var window = parts.Window(windowStyle, w, h, reveal);
            for (var k = 0; k < floors; k++)
            {
                for (var j = 0; j < bays; j++)
                {
                    var room = roomDepth + (1.5f * Hash01(plot.Seed, k, j, 3));
                    kit.Add(window, group, f.Place(Center(j), Base(k) + sill + (h / 2f), -reveal, Vector3.One, new Vector4(w, h, room, plot.Height), new Vector4(frameTone, dirt), new Vector4(seed, sillMaterial, k, j)));
                }
            }

            foreach (var atEnd in new[] { false, true })
            {
                if (atEnd ? plot.FlankEnd : plot.FlankStart)
                {
                    Flank(plot, group, atEnd, wall, recipe, dirt, ground, floorHeight, pitch, windowStyle, w, h, frameTone, sillMaterial);
                }
            }

            Ornaments(plot, group, style, r, recipe, wall, wallTrim, own, floors, bays, ground, floorHeight, sill, w, h, pitch, margin, facadeTop);
            Ground(plot, group, r, wall, wallTrim, own, ground, dirt);
            Outgrowths(plot, group, style, r, floors, bays, ground, floorHeight, sill, w, h, pitch, margin, reveal, dirt);
            Roof(plot, group, style, r, wall, wallTrim, own, mansard, facadeTop, bays, pitch, margin, floors, frameTone, dirt);
        }

        /// <summary>
        /// Le mur d'un immeuble : une matière que son gabarit admet, et de quoi ne ressembler à aucun mur déjà bâti près de lui
        /// (<see cref="VilleWallRecipe.Follows"/>). Tirage à part : le reste de l'immeuble ne bouge pas quand les murs changent.
        /// </summary>
        private static VilleWallRecipe ChooseWall(VilleBuildingStyle style, Plot plot)
        {
            var r = new Random(plot.Seed ^ 0x3D5A17);
            VilleWallRecipe wall = default;
            for (var attempt = 0; attempt < 64; attempt++)
            {
                var material = style switch
                {
                    VilleBuildingStyle.Tenement => VilleMat.Brick,
                    VilleBuildingStyle.Stucco => VilleMat.Plaster,
                    VilleBuildingStyle.Modern => Pick(r, (VilleMat.Concrete, 0.58f), (VilleMat.Plaster, 0.22f), (VilleMat.Brick, 0.2f)),
                    _ => Pick(r, (VilleMat.Tile, 0.86f), (VilleMat.Concrete, 0.14f)),
                };
                var skin = r.Next(material == VilleMat.Tile ? 8 : material == VilleMat.Plaster ? 3 : 5);
                var wear = 1 + (int)(6.99f * MathF.Pow(r.NextSingle(), 1.15f));
                var coat = VilleWallCoat.None;
                var roll = r.NextSingle();
                if (material == VilleMat.Brick)
                {
                    coat = roll < 0.3f ? VilleWallCoat.Render : roll < 0.6f ? VilleWallCoat.Ground : roll < 0.7f ? VilleWallCoat.Paint : VilleWallCoat.None;
                }
                else if (material == VilleMat.Concrete)
                {
                    coat = roll < 0.3f ? VilleWallCoat.Ground : roll < 0.5f ? VilleWallCoat.Paint : VilleWallCoat.None;
                }
                else if (material == VilleMat.Plaster)
                {
                    coat = roll < 0.35f ? VilleWallCoat.Ground : VilleWallCoat.None;
                }

                Vector3[] tints = material == VilleMat.Brick ? BrickTints : material == VilleMat.Concrete ? ConcreteTints : material == VilleMat.Plaster ? StuccoTints : TileTints;
                var other = r.Next(8);
                if (material == VilleMat.Brick && other % 5 == skin)
                {
                    // Des briques rapportées viennent d'une autre photo, sinon la réparation ne se voit pas.
                    other = (skin + 1 + (other % 4)) % 5;
                }

                wall = new VilleWallRecipe(material, skin, other, coat, r.Next(8), wear, tints[r.Next(tints.Length)] * (0.92f + (0.16f * r.NextSingle())))
                {
                    Posters = r.NextSingle() < 0.35f,
                    Base = r.NextSingle() < 0.45f,
                };
                if (wall.Follows(plot.Neighbours))
                {
                    break;
                }
            }

            // Rien trouvé en soixante-quatre tirages : le dernier reste. VilleMursTests refuse que cela arrive.
            return wall;
        }

        // Linteaux, encadrements, bandeaux, corniche.
        private void Ornaments(Plot plot, int group, VilleBuildingStyle style, Random r, VilleWallRecipe recipe, Vector4 wall, Vector4 wallTrim, Vector4 own, int floors, int bays, float ground, float floorHeight, float sill, float w, float h, float pitch, float margin, float facadeTop)
        {
            var f = plot.Frame;
            var seed = own.X;
            var stone = new Vector4(seed, VilleMat.Stone, 0f, 0f);
            float Center(int j) => margin + (pitch * (j + 0.5f));
            float Base(int k) => ground + (k * floorHeight);

            // Bandeau au-dessus des boutiques : il porte les enseignes.
            kit.Add(parts.Facade, group, f.Box(0.02f, plot.Width - 0.02f, ground - 0.16f, ground + 0.04f, -0.1f, 0.07f, wall, wallTrim, style == VilleBuildingStyle.Tenement ? stone : own));
            switch (style)
            {
                case VilleBuildingStyle.Tenement:
                    for (var k = 0; k < floors; k++)
                    {
                        var top = Base(k) + sill + h;
                        for (var j = 0; j < bays; j++)
                        {
                            kit.Add(parts.Facade, group, f.Box(Center(j) - (w / 2f) - 0.1f, Center(j) + (w / 2f) + 0.1f, top, top + 0.22f, -0.02f, 0.03f, wall, wallTrim, stone));
                        }
                    }

                    break;
                case VilleBuildingStyle.Stucco:
                    for (var k = 0; k < floors; k++)
                    {
                        var wb = Base(k) + sill;
                        kit.Add(parts.Facade, group, f.Box(0.02f, plot.Width - 0.02f, Base(k) - 0.1f, Base(k) + 0.05f, -0.02f, 0.05f, wall, wallTrim, own));
                        for (var j = 0; j < bays; j++)
                        {
                            var c = Center(j);
                            kit.Add(parts.Detail, group, f.Box(c - (w / 2f) - 0.13f, c - (w / 2f), wb, wb + h, -0.02f, 0.025f, wall, wallTrim, own));
                            kit.Add(parts.Detail, group, f.Box(c + (w / 2f), c + (w / 2f) + 0.13f, wb, wb + h, -0.02f, 0.025f, wall, wallTrim, own));
                            kit.Add(parts.Facade, group, f.Box(c - (w / 2f) - 0.18f, c + (w / 2f) + 0.18f, wb + h, wb + h + 0.16f, -0.02f, 0.05f, wall, wallTrim, own));
                        }
                    }

                    break;
                default:
                    for (var k = 1; k < floors; k++)
                    {
                        kit.Add(parts.Facade, group, f.Box(0.02f, plot.Width - 0.02f, Base(k) - 0.24f, Base(k) + 0.04f, -0.02f, 0.035f, wall, wallTrim, own));
                    }

                    break;
            }

            // Couronnement : corniche de tôle ou de pierre, ou couvertine sur l'acrotère.
            if (style is VilleBuildingStyle.Tenement or VilleBuildingStyle.Stucco)
            {
                var length = plot.Width - 0.3f;
                var pieces = Math.Max(1, (int)MathF.Round(length / 3f));
                var paint = style == VilleBuildingStyle.Tenement ? Paints[r.Next(Paints.Length)] : new Vector3(wall.X, wall.Y, wall.Z);
                var corniceOwn = style == VilleBuildingStyle.Tenement ? new Vector4(seed, VilleMat.Iron, 0f, 0f) : own;
                for (var k = 0; k < pieces; k++)
                {
                    var u = 0.15f + ((k + 0.5f) * length / pieces);
                    kit.Add(parts.Cornice, group, f.Place(u, facadeTop, 0f, new Vector3(length / pieces / 3f, 1f, 1f), new Vector4(paint, facadeTop), wallTrim, corniceOwn));
                }
            }
            else
            {
                kit.Add(parts.Facade, group, f.Box(0f, plot.Width, facadeTop - 0.08f, facadeTop + 0.04f, -plot.Depth, 0.05f, wall, wallTrim, new Vector4(seed, VilleMat.Concrete, 0f, 0f)));
            }

            // Descente d'eau, à un bout de la façade.
            r.NextSingle();
            var pipeU = recipe.PipeAtEnd ? plot.Width - 0.14f : 0.14f;
            if (!Blocked(f, pipeU - 0.1f, pipeU + 0.1f, 0f, facadeTop, 0f, 0.2f))
            {
                // Zinguée, ou peinte comme le reste du métal ; un peu de travers, comme tout ce qui tient par des colliers.
                var pick = Hash01(plot.Seed, 2, 0, 21);
                var bare = pick < 0.55f;
                var paint = Paints[(int)(pick * 97f) % Paints.Length] * 1.4f;
                var lean = (Hash01(plot.Seed, 3, 0, 21) - 0.5f) * 0.05f;
                parts.Downpipe(group, f, pipeU, VilleLayout.SidewalkHeight, facadeTop - 0.75f, lean, true, new Vector4(paint, facadeTop), wallTrim, new Vector4(seed, bare ? VilleMat.Zinc : VilleMat.Iron, VilleBuildingParts.PipeRadius, 0f));
            }
        }

        // Rez-de-chaussée : vitrines, rideaux baissés, porte de l'immeuble, piles et linteaux.
        private void Ground(Plot plot, int group, Random r, Vector4 wall, Vector4 wallTrim, Vector4 own, float ground, float dirt)
        {
            var f = plot.Frame;
            var seed = own.X;
            var top = VilleLayout.ShopTop;
            const float front = 0.03f;

            // Linteau continu au-dessus des vitrines, jusqu'au bandeau.
            kit.Add(parts.Facade, group, f.Box(0f, plot.Width, top, ground - 0.1f, -GroundRecess, front, wall, wallTrim, own));

            // Les intervalles entre vitrines : piles, et la porte de l'immeuble dans le plus large des deux bouts.
            var cursor = 0f;
            var gaps = new List<(float A, float B)>();
            foreach (var shop in plot.Shops)
            {
                gaps.Add((cursor, shop.U0));
                cursor = shop.U1;
            }

            gaps.Add((cursor, plot.Width));
            var doorGap = gaps.Select((g, i) => (g, i)).Where(x => x.i == 0 || x.i == gaps.Count - 1).MaxBy(x => x.g.B - x.g.A).i;
            for (var i = 0; i < gaps.Count; i++)
            {
                var (a, b) = gaps[i];
                if (b - a < 0.01f)
                {
                    continue;
                }

                if (i == doorGap && b - a > 1.7f)
                {
                    Door(f, group, (a + b) / 2f, a, b, r, wall, wallTrim, own, seed);
                    continue;
                }

                kit.Add(parts.Facade, group, f.Box(a, b, 0f, top, -GroundRecess, front, wall, wallTrim, own));
            }

            foreach (var shop in plot.Shops)
            {
                if (shop.Open)
                {
                    ShopWindow(plot, group, shop, r, wall, dirt, seed);
                }
                else
                {
                    Shutter(f, group, shop, r, dirt, seed);
                }
            }
        }

        private void Door(VilleFacadeFrame f, int group, float c, float a, float b, Random r, Vector4 wall, Vector4 wallTrim, Vector4 own, float seed)
        {
            var top = VilleLayout.ShopTop;
            const float half = 0.72f;
            const float back = -0.9f;
            kit.Add(parts.Facade, group, f.Box(a, c - half, 0f, top, -GroundRecess, 0.03f, wall, wallTrim, own));
            kit.Add(parts.Facade, group, f.Box(c + half, b, 0f, top, -GroundRecess, 0.03f, wall, wallTrim, own));

            // Le linteau va jusqu'au fond et fait plafond ; le fond passe derrière le dormant : sans eux, on voyait tout autour de la porte le
            // volume nu de l'immeuble, éclairé de tout près par le plafonnier.
            kit.Add(parts.Facade, group, f.Box(c - half, c + half, 2.62f, top, back - 0.08f, 0.03f, wall, wallTrim, own));
            kit.Add(parts.Facade, group, f.Box(c - half, c + half, 0f, 2.62f, back - 0.08f, back - 0.03f, wall, wallTrim, own));

            // Joues du renfoncement, marche, porte au fond, plafonnier.
            kit.Add(parts.Detail, group, f.Box(c - half, c - half + 0.06f, 0f, top, back - 0.05f, -0.3f, wall, wallTrim, own));
            kit.Add(parts.Detail, group, f.Box(c + half - 0.06f, c + half, 0f, top, back - 0.05f, -0.3f, wall, wallTrim, own));
            kit.Add(parts.Facade, group, f.Box(c - half, c + half, 0f, 0.17f, back, 0.0f, wall, wallTrim, new Vector4(seed, VilleMat.Stone, 0f, 0f)));
            var paint = Paints[r.Next(Paints.Length)];
            var hall = new Vector3(1f, 0.74f, 0.46f) * (0.5f + (0.6f * r.NextSingle()));
            kit.Add(parts.Door, group, f.Place(c, 0.17f, back, Vector3.One, new Vector4(paint, 0f), new Vector4(hall, 0.4f), new Vector4(seed, VilleMat.Iron, 0f, 0f)));
            kit.Add(parts.Detail, group, f.Box(c - 0.1f, c + 0.1f, 2.56f, 2.62f, -0.6f, -0.45f, new Vector4(new Vector3(1f, 0.8f, 0.58f) * 7f, 0f), default, new Vector4(seed, VilleMat.Emissive, 0f, 0f)));
        }

        private void ShopWindow(Plot plot, int group, ShopFront shop, Random r, Vector4 wall, float dirt, float seed)
        {
            var f = plot.Frame;
            var top = VilleLayout.ShopTop;
            var glassTop = top - ShopHead;
            var glassHeight = glassTop - ShopGlassBottom;
            const float glassD = -0.22f;
            var width = shop.U1 - shop.U0;
            var center = (shop.U0 + shop.U1) / 2f;
            var tone = FrameTones[r.Next(FrameTones.Length)];
            // Une vitrine s'entretient mieux qu'un mur : sa menuiserie est deux fois moins vieille que lui.
            var frameTrim = new Vector4(tone, dirt * 0.55f);
            var trim = new Vector4(seed, VilleMat.Trim, 0f, 0f);
            var intensity = shop.Kind switch
            {
                0 => 3.2f,
                1 => 2.2f,
                2 => 2.6f,
                _ => 1.6f,
            };

            // Allège, verre avec la boutique derrière, montants, traverse, linteau.
            var riser = new Vector4(Paints[r.Next(Paints.Length)] * 1.3f, 0f);
            kit.Add(parts.Facade, group, f.Box(shop.U0, shop.U1, 0f, ShopGlassBottom, glassD - 0.08f, glassD + 0.06f, riser, new Vector4(tone, dirt), new Vector4(seed, VilleMat.Tile, 0f, 0f)));
            kit.Add(parts.Panel, group, f.Place(center, ShopGlassBottom + (glassHeight / 2f), glassD, new Vector3(width, glassHeight, 1f), new Vector4(width, glassHeight, shop.Kind, 0f), new Vector4(shop.Light * intensity, 0f), new Vector4(shop.Seed, VilleMat.ShopGlass, 0f, 1f)));
            kit.Add(parts.Facade, group, f.Box(shop.U0, shop.U1, glassTop, top, -GroundRecess, glassD + 0.08f, wall, frameTrim, trim));
            kit.Add(parts.Facade, group, f.Box(shop.U0, shop.U0 + 0.07f, ShopGlassBottom, glassTop, glassD - 0.04f, glassD + 0.07f, wall, frameTrim, trim));
            kit.Add(parts.Facade, group, f.Box(shop.U1 - 0.07f, shop.U1, ShopGlassBottom, glassTop, glassD - 0.04f, glassD + 0.07f, wall, frameTrim, trim));
            var panes = Math.Max(1, (int)MathF.Round(width / (1.4f + (0.8f * r.NextSingle()))));
            for (var k = 1; k < panes; k++)
            {
                var u = shop.U0 + (width * k / panes);
                kit.Add(parts.Facade, group, f.Box(u - 0.035f, u + 0.035f, ShopGlassBottom, glassTop, glassD - 0.03f, glassD + 0.06f, wall, frameTrim, trim));
            }

            if (r.NextSingle() < 0.5f)
            {
                var y = glassTop - 0.45f;
                kit.Add(parts.Detail, group, f.Box(shop.U0, shop.U1, y - 0.03f, y + 0.03f, glassD - 0.02f, glassD + 0.05f, wall, frameTrim, trim));
            }

            // La porte, dans la première vitre : deux battants à bas de tôle devant l'allège, leurs montants, et leurs poignées en tube.
            var leaf0 = shop.U0 + 0.07f;
            var leaf1 = shop.U0 + (width / panes) - (panes > 1 ? 0.035f : 0.07f);
            var middle = (leaf0 + leaf1) / 2f;
            var steel = new Vector4(seed, VilleMat.Galvanized, 0f, 0f);
            foreach (var side in new[] { -1f, 1f })
            {
                var near = middle + (side * 0.004f);
                var far = side < 0f ? leaf0 : leaf1;
                kit.Add(parts.Detail, group, f.Box(MathF.Min(near, far), MathF.Max(near, far), 0.19f, ShopGlassBottom + 0.03f, glassD + 0.04f, glassD + 0.075f, wall, frameTrim, trim));
                kit.Add(parts.Detail, group, f.Box(MathF.Min(near, near + (side * 0.045f)), MathF.Max(near, near + (side * 0.045f)), ShopGlassBottom, glassTop, glassD - 0.02f, glassD + 0.055f, wall, frameTrim, trim));
                kit.Add(parts.Detail, group, f.Box(middle + (side * 0.09f) - 0.012f, middle + (side * 0.09f) + 0.012f, 0.95f, 1.45f, glassD + 0.085f, glassD + 0.109f, wall, frameTrim, steel));
                foreach (var y in new[] { 1.0f, 1.4f })
                {
                    kit.Add(parts.Detail, group, f.Box(middle + (side * 0.09f) - 0.008f, middle + (side * 0.09f) + 0.008f, y - 0.008f, y + 0.008f, glassD, glassD + 0.09f, wall, frameTrim, steel));
                }
            }

            // Store, s'il ne gêne aucune enseigne. Jamais à la vitrine qui touche la ruelle : la caméra le verrait par la tranche, qui passerait
            // le coin du mur et s'arrêterait dans le vide de l'ouverture.
            var drop = 0.45f + (0.2f * r.NextSingle());
            var reach = 1.1f + (0.4f * r.NextSingle());
            var y0 = top + 0.12f;
            if (r.NextSingle() < 0.42f && !Blocked(f, shop.U0, shop.U1, y0 - (drop * 1.3f), y0 + 0.15f, 0f, reach + 0.1f))
            {
                // La toile se tire dans tous les cas : le reste de l'immeuble ne bouge pas.
                var fabric = Fabrics[r.Next(Fabrics.Length)];
                if (!plot.AlleyEnd || shop != plot.Shops[^1])
                {
                    kit.Add(parts.Awning, group, f.Place(center, y0, 0.04f, new Vector3(width - 0.08f, drop, reach),
                        new Vector4(fabric, 0f), new Vector4(0.2f, 0.2f, 0.2f, dirt), new Vector4(shop.Seed, VilleMat.Awning, 0f, 0f)));
                }
            }
        }

        private void Shutter(VilleFacadeFrame f, int group, ShopFront shop, Random r, float dirt, float seed)
        {
            var top = VilleLayout.ShopTop;
            var width = shop.U1 - shop.U0;
            var paint = new Vector4((Paints[r.Next(Paints.Length)] * 1.2f) + new Vector3(0.05f), top);
            var galvanized = new Vector4(seed, VilleMat.Galvanized, 0f, 0f);
            kit.Add(parts.Panel, group, f.Place((shop.U0 + shop.U1) / 2f, (top - 0.28f) / 2f, -0.05f, new Vector3(width, top - 0.28f, 1f), paint, new Vector4(0.3f, 0.3f, 0.3f, dirt), new Vector4(shop.Seed, VilleMat.Shutter, 0f, 0f)));
            kit.Add(parts.Facade, group, f.Box(shop.U0 - 0.04f, shop.U1 + 0.04f, top - 0.3f, top, -0.12f, 0.1f, paint, default, galvanized));
            kit.Add(parts.Facade, group, f.Box(shop.U0 - 0.04f, shop.U0 + 0.03f, 0f, top - 0.3f, -0.08f, 0.02f, paint, default, galvanized));
            kit.Add(parts.Facade, group, f.Box(shop.U1 - 0.03f, shop.U1 + 0.04f, 0f, top - 0.3f, -0.08f, 0.02f, paint, default, galvanized));
            kit.Add(parts.Facade, group, f.Box(shop.U0, shop.U1, 0f, ShopGlassBottom, -GroundRecess, -0.2f, paint, default, new Vector4(seed, VilleMat.Stone, 0f, 0f)));
            kit.Add(parts.Detail, group, f.Box(shop.U0 + (width / 2f) - 0.08f, shop.U0 + (width / 2f) + 0.08f, 0.04f, 0.1f, -0.05f, 0.0f, paint, default, galvanized));
        }

        // Ce qui sort de la façade : escaliers de secours, balcons, garde-corps, climatiseurs, pots.
        private void Outgrowths(Plot plot, int group, VilleBuildingStyle style, Random r, int floors, int bays, float ground, float floorHeight, float sill, float w, float h, float pitch, float margin, float reveal, float dirt)
        {
            var f = plot.Frame;
            var seed = (float)(plot.Seed & VilleLayout.SeedMask);
            var paint = Paints[r.Next(Paints.Length)];
            var iron = new Vector4(seed, VilleMat.Iron, 0f, 0f);
            var ironColor = new Vector4(paint, 0f);
            var ironTrim = new Vector4(0.2f, 0.2f, 0.2f, dirt);
            float Center(int j) => margin + (pitch * (j + 0.5f));
            float Base(int k) => ground + (k * floorHeight);
            var busy = new bool[bays];

            if (style == VilleBuildingStyle.Tenement && bays >= 2 && floors >= 3 && r.NextSingle() < 0.7f)
            {
                // Le premier palier monte d'un étage si une enseigne occupe le bas de la façade ; l'échelle pend dessous.
                var j0 = r.Next(bays - 1);
                var c = (Center(j0) + Center(j0 + 1)) / 2f;
                var width = MathF.Min((2f * pitch) - 0.2f, 5.4f);
                var first = Enumerable.Range(0, 2).Cast<int?>().FirstOrDefault(k =>
                    !Blocked(f, c - (width / 2f), c + (width / 2f), Base(k!.Value) + sill - 2.8f, Base(floors - 1) + floorHeight, 0f, 1f));
                if (first is { } start)
                {
                    var low = Base(start) + sill - 0.4f;
                    busy[j0] = busy[j0 + 1] = true;
                    for (var k = start; k < floors; k++)
                    {
                        var landing = Base(k) + sill - 0.4f;
                        var kind = parts.FireEscape(width, floorHeight, k < floors - 1);
                        kit.Add(kind, group, f.Place(c, landing, 0f, Vector3.One, ironColor, ironTrim, iron));
                    }

                    // Échelle repliée sous le premier palier.
                    kit.Add(parts.Ladder, group, f.Place(c + (width / 2f) - 0.55f, low - 2.3f, 0.82f, new Vector3(1f, 2.3f, 1f), ironColor, ironTrim, iron));
                }
            }

            if (style == VilleBuildingStyle.Modern && floors >= 2)
            {
                var balconyStyle = (VilleBalconyStyle)r.Next(3);
                var depth = 1.1f + (0.3f * r.NextSingle());
                var bw = MathF.Min(w + 0.9f, pitch + 0.4f);
                var kind = parts.Balcony(balconyStyle, bw, depth);
                var balconyColor = new Vector4(paint, plot.Height);
                var balconyOwn = new Vector4(seed, balconyStyle == VilleBalconyStyle.Concrete ? VilleMat.Concrete : VilleMat.Iron, 0f, 0f);
                for (var j = 0; j < bays; j++)
                {
                    // 0,6 m de garde de chaque côté : un balcon ne frôle jamais une enseigne en drapeau (largeur arrondie à 0,2 m par le catalogue).
                    if (r.NextSingle() > 0.45f || Blocked(f, Center(j) - (bw / 2f) - 0.6f, Center(j) + (bw / 2f) + 0.6f, Base(0) - 0.3f, Base(floors - 1) + 1.2f, 0f, depth + 0.2f))
                    {
                        continue;
                    }

                    busy[j] = true;
                    for (var k = 0; k < floors; k++)
                    {
                        kit.Add(kind, group, f.Place(Center(j), Base(k), 0f, Vector3.One, balconyColor, ironTrim, balconyOwn));
                        if (!light && Hash01(plot.Seed, k, j, 7) < 0.35f)
                        {
                            var u = Center(j) + ((Hash01(plot.Seed, k, j, 8) - 0.5f) * (bw - 0.6f));
                            kit.Add(parts.Pot, group, f.Place(u, Base(k), 0.25f + (0.4f * Hash01(plot.Seed, k, j, 9)), Vector3.One, new Vector4(0.3f, 0.13f, 0.07f, 0f), ironTrim, new Vector4(seed, VilleMat.Plastic, 0f, 0f)));
                        }
                    }
                }
            }

            if (style == VilleBuildingStyle.Stucco && windowStyleIsFrench(w, h))
            {
                var kind = parts.Balconet(w);
                for (var k = 0; k < floors; k++)
                {
                    for (var j = 0; j < bays; j++)
                    {
                        if (!Blocked(f, Center(j) - (w / 2f), Center(j) + (w / 2f), Base(k) + sill, Base(k) + sill + 1f, 0f, 0.2f))
                        {
                            kit.Add(kind, group, f.Place(Center(j), Base(k) + sill, 0f, Vector3.One, ironColor, ironTrim, iron));
                        }
                    }
                }
            }

            // Climatiseurs : dans la fenêtre pour la brique, au mur ailleurs.
            var odds = style switch
            {
                VilleBuildingStyle.Tenement => 0.16f,
                VilleBuildingStyle.Stucco => 0.04f,
                VilleBuildingStyle.Modern => 0.22f,
                _ => 0.3f,
            };
            _ = r.NextSingle();
            for (var k = 0; k < floors; k++)
            {
                for (var j = 0; j < bays; j++)
                {
                    // Même tirage que WallUnitTrails (ville_walls.hlsli) : le mur garde la trace de l'eau et de la rouille sous chacun.
                    if (busy[j] || Hash01(plot.Seed & VilleLayout.SeedMask, k, j, 11) > odds)
                    {
                        continue;
                    }

                    var unitOwn = new Vector4(seed + k + (j * 7), VilleMat.Trim, 0f, 0f);
                    var unitTrim = AirUnitPaint(plot.Seed, k, j);
                    if (style is VilleBuildingStyle.Tenement or VilleBuildingStyle.Stucco)
                    {
                        if (w >= 0.85f && !Blocked(f, Center(j) - 0.45f, Center(j) + 0.45f, Base(k) + sill, Base(k) + sill + 0.6f, 0f, 0.15f))
                        {
                            kit.Add(parts.AirUnit, group, f.Place(Center(j), Base(k) + sill + 0.01f, -reveal - 0.08f, Vector3.One, default, unitTrim, unitOwn));
                        }

                        continue;
                    }

                    // Au mur : sous l'appui, ou à côté de la baie si la pile est assez large.
                    var beside = pitch - w > 1.05f && Hash01(plot.Seed & VilleLayout.SeedMask, k, j, 12) < 0.5f;
                    var u = beside ? Center(j) + (w / 2f) + ((pitch - w) / 2f) : Center(j);
                    var y = beside ? Base(k) + sill + 0.15f : Base(k) + 0.32f;
                    if (beside || sill > 0.95f)
                    {
                        if (!Blocked(f, u - 0.45f, u + 0.45f, y - 0.35f, y + 0.6f, 0f, 0.35f))
                        {
                            kit.Add(parts.AirUnit, group, f.Place(u, y, 0f, Vector3.One, default, unitTrim, unitOwn));
                        }
                    }
                }
            }

            static bool windowStyleIsFrench(float w, float h) => h > 1.6f * w;
        }

        // Toits : réservoirs, cheminées, ventilations, antennes, lucarnes et toit à la Mansart.
        private void Roof(Plot plot, int group, VilleBuildingStyle style, Random r, Vector4 wall, Vector4 wallTrim, Vector4 own, bool mansard, float facadeTop, int bays, float pitch, float margin, int floors, Vector3 frameTone, float dirt)
        {
            var f = plot.Frame;
            var seed = own.X;
            var top = plot.Height;
            var galvanized = new Vector4(seed, VilleMat.Galvanized, 0f, 0f);
            var grey = new Vector4(0.4f, 0.4f, 0.4f, top);
            if (mansard)
            {
                kit.Add(parts.Mansard, group, f.Place(plot.Width / 2f, facadeTop, 0f, new Vector3(plot.Width, top - facadeTop, 2f), grey, wallTrim, new Vector4(seed, VilleMat.Zinc, 0f, 0f)));
                for (var j = 0; j < bays; j++)
                {
                    if (Hash01(plot.Seed, floors, j, 5) < 0.2f)
                    {
                        continue;
                    }

                    var u = margin + (pitch * (j + 0.5f));
                    kit.Add(parts.Dormer, group, f.Place(u, facadeTop + 0.35f, -0.12f, Vector3.One, new Vector4(0.84f, 1.25f, 2.6f, top), new Vector4(frameTone, dirt), new Vector4(seed, VilleMat.Zinc, floors, j)));
                }
            }

            // Ce qui est posé sur la terrasse, loin du bord : vu d'en face, au-dessus de la corniche.
            var flat = mansard ? -2.6f : -0.8f;
            var chimneys = style is VilleBuildingStyle.Tenement or VilleBuildingStyle.Stucco ? 1 + r.Next(3) : 0;
            for (var k = 0; k < chimneys; k++)
            {
                var u = Spot(r, plot.Width, 0.7f);
                var d = flat - 1f - ((plot.Depth + flat - 2f) * r.NextSingle());
                if (float.IsNaN(u))
                {
                    continue;
                }

                kit.Add(parts.Chimney, group, f.Place(u, top, d, Vector3.One, wall, wallTrim, new Vector4(seed, style == VilleBuildingStyle.Tenement ? VilleMat.Brick : VilleMat.Plaster, 0f, 0f)));
            }

            var vents = 1 + r.Next(3);
            for (var k = 0; k < vents; k++)
            {
                var u = Spot(r, plot.Width, 0.38f);
                if (float.IsNaN(u))
                {
                    continue;
                }

                kit.Add(parts.Vent, group, f.Place(u, top, flat - 1.5f - ((plot.Depth + flat - 3f) * r.NextSingle()), Vector3.One, grey, wallTrim, galvanized));
            }

            if (style == VilleBuildingStyle.Tenement && plot.Width > 6f && plot.Depth > 13f && r.NextSingle() < 0.45f)
            {
                kit.Add(parts.WaterTank, group, f.Place(1.8f + ((plot.Width - 3.6f) * r.NextSingle()), top, -plot.Depth * (0.45f + (0.2f * r.NextSingle())), Vector3.One, new Vector4(0.24f, 0.17f, 0.11f, 0f), wallTrim, galvanized));
            }

            if (style is VilleBuildingStyle.Modern or VilleBuildingStyle.Tiled && plot.Width > 5.5f)
            {
                // Édicule d'ascenseur et groupes de climatisation sur la terrasse.
                var u0 = 1f + ((plot.Width - 5f) * r.NextSingle());
                var d0 = -3f - ((plot.Depth - 8f) * r.NextSingle());
                _volumes.Add((group, f.Box(u0, u0 + 3.2f, top, top + 2.6f, d0 - 3f, d0, wall, wallTrim, own)));
                for (var k = 0; k < 2 + r.Next(3); k++)
                {
                    var unitOwn = new Vector4(seed + k, VilleMat.Trim, 0f, 0f);
                    kit.Add(parts.AirUnit, group, f.Place(Spot(r, plot.Width, 0.5f), top + 0.3f, -1.4f - ((plot.Depth - 4f) * r.NextSingle()), Vector3.One, default, AirUnitPaint(plot.Seed, 90, k), unitOwn));
                }
            }

            if (!light && r.NextSingle() < 0.35f && plot.Width > 2.5f)
            {
                kit.Add(parts.Antenna, group, f.Place(Spot(r, plot.Width, 1f), top, flat - 2f - (3f * r.NextSingle()), Vector3.One, grey, wallTrim, galvanized));
            }

            if (!light && r.NextSingle() < 0.3f && plot.Width > 1.5f)
            {
                kit.Add(parts.Dish, group, f.Place(Spot(r, plot.Width, 0.5f), top, flat - 0.5f, Vector3.One, new Vector4(0.7f, 0.7f, 0.68f, 0f), wallTrim, galvanized));
            }
        }
    }

    /// <summary>Hauteur du bas d'une baie au-dessus du plancher : la même formule que la façade peinte (ville_buildings.hlsl).</summary>
    internal static float SillRise(float floorHeight, float windowHeight) => MathF.Max(0.25f, (floorHeight - windowHeight) * 0.6f);

    /// <summary>Façade peinte : pas des travées, hauteur d'étage, rez-de-chaussée et nombre de travées (0 : sans limite).</summary>
    private static Vector3 Painted(float pitch, float floor, float ground, int bays) => new(pitch, floor, (bays * 10f) + ground);

    /// <summary>
    /// Largeur et hauteur des baies peintes en un seul nombre, au-dessus de 100 : le shader y reconnaît une façade peinte. Les dernières décimales
    /// disent ce qui cache la vitre vue de biais : son retrait (m, moins de 0,25), plus 0,25 si un montant la coupe en deux.
    /// </summary>
    private static float Encode(float w, float h, float recess = 0f, VilleWindowStyle style = VilleWindowStyle.Picture)
    {
        var post = style is VilleWindowStyle.French or VilleWindowStyle.Sliding or VilleWindowStyle.Transom ? 0.25f : 0f;
        return 100f + MathF.Round(w * 10f) + ((MathF.Round(h * 10f) + recess + post) / 100f);
    }

    // Coordonnée le long du mur que lit MatMakeFrame (z pour un mur tourné vers x, x sinon), au début de la première travée.
    // Le signe dit si u croît avec elle : le shader retrouve ainsi le numéro des travées de près.
    private static float PaintOrigin(VilleFacadeFrame f, float margin)
    {
        var axis = MathF.Abs(f.Out.X) >= MathF.Abs(f.Out.Z) ? Vector3.UnitZ : Vector3.UnitX;
        var direction = Vector3.Dot(f.Along, axis) >= 0f ? 1f : -1f;
        var origin = Vector3.Dot(f.At(margin, 0f, 0f), axis);

        // Le signe voyage avec l'origine : décalée de 10 000 m quand u décroît le long de l'axe.
        return direction > 0f ? origin : origin + 10000f;
    }

    /// <summary>Place d'une pièce de demi-largeur <paramref name="half"/> sur un toit large de <paramref name="width"/> ; NaN si elle n'y tient pas.</summary>
    private static float Spot(Random r, float width, float half)
    {
        var room = width - (2f * half) - 0.3f;
        var t = r.NextSingle();
        return room < 0f ? float.NaN : half + 0.15f + (room * t);
    }

    // La tôle d'un climatiseur : blanc cassé, gris, ivoire jauni ou bleuté, et son âge (fraction de Trim.a).
    private static Vector4 AirUnitPaint(int seed, int a, int b)
    {
        Vector3[] paints = [new(0.5f, 0.5f, 0.47f), new(0.36f, 0.37f, 0.37f), new(0.46f, 0.41f, 0.29f), new(0.38f, 0.43f, 0.46f)];
        return new Vector4(paints[(int)(Hash01(seed, a, b, 13) * 3.999f)], 0.12f + (0.8f * Hash01(seed, a, b, 14)));
    }

    /// <summary>
    /// Tirage fixe d'après quatre entiers : jamais HashCode.Combine, qui change à chaque lancement. Le shader refait le même (WallHash01,
    /// ville_walls.hlsli) pour savoir où pendent les climatiseurs.
    /// </summary>
    internal static float Hash01(int seed, int a, int b, int salt) => (Mix((uint)seed, (uint)a, (uint)b, (uint)salt) & 0xFFFFFF) / 16777216f;

    private static uint Mix(uint a, uint b, uint c, uint d)
    {
        var x = a * 0x9E3779B1u;
        foreach (var v in new[] { b, c, d })
        {
            x ^= v + 0x7F4A7C15u + (x << 6) + (x >> 2);
            x ^= x >> 16;
            x *= 0x7FEB352Du;
            x ^= x >> 15;
            x *= 0x846CA68Bu;
            x ^= x >> 16;
        }

        return x;
    }

    private static T Pick<T>(Random r, params (T Value, float Weight)[] choices)
    {
        var x = r.NextSingle() * choices.Sum(c => c.Weight);
        foreach (var (value, weight) in choices)
        {
            x -= weight;
            if (x <= 0f)
            {
                return value;
            }
        }

        return choices[^1].Value;
    }
}
