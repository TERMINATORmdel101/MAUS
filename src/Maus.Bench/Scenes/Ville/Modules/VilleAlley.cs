using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// La ruelle où finit le trajet de la caméra : ses murs, son sol de ciment défoncé, ses machines, ses tuyaux, ses lampes et ses quatre enseignes.
/// Les pièces viennent de <see cref="VilleAlleyBuilder"/>, les matières de la bibliothèque commune, comme dans la rue. Ses lumières sont éclairées
/// par le module Lumières (fin du tampon t9, avec leurs ombres) ; elle porte ses ombres dans leur atlas. En mode léger seulement, elle les
/// éclaire encore elle-même, dans cette passe-ci et dans sa propre image du sol, sans ombre portée.
/// </summary>
internal sealed class VilleAlley : IVilleModule, IVilleOpaque, IVilleMirrored, IVilleResolve, IVilleShadowCaster, IVilleTraced
{
    /// <summary>Mur sud de la ruelle (côté z petit), à droite de la rue.</summary>
    public const float ZMin = 119.1f;

    /// <summary>Mur nord : juste devant le flanc de la parcelle suivante, qui commence en z = 123,5.</summary>
    public const float ZMax = 123.45f;

    public const float XEnd = 31f;

    /// <summary>Cases des traces le long de chaque mur, et leur longueur (m) : mêmes valeurs que dans ville_alley.hlsl.</summary>
    internal const int TraceCells = 16;

    internal const float TraceCell = 1.6f;

    private const float Center = (ZMin + ZMax) / 2f;

    // Hauteur que tous les murs de la ruelle atteignent (m) : le plus bas monte à 18 m (VilleAlleyBuilder).
    internal const float WallsTop = 17.9f;

    /// <summary>
    /// Climatiseurs sur équerres : milieu en x, hauteur du milieu, mur qui les porte (ZMin ou ZMax). La carrosserie (0,84 × 0,66 × 0,35 m)
    /// s'arrête à 0,52 m du mur ; la grille est sa face vers la ruelle. La vapeur de la brume en part (<see cref="VilleAtmosphere"/>).
    /// </summary>
    internal static readonly (float X, float Y, float Wall)[] AirConditioners = [(18.2f, 2.9f, ZMin), (12.2f, 4.3f, ZMax), (28.0f, 2.7f, ZMax), (21.6f, 5.2f, ZMin)];

    /// <summary>Milieu de la fenêtre de cuisine du mur sud (0,84 × 0,6 m, cadre de fer), éclairée de l'intérieur.</summary>
    internal static readonly Vector3 KitchenWindow = new(21.2f, 1.95f, ZMin);

    /// <summary>Lampes de mur, sous cage : deux chaudes, une plus froide au fond, une petite au-dessus de la porte de la réserve.</summary>
    internal static readonly (float X, float Y, float Wall, Vector3 Color, float Intensity)[] WallLamps =
    [
        (13f, 3.5f, ZMin, new(1f, 0.7f, 0.42f), 11f), (20.5f, 3.7f, ZMax, new(1f, 0.66f, 0.38f), 12f), (26.9f, 3.4f, ZMin, new(0.7f, 0.86f, 1f), 13f), (25f, 2.8f, ZMax, new(1f, 0.72f, 0.46f), 6f),
    ];

    /// <summary>Benne sur roulettes, contre le mur sud, un mètre après la lampe qui en éclaire le flanc : milieu de son pied.</summary>
    internal static readonly Vector3 Bin = new(29.06f, 0f, ZMin + 0.62f);

    // Boîte qui porte l'ombre de la benne dans la lumière de la ruelle, en mode léger.
    private static readonly Vector3 BinShadowCentre = Bin + new Vector3(0f, 0.73f, 0f);
    private static readonly Vector3 BinShadowHalf = new(1.08f, 0.57f, 0.58f);

    // Profil du sol : il descend du trottoir jusqu'au niveau de la rue, où son image sous le sol se calcule.
    private static readonly (float X, float Y)[] GroundProfile = [(7.98f, 0.142f), (8.6f, 0.1f), (9.4f, 0.012f), (9.9f, 0.002f), (XEnd, 0.002f)];

    private VilleKitBatch? _kit;
    private VilleKitBatch? _ground;
    private VilleKitPipelines? _pipelines;
    private VilleMaterialBank? _bank;
    private IPipeline? _groundPipeline;
    private IBuffer? _dataBuffer;
    private IBuffer? _lightBuffer;
    private IPipeline? _resolve;

    // Mode léger : l'éclairage propre au module (passe 5 et image du sol), sans ombre portée ; sinon tout passe par le module Lumières.
    private bool _ownLights;

    private static IReadOnlyList<(Vector3 Min, Vector3 Max)>? s_clutter;

    // Boîte où les lumières de la ruelle portent : hors de la vue, la passe 5 de la ruelle n'est pas dessinée ; dans la vue, le shader
    // laisse les pixels hors de la boîte sans lire le G-buffer. Rien ne change à l'image : ces pixels ne recevraient aucune lumière.
    private Vector3 _reachMin;
    private Vector3 _reachMax;

    public string Name => "ruelle";

    /// <summary>Le sol n'en est pas : dans un reflet, celui de la rue le prolonge.</summary>
    public IEnumerable<VilleKitBatch> TracedBatches => _kit is null ? [] : [_kit];

    /// <summary>
    /// Les lumières de la ruelle, en lecture seule. La pluie et la brume les lisent ici ; le module Lumières les met en fin de son tampon (hors des
    /// zones du sol), avec leurs ombres. L'ordre compte : la fenêtre de cuisine d'abord, puis la porte, les lampes, les enseignes.
    /// </summary>
    public static IReadOnlyList<VilleAlleyLight> Lights { get; } = ReadLights();

    /// <summary>
    /// Ce qui est posé au sol de la ruelle, en boîtes du monde : rien d'autre ne doit s'y poser. Mêmes valeurs que celles que le module dessine,
    /// et dans les deux modes ; la ruelle n'est construite pour elles que si elle n'est pas encore chargée.
    /// </summary>
    public static IReadOnlyList<(Vector3 Min, Vector3 Max)> Clutter => s_clutter ??= Build(light: true).Builder.Clutter;

    /// <summary>
    /// Vrai si, de cette vue, rien de la rue ne peut se voir : la caméra est entre les murs de la ruelle, et ni son entrée ni le haut de ses murs
    /// ne sont dans le champ. Immeubles et mobilier ne se dessinent alors pas : leur matière serait calculée derrière les murs, pour rien.
    /// </summary>
    public static bool HidesStreet(Vector3 eye, Matrix4x4 viewProj) =>
        eye.X > 8.3f && eye.X < XEnd && eye.Z > ZMin && eye.Z < ZMax && MathF.Abs(eye.Y) < 10f
        && !MayBeSeen(viewProj, new Vector3(7.5f, -WallsTop, ZMin), new Vector3(8f, WallsTop, ZMax))
        && !MayBeSeen(viewProj, new Vector3(8f, WallsTop, ZMin), new Vector3(XEnd, WallsTop, ZMax));

    /// <summary>Ouvre la ruelle dans les parcelles de droite : le reste du plan ne bouge pas, ni le tirage des autres parcelles.</summary>
    public static IEnumerable<VilleLot> CutLots(IEnumerable<VilleLot> lots)
    {
        const float Gap = 0.05f;
        const float Smallest = 1.5f;
        foreach (var lot in lots)
        {
            if (lot.Side < 0f || lot.ZMax <= ZMin - Gap || lot.ZMin >= ZMax + Gap)
            {
                yield return lot;
                continue;
            }

            if (ZMin - Gap - lot.ZMin >= Smallest)
            {
                yield return lot with { ZMax = ZMin - Gap };
            }

            if (lot.ZMax - ZMax - Gap >= Smallest)
            {
                yield return lot with { ZMin = ZMax + Gap, Seed = lot.Seed ^ 0x5bd1e995 };
            }
        }
    }

    /// <summary>Retire les enseignes qui tomberaient dans l'ouverture, de façade ou en drapeau.</summary>
    public static IEnumerable<VilleSignSlot> CutSigns(IEnumerable<VilleSignSlot> signs) =>
        signs.Where(s => s.Center.X < 0f || s.Center.Z + s.HalfExtents(0f).Z <= ZMin || s.Center.Z - s.HalfExtents(0f).Z >= ZMax);

    /// <summary>Toute la géométrie de la ruelle, sans la carte : la même à chaque appel (vérifié par un test).</summary>
    internal static (VilleKitBatch Kit, VilleKitBatch Ground, VilleAlleyBuilder Builder, Vector4[] Data) Build(bool light)
    {
        // Une ruelle ne se voit que de tout près, ou presque pas : passé 45 m, il n'en reste que l'entrée (VilleAlleyBuilder.Panel). Hors du
        // mode léger, le niveau moyen dure toujours : c'est lui qui porte ses ombres.
        var kit = new VilleKitBatch(light ? 14f : 30f, light ? 45f : 1000f) { Surface = VilleRaySurface.Alley };
        var builder = new VilleAlleyBuilder(kit, light);
        builder.Everything();
        var data = new List<Vector4>();
        foreach (var lamp in WallLamps)
        {
            data.Add(new Vector4(LampPosition(lamp.X, lamp.Y, lamp.Wall), 1f));
        }

        PutTraces(data, builder.Traces);
        builder.Signs(data);
        kit.Table = [.. data];

        var ground = new VilleKitBatch(1000f, 1000f);
        var mesh = ground.Mesh(b =>
        {
            for (var k = 0; k + 1 < GroundProfile.Length; k++)
            {
                var (x0, y0) = GroundProfile[k];
                var (x1, y1) = GroundProfile[k + 1];
                b.Quad(new(x0, y0, ZMin - 0.1f), new(x1, y1, ZMin - 0.1f), new(x1, y1, ZMax + 0.1f), new(x0, y0, ZMax + 0.1f), Vector3.Normalize(new Vector3(y0 - y1, x1 - x0, 0f)), VilleMat.Stone);
            }
        });
        var group = ground.Group(new Vector3(7.9f, 0f, ZMin - 0.1f), new Vector3(XEnd, 0.2f, ZMax + 0.1f));
        ground.Add(ground.Kind(mesh, mesh, mesh), group, VilleInstance.World(Vector4.One, default, new Vector4(0f, VilleMat.Stone, 0f, 0f)));
        return (kit, ground, builder, [.. data]);
    }

    public void Load(VilleLoad load)
    {
        var device = load.Device;
        var (kit, ground, builder, data) = Build(load.Light);
        s_clutter ??= builder.Clutter;
        _kit = kit;
        _ground = ground;
        _kit.Build(device, "Ville : ruelle");
        _ground.Build(device, "Ville : sol de la ruelle");
        _bank = VilleMaterialBank.Acquire(load);
        _pipelines = new VilleKitPipelines(load, "Ville : ruelle", "ville_alley.hlsl");
        _groundPipeline = device.CreatePipeline(VilleLoad.Opaque("Ville : sol de la ruelle", load.Shader("ville_alley.hlsl", "KitVS", "vs_5_0"), load.Shader("ville_alley.hlsl", "GroundPS", "ps_5_0"), VilleKitBatch.Layout));
        _dataBuffer = device.CreateBuffer(new BufferDesc(data.Length * 16L, BufferUsage.Structured, 16, "Ville : lampes, traces et néons de la ruelle"), MemoryMarshal.AsBytes(data.AsSpan()));

        _reachMin = new Vector3(float.MaxValue);
        _reachMax = new Vector3(float.MinValue);
        foreach (var light in Lights)
        {
            _reachMin = Vector3.Min(_reachMin, light.Position - new Vector3(light.Radius));
            _reachMax = Vector3.Max(_reachMax, light.Position + new Vector3(light.Radius));
        }

        _ownLights = load.Light;
        if (_ownLights)
        {
            var lights = Lights.Select(l => new AlleyLight(new Vector4(l.Position, l.Radius), new Vector4(l.Color, l.Intensity), new Vector4(l.Inside ? 1f : 0f, l.Flicker, l.Lamp ? 1f : 0f, 0f))).ToArray();
            _lightBuffer = device.CreateBuffer(new BufferDesc(lights.Length * 48L, BufferUsage.Structured, 48, "Ville : lumières de la ruelle"), MemoryMarshal.AsBytes(lights.AsSpan()));
            _resolve = device.CreatePipeline(load.Resolve("Ville : lumières de la ruelle", load.Shader("ville_alley.hlsl", "ResolvePS", "ps_5_0"), BlendMode.Additive));
        }
    }

    public void DrawOpaque(VilleFrame frame)
    {
        Begin(frame, _pipelines!.Opaque);
        _kit!.Draw(frame, frame.Constants, VilleKitView.Camera);
        Begin(frame, _groundPipeline!);
        _ground!.Draw(frame, frame.Constants, VilleKitView.Camera);
    }

    /// <summary>La ruelle vue dans le sol mouillé ; le sol, qui en est le miroir, n'y est pas.</summary>
    public void DrawMirrored(VilleFrame frame)
    {
        Begin(frame, _pipelines!.Mirrored);
        frame.Commands.SetBuffer(1, _ownLights ? _lightBuffer : null);
        _kit!.Draw(frame, frame.MirrorConstants, VilleKitView.Mirror);
    }

    /// <summary>Murs, benne, climatiseurs, tuyaux, câbles et enseignes dans l'atlas des ombres des lumières (pas en mode léger).</summary>
    public void DrawShadow(VilleFrame frame)
    {
        if (_ownLights)
        {
            return;
        }

        frame.Commands.SetPipeline(_pipelines!.Shadow);
        _kit!.Draw(frame, frame.Constants, VilleKitView.Shadow);
    }

    public void Resolve(VilleFrame frame)
    {
        // Hors du mode léger, la passe 5 du module Lumières éclaire déjà la ruelle : rien de plus ici, sinon deux fois.
        if (!_ownLights || !MayBeSeen(frame.Constants.ViewProjNoJitter, _reachMin, _reachMax))
        {
            return;
        }

        var cmd = frame.Commands;
        cmd.SetPipeline(_resolve!);
        SetConstants(frame);
        cmd.SetTexture(0, frame.Targets.Albedo);
        cmd.SetTexture(1, frame.Targets.Normal);
        cmd.SetBuffer(2, _lightBuffer);
        cmd.SetTexture(8, frame.Post.Depth);
        frame.Context.DrawFullscreenInBands(2);
    }

    public void Dispose()
    {
        if (_kit is { } kit)
        {
            VilleKitStats.Report(Name, kit);
            kit.Dispose();
        }

        _ground?.Dispose();
        _dataBuffer?.Dispose();
        _lightBuffer?.Dispose();
        _groundPipeline?.Dispose();
        _resolve?.Dispose();
        _pipelines?.Dispose();
        _bank?.Dispose();
    }

    // Une lampe de mur éclaire depuis 30 cm devant lui : le verre, pas le socle.
    private static Vector3 LampPosition(float x, float y, float wall) => new(x, y, wall + (wall < Center ? 0.3f : -0.3f));

    private static VilleAlleyLight[] ReadLights()
    {
        var palette = VilleAlleySigns.Palette;
        List<VilleAlleyLight> lights =
        [
            new(new Vector3(KitchenWindow.X, 1.9f, ZMin + 0.45f), new Vector3(1f, 0.7f, 0.42f), 1.6f, 5f, true),
            new(new Vector3(25f, 2.1f, ZMax - 0.5f), new Vector3(1f, 0.62f, 0.32f), 2.2f, 5f, true),
            .. WallLamps.Select(l => new VilleAlleyLight(LampPosition(l.X, l.Y, l.Wall), l.Color, l.Intensity, 9f, true, Lamp: true)),

            // Le bandeau de l'entrée éclaire des deux côtés. Sa lumière reste celle d'un tube : le coin de brique rougit sans virer au rouge pur.
            new(new Vector3(7.8f, 3.5f, Center), palette[5], 6.5f, 9f, false, Flicker: 0.31f),
            new(new Vector3(9f, 3.5f, Center), palette[5], 4.5f, 8f, true, Flicker: 0.31f),
            new(new Vector3(15.5f, 3.3f, ZMax - 0.6f), palette[3], 4f, 7f, true, Flicker: 0.62f),
            new(new Vector3(21.8f, 3.5f, ZMin + 0.5f), palette[1], 5f, 7f, true, Flicker: 0.47f),
            new(new Vector3(XEnd - 1f, 3f, Center), palette[0], 9f, 9f, true, Flicker: 0.88f),
        ];
        return [.. lights];
    }

    // Les traces des pièces sur les murs, rangées par case : un pixel ne lit que celles qui peuvent le toucher. Une trace à cheval sur deux cases
    // est dans les deux.
    private static void PutTraces(List<Vector4> data, IReadOnlyList<Vector4> traces)
    {
        var table = data.Count;
        data.AddRange(new Vector4[3 * TraceCells]);
        for (var wall = 0; wall < 3; wall++)
        {
            var origin = wall == 2 ? MathF.Floor(ZMin) : 7f;
            for (var cell = 0; cell < TraceCells; cell++)
            {
                var from = origin + (cell * TraceCell);
                var first = data.Count;
                for (var k = 0; k + 1 < traces.Count; k += 2)
                {
                    var (a, b) = (traces[k], traces[k + 1]);
                    var margin = (b.X * 2f) + 0.1f;
                    if ((int)a.Z % 4 == wall && a.X + margin > from && a.X - margin < from + TraceCell)
                    {
                        data.Add(a);
                        data.Add(b);
                    }
                }

                data[table + (wall * TraceCells) + cell] = new Vector4(first, (data.Count - first) / 2, 0f, 0f);
            }
        }
    }

    private void Begin(VilleFrame frame, IPipeline pipeline)
    {
        var cmd = frame.Commands;
        cmd.SetPipeline(pipeline);
        SetConstants(frame);
        _bank!.Bind(cmd);
        cmd.SetBuffer(0, _dataBuffer);
    }

    private void SetConstants(VilleFrame frame) =>
        frame.SetModuleConstants(
            new Vector4(Lights.Count, ZMin, ZMax, XEnd),
            new Vector4(_reachMin, BinShadowHalf.X),
            new Vector4(_reachMax, BinShadowHalf.Y),
            new Vector4(BinShadowCentre, BinShadowHalf.Z));

    /// <summary>Faux seulement si les huit coins de la boîte sont tous du même côté d'un même plan de la vue : test prudent.</summary>
    private static bool MayBeSeen(Matrix4x4 viewProj, Vector3 min, Vector3 max)
    {
        Span<Vector4> corners = stackalloc Vector4[8];
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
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

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AlleyLight(Vector4 PositionRadius, Vector4 ColorIntensity, Vector4 Info);
}

/// <summary>
/// Une lumière de la ruelle vue du dehors : position, couleur, intensité, rayon, si elle n'éclaire que la ruelle, si c'est une lampe murale
/// (pas une enseigne), et le tirage de son scintillement (négatif : stable ; même formule que Flicker de ville_alley.hlsl).
/// </summary>
internal readonly record struct VilleAlleyLight(Vector3 Position, Vector3 Color, float Intensity, float Radius, bool Inside, bool Lamp = false, float Flicker = -1f);
