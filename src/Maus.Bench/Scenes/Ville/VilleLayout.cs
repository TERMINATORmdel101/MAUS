using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Une parcelle bâtie le long de la rue.</summary>
/// <param name="Side">Côté de la rue : -1 (x négatif) ou +1.</param>
/// <param name="ZMin">Début de la parcelle le long de la rue.</param>
/// <param name="ZMax">Fin de la parcelle.</param>
/// <param name="Depth">Profondeur depuis la façade (mètres).</param>
/// <param name="Height">Hauteur (mètres).</param>
/// <param name="Seed">Tirage propre à la parcelle : à reprendre pour tout ce qui s'y rattache.</param>
internal readonly record struct VilleLot(float Side, float ZMin, float ZMax, float Depth, float Height, int Seed);

/// <summary>Un lampadaire : pied au sol, tête de la lumière.</summary>
internal readonly record struct VilleLamp(Vector3 Foot, Vector3 Head, Vector3 Color, float Radius);

/// <summary>Un emplacement d'enseigne.</summary>
/// <param name="Center">Centre de l'enseigne.</param>
/// <param name="Normal">Direction de sa face : vers la rue, ou le long de la rue pour une enseigne en drapeau (les deux faces sont visibles).</param>
/// <param name="Size">Largeur et hauteur (mètres). La largeur va le long de la rue, ou en travers pour une enseigne en drapeau.</param>
/// <param name="Color">Couleur dominante de la lumière.</param>
/// <param name="Seed">Tirage propre à l'enseigne (texte, clignotement), sur 20 bits (<see cref="VilleLayout.SeedMask"/>).</param>
/// <param name="Across">Enseigne en drapeau : perpendiculaire à la façade, elle sort sur le trottoir.</param>
/// <param name="Choice">Ce qu'elle montre, quand c'est choisi à la main ; sinon, tiré de <paramref name="Seed"/>.</param>
internal readonly record struct VilleSignSlot(Vector3 Center, Vector3 Normal, Vector2 Size, Vector3 Color, int Seed, bool Across = false, VilleSignChoice? Choice = null)
{
    /// <summary>Demi-tailles de la boîte qui l'enveloppe, selon x, y et z : la seule façon de lire la place d'une enseigne, dans les deux sens.</summary>
    /// <param name="thickness">Épaisseur de la boîte, le long de sa face.</param>
    public Vector3 HalfExtents(float thickness) => Across
        ? new Vector3(Size.X / 2f, Size.Y / 2f, thickness / 2f)
        : new Vector3(thickness / 2f, Size.Y / 2f, Size.X / 2f);

    /// <summary>Vrai si les deux enseignes se traversent : leurs boîtes, de 30 cm d'épaisseur, ont une partie commune.</summary>
    public bool Touches(VilleSignSlot other)
    {
        const float thickness = 0.3f;
        var apart = Vector3.Abs(Center - other.Center);
        var reach = HalfExtents(thickness) + other.HalfExtents(thickness);
        return apart.X < reach.X && apart.Y < reach.Y && apart.Z < reach.Z;
    }
}

/// <summary>Ce que montre une enseigne choisie à la main. Le reste (peinture, saleté, épaisseur des tubes) vient de son tirage.</summary>
/// <param name="Kind">Caisson lumineux, ou tubes sur un panneau de tôle.</param>
/// <param name="Trade">Commerce, par son nom latin (<see cref="VilleSignDesign"/>).</param>
/// <param name="Text">Texte, dans une écriture de ce commerce.</param>
/// <param name="Sub">Petite ligne de ce commerce ; vide : aucune.</param>
/// <param name="Tint">Gaz des tubes ; encre d'un caisson blanc, ou film du fond d'un caisson de couleur.</param>
/// <param name="Age">De 0 (neuve) à 1 (très vieille).</param>
/// <param name="Framed">Un tube, ou un filet, cadre la face.</param>
/// <param name="DeadTube">Tube mort derrière la face d'un caisson ; -1 : aucun.</param>
internal sealed record VilleSignChoice(VilleSignKind Kind, string Trade, string Text, string Sub, Vector3 Tint, float Age, bool Framed = false, int DeadTube = -1);

/// <summary>Une boutique en rez-de-chaussée : sa vitrine éclaire le trottoir (pour le module des lumières).</summary>
/// <param name="Lot">Numéro de la parcelle dans <see cref="VilleLayout.Lots"/>.</param>
/// <param name="Center">Centre de la vitrine, sur le plan de la façade.</param>
/// <param name="Normal">Direction vers la rue.</param>
/// <param name="Size">Largeur et hauteur de la vitrine (mètres).</param>
/// <param name="Color">Couleur de la lumière de la boutique (noir si rideau baissé).</param>
/// <param name="Kind">Genre de boutique, sans enseigne : 0 claire, 1 restaurant, 2 froide, 3 chaude et feutrée.</param>
/// <param name="Open">Faux : rideau métallique baissé, aucune lumière.</param>
/// <param name="Seed">Tirage propre à la boutique.</param>
internal readonly record struct VilleShop(int Lot, Vector3 Center, Vector3 Normal, Vector2 Size, Vector3 Color, int Kind, bool Open, int Seed);

/// <summary>Un objet allumé de la rue, autre qu'un lampadaire ou une enseigne : pour le module des lumières.</summary>
/// <param name="Center">Centre de la face allumée.</param>
/// <param name="Normal">Direction de cette face.</param>
/// <param name="Color">Lumière de la face (luminance, déjà à l'échelle commune).</param>
/// <param name="Kind">0 : distributeur de boissons (face de 0,9 sur 1,1 m) ; 1 : feu de carrefour allumé (disque de 20 cm).</param>
internal readonly record struct VilleFixture(Vector3 Center, Vector3 Normal, Vector3 Color, int Kind);

/// <summary>Une lanterne de papier allumée, pendue devant un restaurant ou un bar.</summary>
/// <param name="Center">Centre de la lanterne.</param>
/// <param name="Normal">Direction vers la rue (celle de la façade).</param>
/// <param name="Color">Lumière du papier (luminance, à l'échelle commune).</param>
internal readonly record struct VilleLantern(Vector3 Center, Vector3 Normal, Vector3 Color);

/// <summary>
/// Plan de la ville : la référence commune à tous les modules. Repère : y vers le haut, sol de la chaussée à y = 0, rue
/// le long de z (la caméra avance vers les z croissants), x en travers. Reproductible : même plan à chaque lancement.
/// </summary>
internal sealed class VilleLayout
{
    public const float RoadHalfWidth = 4.5f;
    public const float SidewalkHeight = 0.14f;
    public const float SidewalkWidth = 3.5f;

    /// <summary>Distance entre l'axe de la rue et les façades.</summary>
    public const float FacadeX = RoadHalfWidth + SidewalkWidth;

    public const float StreetStart = -60f;
    public const float StreetEnd = 520f;
    public const float CrossStreetWidth = 16f;

    /// <summary>Hauteur du haut d'une vitrine : les bandeaux et enseignes commencent au-dessus.</summary>
    public const float ShopTop = 3.05f;

    /// <summary>Hauteur au moins des deux immeubles qui bordent la ruelle.</summary>
    private const float AlleyNeighbourHeight = 23.5f;

    /// <summary>Part des parcelles sans aucune enseigne.</summary>
    private const float BareLots = 0.25f;

    /// <summary>Part des enseignes en drapeau parmi les enseignes de la rue.</summary>
    private const float AcrossSigns = 0.45f;

    // Les trois enseignes en drapeau du trottoir côté x positif, sous lesquelles passe la caméra, entre t = 50 et t = 75 (voir PLAN.md).
    private static readonly VilleSignSlot[] SidewalkBlades =
    [
        new(new Vector3(7.1f, 4.7f, 79.5f), -Vector3.UnitZ, new Vector2(1.7f, 3.1f), new Vector3(1f, 0.16f, 0.42f), 79501, true),
        new(new Vector3(7.1f, 4.7f, 91.2f), -Vector3.UnitZ, new Vector2(1.7f, 3.1f), new Vector3(0.1f, 0.75f, 1f), 91201, true),
        new(new Vector3(7.1f, 4.7f, 104.8f), -Vector3.UnitZ, new Vector2(1.7f, 3.1f), new Vector3(1f, 0.55f, 0.12f), 104801, true),
    ];

    // Six enseignes choisies en face, côté x négatif, où le tirage n'en a mis aucune de z = 67 à 170 : un grand pan noir devant la caméra
    // de t = 27 à 75, et une chaussée sans rien à refléter. Toutes basses, pour que leur reflet traverse la rue jusqu'à la caméra (voir
    // PLAN.md), entre les baies des étages, au-dessus des stores, avec du noir entre elles. Rouge, vert, ivoire, bleu, ambre : ce qui
    // manque au côté d'en face, rose, cyan, orange et violet. La verte clignote rarement (tirage choisi : trois creux de t = 48 à 74), un tube
    // du drapeau bleu est mort. En mode léger, le tirage est une autre rue : celles qui touchent une enseigne tirée n'y sont pas posées.
    private static readonly VilleSignSlot[] FacingSigns =
    [
        new(new Vector3(-FacadeX + 0.05f, 4.45f, 107.4f), Vector3.UnitX, new Vector2(4.4f, 1.5f), new Vector3(1f, 0.16f, 0.42f), 107401, false,
            new VilleSignChoice(VilleSignKind.Neon, "KARAOKE", "カラオケ", "2F", new Vector3(1f, 0.06f, 0.08f), 0.5f)),
        new(new Vector3(-7.4f, 4.9f, 112.8f), -Vector3.UnitZ, new Vector2(0.95f, 3f), new Vector3(0.3f, 1f, 0.35f), 541969, true,
            new VilleSignChoice(VilleSignKind.Neon, "DARTS BAR", "DARTS", "2F", new Vector3(0.3f, 1f, 0.22f), 0.35f, Framed: true)),
        new(new Vector3(-FacadeX + 0.05f, 2.92f, 118.39f), Vector3.UnitX, new Vector2(1.15f, 0.42f), new Vector3(1f, 0.86f, 0.68f), 118401, false,
            new VilleSignChoice(VilleSignKind.Lightbox, "BAR", "BAR", string.Empty, new Vector3(0.025f, 0.025f, 0.025f), 0.7f)),
        new(new Vector3(-FacadeX + 0.05f, 3.95f, 122.5f), Vector3.UnitX, new Vector2(4.8f, 0.85f), new Vector3(1f, 0.92f, 0.8f), 122500, false,
            new VilleSignChoice(VilleSignKind.Lightbox, "SNACK", "スナック 小川", string.Empty, new Vector3(0.75f, 0.02f, 0.2f), 0.45f)),
        new(new Vector3(-7.38f, 6.6f, 139.25f), -Vector3.UnitZ, new Vector2(1f, 4.4f), new Vector3(0.12f, 0.38f, 1f), 139201, true,
            new VilleSignChoice(VilleSignKind.Lightbox, "GAME", "ゲーム", "24H", new Vector3(0.12f, 0.38f, 1f), 0.6f, DeadTube: 2)),
        new(new Vector3(-FacadeX + 0.05f, 4.65f, 149.5f), Vector3.UnitX, new Vector2(3.6f, 1.3f), new Vector3(1f, 0.55f, 0.12f), 149501, false,
            new VilleSignChoice(VilleSignKind.Neon, "YAKITORI", "ヤキトリ", "生ビール", new Vector3(1f, 0.55f, 0.12f), 0.45f, Framed: true)),
    ];

    /// <summary>Part des enseignes en blanc chaud : la palette n'est pas le tout néon.</summary>
    private const float WarmSigns = 0.6f;

    /// <summary>Centres des rues transversales (z) : la première s'ouvre devant la caméra en fin de trajet.</summary>
    public static readonly float[] CrossStreets = [168f, 340f];

    private VilleLayout(VilleLot[] lots, VilleLamp[] lamps, VilleSignSlot[] signs, VilleShop[] shops, VilleFixture[] fixtures)
    {
        Fixtures = fixtures;
        Lots = lots;
        Lamps = lamps;
        Signs = signs;
        Shops = shops;
    }

    public IReadOnlyList<VilleLot> Lots { get; }

    public IReadOnlyList<VilleLamp> Lamps { get; }

    public IReadOnlyList<VilleSignSlot> Signs { get; }

    public IReadOnlyList<VilleShop> Shops { get; }

    /// <summary>Distributeurs et feux allumés, dessinés par le mobilier.</summary>
    public IReadOnlyList<VilleFixture> Fixtures { get; }

    /// <summary>
    /// Lanternes de papier : une paire devant chaque restaurant ou bar ouvert assez large (genres 1 et 3), aux deux bords de la vitrine,
    /// 32 cm devant la façade, sous les stores. Aucune devant un distributeur ni sous une enseigne en drapeau basse. Rouges le plus
    /// souvent, parfois de papier blanc. Tirées des boutiques seules, sans toucher aux autres tirages.
    /// </summary>
    public IEnumerable<VilleLantern> Lanterns()
    {
        foreach (var shop in Shops)
        {
            if (!shop.Open || (shop.Kind != 1 && shop.Kind != 3) || shop.Size.X < 2.2f)
            {
                continue;
            }

            var white = (shop.Seed % 5) == 0;
            var color = white ? new Vector3(1.1f, 0.88f, 0.55f) : new Vector3(1.25f, 0.2f, 0.06f);
            foreach (var edge in new[] { -1f, 1f })
            {
                var z = shop.Center.Z + (edge * ((shop.Size.X / 2f) - 0.4f));
                var center = new Vector3(shop.Center.X, 2.3f, z) + (shop.Normal * 0.32f);
                var blocked = Fixtures.Any(f => f.Kind == 0 && MathF.Sign(f.Center.X) == MathF.Sign(center.X) && MathF.Abs(f.Center.Z - z) < 1f)
                    || Signs.Any(s => s.Across && MathF.Sign(s.Center.X) == MathF.Sign(center.X) && MathF.Abs(s.Center.Z - z) < 0.8f && s.Center.Y - (s.Size.Y / 2f) < 3f);
                if (!blocked)
                {
                    yield return new VilleLantern(center, shop.Normal, color);
                }
            }
        }
    }

    /// <summary>
    /// Distributeurs contre les façades (côté, z, tourné) : deux sur le trottoir que longe la caméra, deux en face. Celui de z = 98,2 est
    /// tourné vers le trottoir qui arrive, dos à un muret de parpaings (VilleProps) : la caméra qui longe la façade voit sa vitrine de face.
    /// </summary>
    private static readonly (float Side, float Z, bool Turned)[] VendingSpots = [(1f, 86.4f, false), (1f, 98.2f, true), (-1f, 41.5f, false), (-1f, 131.8f, false)];

    /// <summary>Distance de la façade au milieu d'un distributeur tourné vers le trottoir.</summary>
    public const float TurnedVendingInset = 0.52f;

    /// <summary>Tout tirage du plan tient sur 20 bits : un float des sommets le garde exact, panneau et lumière clignotent donc ensemble.</summary>
    public const int SeedMask = 0xFFFFF;

    public static VilleLayout Create(bool light)
    {
        var random = new Random(20261102);

        // Tirage à part pour la mise en scène des enseignes : la suite principale reste la même, parcelles et lampadaires ne bougent pas.
        var staging = new Random(20261103);
        var lots = new List<VilleLot>();
        var signs = new List<VilleSignSlot>();
        Vector3[] palette = [new(1f, 0.16f, 0.42f), new(0.1f, 0.75f, 1f), new(1f, 0.55f, 0.12f), new(0.45f, 1f, 0.55f), new(0.7f, 0.3f, 1f)];
        Vector3[] warm = [new(1f, 0.86f, 0.68f), new(1f, 0.8f, 0.58f), new(1f, 0.92f, 0.8f)];
        foreach (var side in new[] { -1f, 1f })
        {
            var z = StreetStart;
            while (z < StreetEnd)
            {
                var width = 8f + (10f * random.NextSingle());
                var start = z;
                var end = z + width;
                var crossing = Array.FindIndex(CrossStreets, c => end > c - (CrossStreetWidth / 2f) && start < c + (CrossStreetWidth / 2f));
                if (crossing >= 0)
                {
                    // La dernière parcelle avant le carrefour va jusqu'au coin : pas de terrain vague à l'angle.
                    var corner = CrossStreets[crossing] - (CrossStreetWidth / 2f);
                    if (lots.Count > 0 && lots[^1].Side == side && lots[^1].ZMax < corner)
                    {
                        lots[^1] = lots[^1] with { ZMax = corner };
                    }

                    z = CrossStreets[crossing] + (CrossStreetWidth / 2f);
                    continue;
                }

                var height = 12f + (46f * MathF.Pow(random.NextSingle(), 1.6f));
                lots.Add(new VilleLot(side, z, z + width, 14f + (10f * random.NextSingle()), height, random.Next() & SeedMask));

                // Une enseigne ou deux par parcelle ; certaines parcelles n'en ont aucune. Jamais toujours à la même place
                // ni à la même hauteur. Rez-de-chaussée pour la moitié, étages pour un tiers, haut de façade pour le reste (immeuble assez
                // haut) ; petits drapeaux en bas, grands et étroits aux étages, parfois deux l'un sur l'autre ; décalage tiré sur toute la
                // parcelle. Tout vient du tirage à part (staging) : parcelles, lampadaires et boutiques ne bougent pas.
                var bare = staging.NextSingle() < BareLots;
                var count = light ? 1 : 1 + random.Next(2);
                var lastTop = 0f;
                for (var k = 0; k < count; k++)
                {
                    var size = new Vector2(2f + (random.NextSingle() * (width - 3f)), 0.8f + (1.6f * random.NextSingle()));
                    random.NextSingle();
                    var neon = palette[random.Next(palette.Length)];
                    var seed = random.Next() & SeedMask;
                    var color = staging.NextSingle() < WarmSigns ? warm[staging.Next(warm.Length)] : neon;
                    var across = staging.NextSingle() < AcrossSigns;
                    var tierRoll = staging.NextSingle();
                    var rise = staging.NextSingle();
                    var slide = staging.NextSingle();
                    var shape = staging.NextSingle();
                    var stackRoll = staging.NextSingle();
                    var stackSeed = staging.Next() & SeedMask;
                    if (bare)
                    {
                        continue;
                    }

                    var tier = tierRoll < 0.5f ? 0 : tierRoll < 0.83f || height < 15f ? 1 : 2;
                    var face = across
                        ? tier == 0
                            ? new Vector2(0.6f + (0.35f * shape), 1.0f + (0.7f * rise))
                            : new Vector2(0.8f + (0.4f * shape), 3f + (3f * rise))
                        : tier == 1 && shape < 0.3f
                            ? new Vector2(0.7f + shape, 2.5f + (2f * rise))
                            : size;
                    var bottom = tier switch
                    {
                        0 => 3.2f + rise,
                        1 => 6f + (5f * slide * rise),
                        _ => height - 1.4f - face.Y,
                    };

                    // Deux enseignes de la même parcelle ne se chevauchent pas, et rien ne dépasse du toit.
                    bottom = MathF.Max(bottom, lastTop + (k > 0 ? 0.6f : 0f));
                    bottom = MathF.Min(bottom, height - 1.2f - face.Y);
                    if (bottom < 3.2f)
                    {
                        continue;
                    }

                    var free = MathF.Max(0f, width - (across ? 1.2f : face.X + 1f));
                    var along = z + (across ? 0.6f : (face.X / 2f) + 0.5f) + (free * slide);
                    var center = bottom + (face.Y / 2f);
                    lastTop = bottom + face.Y;
                    if (across)
                    {
                        var x = (FacadeX - 0.12f - (face.X / 2f)) * side;
                        signs.Add(new VilleSignSlot(new Vector3(x, center, along), -Vector3.UnitZ, face, color, seed, true));

                        // Parfois un second drapeau, grand et étroit, au-dessus du petit.
                        if (tier == 0 && stackRoll < 0.25f && height >= 15f)
                        {
                            var upper = new Vector2(face.X + 0.2f, 2.5f + (2.5f * stackRoll * 4f));
                            var upperBottom = lastTop + 0.5f;
                            if (upperBottom + upper.Y < height - 1.2f)
                            {
                                var upperX = (FacadeX - 0.12f - (upper.X / 2f)) * side;
                                signs.Add(new VilleSignSlot(new Vector3(upperX, upperBottom + (upper.Y / 2f), along), -Vector3.UnitZ, upper, staging.NextSingle() < 0.5f ? color : neon, stackSeed, true));
                                lastTop = upperBottom + upper.Y;
                            }
                        }
                    }
                    else
                    {
                        signs.Add(new VilleSignSlot(new Vector3((FacadeX - 0.05f) * side, center, along), new Vector3(-side, 0f, 0f), face, color, seed));
                    }
                }

                z += width;
            }
        }

        // Lampadaires en quinconce, tous les 26 mètres de chaque côté.
        var lamps = new List<VilleLamp>();
        for (var k = 0; ; k++)
        {
            var z = StreetStart + (k * 13f);
            if (z > StreetEnd)
            {
                break;
            }

            var side = k % 2 == 0 ? -1f : 1f;

            // Jamais un mât au milieu d'une rue transversale : il recule jusqu'au trottoir du coin.
            foreach (var c in CrossStreets)
            {
                if (MathF.Abs(z - c) < RoadHalfWidth + 0.4f)
                {
                    z = c + ((z < c ? -1f : 1f) * (RoadHalfWidth + 1.2f));
                }
            }

            // Trois familles qui se distinguent dans la brume : diodes blanc froid vers 5 500 K (un mât sur trois), vieux sodium orangé vers
            // 2 200 K (un sur trois), blanc chaud vers 3 000 K pour les autres.
            var foot = new Vector3((RoadHalfWidth + 0.6f) * side, SidewalkHeight, z);
            var color = (k % 3) switch
            {
                1 => new Vector3(0.84f, 0.92f, 1f),
                2 => new Vector3(1f, 0.6f, 0.27f),
                _ => new Vector3(1f, 0.8f, 0.56f),
            };
            lamps.Add(new VilleLamp(foot, new Vector3((RoadHalfWidth - 0.8f) * side, 6.4f, z), color, 22f));
        }

        // La seule ruelle est ouverte ici. Tout tirage qui numérote les parcelles (les boutiques) vient après, sur ce tableau-ci.
        // Les deux immeubles qui bordent la ruelle dépassent ses murs (18 et 21 m) : aucun mur de brique ne sort au-dessus d'un toit.
        VilleLot[] finalLots =
        [
            .. VilleAlley.CutLots(lots).Select(lot => lot with
            {
                Seed = lot.Seed & SeedMask,
                Height = lot.Side > 0f && lot.ZMax > VilleAlley.ZMin - 1f && lot.ZMin < VilleAlley.ZMax + 1f ? MathF.Max(lot.Height, AlleyNeighbourHeight) : lot.Height,
            }),
        ];
        VilleSignSlot[] drawn =
        [
            .. VilleAlley.CutSigns(signs).Where(sign => !(sign.Across && sign.Center.X > 0f && SidewalkBlades.Any(blade => MathF.Abs(blade.Center.Z - sign.Center.Z) < 1f))),
            .. SidewalkBlades,
        ];

        // Les choisies en dernier : les tirées gardent leur rang.
        VilleSignSlot[] finalSigns = [.. drawn, .. FacingSigns.Where(chosen => !drawn.Any(sign => chosen.Touches(sign)))];

        // Boutiques : tirées d'après chaque parcelle, sans toucher à la suite principale, après la coupe pour que VilleShop.Lot reste juste.
        var shops = new List<VilleShop>();
        for (var i = 0; i < finalLots.Length; i++)
        {
            AddShops(shops, i, finalLots[i], new Random(finalLots[i].Seed ^ 0x5A17), light);
        }

        return new VilleLayout(finalLots, [.. lamps], finalSigns, [.. shops], PlaceFixtures());
    }

    // Distributeurs adossés aux façades, puis le disque allumé de chaque feu : rouge pour la rue, aux quatre angles des carrefours.
    private static VilleFixture[] PlaceFixtures()
    {
        var fixtures = new List<VilleFixture>();
        foreach (var (side, z, turned) in VendingSpots)
        {
            // Centre de la face allumée : 0,715 m devant le mur, ou devant le muret pour un distributeur tourné.
            var normal = turned ? -Vector3.UnitZ : new Vector3(-side, 0f, 0f);
            var center = turned
                ? new Vector3(side * (FacadeX - TurnedVendingInset), SidewalkHeight + 1.12f, z)
                : new Vector3(side * (FacadeX - 0.01f), SidewalkHeight + 1.12f, z) + (normal * 0.715f);
            fixtures.Add(new VilleFixture(center, normal, new Vector3(1.95f, 2.15f, 2.4f), 0));
        }

        foreach (var c in CrossStreets)
        {
            foreach (var side in new[] { -1f, 1f })
            {
                foreach (var face in new[] { -1f, 1f })
                {
                    var look = new Vector3(0f, 0f, face > 0f ? -1f : 1f);
                    var foot = new Vector3(side * (RoadHalfWidth + 0.5f), SidewalkHeight, c + (face * ((CrossStreetWidth / 2f) - 0.6f)));
                    fixtures.Add(new VilleFixture(foot + new Vector3(0f, 3f, 0f) + (look * 0.25f), look, new Vector3(14f, 0.9f, 0.35f), 1));
                }
            }
        }

        return [.. fixtures];
    }

    /// <summary>
    /// Mode léger : places (z) du trottoir de la caméra où la boutique est ouverte, et de ce genre, quel que soit son tirage. Fermées, ces deux
    /// longues façades laisseraient le bord de l'image noir au début de la marche, puis devant la ruelle.
    /// </summary>
    internal static readonly (float Z, int Kind)[] AlwaysOpenLight = [(42f, 2), (115f, 1)];

    /// <summary>Découpe le rez-de-chaussée en une à trois boutiques, en gardant de la place pour la porte des étages.</summary>
    private static void AddShops(List<VilleShop> shops, int index, in VilleLot lot, Random random, bool light)
    {
        var width = lot.ZMax - lot.ZMin;
        const float margin = 0.45f;
        const float doorZone = 1.9f;
        var doorAtStart = random.NextSingle() < 0.5f;
        var from = lot.ZMin + (doorAtStart ? doorZone : margin);
        var to = lot.ZMax - (doorAtStart ? margin : doorZone);

        // Une parcelle coupée par la ruelle peut être trop étroite pour une vitrine (mode léger) : aucune boutique, jamais de largeur négative.
        if (to - from < 1.2f)
        {
            return;
        }

        var units = width < 9.5f ? 1 : width < 14f ? 1 + random.Next(2) : 2 + random.Next(2);
        var cuts = new float[units + 1];
        for (var k = 0; k <= units; k++)
        {
            cuts[k] = from + ((to - from) * k / units);
        }

        for (var k = 1; k < units; k++)
        {
            cuts[k] += (random.NextSingle() - 0.5f) * 0.6f * (to - from) / units;
        }

        Vector3[] tones = [new(0.92f, 0.96f, 1f), new(1f, 0.62f, 0.3f), new(0.68f, 0.86f, 1f), new(1f, 0.72f, 0.42f)];
        for (var k = 0; k < units; k++)
        {
            var a = cuts[k] + (k > 0 ? 0.2f : 0f);
            var b = cuts[k + 1] - (k < units - 1 ? 0.2f : 0f);
            var open = random.NextSingle() < 0.68f;
            var kind = random.Next(tones.Length);
            foreach (var chosen in AlwaysOpenLight)
            {
                if (light && lot.Side > 0f && chosen.Z > a && chosen.Z < b)
                {
                    (open, kind) = (true, chosen.Kind);
                }
            }

            var size = new Vector2(b - a, ShopTop);
            var center = new Vector3(lot.Side * FacadeX, ShopTop / 2f, (a + b) / 2f);
            shops.Add(new VilleShop(index, center, new Vector3(-lot.Side, 0f, 0f), size, open ? tones[kind] : Vector3.Zero, kind, open, random.Next() & SeedMask));
        }
    }
}
