using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Module qui lance des rayons : la route lui donne la ville en triangles, faite après le chargement de tous les modules.</summary>
internal interface IVilleRayTracer
{
    /// <summary>Le module devient propriétaire de <paramref name="scene"/>.</summary>
    void SetRayScene(VilleRayScene scene);
}

/// <summary>
/// La ville vue par les rayons : un seul tampon, au registre t0 de tous leurs shaders (ville_rays.hlsli), fait une fois au chargement. Un
/// en-tête, l'arbre des boîtes, les triangles dans l'ordre des feuilles, les faces des maillages, les pièces placées, les enseignes. Un seul
/// tampon parce que les shaders n'ont que seize places de lecture, presque toutes prises par les matières et les lumières.
/// </summary>
internal sealed class VilleRayScene : IDisposable
{
    /// <summary>Octets d'un élément du tampon : quatre nombres.</summary>
    public const int Stride = 16;

    /// <summary>Un tampon structuré de Direct3D 11 est garanti jusqu'à 128 Mo.</summary>
    public const long SizeMost = 128L * 1024 * 1024;

    /// <summary>Un point touché range le numéro de son triangle dans un flottant (PackHit) : au-delà, deux voisins auraient le même.</summary>
    public const int TrianglesMost = (1 << 20) - 2;

    /// <summary>
    /// Distances au trajet de la caméra jusqu'où une pièce garde son maillage de près, puis celui de moyenne distance. Celles des immeubles,
    /// les plus longues ; le mobilier et les enseignes changent plus tôt à l'image (40 m) : entre les deux, un reflet lu dans l'arbre montre
    /// le maillage le plus fin, et un point que l'image montre garde sa lumière à quelques centimètres près (ReadOnScreen).
    /// </summary>
    public const float NearDistance = 48f;

    public const float MidDistance = 165f;

    private const int HeaderElements = 2;

    private readonly IBuffer _buffer;

    private VilleRayScene(IBuffer buffer, IBuffer? alley, VilleRayGeometry geometry)
    {
        _buffer = buffer;
        Alley = alley;
        HasDebris = Array.Exists(geometry.Triangles, t => t.Flags >> VilleRayGeometry.SortShift == (uint)VilleRaySort.Debris);
    }

    /// <summary>Vrai si la rue a des débris : leur matière a son propre shader, demandé seulement alors.</summary>
    public bool HasDebris { get; }

    /// <summary>Lampes, traces et néons de la ruelle, que sa matière relit ; rien si la ruelle n'est pas là.</summary>
    public IBuffer? Alley { get; }

    /// <summary>
    /// Fabrique et envoie le tampon, puis rend la copie en mémoire des lots. MAUS_VILLE_STATS=1 en annonce la taille et la durée.
    /// </summary>
    public static VilleRayScene Create(IGpuDevice device, VilleLayout layout, IReadOnlyList<VilleKitBatch> batches)
    {
        var clock = Stopwatch.StartNew();
        var shapes = batches.Select(b => b.Shape()).ToArray();
        foreach (var batch in batches)
        {
            batch.ReleaseShape();
        }

        // Vasques des lampadaires : leur reflet est calculé source par source, un rayon les voit éteintes.
        var lamps = VilleReflections.LampSources(layout, light: false).Select(l => new Vector3(l.PositionSize.X, l.PositionSize.Y, l.PositionSize.Z)).ToArray();
        var geometry = VilleRayGeometry.Create(shapes, VilleRayGeometry.CameraPath(), lamps, NearDistance, MidDistance);
        var tree = VilleRayTree.Build(geometry.Boxes());
        var data = Pack(geometry, tree, [.. VilleSignDesign.For(layout).Select(d => d.ToGpu())]);
        var buffer = device.CreateBuffer(new BufferDesc(data.Length, BufferUsage.Structured, Stride, "Ville : rayons, arbre et triangles"), data);
        VilleKitStats.Report($"rayons : {geometry.Triangles.Length} triangles, {tree.Nodes.Length} noeuds, profondeur {tree.Depth}, coût {tree.Cost:F1}, {data.Length / 1048576.0:F1} Mo, faits en {clock.ElapsedMilliseconds} ms");
        var table = shapes.SelectMany(s => s.Table).ToArray();
        var alley = table.Length == 0 ? null : device.CreateBuffer(new BufferDesc(table.Length * 16L, BufferUsage.Structured, 16, "Ville : rayons, lampes, traces et néons de la ruelle"), MemoryMarshal.AsBytes(table.AsSpan()));
        return new VilleRayScene(buffer, alley, geometry);
    }

    /// <summary>Les octets du tampon : les mêmes à chaque chargement.</summary>
    internal static byte[] Pack(VilleRayGeometry geometry, VilleRayTree tree, IReadOnlyList<VilleSignGpu> signs)
    {
        var nodes = HeaderElements;
        var triangles = nodes + (tree.Nodes.Length * (VilleRayNode.Stride / Stride));
        var faces = triangles + (geometry.Triangles.Length * (VilleRayTriangle.Stride / Stride));
        var pieces = faces + (geometry.Faces.Length * (VilleRayFace.Stride / Stride));
        var table = pieces + (geometry.Pieces.Length * (VilleInstance.Stride / Stride));
        var size = (table * (long)Stride) + (signs.Count * (long)VilleSignGpu.Stride);
        Check(geometry.Triangles.Length, size);

        var data = new byte[size];
        var header = MemoryMarshal.Cast<byte, uint>(data.AsSpan(0, HeaderElements * Stride));
        header[0] = (uint)nodes;
        header[1] = (uint)triangles;
        header[2] = (uint)faces;
        header[3] = (uint)pieces;
        header[4] = (uint)table;
        header[5] = (uint)geometry.Triangles.Length;

        tree.Nodes.CopyTo(MemoryMarshal.Cast<byte, VilleRayNode>(data.AsSpan(nodes * Stride)));
        var ordered = MemoryMarshal.Cast<byte, VilleRayTriangle>(data.AsSpan(triangles * Stride));
        for (var i = 0; i < tree.Order.Length; i++)
        {
            ordered[i] = geometry.Triangles[tree.Order[i]];
        }

        geometry.Faces.CopyTo(MemoryMarshal.Cast<byte, VilleRayFace>(data.AsSpan(faces * Stride)));
        geometry.Pieces.CopyTo(MemoryMarshal.Cast<byte, VilleInstance>(data.AsSpan(pieces * Stride)));
        signs.ToArray().CopyTo(MemoryMarshal.Cast<byte, VilleSignGpu>(data.AsSpan(table * Stride)));
        return data;
    }

    /// <summary>Refuse, au chargement, une rue que les shaders liraient de travers.</summary>
    internal static void Check(int triangles, long size)
    {
        if (triangles > TrianglesMost || size > SizeMost)
        {
            throw new InvalidOperationException(
                $"Géométrie des rayons trop grosse : {triangles} triangles ({TrianglesMost} au plus), {size >> 20} Mo ({SizeMost >> 20} au plus).");
        }
    }

    public void Bind(ICommandList commands) => commands.SetBuffer(0, _buffer);

    public void Dispose()
    {
        _buffer.Dispose();
        Alley?.Dispose();
    }
}
