using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Trois plans noirs juste derrière les murs de la ruelle, vus de son côté seulement. <see cref="VilleBuildings"/> les dessine avant tout le
/// reste : la carte sait alors que rien ne se verra derrière eux. Sans cela, elle calculait la matière des immeubles voisins, que la ruelle,
/// dessinée après, recouvrait aussitôt : plusieurs millisecondes par image devant son entrée.
/// </summary>
internal sealed class VilleAlleyBacking : IDisposable
{
    /// <summary>Distance de ces plans derrière les murs (m) : plus que les baies les plus creuses, moins que le recul des volumes voisins.</summary>
    internal const float Depth = 0.32f;

    private readonly VilleKitBatch _kit;
    private readonly IPipeline _opaque;
    private readonly IPipeline? _mirrored;

    public VilleAlleyBacking(VilleLoad load)
    {
        const string name = "Ville : derrière la ruelle";
        const string shader = "ville_alley.hlsl";
        _kit = Build();
        _kit.Build(load.Device, name);
        var vs = load.Shader(shader, "KitVS", "vs_5_0");
        _opaque = load.Device.CreatePipeline(VilleLoad.Opaque(name, vs, load.Shader(shader, "BackingPS", "ps_5_0"), VilleKitBatch.Layout));
        if (load.Light)
        {
            _mirrored = load.Device.CreatePipeline(VilleLoad.Mirrored(name + ", dans le sol", vs, load.Shader(shader, "BackingMirrorPS", "ps_5_0"), VilleKitBatch.Layout));
        }
    }

    internal static VilleKitBatch Build()
    {
        const float x0 = VilleLayout.FacadeX + Depth;
        const float x1 = VilleAlley.XEnd + Depth;
        const float z0 = VilleAlley.ZMin - Depth;
        const float z1 = VilleAlley.ZMax + Depth;
        const float top = VilleAlley.WallsTop;
        var kit = new VilleKitBatch(1000f, 1000f);
        var mesh = kit.Mesh(b =>
        {
            b.Quad(new(x0, 0f, z0), new(x1, 0f, z0), new(x1, top, z0), new(x0, top, z0), Vector3.UnitZ, VilleMat.Void);
            b.Quad(new(x1, 0f, z1), new(x0, 0f, z1), new(x0, top, z1), new(x1, top, z1), -Vector3.UnitZ, VilleMat.Void);
            b.Quad(new(x1, 0f, z0), new(x1, 0f, z1), new(x1, top, z1), new(x1, top, z0), -Vector3.UnitX, VilleMat.Void);
        });
        var group = kit.Group(new Vector3(x0, 0f, z0), new Vector3(x1, top, z1));
        kit.Add(kit.Kind(mesh, mesh, mesh), group, VilleInstance.World(default, default, new Vector4(0f, VilleMat.Void, 0f, 0f)));
        return kit;
    }

    /// <summary>L'image dans le sol (passe 3) n'existe qu'en mode léger : ailleurs, la route ne la demande pas.</summary>
    public void Draw(VilleFrame frame, in FrameConstants camera, VilleKitView view)
    {
        frame.Commands.SetPipeline(view == VilleKitView.Mirror ? _mirrored! : _opaque);
        _kit.Draw(frame, camera, view);
    }

    public void Dispose()
    {
        _kit.Dispose();
        _opaque.Dispose();
        _mirrored?.Dispose();
    }
}
