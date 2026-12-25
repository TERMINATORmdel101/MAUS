using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Matières de la géométrie de la ville, mêmes numéros que MAT_ dans ville_kit.hlsli. Une pièce porte sa matière sommet par
/// sommet ; <see cref="Own"/> veut dire : celle de l'instance (Params.y).
/// </summary>
internal static class VilleMat
{
    public const float Own = -1f;
    public const float Brick = 0f;
    public const float Concrete = 1f;
    public const float Plaster = 2f;
    public const float Tile = 3f;
    public const float Stone = 4f;
    public const float Zinc = 5f;
    public const float Curtain = 6f;
    public const float Iron = 7f;
    public const float Galvanized = 8f;
    public const float Plastic = 9f;
    public const float Void = 10f;
    public const float Wood = 11f;
    public const float Felt = 12f;
    public const float Trim = 13f;
    public const float Glass = 14f;
    public const float ShopGlass = 15f;
    public const float Shutter = 16f;
    public const float Awning = 17f;
    public const float Emissive = 18f;
    public const float Door = 19f;
    public const float Louvre = 20f;
    public const float Proxy = 21f;
    public const float Blink = 22f;
    public const float RoadSign = 23f;
    public const float Signal = 24f;
    public const float Vending = 25f;
    public const float VendingCase = 26f;

    /// <summary>Échantillon allumé dans la vitrine d'un distributeur : u = case et tour (partie entière : la case), v = hauteur en mètres.</summary>
    public const float VendingSample = 27f;

    /// <summary>Bas de la porte d'un distributeur, peint : coordonnées de la machine en mètres (u depuis son bord gauche, v depuis le sol).</summary>
    public const float VendingPanel = 28f;

    /// <summary>Feuillage d'une plante en pot : teinte de l'instance, nervures et taches tirées par le shader.</summary>
    public const float Foliage = 29f;
}

/// <summary>
/// Une pièce placée. Les axes sont les images des axes de la pièce (rotation et échelle, sans symétrie), la translation est
/// dans les w. Même ordre que les TEXCOORD2 à 7 de ville_kit.hlsli.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VilleInstance
{
    public Vector4 AxisX;
    public Vector4 AxisY;
    public Vector4 AxisZ;

    /// <summary>Couleur principale (rgb), libre (a).</summary>
    public Vector4 Color;

    /// <summary>Couleur secondaire (rgb), libre (a).</summary>
    public Vector4 Trim;

    /// <summary>x = tirage, y = matière, z et w = libres (étage et travée pour une fenêtre).</summary>
    public Vector4 Params;

    public const int Stride = 96;

    public static VilleInstance Place(Vector3 origin, Vector3 x, Vector3 y, Vector3 z, Vector4 color, Vector4 trim, Vector4 parameters) => new()
    {
        AxisX = new Vector4(x, origin.X),
        AxisY = new Vector4(y, origin.Y),
        AxisZ = new Vector4(z, origin.Z),
        Color = color,
        Trim = trim,
        Params = parameters,
    };

    /// <summary>Une pièce dont le maillage est déjà en coordonnées du monde (câbles, bordures).</summary>
    public static VilleInstance World(Vector4 color, Vector4 trim, Vector4 parameters) =>
        Place(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, color, trim, parameters);
}

/// <summary>À quel shader va un point d'un lot touché par un rayon : <see cref="VilleRayGeometry"/> en tire sa sorte (<see cref="VilleRaySort"/>).</summary>
internal enum VilleRaySurface
{
    /// <summary>Une pièce du Kit : KitMaterial, ou la matière des immeubles, du mobilier et des débris, d'après le numéro de sa matière.</summary>
    Kit = 0,

    /// <summary>Une enseigne : le numéro de matière porte la partie, la source et l'enseigne (<see cref="VilleSigns"/>).</summary>
    Sign = 1,

    /// <summary>Une pièce de la ruelle, dont les murs portent des traces et les néons des traits (<see cref="VilleAlley"/>).</summary>
    Alley = 2,
}

/// <summary>Une pièce placée d'une <see cref="VilleKitShape"/> : sa sorte, son groupe, son instance.</summary>
internal readonly record struct VilleKitPiece(int Kind, int Group, VilleInstance Instance);

/// <summary>
/// Copie, en mémoire, de toute la géométrie d'un lot, pour l'arbre des rayons : sommets (neuf flottants), indices, maillages, sortes (de près,
/// de moyenne distance, de loin), boîtes des groupes, pièces.
/// </summary>
internal sealed record VilleKitShape(
    VilleRaySurface Surface,
    float[] Vertices,
    uint[] Indices,
    (int First, int Count)[] Meshes,
    (int Near, int Mid, int Far)[] Kinds,
    (Vector3 Min, Vector3 Max)[] Groups,
    VilleKitPiece[] Pieces,
    Vector4[] Table);

/// <summary>Quelle vue dessine : la caméra, l'image dans le sol, ou une vue d'ombre.</summary>
internal enum VilleKitView
{
    Camera,
    Mirror,
    Shadow,
}

/// <summary>Faces d'une boîte à ne pas fabriquer (pièces collées à un mur, niveaux de détail réduits).</summary>
[Flags]
internal enum BoxOmit
{
    None = 0,
    Back = 1,
    Bottom = 2,
    Top = 4,
    Sides = 8,
    Front = 16,
}

/// <summary>Écrit les sommets d'une pièce. Sens des triangles réglé d'après la normale : horaire vu de l'extérieur, comme veut Direct3D.</summary>
internal sealed class VilleMeshBuilder(List<float> vertices, List<uint> indices)
{
    private uint Vertex(Vector3 p, Vector3 n, Vector2 uv, float mat)
    {
        var index = (uint)(vertices.Count / 9);
        vertices.Add(p.X);
        vertices.Add(p.Y);
        vertices.Add(p.Z);
        vertices.Add(n.X);
        vertices.Add(n.Y);
        vertices.Add(n.Z);
        vertices.Add(uv.X);
        vertices.Add(uv.Y);
        vertices.Add(mat);
        return index;
    }

    public void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 n, float mat, Vector2 ua = default, Vector2 ub = default, Vector2 uc = default)
    {
        var ia = Vertex(a, n, ua, mat);
        var ib = Vertex(b, n, ub, mat);
        var ic = Vertex(c, n, uc, mat);
        Wind(ia, ib, ic, a, b, c, n);
    }

    private void Wind(uint ia, uint ib, uint ic, Vector3 a, Vector3 b, Vector3 c, Vector3 n)
    {
        indices.Add(ia);
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) > 0f)
        {
            indices.Add(ic);
            indices.Add(ib);
        }
        else
        {
            indices.Add(ib);
            indices.Add(ic);
        }
    }

    /// <summary>Quadrilatère a, b, c, d dans l'ordre du tour ; coordonnées de a (min, min) à c (max, max).</summary>
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, float mat, Vector2 uvMin = default, Vector2 uvMax = default)
    {
        var ia = Vertex(a, n, uvMin, mat);
        var ib = Vertex(b, n, new Vector2(uvMax.X, uvMin.Y), mat);
        var ic = Vertex(c, n, uvMax, mat);
        var id = Vertex(d, n, new Vector2(uvMin.X, uvMax.Y), mat);
        Wind(ia, ib, ic, a, b, c, n);
        Wind(ia, ic, id, a, c, d, n);
    }

    public void Box(Vector3 min, Vector3 max, float mat, BoxOmit omit = BoxOmit.None)
    {
        var s = max - min;
        if (!omit.HasFlag(BoxOmit.Front))
        {
            Quad(new(min.X, min.Y, max.Z), new(max.X, min.Y, max.Z), new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z), Vector3.UnitZ, mat, default, new(s.X, s.Y));
        }

        if (!omit.HasFlag(BoxOmit.Back))
        {
            Quad(new(max.X, min.Y, min.Z), new(min.X, min.Y, min.Z), new(min.X, max.Y, min.Z), new(max.X, max.Y, min.Z), -Vector3.UnitZ, mat, default, new(s.X, s.Y));
        }

        if (!omit.HasFlag(BoxOmit.Top))
        {
            Quad(new(min.X, max.Y, max.Z), new(max.X, max.Y, max.Z), new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z), Vector3.UnitY, mat, default, new(s.X, s.Z));
        }

        if (!omit.HasFlag(BoxOmit.Bottom))
        {
            Quad(new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, min.Y, max.Z), new(min.X, min.Y, max.Z), -Vector3.UnitY, mat, default, new(s.X, s.Z));
        }

        if (!omit.HasFlag(BoxOmit.Sides))
        {
            Quad(new(max.X, min.Y, max.Z), new(max.X, min.Y, min.Z), new(max.X, max.Y, min.Z), new(max.X, max.Y, max.Z), Vector3.UnitX, mat, default, new(s.Z, s.Y));
            Quad(new(min.X, min.Y, min.Z), new(min.X, min.Y, max.Z), new(min.X, max.Y, max.Z), new(min.X, max.Y, min.Z), -Vector3.UnitX, mat, default, new(s.Z, s.Y));
        }
    }

    /// <summary>Tube de a à b, rayon r0 puis r1, normales arrondies.</summary>
    public void Tube(Vector3 a, Vector3 b, float r0, float r1, int sides, float mat, bool caps = false, float uOffset = 0f)
    {
        var axis = Vector3.Normalize(b - a);
        var u = Vector3.Normalize(Vector3.Cross(MathF.Abs(axis.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, axis));
        var v = Vector3.Cross(axis, u);
        var length = (b - a).Length();
        for (var k = 0; k < sides; k++)
        {
            var a0 = MathF.Tau * k / sides;
            var a1 = MathF.Tau * (k + 1) / sides;
            var n0 = (u * MathF.Cos(a0)) + (v * MathF.Sin(a0));
            var n1 = (u * MathF.Cos(a1)) + (v * MathF.Sin(a1));
            var u0 = uOffset + (k / (float)sides);
            var u1 = uOffset + ((k + 1) / (float)sides);
            var i0 = Vertex(a + (n0 * r0), n0, new(u0, 0f), mat);
            var i1 = Vertex(a + (n1 * r0), n1, new(u1, 0f), mat);
            var i2 = Vertex(b + (n1 * r1), n1, new(u1, length), mat);
            var i3 = Vertex(b + (n0 * r1), n0, new(u0, length), mat);
            var face = Vector3.Normalize(n0 + n1);
            Wind(i0, i1, i2, a + (n0 * r0), a + (n1 * r0), b + (n1 * r1), face);
            Wind(i0, i2, i3, a + (n0 * r0), b + (n1 * r1), b + (n0 * r1), face);
        }

        if (caps)
        {
            Disc(a, -axis, r0, sides, mat);
            Disc(b, axis, r1, sides, mat);
        }
    }

    /// <summary>Barre de section carrée entre deux points quelconques.</summary>
    public void Bar(Vector3 a, Vector3 b, float half, float mat) => Tube(a, b, half * 1.41f, half * 1.41f, 4, mat);

    public void Disc(Vector3 center, Vector3 normal, float radius, int sides, float mat)
    {
        var u = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, normal));
        var v = Vector3.Cross(normal, u);
        for (var k = 0; k < sides; k++)
        {
            var a0 = MathF.Tau * k / sides;
            var a1 = MathF.Tau * (k + 1) / sides;
            var p0 = center + (((u * MathF.Cos(a0)) + (v * MathF.Sin(a0))) * radius);
            var p1 = center + (((u * MathF.Cos(a1)) + (v * MathF.Sin(a1))) * radius);
            Triangle(center, p0, p1, normal, mat, new(0.5f, 0.5f), new(0.5f + (0.5f * MathF.Cos(a0)), 0.5f + (0.5f * MathF.Sin(a0))), new(0.5f + (0.5f * MathF.Cos(a1)), 0.5f + (0.5f * MathF.Sin(a1))));
        }
    }

    /// <summary>
    /// Boîte aux arêtes et aux coins arrondis de rayon <paramref name="radius"/>, <paramref name="steps"/> facettes par demi-arrondi, normales
    /// lissées. Coordonnées en mètres sur chaque face, u vers la droite vu de dehors, v vers le haut (sur le dessus : depuis l'arête de
    /// devant, z le plus grand), décalées de <paramref name="uvOrigin"/> : un texte peint ne se lit jamais à l'envers.
    /// </summary>
    public void RoundedBox(Vector3 min, Vector3 max, float radius, int steps, float mat, Vector2 uvOrigin = default)
    {
        var size = max - min;
        var r = Math.Clamp(radius, 1e-4f, MathF.Min(size.X, MathF.Min(size.Y, size.Z)) * 0.5f);
        var lo = min + new Vector3(r);
        var hi = max - new Vector3(r);
        var half = Math.Max(1, steps);
        float[][] stops = [Stops(lo.X, hi.X), Stops(lo.Y, hi.Y), Stops(lo.Z, hi.Z)];
        for (var axis = 0; axis < 3; axis++)
        {
            foreach (var sign in new[] { -1f, 1f })
            {
                var n = Component(Vector3.Zero, axis, sign);
                var up = axis == 1 ? new Vector3(0f, 0f, -sign) : Vector3.UnitY;
                var right = Vector3.Cross(up, n);
                var uMin = MathF.Min(Vector3.Dot(min, right), Vector3.Dot(max, right));
                var vMin = MathF.Min(Vector3.Dot(min, up), Vector3.Dot(max, up));
                var a = (axis + 1) % 3;
                var b = (axis + 2) % 3;
                var sa = stops[a];
                var sb = stops[b];
                var ids = new uint[sa.Length, sb.Length];
                var points = new Vector3[sa.Length, sb.Length];
                var face = Component(Vector3.Zero, axis, sign > 0f ? Get(max, axis) : Get(min, axis));
                for (var i = 0; i < sa.Length; i++)
                {
                    for (var j = 0; j < sb.Length; j++)
                    {
                        var p = Component(Component(face, a, sa[i]), b, sb[j]);
                        var c = Vector3.Clamp(p, lo, hi);
                        var d = p - c;
                        var normal = d.LengthSquared() > 1e-12f ? Vector3.Normalize(d) : n;
                        points[i, j] = c + (normal * r);
                        ids[i, j] = Vertex(points[i, j], normal, new Vector2(Vector3.Dot(p, right) - uMin, Vector3.Dot(p, up) - vMin) + uvOrigin, mat);
                    }
                }

                for (var i = 0; i + 1 < sa.Length; i++)
                {
                    for (var j = 0; j + 1 < sb.Length; j++)
                    {
                        Wind(ids[i, j], ids[i + 1, j], ids[i + 1, j + 1], points[i, j], points[i + 1, j], points[i + 1, j + 1], n);
                        Wind(ids[i, j], ids[i + 1, j + 1], ids[i, j + 1], points[i, j], points[i + 1, j + 1], points[i, j + 1], n);
                    }
                }
            }
        }

        // Le long d'un axe : la moitié de l'arrondi de chaque côté (l'autre moitié est sur la face voisine), le plat entre les deux.
        float[] Stops(float inA, float inB)
        {
            var list = new List<float>();
            for (var j = half; j >= 1; j--)
            {
                list.Add(inA - (r * MathF.Tan(MathF.PI / 4f * j / half)));
            }

            list.Add(inA);
            if (inB > inA + 1e-5f)
            {
                list.Add(inB);
            }

            for (var j = 1; j <= half; j++)
            {
                list.Add(inB + (r * MathF.Tan(MathF.PI / 4f * j / half)));
            }

            return [.. list];
        }
    }

    private static float Get(Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    private static Vector3 Component(Vector3 v, int axis, float value) => axis == 0 ? v with { X = value } : axis == 1 ? v with { Y = value } : v with { Z = value };

    /// <summary>Anneau plat (grille de ventilateur, jante).</summary>
    public void Ring(Vector3 center, Vector3 normal, float radius, float halfWidth, int sides, float mat)
    {
        var u = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, normal));
        var v = Vector3.Cross(normal, u);
        for (var k = 0; k < sides; k++)
        {
            var a0 = MathF.Tau * k / sides;
            var a1 = MathF.Tau * (k + 1) / sides;
            var d0 = (u * MathF.Cos(a0)) + (v * MathF.Sin(a0));
            var d1 = (u * MathF.Cos(a1)) + (v * MathF.Sin(a1));
            Quad(center + (d0 * (radius - halfWidth)), center + (d1 * (radius - halfWidth)), center + (d1 * (radius + halfWidth)), center + (d0 * (radius + halfWidth)), normal, mat);
        }
    }
}

/// <summary>
/// Géométrie instanciée d'un module. Chaque sorte de pièce a jusqu'à trois maillages (de près, de moyenne distance, de loin) ;
/// les instances sont groupées par parcelle, et une parcelle choisit son niveau d'après sa distance à la caméra. Les parcelles
/// voisines de même niveau partent en un seul dessin. Aucune allocation pendant le rendu.
/// </summary>
internal sealed class VilleKitBatch : IDisposable
{
    private const int VertexStride = 36;

    /// <summary>Sommets : position, normale, coordonnées, matière. Puis, par instance, les six vecteurs de <see cref="VilleInstance"/>.</summary>
    public static readonly VertexElement[] Layout =
    [
        new("POSITION", 0, VertexFormat.Float3, 0),
        new("NORMAL", 0, VertexFormat.Float3, 12),
        new("TEXCOORD", 0, VertexFormat.Float2, 24),
        new("TEXCOORD", 1, VertexFormat.Float1, 32),
        new("TEXCOORD", 2, VertexFormat.Float4, 0, 1, true),
        new("TEXCOORD", 3, VertexFormat.Float4, 16, 1, true),
        new("TEXCOORD", 4, VertexFormat.Float4, 32, 1, true),
        new("TEXCOORD", 5, VertexFormat.Float4, 48, 1, true),
        new("TEXCOORD", 6, VertexFormat.Float4, 64, 1, true),
        new("TEXCOORD", 7, VertexFormat.Float4, 80, 1, true),
    ];

    private readonly List<float> _vertexData = [];
    private readonly List<uint> _indexData = [];
    private readonly List<(int First, int Count)> _meshes = [];
    private readonly List<KindInfo> _kinds = [];
    private readonly List<(Vector3 Min, Vector3 Max)> _groups = [];
    private readonly List<List<(int Group, VilleInstance Instance)>> _pending = [];
    private readonly Vector4[] _planes = new Vector4[6];

    // Lots envoyés à une carte et pas encore repris par les rayons (TakeSent). Une liste par carte : deux scènes, ou deux tests, ne se
    // mêlent pas, et rien ne survit à la carte.
    private static readonly ConditionalWeakTable<IGpuDevice, List<VilleKitBatch>> Sent = new();

    private readonly float _nearDistance;
    private readonly float _midDistance;

    private IBuffer? _vertices;
    private IBuffer? _indices;
    private IBuffer? _instances;
    private VilleKitShape? _shape;
    private int[] _lod = [];
    private Vector3[] _groupMin = [];
    private Vector3[] _groupMax = [];
    private int[] _kindFirst = [];
    private Entry[] _entries = [];
    private KindInfo[] _kindTable = [];
    private (int First, int Count)[] _meshTable = [];

    /// <param name="nearDistance">Jusqu'où une parcelle garde ses maillages de près (mètres).</param>
    /// <param name="midDistance">Jusqu'où elle garde ceux de moyenne distance.</param>
    public VilleKitBatch(float nearDistance, float midDistance)
    {
        _nearDistance = nearDistance;
        _midDistance = midDistance;
    }

    public int InstanceCount { get; private set; }

    /// <summary>Comment s'ombre un point de ce lot touché par un rayon.</summary>
    public VilleRaySurface Surface { get; init; } = VilleRaySurface.Kit;

    /// <summary>Ce que la matière de ce lot relit en plus de ses pièces, et qu'un rayon doit donc lire aussi.</summary>
    public Vector4[] Table { get; set; } = [];

    /// <summary>Triangles et dessins de la dernière vue caméra (notes de mesure).</summary>
    public long LastTriangles { get; private set; }

    public int LastDraws { get; private set; }

    /// <summary>Fabrique un maillage et rend son numéro.</summary>
    public int Mesh(Action<VilleMeshBuilder> draw)
    {
        var first = _indexData.Count;
        draw(new VilleMeshBuilder(_vertexData, _indexData));
        _meshes.Add((first, _indexData.Count - first));
        return _meshes.Count - 1;
    }

    /// <summary>Déclare une sorte de pièce ; -1 : rien à ce niveau. <paramref name="casts"/> : dessinée aussi dans les vues d'ombre.</summary>
    public int Kind(int near, int mid, int far, bool casts = false)
    {
        _kinds.Add(new KindInfo(near, mid, far, casts));
        _pending.Add([]);
        return _kinds.Count - 1;
    }

    /// <summary>Groupe d'instances choisissant ensemble leur niveau : une parcelle, un tronçon. Boîte en coordonnées du monde.</summary>
    public int Group(Vector3 min, Vector3 max)
    {
        _groups.Add((min, max));
        return _groups.Count - 1;
    }

    public void Add(int kind, int group, in VilleInstance instance) => _pending[kind].Add((group, instance));

    /// <summary>Instances pas encore envoyées, pour les tests : sorte, groupe, instance.</summary>
    internal IEnumerable<(int Kind, int Group, VilleInstance Instance)> Pending() =>
        _pending.SelectMany((list, kind) => list.Select(p => (kind, p.Group, p.Instance)));

    /// <summary>Boîte d'un groupe, en coordonnées du monde.</summary>
    internal (Vector3 Min, Vector3 Max) GroupBounds(int group) => _groups[group];

    /// <summary>Sommets du maillage d'une sorte à un niveau (0 de près, 1, 2 de loin), avant l'envoi ; vide s'il n'y en a pas.</summary>
    internal IEnumerable<Vector3> Positions(int kind, int level)
    {
        var info = _kinds[kind];
        var mesh = level switch
        {
            0 => info.Near,
            1 => info.Mid,
            _ => info.Far,
        };
        if (mesh < 0)
        {
            return [];
        }

        var (first, count) = _meshes[mesh];
        return _indexData.Skip(first).Take(count).Distinct().Select(i => new Vector3(_vertexData[(int)i * 9], _vertexData[((int)i * 9) + 1], _vertexData[((int)i * 9) + 2])).ToArray();
    }

    /// <summary>
    /// Rend une seule fois les lots envoyés à cette carte depuis le dernier appel, dans l'ordre des envois. La route l'appelle après le
    /// chargement de tous les modules : <see cref="ReleaseShape"/> rend la copie de ceux qu'aucun ne montre aux rayons.
    /// </summary>
    internal static IReadOnlyList<VilleKitBatch> TakeSent(IGpuDevice device)
    {
        if (!Sent.TryGetValue(device, out var batches))
        {
            return [];
        }

        Sent.Remove(device);
        return batches;
    }

    /// <summary>Toute la géométrie du lot, avant ou après son envoi à la carte (un lot fait seulement pour les rayons n'est jamais envoyé).</summary>
    internal VilleKitShape Shape() => _shape ?? new VilleKitShape(
        Surface,
        [.. _vertexData],
        [.. _indexData],
        [.. _meshes],
        [.. _kinds.Select(k => (k.Near, k.Mid, k.Far))],
        [.. _groups],
        [.. _pending.SelectMany((list, kind) => list.Select(p => new VilleKitPiece(kind, p.Group, p.Instance)))],
        Table);

    /// <summary>L'arbre des rayons est fait : la copie en mémoire ne sert plus.</summary>
    internal void ReleaseShape() => _shape = null;

    /// <summary>Envoie tout à la carte : à appeler une fois, après le dernier <see cref="Add"/>.</summary>
    public void Build(IGpuDevice device, string name)
    {
        // Les listes sont rendues à la fin de l'envoi : la copie pour les rayons se prend ici.
        _shape = Shape();
        Sent.GetOrCreateValue(device).Add(this);
        _vertices = device.CreateBuffer(new BufferDesc(_vertexData.Count * 4L, BufferUsage.Vertex, VertexStride, name + " : sommets"), MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_vertexData)));
        _indices = device.CreateBuffer(new BufferDesc(_indexData.Count * 4L, BufferUsage.Index, 4, name + " : indices"), MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_indexData)));

        var total = _pending.Sum(p => p.Count);
        InstanceCount = total;
        var instances = new VilleInstance[Math.Max(1, total)];
        var entries = new List<Entry>();
        _kindFirst = new int[_kinds.Count + 1];
        var cursor = 0;
        for (var kind = 0; kind < _kinds.Count; kind++)
        {
            _kindFirst[kind] = entries.Count;
            foreach (var bucket in _pending[kind].GroupBy(p => p.Group).OrderBy(g => g.Key))
            {
                var first = cursor;
                foreach (var item in bucket)
                {
                    instances[cursor++] = item.Instance;
                }

                entries.Add(new Entry(bucket.Key, first, cursor - first));
            }
        }

        _kindFirst[_kinds.Count] = entries.Count;
        _entries = [.. entries];
        _kindTable = [.. _kinds];
        _meshTable = [.. _meshes];
        _instances = device.CreateBuffer(new BufferDesc(instances.Length * (long)VilleInstance.Stride, BufferUsage.Vertex, VilleInstance.Stride, name + " : instances"), MemoryMarshal.AsBytes(instances.AsSpan()));
        _lod = new int[_groups.Count];
        _groupMin = [.. _groups.Select(g => g.Min)];
        _groupMax = [.. _groups.Select(g => g.Max)];

        _vertexData.Clear();
        _vertexData.TrimExcess();
        _indexData.Clear();
        _indexData.TrimExcess();
        _pending.Clear();
    }

    /// <summary>Dessine ce qui est dans le champ de <paramref name="view"/> ; le pipeline et les constantes de module sont déjà posés.</summary>
    public void Draw(VilleFrame frame, in FrameConstants camera, VilleKitView view)
    {
        var cmd = frame.Commands;
        SelectLevels(frame.Constants.CameraPos, camera.ViewProjNoJitter, view);
        cmd.SetVertexBuffer(0, _vertices, VertexStride);
        cmd.SetVertexBuffer(1, _instances, VilleInstance.Stride);
        cmd.SetIndexBuffer(_indices);

        long triangles = 0;
        var draws = 0;
        for (var kind = 0; kind < _kindTable.Length; kind++)
        {
            var info = _kindTable[kind];
            if (view == VilleKitView.Shadow && !info.Casts)
            {
                continue;
            }

            var runLevel = -1;
            var runFirst = 0;
            var runCount = 0;
            for (var e = _kindFirst[kind]; e < _kindFirst[kind + 1]; e++)
            {
                ref readonly var entry = ref _entries[e];
                var level = _lod[entry.Group];
                if (level != runLevel)
                {
                    Flush(cmd, info, runLevel, runFirst, runCount, ref triangles, ref draws);
                    runLevel = level;
                    runFirst = entry.First;
                    runCount = 0;
                }

                runCount += entry.Count;
            }

            Flush(cmd, info, runLevel, runFirst, runCount, ref triangles, ref draws);
        }

        if (view == VilleKitView.Camera)
        {
            LastTriangles = triangles;
            LastDraws = draws;
        }
    }

    public void Dispose()
    {
        _vertices?.Dispose();
        _indices?.Dispose();
        _instances?.Dispose();
    }

    private void Flush(ICommandList cmd, in KindInfo info, int level, int first, int count, ref long triangles, ref int draws)
    {
        if (level < 0 || count == 0)
        {
            return;
        }

        var mesh = level switch
        {
            0 => info.Near,
            1 => info.Mid,
            _ => info.Far,
        };
        if (mesh < 0)
        {
            return;
        }

        var (firstIndex, indexCount) = _meshTable[mesh];
        cmd.DrawIndexed(indexCount, count, firstIndex, 0, first);
        triangles += (long)(indexCount / 3) * count;
        draws++;
    }

    private void SelectLevels(Vector3 eye, in Matrix4x4 viewProj, VilleKitView view)
    {
        ExtractPlanes(viewProj);
        var nearLimit = _nearDistance;
        var midLimit = _midDistance;
        if (view == VilleKitView.Mirror)
        {
            nearLimit = 0f;
            midLimit *= 0.6f;
        }

        for (var g = 0; g < _lod.Length; g++)
        {
            var min = _groupMin[g];
            var max = _groupMax[g];
            var closest = Vector3.Clamp(eye, min, max);
            var distance = Vector3.Distance(eye, closest);
            if (view == VilleKitView.Shadow)
            {
                _lod[g] = distance < midLimit * 0.5f ? 1 : -1;
                continue;
            }

            if (!Visible(min, max))
            {
                _lod[g] = -1;
                continue;
            }

            _lod[g] = distance < nearLimit ? 0 : distance < midLimit ? 1 : 2;
        }
    }

    /// <summary>Plans de la pyramide de vue (Gribb et Hartmann), matrices en lignes, profondeur de 0 à 1.</summary>
    private void ExtractPlanes(in Matrix4x4 m)
    {
        var c1 = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var c2 = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var c3 = new Vector4(m.M13, m.M23, m.M33, m.M43);
        var c4 = new Vector4(m.M14, m.M24, m.M34, m.M44);
        _planes[0] = c4 + c1;
        _planes[1] = c4 - c1;
        _planes[2] = c4 + c2;
        _planes[3] = c4 - c2;
        _planes[4] = c3;
        _planes[5] = c4 - c3;
    }

    private bool Visible(Vector3 min, Vector3 max)
    {
        foreach (var plane in _planes)
        {
            var x = plane.X >= 0f ? max.X : min.X;
            var y = plane.Y >= 0f ? max.Y : min.Y;
            var z = plane.Z >= 0f ? max.Z : min.Z;
            if ((plane.X * x) + (plane.Y * y) + (plane.Z * z) + plane.W < 0f)
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct KindInfo(int Near, int Mid, int Far, bool Casts);

    private readonly record struct Entry(int Group, int First, int Count);
}

/// <summary>Pipelines d'un module : même géométrie, même sommet, sorties différentes selon la passe.</summary>
internal sealed class VilleKitPipelines : IDisposable
{
    private readonly IPipeline? _mirrored;

    public VilleKitPipelines(VilleLoad load, string name, string shaderFile)
    {
        var device = load.Device;
        var vs = load.Shader(shaderFile, "KitVS", "vs_5_0");
        Opaque = device.CreatePipeline(VilleLoad.Opaque(name, vs, load.Shader(shaderFile, "OpaquePS", "ps_5_0"), VilleKitBatch.Layout));
        if (load.Light)
        {
            _mirrored = device.CreatePipeline(VilleLoad.Mirrored(name + " : dans le sol", vs, load.Shader(shaderFile, "MirrorPS", "ps_5_0"), VilleKitBatch.Layout));
        }

        Shadow = device.CreatePipeline(VilleLoad.Shadow(name + " : ombres", load.Shader(shaderFile, "KitShadowVS", "vs_5_0"), VilleKitBatch.Layout));
    }

    public IPipeline Opaque { get; }

    /// <summary>Passe 3 : en mode léger seulement, ailleurs la route ne l'appelle pas.</summary>
    public IPipeline Mirrored => _mirrored ?? throw new InvalidOperationException("Pas d'image dans le sol hors du mode léger.");

    public IPipeline Shadow { get; }

    public void Dispose()
    {
        Opaque.Dispose();
        _mirrored?.Dispose();
        Shadow.Dispose();
    }
}

/// <summary>Réglage d'essai : MAUS_VILLE_STATS=1 annonce la taille de la géométrie d'un module à sa libération. Sans effet sinon.</summary>
internal static class VilleKitStats
{
    private static readonly bool Enabled = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MAUS_VILLE_STATS"));

    public static void Report(string module, VilleKitBatch batch) =>
        Report($"{module} : {batch.InstanceCount} instances, dernière vue : {batch.LastTriangles} triangles en {batch.LastDraws} dessins");

    public static void Report(string text)
    {
        if (Enabled)
        {
            Console.WriteLine(text);
        }
    }
}

/// <summary>
/// Petits textes peints sur les pièces (prix, étiquettes, lanternes), écrits avec les signes des enseignes (<see cref="VilleSignFont"/>),
/// jamais de faux caractères. Une ligne de la carte par texte, une case carrée par signe ; R = distance au tracé, jusqu'à <see cref="Range"/>
/// case. Lue par KitLabelDistance (ville_kit_text.hlsli), au registre t1 du module qui la pose.
/// </summary>
internal static class VilleKitLabels
{
    /// <summary>Côté d'une case, en pixels.</summary>
    public const int CellPixels = 64;

    /// <summary>Cases par ligne, et lignes de la carte : un texte de seize signes au plus, seize textes au plus.</summary>
    public const int Cells = 16;

    /// <summary>Portée de la distance codée, en côtés de case : même valeur que KitLabelRange.</summary>
    public const float Range = 0.15f;

    /// <summary>Carte des distances, RVBA 8 bits, la ligne du haut en premier. Un texte vertical dresse son trait d'allongement.</summary>
    public static byte[] Bake(IReadOnlyList<(string Text, bool Vertical)> texts)
    {
        if (texts.Count > Cells || texts.Any(t => t.Text.Length > Cells || !t.Text.All(VilleSignFont.Has)))
        {
            throw new ArgumentException("Texte trop long, trop de textes, ou signe absent de la police des enseignes.", nameof(texts));
        }

        const int width = Cells * CellPixels;
        var pixels = new byte[width * width * 4];
        Array.Fill(pixels, (byte)255);
        for (var row = 0; row < texts.Count; row++)
        {
            var (text, vertical) = texts[row];
            for (var cell = 0; cell < text.Length; cell++)
            {
                var segments = VilleSignFont.Strokes(VilleSignFont.Code(text[cell], vertical)).SelectMany(line => line.Zip(line.Skip(1))).ToArray();
                if (segments.Length == 0)
                {
                    continue;
                }

                for (var y = 0; y < CellPixels; y++)
                {
                    for (var x = 0; x < CellPixels; x++)
                    {
                        // Ligne du haut de la case = haut du signe.
                        var p = new Vector2((x + 0.5f) / CellPixels, 1f - ((y + 0.5f) / CellPixels));
                        var best = float.MaxValue;
                        foreach (var (a, b) in segments)
                        {
                            var ab = b - a;
                            var t = Math.Clamp(Vector2.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-9f), 0f, 1f);
                            best = MathF.Min(best, Vector2.DistanceSquared(p, a + (ab * t)));
                        }

                        var o = ((((row * CellPixels) + y) * width) + (cell * CellPixels) + x) * 4;
                        pixels[o] = (byte)MathF.Round(255f * MathF.Min(1f, MathF.Sqrt(best) / Range));
                    }
                }
            }
        }

        return pixels;
    }

    /// <summary>La carte sur la carte graphique, avec ses niveaux (arrêtés à 4 pixels par case : deux signes voisins ne se mêlent pas).</summary>
    public static ITexture Create(IGpuDevice device, IReadOnlyList<(string Text, bool Vertical)> texts, string name)
    {
        const int width = Cells * CellPixels;
        var levels = ImageAssets.MipChain(Bake(texts), width, width, ImageRole.Data).Take(5).ToList();
        var texture = device.CreateTexture(TextureDesc.Image(width, width, PixelFormat.Rgba8Unorm, name, levels.Count));
        for (var i = 0; i < levels.Count; i++)
        {
            device.UploadTexture(texture, i, levels[i].Pixels, levels[i].Width * 4);
        }

        return texture;
    }
}
