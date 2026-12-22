using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// La ruelle où finit le trajet de la caméra : murs de brique, sol, tuyaux, climatiseurs, câbles, porte, lampes et ses quatre enseignes.
/// Textes inventés et génériques. Tout est calculé au chargement ou dans le shader, aucun fichier repris. Ses lumières sont éclairées par
/// le module Lumières (fin du tampon t9, avec leurs ombres) ; elle porte ses ombres dans leur atlas. En mode léger seulement, elle les
/// éclaire encore elle-même, dans cette passe-ci et dans sa propre image du sol, sans ombre portée.
/// </summary>
internal sealed class VilleAlley : IVilleModule, IVilleOpaque, IVilleMirrored, IVilleResolve, IVilleShadowCaster
{
    /// <summary>Mur sud de la ruelle (côté z petit), à droite de la rue.</summary>
    public const float ZMin = 119.1f;

    /// <summary>Mur nord : juste devant le flanc de la parcelle suivante, qui commence en z = 123,5.</summary>
    public const float ZMax = 123.45f;

    public const float XEnd = 31f;

    private const float Center = (ZMin + ZMax) / 2f;
    private const int Stride = 48;

    /// <summary>
    /// Climatiseurs sur équerres : milieu en x, hauteur du milieu, mur qui les porte (ZMin ou ZMax). La carrosserie (0,84 × 0,66 × 0,48 m)
    /// sort de 0,51 m du mur ; la grille est sa face vers la ruelle. La vapeur de la brume en part (<see cref="VilleAtmosphere"/>).
    /// </summary>
    internal static readonly (float X, float Y, float Wall)[] AirConditioners = [(18.2f, 2.9f, ZMin), (12.2f, 4.3f, ZMax), (28.0f, 2.7f, ZMax), (21.6f, 5.2f, ZMin)];

    /// <summary>Milieu de la fenêtre de cuisine du mur sud (0,84 × 0,6 m, cadre de fer), éclairée de l'intérieur.</summary>
    internal static readonly Vector3 KitchenWindow = new(21.2f, 1.95f, ZMin);

    // Benne sur roulettes, contre le mur sud ; boîte qui porte son ombre dans la lumière de la ruelle, couvercles compris.
    private static readonly Vector3 Bin = new(27.4f, 0f, ZMin + 0.62f);
    private static readonly Vector3 BinShadowCentre = Bin + new Vector3(0f, 0.73f, 0f);
    private static readonly Vector3 BinShadowHalf = new(1.08f, 0.57f, 0.58f);

    // Matières : mêmes numéros que dans ville_alley.hlsl.
    private const float Brick = 0f;
    private const float Ground = 1f;
    private const float Metal = 2f;
    private const float Neon = 3f;
    private const float LampGlass = 4f;
    private const float Painted = 5f;
    private const float Transom = 6f;
    private const float Grille = 7f;

    // Couleurs des néons : mêmes numéros que dans ville_alley.hlsl.
    private static readonly Vector3[] Palette =
    [
        new(1f, 0.1f, 0.32f), new(0.08f, 0.72f, 1f), new(1f, 0.5f, 0.1f), new(0.35f, 1f, 0.5f), new(0.65f, 0.25f, 1f), new(1f, 0.16f, 0.08f),
    ];

    // Traits de chaque signe, dans une case de 1 sur 1, y vers le haut : une ligne brisée par trait, comme un tube de néon.
    private static readonly Dictionary<char, float[][]> Glyphs = new()
    {
        ['A'] = [[0, 0, 0.5f, 1, 1, 0], [0.2f, 0.38f, 0.8f, 0.38f]],
        ['B'] = [[0, 0, 0, 1, 0.65f, 1, 0.85f, 0.88f, 0.85f, 0.62f, 0.65f, 0.5f, 0, 0.5f], [0.65f, 0.5f, 0.95f, 0.38f, 0.95f, 0.12f, 0.7f, 0, 0, 0]],
        ['E'] = [[1, 0, 0, 0, 0, 1, 1, 1], [0, 0.5f, 0.75f, 0.5f]],
        ['G'] = [[0.95f, 0.82f, 0.75f, 1, 0.25f, 1, 0.05f, 0.8f, 0.05f, 0.2f, 0.25f, 0, 0.75f, 0, 0.95f, 0.2f, 0.95f, 0.48f, 0.55f, 0.48f]],
        ['N'] = [[0, 0, 0, 1, 1, 0, 1, 1]],
        ['O'] = [[0.25f, 0, 0.05f, 0.2f, 0.05f, 0.8f, 0.25f, 1, 0.75f, 1, 0.95f, 0.8f, 0.95f, 0.2f, 0.75f, 0, 0.25f, 0]],
        ['P'] = [[0, 0, 0, 1, 0.7f, 1, 0.95f, 0.85f, 0.95f, 0.6f, 0.7f, 0.45f, 0, 0.45f]],
        ['R'] = [[0, 0, 0, 1, 0.7f, 1, 0.95f, 0.85f, 0.95f, 0.6f, 0.7f, 0.45f, 0, 0.45f], [0.45f, 0.45f, 0.95f, 0]],
        ['S'] = [[0.95f, 0.82f, 0.75f, 1, 0.25f, 1, 0.05f, 0.82f, 0.05f, 0.62f, 0.25f, 0.5f, 0.75f, 0.5f, 0.95f, 0.38f, 0.95f, 0.18f, 0.75f, 0, 0.25f, 0, 0.05f, 0.18f]],
        ['カ'] = [[0.08f, 0.68f, 0.9f, 0.68f, 0.86f, 0.25f, 0.72f, 0.02f, 0.58f, 0.1f], [0.48f, 0.98f, 0.42f, 0.55f, 0.25f, 0.2f, 0.05f, 0.02f]],
        ['フ'] = [[0.1f, 0.88f, 0.9f, 0.88f, 0.82f, 0.5f, 0.55f, 0.18f, 0.25f, 0]],
        ['ェ'] = [[0.25f, 0.7f, 0.75f, 0.7f], [0.5f, 0.7f, 0.5f, 0.2f], [0.15f, 0.2f, 0.85f, 0.2f]],
    };

    private readonly List<float> _vertices = new(64_000);
    private readonly List<uint> _indices = new(32_000);
    private readonly List<Vector4> _segments = [];
    private readonly List<AlleyLight> _lights = [];
    private IndexedMesh? _mesh;
    private IBuffer? _segmentBuffer;
    private IBuffer? _lightBuffer;
    private IPipeline? _opaque;
    private IPipeline? _mirrored;
    private IPipeline? _resolve;
    private IPipeline? _shadow;
    private int _groundIndices;

    // Mode léger : l'éclairage privé d'avant (passe 5 et image du sol), sans ombre portée ; sinon tout passe par le module Lumières.
    private bool _ownLights;

    // Boîte où les lumières de la ruelle portent : hors de la vue, la passe 5 de la ruelle n'est pas dessinée ; dans la vue, le shader
    // laisse les pixels hors de la boîte sans lire le G-buffer. Rien ne change à l'image : ces pixels ne recevraient aucune lumière.
    private Vector3 _reachMin;
    private Vector3 _reachMax;

    public string Name => "ruelle";

    /// <summary>
    /// Les lumières de la ruelle, en lecture seule : mêmes valeurs que celles que ce module dessine, tirées des mêmes appels. La pluie et la
    /// brume les lisent ici ; le module Lumières les met en fin de son tampon (hors des zones du sol), avec leurs ombres.
    /// </summary>
    public static IReadOnlyList<VilleAlleyLight> Lights { get; } = ReadLights();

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

    private static VilleAlleyLight[] ReadLights()
    {
        // Même ordre que Load : la fenêtre de cuisine (AddMachines) en premier, elle manquait ici.
        var alley = new VilleAlley();
        alley.AddMachines();
        alley.AddDoorAndLamps();
        alley.AddSigns();
        return [.. alley._lights.Select(l => new VilleAlleyLight(
            new Vector3(l.PositionRadius.X, l.PositionRadius.Y, l.PositionRadius.Z),
            new Vector3(l.ColorIntensity.X, l.ColorIntensity.Y, l.ColorIntensity.Z), l.ColorIntensity.W, l.PositionRadius.W, l.Info.X > 0.5f, l.Info.Z > 0.5f, l.Info.Y))];
    }

    /// <summary>Retire les enseignes qui tomberaient dans l'ouverture, de façade ou en drapeau.</summary>
    public static IEnumerable<VilleSignSlot> CutSigns(IEnumerable<VilleSignSlot> signs) =>
        signs.Where(s => s.Center.X < 0f || s.Center.Z + s.HalfExtents(0f).Z <= ZMin || s.Center.Z - s.HalfExtents(0f).Z >= ZMax);

    public void Load(VilleLoad load)
    {
        // Le sol d'abord : il n'est pas dessiné dans l'image symétrique, puisqu'il en est le miroir.
        AddBox(new Vector3((7.98f + XEnd) / 2f, -0.008f, Center), new Vector3((XEnd - 7.98f) / 2f, 0.01f, (ZMax - ZMin) / 2f), Ground);
        _groundIndices = _indices.Count;
        AddWalls();
        AddPipesAndCables();
        AddMachines();
        AddDoorAndLamps();
        AddSigns();

        var device = load.Device;
        _mesh = IndexedMesh.Create(device, "Ville : ruelle", [.. _vertices], [.. _indices], Stride);
        var segments = _segments.ToArray();
        _segmentBuffer = device.CreateBuffer(new BufferDesc(segments.Length * 16L, BufferUsage.Structured, 16, "Ville : traits des néons"), MemoryMarshal.AsBytes(segments.AsSpan()));
        var lights = _lights.ToArray();
        _reachMin = new Vector3(float.MaxValue);
        _reachMax = new Vector3(float.MinValue);
        foreach (var light in lights)
        {
            var center = new Vector3(light.PositionRadius.X, light.PositionRadius.Y, light.PositionRadius.Z);
            _reachMin = Vector3.Min(_reachMin, center - new Vector3(light.PositionRadius.W));
            _reachMax = Vector3.Max(_reachMax, center + new Vector3(light.PositionRadius.W));
        }

        _lightBuffer = device.CreateBuffer(new BufferDesc(lights.Length * 48L, BufferUsage.Structured, 48, "Ville : lumières de la ruelle"), MemoryMarshal.AsBytes(lights.AsSpan()));

        VertexElement[] layout =
        [
            new("POSITION", 0, VertexFormat.Float3, 0), new("NORMAL", 0, VertexFormat.Float3, 12),
            new("TEXCOORD", 0, VertexFormat.Float2, 24), new("TEXCOORD", 1, VertexFormat.Float4, 32),
        ];
        var vs = load.Shader("ville_alley.hlsl", "AlleyVS", "vs_5_0");
        _opaque = device.CreatePipeline(VilleLoad.Opaque("Ville : ruelle", vs, load.Shader("ville_alley.hlsl", "OpaquePS", "ps_5_0"), layout));
        _mirrored = device.CreatePipeline(VilleLoad.Mirrored("Ville : ruelle dans le sol", vs, load.Shader("ville_alley.hlsl", "MirrorPS", "ps_5_0"), layout));
        _ownLights = load.Light;
        if (_ownLights)
        {
            _resolve = device.CreatePipeline(load.Resolve("Ville : lumières de la ruelle", load.Shader("ville_alley.hlsl", "ResolvePS", "ps_5_0"), BlendMode.Additive));
        }
        else
        {
            _shadow = device.CreatePipeline(VilleLoad.Shadow("Ville : ombres de la ruelle", vs, layout));
        }

        _vertices.Clear();
        _indices.TrimExcess();
    }

    public void DrawOpaque(VilleFrame frame)
    {
        var cmd = frame.Commands;
        cmd.SetPipeline(_opaque!);
        SetConstants(frame);
        cmd.SetBuffer(3, _segmentBuffer);
        _mesh!.Bind(cmd);
        cmd.DrawIndexed(_mesh.IndexCount);
    }

    public void DrawMirrored(VilleFrame frame)
    {
        var cmd = frame.Commands;
        cmd.SetPipeline(_mirrored!);
        SetConstants(frame);
        cmd.SetBuffer(2, _ownLights ? _lightBuffer : null);
        cmd.SetBuffer(3, _segmentBuffer);
        _mesh!.Bind(cmd);
        cmd.DrawIndexed(_mesh.IndexCount - _groundIndices, 1, _groundIndices);
    }

    /// <summary>Murs, benne, climatiseurs, tuyaux, câbles et enseignes dans l'atlas des ombres des lumières (pas en mode léger).</summary>
    public void DrawShadow(VilleFrame frame)
    {
        if (_shadow is null)
        {
            return;
        }

        var cmd = frame.Commands;
        cmd.SetPipeline(_shadow);
        _mesh!.Bind(cmd);
        cmd.DrawIndexed(_mesh.IndexCount);
    }

    public void Resolve(VilleFrame frame)
    {
        // Hors du mode léger, la passe 5 du module Lumières éclaire déjà la ruelle : rien de plus ici, sinon deux fois.
        if (!_ownLights || !MayBeSeen(frame.Constants.ViewProjNoJitter))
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
        _mesh?.Dispose();
        _segmentBuffer?.Dispose();
        _lightBuffer?.Dispose();
        _opaque?.Dispose();
        _mirrored?.Dispose();
        _resolve?.Dispose();
        _shadow?.Dispose();
    }

    private void SetConstants(VilleFrame frame) =>
        frame.SetModuleConstants(
            new Vector4(_lights.Count, ZMin, ZMax, XEnd),
            new Vector4(_reachMin, BinShadowHalf.X),
            new Vector4(_reachMax, BinShadowHalf.Y),
            new Vector4(BinShadowCentre, BinShadowHalf.Z));

    /// <summary>Faux seulement si les huit coins de la boîte sont tous du même côté d'un même plan de la vue : test prudent.</summary>
    private bool MayBeSeen(Matrix4x4 viewProj)
    {
        Span<Vector4> corners = stackalloc Vector4[8];
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? _reachMin.X : _reachMax.X, (i & 2) == 0 ? _reachMin.Y : _reachMax.Y, (i & 4) == 0 ? _reachMin.Z : _reachMax.Z);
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

    private void AddWalls()
    {
        // Murs : 20 cm d'épaisseur, dans la parcelle voisine ; leur tranche forme le coin de brique côté rue, à peine devant la façade.
        AddBox(new Vector3((7.98f + XEnd) / 2f, 9f, ZMin - 0.1f), new Vector3((XEnd - 7.98f) / 2f, 9f, 0.1f), Brick);
        AddBox(new Vector3((7.98f + XEnd) / 2f, 10.5f, ZMax + 0.1f), new Vector3((XEnd - 7.98f) / 2f, 10.5f, 0.1f), Brick);
        AddBox(new Vector3(XEnd + 0.1f, 9f, Center), new Vector3(0.1f, 9f, ((ZMax - ZMin) / 2f) + 0.2f), Brick);

        // Soubassement de ciment, où l'eau remonte.
        AddBox(new Vector3((8.2f + XEnd) / 2f, 0.28f, ZMin + 0.015f), new Vector3((XEnd - 8.2f) / 2f, 0.28f, 0.015f), Painted, seed: 0.9f);
        AddBox(new Vector3((8.2f + XEnd) / 2f, 0.28f, ZMax - 0.015f), new Vector3((XEnd - 8.2f) / 2f, 0.28f, 0.015f), Painted, seed: 0.9f);
    }

    private void AddPipesAndCables()
    {
        // Descentes d'eau et gaine le long des murs.
        foreach (var (x, z) in new[] { (11.3f, ZMin + 0.09f), (13.8f, ZMax - 0.09f), (24.5f, ZMin + 0.09f), (29.2f, ZMax - 0.09f) })
        {
            AddTube(new Vector3(x, 0.02f, z), new Vector3(x, 15f, z), 0.05f, 10, Metal, 0.2f);
            for (var y = 1.4f; y < 9f; y += 2.5f)
            {
                var side = z < Center ? -0.04f : 0.04f;
                AddBox(new Vector3(x, y, z + side), new Vector3(0.075f, 0.02f, 0.05f), Metal, seed: 0.2f);
            }
        }

        AddTube(new Vector3(8.6f, 2.62f, ZMin + 0.05f), new Vector3(XEnd, 2.62f, ZMin + 0.05f), 0.022f, 8, Metal, 0.6f);
        AddTube(new Vector3(8.6f, 3.1f, ZMax - 0.05f), new Vector3(XEnd, 3.1f, ZMax - 0.05f), 0.016f, 8, Metal, 0.6f);

        // Câbles en travers, un peu détendus.
        foreach (var (x, y, sag) in new[] { (11.8f, 5.6f, 0.34f), (15.6f, 6.4f, 0.42f), (17.2f, 4.9f, 0.28f), (22.1f, 5.8f, 0.4f), (27.4f, 5.2f, 0.3f), (28.5f, 7.1f, 0.5f) })
        {
            const int Pieces = 10;
            var previous = new Vector3(x, y, ZMin);
            for (var k = 1; k <= Pieces; k++)
            {
                var t = k / (float)Pieces;
                var next = new Vector3(x + (0.5f * t), y - (sag * 4f * t * (1f - t)), ZMin + ((ZMax - ZMin) * t));
                AddTube(previous, next, 0.009f, 5, Metal, 0.05f);
                previous = next;
            }
        }
    }

    private void AddMachines()
    {
        // Climatiseurs sur équerres : carrosserie et grille.
        foreach (var (x, y, wall) in AirConditioners)
        {
            var away = wall < Center ? 1f : -1f;
            var center = new Vector3(x, y, wall + (away * 0.27f));
            AddBox(center, new Vector3(0.42f, 0.33f, 0.24f), Grille, seed: x);
            AddBox(new Vector3(x - 0.3f, y - 0.36f, wall + (away * 0.2f)), new Vector3(0.018f, 0.018f, 0.2f), Metal, seed: 0.5f);
            AddBox(new Vector3(x + 0.3f, y - 0.36f, wall + (away * 0.2f)), new Vector3(0.018f, 0.018f, 0.2f), Metal, seed: 0.5f);
        }

        // Benne sur roulettes et deux caisses, poussées contre les murs : le passage reste libre. Caisse verte à nervures, rebord, deux
        // couvercles gris séparés par leur charnière, poignées aux deux bouts, plaque d'identification sur la face.
        var bin = Bin;
        AddBox(bin + new Vector3(0f, 0.7f, 0f), new Vector3(1.05f, 0.54f, 0.55f), Painted, seed: 0.35f);
        foreach (var dx in new[] { -0.75f, -0.25f, 0.25f, 0.75f })
        {
            AddBox(bin + new Vector3(dx, 0.68f, 0.565f), new Vector3(0.035f, 0.46f, 0.018f), Painted, seed: 0.36f);
        }

        AddBox(bin + new Vector3(0f, 1.2f, 0.575f), new Vector3(1.08f, 0.045f, 0.028f), Painted, seed: 0.37f);
        AddBox(bin + new Vector3(-0.535f, 1.27f, 0.02f), new Vector3(0.515f, 0.025f, 0.6f), Painted, seed: 0.92f);
        AddBox(bin + new Vector3(0.535f, 1.27f, 0.02f), new Vector3(0.515f, 0.025f, 0.6f), Painted, seed: 0.95f);
        AddTube(bin + new Vector3(-1.07f, 1.25f, -0.56f), bin + new Vector3(1.07f, 1.25f, -0.56f), 0.025f, 8, Metal, 0.3f);
        AddBox(bin + new Vector3(0.5f, 0.82f, 0.585f), new Vector3(0.16f, 0.07f, 0.005f), Painted, seed: 0.85f);
        foreach (var end in new[] { -1f, 1f })
        {
            AddTube(bin + new Vector3(end * 1.13f, 0.98f, -0.32f), bin + new Vector3(end * 1.13f, 0.98f, 0.32f), 0.02f, 8, Metal, 0.25f);
            AddBox(bin + new Vector3(end * 1.09f, 0.98f, -0.32f), new Vector3(0.04f, 0.02f, 0.02f), Metal, seed: 0.25f);
            AddBox(bin + new Vector3(end * 1.09f, 0.98f, 0.32f), new Vector3(0.04f, 0.02f, 0.02f), Metal, seed: 0.25f);
            foreach (var dz in new[] { -0.42f, 0.42f })
            {
                AddTube(bin + new Vector3(end * 0.85f, 0.08f, dz - 0.025f), bin + new Vector3(end * 0.85f, 0.08f, dz + 0.025f), 0.075f, 12, Metal, 0.05f);
                AddBox(bin + new Vector3(end * 0.85f, 0.15f, dz), new Vector3(0.05f, 0.02f, 0.05f), Metal, seed: 0.05f);
            }
        }

        // Fenêtre de cuisine en verre armé, éclairée de l'intérieur, sur le mur sud : un peu de lumière chaude au pied du mur.
        var kitchen = KitchenWindow;
        AddBox(kitchen with { Z = ZMin + 0.03f }, new Vector3(0.42f, 0.3f, 0.02f), Transom);
        foreach (var dy in new[] { -0.33f, 0.33f })
        {
            AddBox(new Vector3(kitchen.X, kitchen.Y + dy, ZMin + 0.04f), new Vector3(0.46f, 0.03f, 0.02f), Metal, seed: 0.15f);
        }

        foreach (var dx in new[] { -0.45f, 0.45f })
        {
            AddBox(new Vector3(kitchen.X + dx, kitchen.Y, ZMin + 0.04f), new Vector3(0.03f, 0.3f, 0.02f), Metal, seed: 0.15f);
        }
        AddLight(new Vector3(kitchen.X, 1.9f, ZMin + 0.45f), new Vector3(1f, 0.7f, 0.42f), 1.6f, 5f, true, -1f);
        AddBox(new Vector3(10.5f, 0.27f, ZMax - 0.42f), new Vector3(0.38f, 0.27f, 0.32f), Painted, seed: 0.62f);
        AddBox(new Vector3(10.62f, 0.72f, ZMax - 0.4f), new Vector3(0.3f, 0.18f, 0.27f), Painted, seed: 0.68f);
    }

    private void AddDoorAndLamps()
    {
        // Porte de service sur le mur nord : encadrement, battant, imposte éclairée de l'intérieur.
        const float DoorX = 25f;
        AddBox(new Vector3(DoorX, 1.16f, ZMax - 0.03f), new Vector3(0.58f, 1.16f, 0.03f), Metal, seed: 0.1f);
        AddBox(new Vector3(DoorX, 1.03f, ZMax - 0.07f), new Vector3(0.48f, 1.03f, 0.02f), Painted, seed: 0.15f);
        AddBox(new Vector3(DoorX, 2.2f, ZMax - 0.07f), new Vector3(0.48f, 0.1f, 0.02f), Transom);
        AddLight(new Vector3(DoorX, 2.1f, ZMax - 0.5f), new Vector3(1f, 0.62f, 0.32f), 2.2f, 5f, true, -1f);

        // Lampes de mur, sous cage : deux chaudes, une plus froide au fond.
        AddWallLamp(13f, 3.5f, ZMin, new Vector3(1f, 0.7f, 0.42f), 11f);
        AddWallLamp(20.5f, 3.7f, ZMax, new Vector3(1f, 0.66f, 0.38f), 12f);
        AddWallLamp(27.2f, 3.4f, ZMin, new Vector3(0.7f, 0.86f, 1f), 9f);
        AddWallLamp(DoorX, 2.8f, ZMax, new Vector3(1f, 0.72f, 0.46f), 6f);
    }

    private void AddWallLamp(float x, float y, float wall, Vector3 color, float intensity)
    {
        var away = wall < Center ? 1f : -1f;
        AddBox(new Vector3(x, y, wall + (away * 0.05f)), new Vector3(0.09f, 0.09f, 0.05f), Metal, seed: 0.4f);
        AddBox(new Vector3(x, y, wall + (away * 0.13f)), new Vector3(0.07f, 0.07f, 0.04f), LampGlass, new Vector4(color, 0f));
        AddLight(new Vector3(x, y, wall + (away * 0.3f)), color, intensity, 9f, true, -1f, lamp: true);
    }

    private void AddSigns()
    {
        // Les enseignes en drapeau du trottoir, sous lesquelles passe la caméra, sont à VilleLayout.Signs et au module des enseignes.
        // Bandeau au-dessus de l'entrée de la ruelle. Sa lumière reste celle d'un tube : le coin de brique rougit sans virer au rouge pur.
        AddSign(new Vector3(8.3f, 3.95f, Center), Vector3.UnitX, ((ZMax - ZMin) / 2f) - 0.02f, 0.4f, 0.09f, "PASSAGE", false, 5, 0.31f);
        AddLight(new Vector3(7.8f, 3.5f, Center), Palette[5], 6.5f, 9f, false, 0.31f);
        AddLight(new Vector3(9f, 3.5f, Center), Palette[5], 4.5f, 8f, true, 0.31f);

        // Dans la ruelle : un drapeau de chaque côté, et une enseigne au fond, posée sur le mur.
        AddSign(new Vector3(16.1f, 3.5f, ZMax - 0.52f), Vector3.UnitX, 0.5f, 0.24f, 0.06f, "OPEN", false, 3, 0.62f);
        AddLight(new Vector3(15.5f, 3.3f, ZMax - 0.6f), Palette[3], 4f, 7f, true, 0.62f);
        AddSign(new Vector3(22.4f, 3.7f, ZMin + 0.42f), Vector3.UnitX, 0.34f, 0.85f, 0.06f, "カフェ", true, 1, 0.47f);
        AddLight(new Vector3(21.8f, 3.5f, ZMin + 0.5f), Palette[1], 5f, 7f, true, 0.47f);
        AddSign(new Vector3(XEnd - 0.08f, 3.3f, Center), Vector3.UnitX, 0.95f, 0.42f, 0.05f, "BAR", false, 0, 0.88f);
        AddLight(new Vector3(XEnd - 1f, 3f, Center), Palette[0], 9f, 9f, true, 0.88f);
    }

    /// <summary>Caisson à deux faces lumineuses de normale ±<paramref name="axis"/>, avec un texte en tubes de néon.</summary>
    private void AddSign(Vector3 center, Vector3 axis, float halfWidth, float halfHeight, float thickness, string text, bool vertical, int color, float seed)
    {
        var first = _segments.Count;
        AddText(text, vertical, halfWidth * 2f * 0.84f, halfHeight * 2f * 0.84f);
        var info = new Vector4(Neon, first, _segments.Count - first, color + seed);
        var across = axis == Vector3.UnitX ? Vector3.UnitZ : Vector3.UnitX;
        var half = (axis * thickness) + (across * halfWidth) + (Vector3.UnitY * halfHeight);
        var casing = new Vector4(Metal, 0.25f, 0f, 0f);
        AddBoxFaces(center, half, n => MathF.Abs(Vector3.Dot(n, axis)) > 0.5f ? info : casing);
    }

    /// <summary>Texte en traits, centré sur (0, 0), en mètres dans le plan de la face.</summary>
    private void AddText(string text, bool vertical, float width, float height)
    {
        var count = text.Length;
        var cell = vertical ? MathF.Min(width, height / count) : MathF.Min(width / count, height);
        var advance = cell * 1.0f;
        var size = cell * 0.74f;
        for (var i = 0; i < count; i++)
        {
            var origin = vertical
                ? new Vector2(-size / 2f, ((count - 1 - (2 * i)) * advance / 2f) - (size / 2f))
                : new Vector2((((2 * i) - (count - 1)) * advance / 2f) - (size / 2f), -size / 2f);
            foreach (var stroke in Glyphs[text[i]])
            {
                for (var k = 0; k + 3 < stroke.Length; k += 2)
                {
                    _segments.Add(new Vector4(
                        origin.X + (stroke[k] * size),
                        origin.Y + (stroke[k + 1] * size),
                        origin.X + (stroke[k + 2] * size),
                        origin.Y + (stroke[k + 3] * size)));
                }
            }
        }
    }

    private void AddLight(Vector3 position, Vector3 color, float intensity, float radius, bool inside, float flicker, bool lamp = false) =>
        _lights.Add(new AlleyLight(new Vector4(position, radius), new Vector4(color, intensity), new Vector4(inside ? 1f : 0f, flicker, lamp ? 1f : 0f, 0f)));

    private void AddBox(Vector3 center, Vector3 half, float material, Vector4 tint = default, float seed = 0f)
    {
        var info = tint == default ? new Vector4(material, seed, 0f, 0f) : new Vector4(material, tint.X, tint.Y, tint.Z);
        AddBoxFaces(center, half, _ => info);
    }

    private void AddBoxFaces(Vector3 center, Vector3 half, Func<Vector3, Vector4> info)
    {
        foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            var up = MathF.Abs(n.Y) > 0.5f ? Vector3.UnitZ : Vector3.UnitY;

            // Droite du spectateur qui regarde la face : un texte se lit à l'endroit des deux côtés d'un caisson.
            var right = Vector3.Cross(up, n);
            var u = right * Vector3.Dot(half, Vector3.Abs(right));
            var v = up * Vector3.Dot(half, Vector3.Abs(up));
            var middle = center + (n * Vector3.Dot(half, Vector3.Abs(n)));
            var localU = Vector3.Dot(half, Vector3.Abs(right));
            var localV = Vector3.Dot(half, Vector3.Abs(up));
            var data = info(n);
            var first = (uint)(_vertices.Count / (Stride / 4));
            AddVertex(middle - u - v, n, new Vector2(-localU, -localV), data);
            AddVertex(middle + u - v, n, new Vector2(localU, -localV), data);
            AddVertex(middle + u + v, n, new Vector2(localU, localV), data);
            AddVertex(middle - u + v, n, new Vector2(-localU, localV), data);
            AddTriangle(first, first + 1, first + 2, n);
            AddTriangle(first, first + 2, first + 3, n);
        }
    }

    /// <summary>Tube entre deux points, à <paramref name="sides"/> pans, normales lissées.</summary>
    private void AddTube(Vector3 from, Vector3 to, float radius, int sides, float material, float seed)
    {
        var axis = Vector3.Normalize(to - from);
        var helper = MathF.Abs(axis.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY;
        var a = Vector3.Normalize(Vector3.Cross(axis, helper));
        var b = Vector3.Cross(axis, a);
        var info = new Vector4(material, seed, 0f, 0f);
        var first = (uint)(_vertices.Count / (Stride / 4));
        for (var i = 0; i <= sides; i++)
        {
            var angle = i * MathF.Tau / sides;
            var n = (a * MathF.Cos(angle)) + (b * MathF.Sin(angle));
            AddVertex(from + (n * radius), n, Vector2.Zero, info);
            AddVertex(to + (n * radius), n, Vector2.Zero, info);
        }

        for (var i = 0u; i < sides; i++)
        {
            var (p0, p1, p2, p3) = (first + (i * 2), first + (i * 2) + 1, first + (i * 2) + 3, first + (i * 2) + 2);
            var outward = Normal(p0) + Normal(p2);
            AddTriangle(p0, p1, p2, outward);
            AddTriangle(p0, p2, p3, outward);
        }
    }

    private Vector3 Normal(uint vertex)
    {
        var i = (int)vertex * (Stride / 4);
        return new Vector3(_vertices[i + 3], _vertices[i + 4], _vertices[i + 5]);
    }

    private Vector3 Position(uint vertex)
    {
        var i = (int)vertex * (Stride / 4);
        return new Vector3(_vertices[i], _vertices[i + 1], _vertices[i + 2]);
    }

    private void AddVertex(Vector3 position, Vector3 normal, Vector2 local, Vector4 info) => _vertices.AddRange(
    [
        position.X, position.Y, position.Z, normal.X, normal.Y, normal.Z, local.X, local.Y, info.X, info.Y, info.Z, info.W,
    ]);

    /// <summary>Un triangle, tourné pour être vu du côté de <paramref name="outward"/> (sens horaire vu de l'extérieur, comme Direct3D).</summary>
    private void AddTriangle(uint a, uint b, uint c, Vector3 outward)
    {
        var face = Vector3.Cross(Position(b) - Position(a), Position(c) - Position(a));
        if (Vector3.Dot(face, outward) < 0f)
        {
            _indices.AddRange([a, b, c]);
        }
        else
        {
            _indices.AddRange([a, c, b]);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AlleyLight(Vector4 PositionRadius, Vector4 ColorIntensity, Vector4 Info);
}

/// <summary>
/// Une lumière de la ruelle vue du dehors : position, couleur, intensité, rayon, si elle n'éclaire que la ruelle, si c'est une lampe murale
/// (pas une enseigne), et le tirage de son scintillement (négatif : stable ; même formule que Flicker de ville_alley.hlsl).
/// </summary>
internal readonly record struct VilleAlleyLight(Vector3 Position, Vector3 Color, float Intensity, float Radius, bool Inside, bool Lamp = false, float Flicker = -1f);
