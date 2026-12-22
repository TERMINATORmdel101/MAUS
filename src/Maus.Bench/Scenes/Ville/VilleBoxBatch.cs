using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Une boîte d'essai : centre, demi-tailles, couleur, lumière propre.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VilleBox(Vector4 Center, Vector4 HalfSize, Vector4 Color, Vector4 Emissive);

/// <summary>
/// Échafaudage : un lot de boîtes dessinées en une fois, de quoi prouver la route avant la vraie géométrie. Chaque module
/// le remplace par la sienne ; ce fichier et ville_boxes.hlsli disparaissent quand plus personne ne s'en sert.
/// </summary>
internal sealed class VilleBoxBatch : IDisposable
{
    private readonly IndexedMesh _mesh;
    private readonly IBuffer _instances;
    private readonly IPipeline _opaque;
    private readonly IPipeline _mirrored;
    private readonly IPipeline _shadow;
    private readonly int _count;

    public VilleBoxBatch(VilleLoad load, string name, string shaderFile, VilleBox[] boxes)
    {
        var device = load.Device;
        var (vertices, indices) = UnitBox();
        _mesh = IndexedMesh.Create(device, name + " : boîte", vertices, indices, 24);
        _count = boxes.Length;
        _instances = device.CreateBuffer(new BufferDesc(boxes.Length * 64L, BufferUsage.Structured, 64, name + " : instances"), MemoryMarshal.AsBytes(boxes.AsSpan()));
        VertexElement[] layout = [new("POSITION", 0, VertexFormat.Float3, 0), new("NORMAL", 0, VertexFormat.Float3, 12)];
        var vs = load.Shader(shaderFile, "BoxVS", "vs_5_0");
        _opaque = device.CreatePipeline(VilleLoad.Opaque(name, vs, load.Shader(shaderFile, "OpaquePS", "ps_5_0"), layout));
        _mirrored = device.CreatePipeline(VilleLoad.Mirrored(name + " : dans le sol", vs, load.Shader(shaderFile, "MirrorPS", "ps_5_0"), layout));
        _shadow = device.CreatePipeline(VilleLoad.Shadow(name + " : ombres", vs, layout));
    }

    public void DrawOpaque(VilleFrame frame) => Draw(frame, _opaque);

    public void DrawMirrored(VilleFrame frame) => Draw(frame, _mirrored);

    /// <summary>Passe 2 : la matrice de la lumière est déjà en b0 (voir <see cref="IVilleShadowSource"/>).</summary>
    public void DrawShadow(VilleFrame frame) => Draw(frame, _shadow);

    public void Dispose()
    {
        _mesh.Dispose();
        _instances.Dispose();
        _opaque.Dispose();
        _mirrored.Dispose();
        _shadow.Dispose();
    }

    private void Draw(VilleFrame frame, IPipeline pipeline)
    {
        var cmd = frame.Commands;
        cmd.SetPipeline(pipeline);
        frame.SetModuleConstants();
        cmd.SetBuffer(0, _instances);
        _mesh.Bind(cmd);
        cmd.DrawIndexed(_mesh.IndexCount, _count);
    }

    /// <summary>Cube de -1 à 1, une normale par face. Sens horaire vu de l'extérieur : les faces visibles pour Direct3D.</summary>
    private static (float[] Vertices, uint[] Indices) UnitBox()
    {
        (Vector3 N, Vector3 U, Vector3 V)[] faces =
        [
            (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), (-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY),
            (Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX), (-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ),
            (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY), (-Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX),
        ];
        var vertices = new List<float>(faces.Length * 24);
        var indices = new List<uint>(faces.Length * 6);
        foreach (var (n, u, v) in faces)
        {
            var first = (uint)(vertices.Count / 6);
            foreach (var p in new[] { n - u - v, n + u - v, n + u + v, n - u + v })
            {
                vertices.AddRange([p.X, p.Y, p.Z, n.X, n.Y, n.Z]);
            }

            indices.AddRange([first, first + 2, first + 1, first, first + 3, first + 2]);
        }

        return ([.. vertices], [.. indices]);
    }
}
