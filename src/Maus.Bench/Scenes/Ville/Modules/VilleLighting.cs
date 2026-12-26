using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Lumières : lampadaires, vitrines, plafonniers des portes, enseignes, distributeurs et feux de carrefour, triés par zones du sol
/// (une grille fixe, faite au chargement : les sources ne bougent pas) ; ombres fixes des lampadaires et des vitrines, rendues une fois
/// dans un atlas à lui (8192 de côté, 2048 en mode léger), lues avec une pénombre qui s'élargit selon la distance de l'obstacle (PCSS) ;
/// ombres de contact par marche dans la profondeur de l'image, vers chaque source ; assombrissement des contacts ; feux de voitures lointains (<see cref="VilleTraffic"/>), dans l'image (leur reflet est fait par
/// <see cref="VilleReflections"/>), et faisceaux de leurs phares, de vraies lumières qui bougent.
/// Registres posés pour tous les modules (passes 3 et 5 à 8) : t9 sources, t10 zones, t11 sources par zone, t12 vues des ombres
/// (<see cref="VilleShadowView.RowsPerView"/> lignes chacune), t13 atlas des ombres. Les fenêtres allumées des étages sont dessinées par les immeubles (pièces tirées au hasard) : leur lumière
/// sur la rue est sous le seuil visible (voir <see cref="VilleLightList"/>), elle n'entre pas dans le tampon.
/// Les lumières de la ruelle (<see cref="VilleAlleyLighting"/>) sont en fin du tampon, hors des zones, avec leurs ombres, et leur lumière
/// dans la pluie de la ruelle (cônes sous les lampes murales) est dessinée ici, en passe 5 ; pas en mode léger, où la ruelle les éclaire.
/// </summary>
internal sealed class VilleLighting : IVilleModule, IVilleCompute, IVilleShadowSource, IVilleLightSource, IVilleResolve
{
    private IBuffer? _lights;
    private IBuffer? _cells;
    private IBuffer? _cellLights;
    private IBuffer? _shadowMatrices;
    private IBuffer? _carLamps;
    private IPipeline? _resolve;
    private IPipeline? _carCores;
    private IPipeline? _carHalos;
    private IPipeline? _carBeams;
    private IPipeline? _alleyAir;
    private ITexture? _atlas;
    private VilleShadowView[] _shadowViews = [];
    private VilleCarLamp[] _carLampData = [];
    private int _carLampCount;
    private int _beamCount;
    private int _count;
    private bool _shadowsDrawn;
    private bool _ownAtlas;
    private Vector4 _without;

    // Réglage d'essai, comme MAUS_VILLE_SANS : MAUS_VILLE_LUMIERES_SANS=douces,contact,cones retire les ombres douces (lecture simple de
    // l'atlas), les ombres de contact, ou la lumière des lampes de la ruelle dans sa pluie, pour voir et chronométrer ce que chacune
    // apporte.
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_VILLE_LUMIERES_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    public string Name => "lumieres";

    /// <summary>Ombres fixes : toutes les vues à la première image, puis aucune.</summary>
    public int ShadowViewCount => _shadowsDrawn ? 0 : _shadowViews.Length;

    public int LightCount => _count;

    public void Load(VilleLoad load)
    {
        var device = load.Device;
        var light = load.Light;
        // Ruelle, hors du mode léger : ses vues d'ombre sont prises avant les vitrines, qui gardent les petites cases restantes.
        var alley = light ? [] : VilleAlleyLighting.Create();
        var list = VilleLightList.Create(load.Layout, light, alley.Count(a => a.Eye is { Large: true }), alley.Count(a => a.Eye is { Large: false }));
        var grid = VilleLightGrid.Create(list.Lights, light ? VilleLightGrid.LightPerCell : VilleLightGrid.FullPerCell);
        _without = new Vector4(Removed.Contains("douces") ? 1f : 0f, Removed.Contains("contact") ? 1f : 0f, 0f, 0f);
        var lights = new List<VilleLightData>(list.Lights);
        var eyes = new List<VilleShadowEye>(list.ShadowEyes);
        foreach (var (source, eye) in alley)
        {
            var view = -1f;
            if (eye is { } e)
            {
                view = eyes.Count;
                eyes.Add(e);
            }

            lights.Add(source with { Kind = source.Kind with { Y = view } });
        }

        _count = lights.Count;

        // Atlas à lui : un atlas de 4096 laisserait 3 cm par texel sous un lampadaire ; ici 1024 texels par lampe et 512 par vitrine.
        // Dessiné une seule fois : il ne coûte que sa mémoire (256 Mo) et ses lectures. En mode léger, l'atlas commun (VilleTargets, 2048)
        // suffit.
        var atlasSize = VilleShadowView.AtlasSize(light);
        var common = load.Targets.ShadowAtlas;
        _ownAtlas = common is null || atlasSize != load.Targets.ShadowAtlasSize;
        _atlas = _ownAtlas ? device.CreateTexture(TextureDesc.DepthTarget(atlasSize, atlasSize, "Ville : atlas des ombres fines")) : common;
        _shadowViews = VilleShadowView.Create(eyes, atlasSize);
        var matrices = new Vector4[_shadowViews.Length * VilleShadowView.RowsPerView];
        for (var i = 0; i < _shadowViews.Length; i++)
        {
            _shadowViews[i].WriteRows(matrices.AsSpan(i * VilleShadowView.RowsPerView, VilleShadowView.RowsPerView), atlasSize);
        }

        _lights = device.CreateBuffer(new BufferDesc(_count * (long)VilleLightData.Stride, BufferUsage.Structured, VilleLightData.Stride, "Ville : lumières"), MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(lights)));
        _cells = device.CreateBuffer(new BufferDesc(grid.Cells.Length * 8L, BufferUsage.Structured, 8, "Ville : zones des lumières"), MemoryMarshal.AsBytes(grid.Cells.AsSpan()));
        _cellLights = device.CreateBuffer(new BufferDesc(Math.Max(1, grid.Indices.Length) * 4L, BufferUsage.Structured, 4, "Ville : lumières par zone"), MemoryMarshal.AsBytes(grid.Indices.AsSpan()));
        _shadowMatrices = device.CreateBuffer(new BufferDesc(Math.Max(VilleShadowView.RowsPerView, matrices.Length) * 16L, BufferUsage.Structured, 16, "Ville : matrices des ombres"), MemoryMarshal.AsBytes(matrices.AsSpan()));

        _carLampData = new VilleCarLamp[VilleTraffic.MaxLamps + VilleTraffic.MaxBeams];
        _carLamps = device.CreateBuffer(new BufferDesc(_carLampData.Length * (long)VilleCarLamp.Stride, BufferUsage.Structured, VilleCarLamp.Stride, "Ville : feux des voitures"));

        _resolve = device.CreatePipeline(load.Resolve("Ville : lumières", load.Shader("ville_lighting.hlsl", "ResolvePS", "ps_5_0"), BlendMode.Additive));
        // Feux : le cœur écrit la profondeur, le halo non (voir ville_lumieres_feux.hlsl). Leur reflet dans le sol est fait source par
        // source par VilleReflections (passe 6), avec la même loi de traînée que le reste du sol : ils ne sont plus dessinés dans l'image du sol.
        var lampVs = load.Shader("ville_lumieres_feux.hlsl", "LampVS", "vs_5_0");
        var lampPs = load.Shader("ville_lumieres_feux.hlsl", "LampPS", "ps_5_0");
        var overlay = VilleLoad.Overlay("Ville : feux des voitures", lampVs, lampPs, [], BlendMode.Additive);
        _carHalos = device.CreatePipeline(overlay);
        _carCores = device.CreatePipeline(overlay with { Name = "Ville : cœur des feux des voitures", Depth = DepthMode.TestWrite });
        _carBeams = device.CreatePipeline(new GraphicsPipelineDesc(
            "Ville : faisceaux des phares", load.Shader("ville_lumieres_phares.hlsl", "BeamVS", "vs_5_0"), load.Shader("ville_lumieres_phares.hlsl", "BeamPS", "ps_5_0"),
            [], BlendMode.Additive, DepthMode.None, CullMode.None, [PixelFormat.Rgba16Float]));

        if (alley.Length > 0 && !Removed.Contains("cones"))
        {
            _alleyAir = device.CreatePipeline(load.Resolve("Ville : lampes de la ruelle dans la pluie", load.Shader("ville_lumieres_ruelle.hlsl", "AirPS", "ps_5_0"), BlendMode.Additive));
        }
    }

    public void Compute(VilleFrame frame)
    {
        // Feux des voitures de cette image, d'après le temps seul, avant la passe 5 qui les dessine.
        var span = _carLampData.AsSpan();
        _carLampCount = VilleTraffic.Fill(frame.Constants.Time, span[..VilleTraffic.MaxLamps], span.Slice(VilleTraffic.MaxLamps, VilleTraffic.MaxBeams), out _beamCount);
        frame.Commands.UpdateBuffer<VilleCarLamp>(_carLamps!, span);
    }

    public void BeginShadowView(VilleFrame frame, int view)
    {
        var cmd = frame.Commands;
        if (view > 0)
        {
            // Chaque vue est un lot à part : une commande trop longue ferait croire à Windows que la carte est bloquée.
            cmd.Flush();
        }
        else if (_ownAtlas)
        {
            // La route vide l'atlas commun ; celui-ci est au module.
            cmd.ClearDepth(_atlas!, 1f);
        }

        var shadow = _shadowViews[view];
        cmd.SetRenderTarget(null, _atlas);
        cmd.SetViewport(shadow.Tile.X, shadow.Tile.Y, shadow.Tile.Z, shadow.Tile.Z);
        cmd.SetScissor((int)shadow.Tile.X, (int)shadow.Tile.Y, (int)(shadow.Tile.X + shadow.Tile.Z), (int)(shadow.Tile.Y + shadow.Tile.Z));
        var constants = frame.ShadowConstants(shadow.ViewProj, shadow.Eye);
        cmd.SetConstants(0, constants);

        // Les objets choisissent leurs niveaux de détail d'après frame.Constants : la vue part de la lampe, pas de la caméra. La route
        // rend la caméra après la dernière vue (VilleRoute.Shadows).
        frame.Constants = constants;

        _shadowsDrawn = true;
    }

    public void BindLights(VilleFrame frame)
    {
        var cmd = frame.Commands;
        cmd.SetBuffer(9, _lights);
        cmd.SetBuffer(10, _cells);
        cmd.SetBuffer(11, _cellLights);
        cmd.SetBuffer(12, _shadowMatrices);
        cmd.SetTexture(13, _shadowsDrawn ? _atlas : null);
    }

    public void Resolve(VilleFrame frame)
    {
        var cmd = frame.Commands;
        var post = frame.Post;
        cmd.SetPipeline(_resolve!);
        frame.SetModuleConstants(_without);
        cmd.SetTexture(0, frame.Targets.Albedo);
        cmd.SetTexture(1, frame.Targets.Normal);
        cmd.SetTexture(8, post.Depth);
        frame.Context.DrawFullscreenInBands(2);

        // Lampes de la ruelle dans sa pluie, si la ruelle peut être vue : les pixels dont le rayon la manque sortent tout de suite.
        if (_alleyAir is not null && VilleAlleyLighting.MayBeSeen(frame.Constants.ViewProjNoJitter))
        {
            cmd.SetPipeline(_alleyAir);
            frame.Context.DrawFullscreenInBands(2);
        }

        // Faisceaux des phares : lumières qui bougent, lues sur le G-buffer et la profondeur, encore posés.
        if (_beamCount > 0)
        {
            cmd.SetPipeline(_carBeams!);
            frame.SetModuleConstants(default, new Vector4(VilleTraffic.MaxLamps, 0f, 0f, 0f));
            cmd.SetBuffer(2, _carLamps);
            cmd.Draw(6, _beamCount);
            cmd.SetBuffer(2, null);
        }

        // Feux des voitures : additifs, testés contre la profondeur, qui ne peut donc plus être lue.
        cmd.SetTexture(8, null);
        if (_carLampCount > 0)
        {
            cmd.SetRenderTarget(post.HdrColor, post.Depth);
            cmd.SetBuffer(0, _carLamps);
            cmd.SetPipeline(_carCores!);
            frame.SetModuleConstants(new Vector4(0f, 1f, 1f, 0f));
            cmd.Draw(6, _carLampCount);
            cmd.SetPipeline(_carHalos!);
            frame.SetModuleConstants(new Vector4(0f, 2f, 1f, 0f));
            cmd.Draw(6, _carLampCount);
            cmd.SetBuffer(0, null);
            cmd.SetRenderTarget(post.HdrColor);
        }
    }

    public void Dispose()
    {
        _lights?.Dispose();
        _cells?.Dispose();
        _cellLights?.Dispose();
        _shadowMatrices?.Dispose();
        _carLamps?.Dispose();
        _resolve?.Dispose();
        _carCores?.Dispose();
        _carHalos?.Dispose();
        _carBeams?.Dispose();
        _alleyAir?.Dispose();
        if (_ownAtlas)
        {
            _atlas?.Dispose();
        }
    }
}

/// <summary>
/// Une source du tampon t9 (struct VilleLight de ville_lights.hlsli, même ordre).
/// </summary>
/// <param name="PositionRadius">Position (xyz), portée (w), au-delà de laquelle elle n'éclaire plus rien.</param>
/// <param name="Color">Couleur multipliée par l'intensité (rgb) ; w = tirage du clignotement d'une enseigne, ou -1.</param>
/// <param name="Direction">Sens principal de l'émission (xyz) ; w : lampadaire, part vers le haut ; enseigne, débord derrière la face ;
/// ouverture, étalement de la pénombre.</param>
/// <param name="Shape">Ouverture seulement : x du plan de la vitre ou du seuil, demi-largeur le long de z, bas et haut.</param>
/// <param name="Kind">x = sorte (<see cref="VilleLightKind"/>), y = vue d'ombre ou -1, z = rayon de la source (adoucit le pied de la lumière),
/// w = taille de la source pour la pénombre des ombres (mètres), ou 0.</param>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VilleLightData(Vector4 PositionRadius, Vector4 Color, Vector4 Direction, Vector4 Shape, Vector4 Kind)
{
    public const int Stride = 80;

    public Vector3 Position => new(PositionRadius.X, PositionRadius.Y, PositionRadius.Z);

    public float Radius => PositionRadius.W;

    /// <summary>Intensité la plus forte, pour trier les sources d'une zone.</summary>
    public float Strength => MathF.Max(Color.X, MathF.Max(Color.Y, Color.Z));
}

/// <summary>Sortes de sources, mêmes numéros que ville_lights.hlsli.</summary>
internal static class VilleLightKind
{
    /// <summary>Lampadaire : surtout vers le bas, avec une ombre fixe.</summary>
    public const float Lamp = 0f;

    /// <summary>Enseigne, distributeur, feu : une face qui rayonne devant elle, ou dans tous les sens si sa direction est nulle.</summary>
    public const float Panel = 1f;

    /// <summary>Lumière d'intérieur qui ne sort que par une ouverture : vitrine, renfoncement de porte.</summary>
    public const float Opening = 2f;
}

/// <summary>
/// Les sources de la rue, tirées du plan commun et rangées à l'échelle de lumière de PLAN.md. Intensité en unités de l'image HDR multipliées
/// par des mètres carrés : une surface claire (albédo 0,35) à d mètres, face à la source, prend environ 0,11 × intensité / d².
/// Fenêtres des étages, calcul : une fenêtre allumée de 0,4 à 1,2 sur 2 m² donne au plus 2,4 ; à 16 m, la façade d'en face reçoit 0,001,
/// sous le grain du film. Elles restent donc dans le shader des immeubles, sans source ici.
/// </summary>
internal static class VilleLightList
{
    /// <summary>Lampadaire : 70 à 6 m donne environ 2 d'éclairement au pied du mât, 0,1 à 0,2 de luminance sur la façade voisine (échelle : façade éclairée).</summary>
    public const float LampIntensity = 70f;

    public const float LampRadius = 24f;

    /// <summary>La source d'un lampadaire, un peu sous la vasque (VilleProps la dessine 6 à 9 cm sous la tête du plan).</summary>
    public const float LampDrop = 0.25f;

    /// <summary>Fond de la vitre des vitrines (VilleBuildings : 22 cm derrière la façade), bas et haut du verre.</summary>
    public const float ShopGlassDepth = 0.22f;

    public const float ShopGlassBottom = 0.42f;

    public const float ShopGlassTop = VilleLayout.ShopTop - 0.3f;

    /// <summary>Lumière de la boutique, au fond, à mi-hauteur haute : la tache sur le trottoir prend la forme de la vitrine.</summary>
    private const float ShopLightDepth = 1.6f;

    private const float ShopLightHeight = 2.1f;

    /// <summary>
    /// Plafonnier des portes d'immeuble (VilleBuildings : 2,56 à 2,62 m, 0,45 à 0,6 m derrière la façade, luminance 7) : de quoi voir la porte,
    /// les joues et le seuil ; un mètre devant, sur le trottoir, un vingtième de ce que donne un lampadaire à son pied.
    /// </summary>
    private const float DoorIntensity = 2.6f;

    /// <summary>Demi-largeur du renfoncement d'une porte, entre ses piles (VilleBuildings).</summary>
    private const float DoorHalfWidth = 0.72f;

    /// <summary>Taille de la vasque d'un lampadaire, pour la pénombre de ses ombres.</summary>
    public const float LampShadowSize = 0.32f;

    /// <summary>
    /// Sources de la rue et leurs vues d'ombre. <paramref name="reservedLarge"/> et <paramref name="reservedSmall"/> : cases de l'atlas
    /// gardées pour d'autres vues (la ruelle), que les vitrines ne prennent pas.
    /// </summary>
    public static (VilleLightData[] Lights, VilleShadowEye[] ShadowEyes) Create(VilleLayout layout, bool light, int reservedLarge = 0, int reservedSmall = 0)
    {
        var lights = new List<VilleLightData>();
        var eyes = new List<VilleShadowEye>();

        // Lampadaires : même teinte que leur vasque, à peine plus ou moins forts d'un mât à l'autre (lampes d'âges différents).
        for (var i = 0; i < layout.Lamps.Count; i++)
        {
            var lamp = layout.Lamps[i];
            var age = LampAge(i);
            var position = lamp.Head - new Vector3(0f, LampDrop, 0f);
            var shadow = eyes.Count < VilleShadowView.MaxViews ? eyes.Count : -1;
            if (shadow >= 0)
            {
                eyes.Add(new VilleShadowEye(position, -Vector3.UnitY, Vector3.UnitZ, VilleShadowView.Near, LampRadius, true));
            }

            lights.Add(new VilleLightData(
                new Vector4(position, LampRadius),
                new Vector4(lamp.Color * LampIntensity * age, -1f),
                new Vector4(0f, -1f, 0f, 0.12f),
                default,
                new Vector4(VilleLightKind.Lamp, shadow, 0.3f, LampShadowSize)));
        }

        // Vitrines ouvertes qui ont une ombre : les plus proches du trajet de la caméra, dans les petites cases laissées par les lampadaires.
        var shadowShops = ShadowShops(layout, VilleShadowView.SmallSlots(eyes.Count + reservedLarge, light) - reservedSmall);

        // Vitrines ouvertes : la lumière du fond de la boutique, qui ne passe que par le verre.
        for (var s = 0; s < layout.Shops.Count; s++)
        {
            var shop = layout.Shops[s];
            if (!shop.Open)
            {
                continue;
            }

            var level = shop.Kind switch
            {
                0 => 3.2f,
                1 => 2.2f,
                2 => 2.6f,
                _ => 1.6f,
            };
            var area = shop.Size.X * (ShopGlassTop - ShopGlassBottom);
            var intensity = level * area * 1.8f;
            var side = -shop.Normal.X;
            var glassX = side * (VilleLayout.FacadeX + ShopGlassDepth);
            var position = new Vector3(side * (VilleLayout.FacadeX + ShopGlassDepth + ShopLightDepth), ShopLightHeight, shop.Center.Z);
            var radius = Math.Clamp(2.4f * MathF.Sqrt(intensity), 7f, 17f);

            // Vue d'ombre depuis la lumière, regard vers la rue ; son plan proche est juste devant la façade, pour que le mur et le verre
            // n'y soient pas. Pénombre d'une source large comme la moitié de la vitrine : tout le plafond de la boutique éclaire.
            var shadow = -1;
            if (shadowShops.Contains(s))
            {
                shadow = eyes.Count;
                eyes.Add(new VilleShadowEye(position, shop.Normal, Vector3.UnitY, ShopGlassDepth + ShopLightDepth + 0.1f, radius, false));
            }

            lights.Add(new VilleLightData(
                new Vector4(position, radius),
                new Vector4(shop.Color * intensity, -1f),
                new Vector4(shop.Normal, 1.1f / ShopLightDepth),
                new Vector4(glassX, shop.Size.X / 2f, ShopGlassBottom, ShopGlassTop),
                new Vector4(VilleLightKind.Opening, shadow, 0.6f, Math.Clamp(shop.Size.X * 0.25f, 0.4f, 1.2f))));
        }

        // Plafonnier de chaque porte d'immeuble, tourné vers le bas et un peu vers la rue : il éclaire la porte, les joues et le seuil, et un peu
        // le trottoir devant.
        foreach (var door in Doors(layout))
        {
            // Mode léger : seulement le long du trajet de la caméra.
            if (light && door.Y is < -10f or > 140f)
            {
                continue;
            }

            var side = MathF.Sign(door.X);
            lights.Add(new VilleLightData(
                new Vector4(side * (VilleLayout.FacadeX + 0.5f), 2.52f, door.Y, 6f),
                new Vector4(new Vector3(1f, 0.8f, 0.58f) * DoorIntensity, -1f),
                new Vector4(Vector3.Normalize(new Vector3(-side * 0.35f, -0.94f, 0f)), 1.2f / 0.5f),
                new Vector4(side * VilleLayout.FacadeX, DoorHalfWidth, 0f, 2.62f),
                new Vector4(VilleLightKind.Opening, -1f, 0.15f, 0f)));
        }

        // Enseignes : un caisson (luminance 1 à 2,4) ou des tubes (6 à 14 sur environ un sixième de la face), à l'échelle de PLAN.md : même
        // ordre d'intensité. Elles clignotent avec leur panneau, et suivent le dessin du module des enseignes : éteinte, aucune lumière ;
        // lettres mortes, moins ; la teinte de leurs tubes ou de leur face.
        // La source est 0,3 m sous l'enseigne, tournée vers le trottoir : elle n'éclaire pas sa propre face. Plus forte que la face seule
        // (luminance 8 et 7, contre 2,4 au plus pour une face) : le caisson rayonne aussi par ses côtés et ses tubes nus, et une enseigne doit teinter
        // nettement le trottoir mouillé, le distributeur et le mur sous elle (un caisson de 3 m² vaut environ la moitié d'un lampadaire).
        foreach (var (sign, color, scale) in LitSigns(layout))
        {
            var warm = sign.Color.Y > 0.75f && sign.Color.Z > 0.5f && sign.Color.X > 0.95f;
            var luminance = warm ? 8f : 7f;
            var intensity = MathF.Min(luminance * sign.Size.X * sign.Size.Y, 40f) * scale;
            var below = sign.Center - new Vector3(0f, (sign.Size.Y / 2f) + 0.3f, 0f);
            var position = sign.Across ? below : below + (sign.Normal * 0.3f);
            var direction = sign.Across ? Vector3.Zero : Vector3.Normalize(sign.Normal - new Vector3(0f, 1f, 0f));
            lights.Add(new VilleLightData(
                new Vector4(position, Math.Clamp(3f * MathF.Sqrt(intensity), 5f, 12f)),
                new Vector4(color * intensity, sign.Seed),
                new Vector4(direction, 0.25f),
                default,
                new Vector4(VilleLightKind.Panel, -1f, Math.Clamp(0.5f * MathF.Max(sign.Size.X, sign.Size.Y), 0.3f, 1.2f), 0f)));

            // Une enseigne murale est à quelques centimètres de son mur : il prend sa couleur tout autour. Source sur le bord haut, à
            // 8 cm du mur, en retrait du plan de la face (10 à 13 cm du mur) : la face de l'enseigne ne la reçoit pas, sinon une limite
            // d'ombre nette en biais la traverse. Source large (la moitié de l'enseigne) : une lueur étalée autour du caisson.
            if (!sign.Across)
            {
                var wash = intensity * 0.5f;
                var above = sign.Center + new Vector3(0f, (sign.Size.Y / 2f) + 0.05f, 0f) + (sign.Normal * 0.03f);
                lights.Add(new VilleLightData(
                    new Vector4(above, Math.Clamp(2.5f * MathF.Sqrt(wash), 4f, 7f)),
                    new Vector4(color * wash, sign.Seed),
                    new Vector4(Vector3.Zero, 0.25f),
                    default,
                    new Vector4(VilleLightKind.Panel, -1f, Math.Clamp(0.5f * MathF.Max(sign.Size.X, sign.Size.Y), 0.3f, 1.2f), 0f)));
            }
        }

        // Distributeurs (face de 0,9 × 1,1 m) et disques des feux rouges.
        foreach (var fixture in layout.Fixtures)
        {
            // Un distributeur est une lampe à lui seul, l'une des plus fortes du trottoir au Japon : une flaque de lumière froide bien
            // marquée sur le trottoir mouillé devant lui (environ un dixième d'un lampadaire).
            var vending = fixture.Kind == 0;
            var intensity = vending ? 6f : 0.05f;
            lights.Add(new VilleLightData(
                new Vector4(fixture.Center + (fixture.Normal * (vending ? 0.1f : 0.05f)), vending ? 10f : 5f),
                new Vector4(fixture.Color * intensity, -1f),
                new Vector4(fixture.Normal, vending ? 0.1f : 0.3f),
                default,
                new Vector4(VilleLightKind.Panel, -1f, vending ? 0.45f : 0.1f, 0f)));
        }

        // Lanternes de papier : une boule de lumière rouge ou blanche (luminance 1,2 environ sur 0,7 m², et le papier rayonne de tous
        // côtés), qui teinte le mur et le trottoir autour d'elle.
        foreach (var lantern in layout.Lanterns())
        {
            lights.Add(new VilleLightData(
                new Vector4(lantern.Center, 5f),
                new Vector4(lantern.Color * 1.4f, -1f),
                new Vector4(Vector3.Zero, 0.25f),
                default,
                new Vector4(VilleLightKind.Panel, -1f, 0.2f, 0f)));
        }

        return ([.. lights], [.. eyes]);
    }

    /// <summary>
    /// Numéros des vitrines ouvertes qui ont une ombre : au plus <paramref name="slots"/>, les plus proches du trajet de la caméra
    /// (z de -10 à 140), à égalité le numéro de la boutique.
    /// </summary>
    internal static HashSet<int> ShadowShops(VilleLayout layout, int slots)
    {
        var open = new List<(int Index, float Gap)>();
        for (var i = 0; i < layout.Shops.Count; i++)
        {
            var z = layout.Shops[i].Center.Z;
            if (layout.Shops[i].Open)
            {
                open.Add((i, MathF.Max(0f, MathF.Max(z - 140f, -10f - z))));
            }
        }

        open.Sort((a, b) => a.Gap != b.Gap ? a.Gap.CompareTo(b.Gap) : a.Index.CompareTo(b.Index));
        return [.. open.Take(Math.Max(0, slots)).Select(o => o.Index)];
    }

    /// <summary>
    /// Centres des portes d'immeuble (x = côté de la façade, y = z) : même règle que VilleBuildings, la porte prend le plus large des deux
    /// bouts de la parcelle laissés par les boutiques, s'il fait plus de 1,7 m. Sans boutique, elle est au milieu de la parcelle.
    /// </summary>
    public static IEnumerable<Vector2> Doors(VilleLayout layout)
    {
        for (var i = 0; i < layout.Lots.Count; i++)
        {
            var lot = layout.Lots[i];
            var shops = layout.Shops.Where(s => s.Lot == i).Select(s => (Min: s.Center.Z - (s.Size.X / 2f), Max: s.Center.Z + (s.Size.X / 2f))).OrderBy(s => s.Min).ToArray();

            // Ordre de la façade (VilleFacadeFrame) : z croissant côté x positif, décroissant de l'autre côté. À largeur égale, le premier gagne.
            var low = (A: lot.ZMin, B: shops.Length > 0 ? shops[0].Min : lot.ZMax);
            var high = (A: shops.Length > 0 ? shops[^1].Max : lot.ZMin, B: lot.ZMax);
            var first = lot.Side > 0f ? low : high;
            var last = lot.Side > 0f ? high : low;
            var door = last.B - last.A > first.B - first.A ? last : first;
            if (door.B - door.A > 1.7f)
            {
                yield return new Vector2(lot.Side * VilleLayout.FacadeX, (door.A + door.B) / 2f);
            }
        }
    }

    /// <summary>
    /// Enseignes qui éclairent, avec la couleur de leur lumière et sa part (<see cref="VilleSignDesign.LightScale"/>) : une enseigne
    /// éteinte n'y est pas ; un néon prend la teinte de ses tubes, un caisson celle de sa face, le film et environ un dixième de lettres.
    /// Une seule règle pour les lumières de la rue, la brume et la pluie.
    /// </summary>
    internal static IEnumerable<(VilleSignSlot Sign, Vector3 Color, float Scale)> LitSigns(VilleLayout layout)
    {
        var designs = VilleSignDesign.For(layout);
        for (var i = 0; i < layout.Signs.Count; i++)
        {
            var design = designs[i];
            if (design.LightScale > 0f)
            {
                var sign = layout.Signs[i];
                var face = design.Kind == VilleSignKind.Neon ? design.Ink : Vector3.Lerp(design.Ground, design.Ink, 0.1f);
                yield return (sign, Retint(face, sign.Color), design.LightScale);
            }
        }
    }

    /// <summary>Teinte de l'enseigne ramenée à la force de la couleur de l'emplacement (même plus forte composante).</summary>
    private static Vector3 Retint(Vector3 tint, Vector3 slot)
    {
        var top = MathF.Max(tint.X, MathF.Max(tint.Y, tint.Z));
        return top <= 1e-4f ? slot : tint * (MathF.Max(slot.X, MathF.Max(slot.Y, slot.Z)) / top);
    }

    /// <summary>Âge de la lampe du mât donné : à peine plus ou moins forte d'un mât à l'autre. Lu aussi par la brume.</summary>
    internal static float LampAge(int index) => 0.88f + (0.24f * Unit((index * 7919) + 13));

    private static float Unit(int seed)
    {
        var x = (uint)seed;
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return ((w >> 22) ^ w) / 4294967296f;
    }
}

/// <summary>
/// Tri par zones : une grille fixe sur le sol (mêmes valeurs que ville_lights.hlsli), chaque case garde ses sources les plus fortes.
/// Faite une fois au chargement : les sources ne bougent pas, le clignotement ne change que leur force.
/// </summary>
internal sealed class VilleLightGrid
{
    public const float X0 = -36f;
    public const float Z0 = -72f;
    public const float Cell = 4f;
    public const int Columns = 18;
    public const int Rows = 152;
    /// <summary>Sources par case : 64 en complet (la passe 5 les éclaire toutes, par pixel) ; 16 en mode léger, l'image du sol en garde 8.</summary>
    public const int FullPerCell = 64;
    public const int LightPerCell = 16;

    private VilleLightGrid(uint[] cells, uint[] indices)
    {
        Cells = cells;
        Indices = indices;
    }

    /// <summary>Par case, deux nombres : début dans <see cref="Indices"/>, et nombre de sources.</summary>
    public uint[] Cells { get; }

    public uint[] Indices { get; }

    public static VilleLightGrid Create(IReadOnlyList<VilleLightData> lights, int perCell)
    {
        var cells = new uint[Columns * Rows * 2];
        var indices = new List<uint>();
        var candidates = new List<(int Index, float Score)>();
        for (var row = 0; row < Rows; row++)
        {
            for (var column = 0; column < Columns; column++)
            {
                var min = new Vector2(X0 + (column * Cell), Z0 + (row * Cell));
                var max = min + new Vector2(Cell);
                candidates.Clear();
                for (var i = 0; i < lights.Count; i++)
                {
                    var p = new Vector2(lights[i].PositionRadius.X, lights[i].PositionRadius.Z);
                    var gap = Vector2.Distance(p, Vector2.Clamp(p, min, max));
                    if (gap < lights[i].Radius)
                    {
                        candidates.Add((i, lights[i].Strength / ((gap * gap) + 1f)));
                    }
                }

                // Les plus fortes d'abord, et toujours le même ordre : à égalité, le numéro de la source.
                candidates.Sort((a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Index.CompareTo(b.Index));
                var cell = ((row * Columns) + column) * 2;
                cells[cell] = (uint)indices.Count;
                cells[cell + 1] = (uint)Math.Min(perCell, candidates.Count);
                for (var k = 0; k < cells[cell + 1]; k++)
                {
                    indices.Add((uint)candidates[k].Index);
                }
            }
        }

        return new VilleLightGrid(cells, [.. indices]);
    }

    /// <summary>Case d'un point du sol, ou -1 hors de la grille.</summary>
    public static int CellOf(float x, float z)
    {
        var column = (int)MathF.Floor((x - X0) / Cell);
        var row = (int)MathF.Floor((z - Z0) / Cell);
        return column < 0 || column >= Columns || row < 0 || row >= Rows ? -1 : (row * Columns) + column;
    }
}

/// <summary>D'où part une vue d'ombre : une lampe (regard vers le bas, grande case) ou la lumière d'une vitrine (vers la rue, petite case).</summary>
internal readonly record struct VilleShadowEye(Vector3 Eye, Vector3 Forward, Vector3 Up, float Near, float Far, bool Large);

/// <summary>
/// Une vue d'ombre fixe dans sa case de l'atlas. Grandes cases : l'atlas coupé en 8 × 8 (1024 texels en 8192), une par lampadaire ;
/// les grandes cases restantes sont coupées en quatre petites, une par vitrine.
/// </summary>
internal readonly record struct VilleShadowView(Vector3 Eye, Matrix4x4 ViewProj, Vector3 Tile, float NearPlane, float FarPlane)
{
    /// <summary>Grandes cases de l'atlas : 8 × 8.</summary>
    public const int PerRow = 8;

    public const int MaxViews = PerRow * PerRow;

    /// <summary>Lignes par vue dans le tampon t12 : matrice (4), case (coin u et v, côté, plan proche), puis plan lointain et échelle.</summary>
    public const int RowsPerView = 6;

    /// <summary>Ouverture de la vue : 140 degrés couvrent le trottoir et les auvents jusqu'à 1,7 m sous la lampe à 3 m de côté.</summary>
    public const float FieldDegrees = 140f;

    public const float Near = 0.05f;

    public static int AtlasSize(bool light) => light ? 2048 : 8192;

    /// <summary>Petites cases libres après <paramref name="largeViews"/> grandes ; aucune en mode léger.</summary>
    public static int SmallSlots(int largeViews, bool light) => light ? 0 : Math.Max(0, MaxViews - largeViews) * 4;

    /// <summary>
    /// Les grandes vues d'abord, dans l'ordre de la liste, puis les petites, quatre par grande case restante. Une grande vue peut suivre
    /// une petite dans la liste (la ruelle, après les vitrines) : sa case est quand même prise parmi les grandes.
    /// </summary>
    public static VilleShadowView[] Create(IReadOnlyList<VilleShadowEye> eyes, int atlasSize)
    {
        var tile = atlasSize / PerRow;
        var views = new VilleShadowView[eyes.Count];
        var largeCount = eyes.Count(e => e.Large);
        var large = 0;
        var small = 0;
        for (var i = 0; i < eyes.Count; i++)
        {
            var eye = eyes[i];
            Vector3 place;
            if (eye.Large)
            {
                place = new Vector3((large % PerRow) * tile, (large / PerRow) * tile, tile);
                large++;
            }
            else
            {
                var host = largeCount + (small / 4);
                var quarter = small % 4;
                place = new Vector3(((host % PerRow) * tile) + ((quarter % 2) * (tile / 2)), ((host / PerRow) * tile) + ((quarter / 2) * (tile / 2)), tile / 2);
                small++;
            }

            if (largeCount + ((small + 3) / 4) > MaxViews)
            {
                throw new InvalidOperationException("Ombres : plus de vues que de cases dans l'atlas.");
            }

            var view = Matrix4x4.CreateLookAt(eye.Eye, eye.Eye + eye.Forward, eye.Up);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(FieldDegrees * MathF.PI / 180f, 1f, eye.Near, eye.Far);
            views[i] = new VilleShadowView(eye.Eye, view * projection, place, eye.Near, eye.Far);
        }

        return views;
    }

    /// <summary>
    /// Les <see cref="RowsPerView"/> lignes de la vue (côté shader : ShadowProject). Matrice du monde vers l'atlas entier, mul(float4(p, 1), M) :
    /// x et y en coordonnées de texture de l'atlas, z = profondeur, w = distance le long du regard. Puis la case (coin, côté en
    /// coordonnées de texture, plan proche) ; enfin plan lointain et coordonnées de texture par unité de tangente.
    /// </summary>
    public void WriteRows(Span<Vector4> rows, int atlasSize)
    {
        var size = Tile.Z / atlasSize;
        var u = Tile.X / atlasSize;
        var v = Tile.Y / atlasSize;

        // Projection (-1 à 1, y en haut) vers la case (0 à 1, y en bas).
        var toTile = new Matrix4x4(
            0.5f * size, 0f, 0f, 0f,
            0f, -0.5f * size, 0f, 0f,
            0f, 0f, 1f, 0f,
            u + (0.5f * size), v + (0.5f * size), 0f, 1f);
        var m = ViewProj * toTile;
        rows[0] = new Vector4(m.M11, m.M12, m.M13, m.M14);
        rows[1] = new Vector4(m.M21, m.M22, m.M23, m.M24);
        rows[2] = new Vector4(m.M31, m.M32, m.M33, m.M34);
        rows[3] = new Vector4(m.M41, m.M42, m.M43, m.M44);
        rows[4] = new Vector4(u, v, size, NearPlane);
        rows[5] = new Vector4(FarPlane, size / (2f * MathF.Tan(FieldDegrees * MathF.PI / 360f)), 0f, 0f);
    }
}

/// <summary>
/// Les lumières de la ruelle (<see cref="VilleAlley.Lights"/>) dans le tampon t9, hors du mode léger : après les sources de la rue, hors
/// des zones du sol. Les shaders de ce module, les rayons et la vapeur les lisent à part, quand le point est près de la ruelle
/// (AlleyLightReach de ville_lights.hlsli) ; la pluie et la brume, qui les prennent déjà dans <see cref="VilleAlley.Lights"/>, ne les
/// voient pas : rien n'y est compté deux fois. Une lumière enfermée n'éclaire que la ruelle ; les murs arrêtent les autres comme ceux de
/// la rue.
/// Ombres : une grande case par lampe murale ; une petite pour l'imposte, la fenêtre de cuisine et l'enseigne du fond. Les enseignes en
/// drapeau et le bandeau de l'entrée, lumineux des deux faces, n'ont que les ombres de contact, comme les enseignes de la rue.
/// </summary>
internal static class VilleAlleyLighting
{
    /// <summary>Taille de l'ampoule sous cage, pour la pénombre de ses ombres.</summary>
    public const float LampShadowSize = 0.12f;

    /// <summary>Taille d'une imposte, d'une fenêtre ou d'une enseigne, pour la pénombre.</summary>
    public const float PanelShadowSize = 0.4f;

    /// <summary>
    /// Débord de la lampe murale derrière son sens principal (bas et loin du mur) : son capot garde un peu de lumière vers le haut et sur
    /// le mur, sans la couper net.
    /// </summary>
    public const float LampWrap = 1.5f;

    /// <summary>
    /// Portée dans le tampon, rapportée à celle de la ruelle : la ruelle s'éteignait en (1 - d²/r²)², le tampon en (1 - d⁴/r⁴)², plus
    /// large ; à 0,85 de la portée, la lumière garde à peu près la forme que lui donnait l'extinction de la ruelle seule.
    /// </summary>
    public const float ReachScale = 0.85f;

    /// <summary>Boîte où les lampes de la ruelle diffusent dans la pluie (mêmes valeurs que ville_lumieres_ruelle.hlsl).</summary>
    public static readonly Vector3 AirMin = new(VilleLayout.FacadeX - 0.1f, 0f, VilleAlley.ZMin);

    public static readonly Vector3 AirMax = new(VilleAlley.XEnd, 8f, VilleAlley.ZMax);

    /// <summary>
    /// Une source par lumière de la ruelle, dans l'ordre de <see cref="VilleAlley.Lights"/>, et sa vue d'ombre s'il en faut une (le numéro
    /// de vue, Kind.y, est posé par l'appelant). Shape : x = 1 si elle n'éclaire que la ruelle, y = tirage de son scintillement, z = 1.
    /// </summary>
    public static (VilleLightData Light, VilleShadowEye? Eye)[] Create()
    {
        var center = (VilleAlley.ZMin + VilleAlley.ZMax) / 2f;
        var result = new List<(VilleLightData, VilleShadowEye?)>();
        foreach (var light in VilleAlley.Lights)
        {
            var p = light.Position;
            var away = p.Z < center ? 1f : -1f;
            var wall = MathF.Min(p.Z - VilleAlley.ZMin, VilleAlley.ZMax - p.Z) < 0.7f;
            var end = p.X > VilleAlley.XEnd - 1.5f;
            var sign = light.Flicker >= 0f;

            // Regard de la vue d'ombre : vers le bas et loin du mur pour ce qui y est fixé, vers la ruelle pour le fond, sinon vers le bas.
            var forward = end ? Vector3.Normalize(new Vector3(-1f, -1f, 0f)) : wall ? Vector3.Normalize(new Vector3(0f, -1f, away)) : -Vector3.UnitY;
            VilleShadowEye? eye = light.Lamp || (!sign && wall) || (sign && end)
                ? new VilleShadowEye(p, forward, Vector3.UnitX, VilleShadowView.Near, light.Radius * ReachScale, light.Lamp)
                : null;
            var direction = light.Lamp ? new Vector4(forward, LampWrap) : new Vector4(Vector3.Zero, 0.25f);
            result.Add((new VilleLightData(
                new Vector4(p, light.Radius * ReachScale),
                new Vector4(light.Color * light.Intensity, -1f),
                direction,
                new Vector4(light.Inside ? 1f : 0f, light.Flicker, 1f, 0f),
                new Vector4(VilleLightKind.Panel, -1f, 1f, light.Lamp ? LampShadowSize : PanelShadowSize)), eye));
        }

        return [.. result];
    }

    /// <summary>Faux seulement si les huit coins de la boîte de l'air de la ruelle sont du même côté d'un même plan de la vue.</summary>
    public static bool MayBeSeen(Matrix4x4 viewProj)
    {
        Span<Vector4> corners = stackalloc Vector4[8];
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? AirMin.X : AirMax.X, (i & 2) == 0 ? AirMin.Y : AirMax.Y, (i & 4) == 0 ? AirMin.Z : AirMax.Z);
            corners[i] = Vector4.Transform(new Vector4(corner, 1f), viewProj);
        }

        for (var plane = 0; plane < 5; plane++)
        {
            var outside = true;
            foreach (var c in corners)
            {
                var inside = plane switch
                {
                    0 => c.X >= -c.W,
                    1 => c.X <= c.W,
                    2 => c.Y >= -c.W,
                    3 => c.Y <= c.W,
                    _ => c.W > 0f,
                };
                if (inside)
                {
                    outside = false;
                    break;
                }
            }

            if (outside)
            {
                return false;
            }
        }

        return true;
    }
}
