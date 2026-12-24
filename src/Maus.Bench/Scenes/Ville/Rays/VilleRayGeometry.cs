using System.Numerics;
using System.Runtime.InteropServices;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Un triangle de la ville, en coordonnées du monde, 48 octets : un sommet et deux côtés, puis d'où il vient. Même ordre que dans
/// ville_rays.hlsli. Tourné dans le sens inverse des aiguilles vu de dehors : sa normale est AB × AC.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VilleRayTriangle
{
    public Vector3 A;

    /// <summary>Numéro de la pièce (<see cref="VilleRayGeometry.Pieces"/>).</summary>
    public uint Piece;
    public Vector3 AB;

    /// <summary>Numéro de la face du maillage (<see cref="VilleRayGeometry.Faces"/>).</summary>
    public uint Face;
    public Vector3 AC;

    /// <summary><see cref="VilleRayGeometry.FlagLamp"/>, <see cref="VilleRayGeometry.FlagGlass"/>, et à partir du huitième bit <see cref="VilleRaySort"/>.</summary>
    public uint Flags;

    public const int Stride = 48;

    /// <summary>
    /// Le rayon touche-t-il la face visible du triangle avant <paramref name="most"/> ? Méthode de T. Möller et B. Trumbore (1997). Les dos
    /// sont ignorés, comme au dessin : une boîte sans fond se voit à travers son dos depuis les mêmes places que pour la caméra.
    /// </summary>
    public readonly bool Touch(Vector3 origin, Vector3 direction, float most, out float distance, out float u, out float v)
    {
        var p = Vector3.Cross(direction, AC);
        var det = Vector3.Dot(AB, p);
        var s = origin - A;
        u = Vector3.Dot(s, p);
        var q = Vector3.Cross(s, AB);
        v = Vector3.Dot(direction, q);
        distance = Vector3.Dot(AC, q);
        if (det <= 0f || u < 0f || v < 0f || u + v > det)
        {
            return false;
        }

        var inverse = 1f / det;
        u *= inverse;
        v *= inverse;
        distance *= inverse;
        return distance > 0f && distance < most;
    }
}

/// <summary>
/// Une face d'un maillage, partagée par toutes les pièces qui s'en servent, 48 octets : normales des trois sommets (octaèdre, deux fois
/// 16 bits), matière, coordonnées. Même ordre que dans ville_rays.hlsli.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VilleRayFace
{
    public uint NormalA;
    public uint NormalB;
    public uint NormalC;
    public float Material;
    public Vector2 UvA;
    public Vector2 UvB;
    public Vector2 UvC;
    public Vector2 Spare;

    public const int Stride = 48;
}

/// <summary>
/// Parenté des matières : les points touchés d'une même sorte sont éclairés ensemble. Mêmes numéros que SORT_ dans ville_rays_list.hlsli ;
/// de <see cref="Brick"/> à <see cref="Plain"/>, le même shader (ville_rays_buildings.hlsl).
/// </summary>
internal enum VilleRaySort : uint
{
    Ground,
    Brick,
    Wall,
    Tile,
    Metal,
    Shutter,
    Glass,
    Plain,
    Prop,
    Sign,
    Debris,
    Alley,
}

/// <summary>
/// Toute la ville en triangles du monde, une fois au chargement : la rue est fixe. Chaque pièce prend un seul niveau de détail, d'après sa
/// plus petite distance au trajet de la caméra, connu d'avance : le maillage fin là où la caméra passe, le simple au loin.
/// </summary>
internal sealed class VilleRayGeometry
{
    /// <summary>Vasque d'un lampadaire : son reflet est calculé source par source, un rayon la voit éteinte.</summary>
    public const uint FlagLamp = 1;

    /// <summary>Surface lisse (vitre) : un rayon qui la touche repart.</summary>
    public const uint FlagGlass = 2;

    /// <summary>Premier bit de la sorte de matière.</summary>
    public const int SortShift = 8;

    /// <summary>
    /// Jusqu'où une pièce garde son maillage de près, en longueurs d'elle-même : une cinquantaine de pixels en 2560 x 1440. Un caillou de 10 cm
    /// passe au maillage simple à 4 m du trajet, un vélo le garde aussi loin que son groupe.
    /// </summary>
    private const float FineLengths = 40f;

    private VilleRayGeometry(VilleRayTriangle[] triangles, VilleRayFace[] faces, VilleInstance[] pieces)
    {
        Triangles = triangles;
        Faces = faces;
        Pieces = pieces;
    }

    public VilleRayTriangle[] Triangles { get; }

    public VilleRayFace[] Faces { get; }

    public VilleInstance[] Pieces { get; }

    /// <summary>Places de la caméra, d'un bout à l'autre de la scène : une par quart de seconde, environ 35 cm.</summary>
    public static Vector3[] CameraPath() => [.. Enumerable.Range(0, 385).Select(i => VilleCamera.At(i * 0.25).Position)];

    /// <summary>
    /// Aplatit les lots. Un groupe à moins de <paramref name="near"/> mètres du trajet garde les maillages de près de ses pièces qui s'y
    /// verraient assez grandes, à moins de <paramref name="mid"/> ceux de moyenne distance. <paramref name="lamps"/> : places des vasques
    /// (<see cref="FlagLamp"/>).
    /// </summary>
    public static VilleRayGeometry Create(IReadOnlyList<VilleKitShape> shapes, IReadOnlyList<Vector3> path, IReadOnlyList<Vector3> lamps, float near, float mid)
    {
        // Places de chaque pièce dans les tableaux, puis tout se remplit sur tous les fils.
        var jobs = new List<Job>();
        var faces = new List<VilleRayFace>();
        var triangles = 0;
        var pieces = 0;
        foreach (var shape in shapes)
        {
            var meshes = Choose(shape, path, near, mid);
            var meshFirst = new int[shape.Meshes.Length];
            Array.Fill(meshFirst, -1);
            for (var i = 0; i < meshes.Length; i++)
            {
                var piece = shape.Pieces[i];
                var mesh = meshes[i];
                if (mesh < 0)
                {
                    continue;
                }

                if (meshFirst[mesh] < 0)
                {
                    meshFirst[mesh] = faces.Count;
                    AddFaces(shape, mesh, faces);
                }

                jobs.Add(new Job(shape, mesh, piece.Instance, meshFirst[mesh], triangles, pieces));
                triangles += shape.Meshes[mesh].Count / 3;
                pieces++;
            }
        }

        var all = new VilleRayTriangle[triangles];
        var instances = new VilleInstance[pieces];
        Parallel.For(0, jobs.Count, i => Place(jobs[i], lamps, all, instances));

        // Une face sans aire (boîte plate, bout de tube) ne se touche jamais.
        var kept = Array.FindAll(all, t => Vector3.Cross(t.AB, t.AC).LengthSquared() > 1e-16f);
        return new VilleRayGeometry(kept, [.. faces], instances);
    }

    /// <summary>Boîte de chaque triangle, pour l'arbre.</summary>
    public VilleRayBox[] Boxes() => Array.ConvertAll(Triangles, t =>
    {
        var b = t.A + t.AB;
        var c = t.A + t.AC;
        return new VilleRayBox(Vector3.Min(t.A, Vector3.Min(b, c)), Vector3.Max(t.A, Vector3.Max(b, c)));
    });

    /// <summary>Normale en deux fois 16 bits, projection octaédrique : même pli que EncodeNormal (ville_common.hlsli).</summary>
    internal static uint PackNormal(Vector3 n)
    {
        n /= MathF.Max(MathF.Abs(n.X) + MathF.Abs(n.Y) + MathF.Abs(n.Z), 1e-12f);
        var (x, y) = n.Y >= 0f
            ? (n.X, n.Z)
            : ((1f - MathF.Abs(n.Z)) * (n.X >= 0f ? 1f : -1f), (1f - MathF.Abs(n.X)) * (n.Z >= 0f ? 1f : -1f));
        return Unorm(x) | (Unorm(y) << 16);

        static uint Unorm(float v) => (uint)MathF.Round(Math.Clamp((v * 0.5f) + 0.5f, 0f, 1f) * 65534f);
    }

    /// <summary>Maillage de chaque pièce, -1 pour celles que les rayons ne voient pas.</summary>
    private static int[] Choose(VilleKitShape shape, IReadOnlyList<Vector3> path, float near, float mid)
    {
        var groups = Array.ConvertAll(shape.Groups, g => Distance(g.Min, g.Max, path));
        var boxes = Array.ConvertAll(shape.Meshes, m => Bounds(shape, m));
        var chosen = new int[shape.Pieces.Length];
        Parallel.For(0, chosen.Length, i =>
        {
            var piece = shape.Pieces[i];
            var kind = shape.Kinds[piece.Kind];
            var distance = groups[piece.Group];
            var mesh = distance < near ? kind.Near : distance < mid ? kind.Mid : kind.Far;
            if (mesh >= 0 && shape.Meshes[mesh].Count > 0)
            {
                var (low, high) = World(boxes[mesh], piece.Instance);
                var size = high - low;
                var length = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
                if (IsFlatOnGround(high.Y, size.Y, MathF.Max(size.X, size.Z)))
                {
                    mesh = -1;
                }
                else if (mesh == kind.Near && kind.Mid >= 0 && shape.Meshes[kind.Mid].Count > 0 && Distance(low, high, path) > FineLengths * length)
                {
                    mesh = kind.Mid;
                }
            }
            else
            {
                mesh = -1;
            }

            chosen[i] = mesh;
        });
        return chosen;
    }

    /// <summary>
    /// Papier mouillé, feuille, plaque d'égout : rien qui dépasse, donc rien qu'un reflet montre. Un rayon qui descend là lit le sol, et l'image
    /// du sol porte déjà ce qui est posé dessus.
    /// </summary>
    private static bool IsFlatOnGround(float top, float height, float width) => top < 0.25f && height < 0.05f && height < width * 0.2f;

    private static float Distance(Vector3 low, Vector3 high, IReadOnlyList<Vector3> path)
    {
        var best = float.MaxValue;
        foreach (var eye in path)
        {
            best = MathF.Min(best, Vector3.DistanceSquared(eye, Vector3.Clamp(eye, low, high)));
        }

        return MathF.Sqrt(best);
    }

    private static (Vector3 Low, Vector3 High) Bounds(VilleKitShape shape, (int First, int Count) mesh)
    {
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var i = mesh.First; i < mesh.First + mesh.Count; i++)
        {
            var o = (int)shape.Indices[i] * 9;
            var at = new Vector3(shape.Vertices[o], shape.Vertices[o + 1], shape.Vertices[o + 2]);
            low = Vector3.Min(low, at);
            high = Vector3.Max(high, at);
        }

        return (low, high);
    }

    /// <summary>Boîte du monde qui contient la boîte du maillage une fois placée.</summary>
    private static (Vector3 Low, Vector3 High) World((Vector3 Low, Vector3 High) box, VilleInstance instance)
    {
        var middle = (box.Low + box.High) * 0.5f;
        var half = (box.High - box.Low) * 0.5f;
        var (x, y, z, origin) = Axes(instance);
        var center = origin + (x * middle.X) + (y * middle.Y) + (z * middle.Z);
        var reach = (Vector3.Abs(x) * half.X) + (Vector3.Abs(y) * half.Y) + (Vector3.Abs(z) * half.Z);
        return (center - reach, center + reach);
    }

    private static (Vector3 X, Vector3 Y, Vector3 Z, Vector3 Origin) Axes(in VilleInstance instance) => (
        new Vector3(instance.AxisX.X, instance.AxisX.Y, instance.AxisX.Z),
        new Vector3(instance.AxisY.X, instance.AxisY.Y, instance.AxisY.Z),
        new Vector3(instance.AxisZ.X, instance.AxisZ.Y, instance.AxisZ.Z),
        new Vector3(instance.AxisX.W, instance.AxisY.W, instance.AxisZ.W));

    // Les maillages tournent dans le sens des aiguilles vus de dehors (Direct3D) : le deuxième et le troisième sommet s'échangent ici.
    private static void AddFaces(VilleKitShape shape, int mesh, List<VilleRayFace> faces)
    {
        var (first, count) = shape.Meshes[mesh];
        for (var i = first; i < first + count; i += 3)
        {
            var (a, b, c) = ((int)shape.Indices[i] * 9, (int)shape.Indices[i + 2] * 9, (int)shape.Indices[i + 1] * 9);
            var v = shape.Vertices;
            faces.Add(new VilleRayFace
            {
                NormalA = PackNormal(new Vector3(v[a + 3], v[a + 4], v[a + 5])),
                NormalB = PackNormal(new Vector3(v[b + 3], v[b + 4], v[b + 5])),
                NormalC = PackNormal(new Vector3(v[c + 3], v[c + 4], v[c + 5])),
                Material = v[a + 8],
                UvA = new Vector2(v[a + 6], v[a + 7]),
                UvB = new Vector2(v[b + 6], v[b + 7]),
                UvC = new Vector2(v[c + 6], v[c + 7]),
            });
        }
    }

    private static void Place(in Job job, IReadOnlyList<Vector3> lamps, VilleRayTriangle[] all, VilleInstance[] instances)
    {
        var (shape, instance) = (job.Shape, job.Instance);
        instances[job.Piece] = instance;
        var (x, y, z, origin) = Axes(instance);
        var (first, count) = shape.Meshes[job.Mesh];
        for (var i = 0; i < count / 3; i++)
        {
            var a = World(shape.Indices[first + (i * 3)]);
            var b = World(shape.Indices[first + (i * 3) + 2]);
            var c = World(shape.Indices[first + (i * 3) + 1]);
            all[job.Triangle + i] = new VilleRayTriangle
            {
                A = a,
                AB = b - a,
                AC = c - a,
                Piece = (uint)job.Piece,
                Face = (uint)(job.Face + i),
                Flags = Flags((int)shape.Indices[first + (i * 3)], a),
            };
        }

        Vector3 World(uint vertex)
        {
            var o = (int)vertex * 9;
            return origin + (x * shape.Vertices[o]) + (y * shape.Vertices[o + 1]) + (z * shape.Vertices[o + 2]);
        }

        uint Flags(int vertex, Vector3 at)
        {
            if (shape.Surface == VilleRaySurface.Sign)
            {
                return (uint)VilleRaySort.Sign << SortShift;
            }

            var own = shape.Vertices[(vertex * 9) + 8];
            var material = own < 0f ? instance.Params.Y : own;
            var marks = material switch
            {
                VilleMat.Glass or VilleMat.ShopGlass => FlagGlass,
                VilleMat.Emissive when lamps.Any(l => Vector3.DistanceSquared(l, at) < 1f) => FlagLamp,
                _ => 0u,
            };
            return marks | ((uint)(shape.Surface == VilleRaySurface.Alley ? VilleRaySort.Alley : Sort(material)) << SortShift);
        }
    }

    /// <summary>Sorte d'une matière du Kit.</summary>
    internal static VilleRaySort Sort(float material) => material switch
    {
        VilleMat.Brick => VilleRaySort.Brick,
        VilleMat.Concrete or VilleMat.Plaster or VilleMat.Stone => VilleRaySort.Wall,
        VilleMat.Tile => VilleRaySort.Tile,
        VilleMat.Zinc or VilleMat.Iron or VilleMat.Galvanized => VilleRaySort.Metal,
        VilleMat.Shutter or VilleMat.Louvre => VilleRaySort.Shutter,
        VilleMat.Glass or VilleMat.ShopGlass => VilleRaySort.Glass,
        >= VilleMat.RoadSign and <= VilleMat.Foliage => VilleRaySort.Prop,
        > VilleMat.Foliage => VilleRaySort.Debris,
        _ => VilleRaySort.Plain,
    };

    private readonly record struct Job(VilleKitShape Shape, int Mesh, VilleInstance Instance, int Face, int Triangle, int Piece);
}
