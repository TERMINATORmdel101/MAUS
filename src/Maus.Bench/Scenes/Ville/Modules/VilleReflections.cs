using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Reflets (passe 6) : tout ce qui est mouillé ou lisse montre la rue. En mode normal, des rayons lancés dans sa vraie géométrie
/// (<see cref="VilleRayReflections"/>) ; en mode léger, l'image symétrique de la rue dans le sol (<see cref="VilleMirrorReflections"/>).
/// Puis, dans les deux, le reflet des petites sources vives sur le sol, calculé source par source : vasques des lampadaires et feux des
/// voitures. Vues dans le sol, elles tiennent dans moins d'un pixel : tirées au hasard ou lues dans une image, elles clignoteraient. En mode
/// normal, un rayon vérifie que rien ne les cache.
/// Règles : « Le sol mouillé » dans PLAN.md.
/// </summary>
internal sealed class VilleReflections : IVilleModule, IVilleCompute, IVilleResolve, IVilleRayTracer
{
    /// <summary>
    /// Part de la luminance vraie d'une vasque gardée dans son reflet : choix d'image, sur capture. Entière, la traînée blanche des
    /// lampadaires (environ 800) couvre celles des néons, qui font la rue.
    /// </summary>
    internal const float LampReflectionShare = 0.35f;

    private readonly VilleCarLamp[] _beamData = new VilleCarLamp[VilleTraffic.MaxBeams];
    private readonly bool _withLamps = !VilleDevelopment.IsRemoved("lumieres");
    private IPipeline? _lamps;
    private IBuffer? _lampBuffer;
    private VilleCarLamp[] _lampData = [];
    private int _fixedCount;
    private int _lampCount;
    private VilleLoad? _load;
    private VilleMirrorReflections? _mirror;
    private VilleRayReflections? _rays;

    public string Name => "reflets";

    public void SetRayScene(VilleRayScene scene) => _rays = new VilleRayReflections(_load!, scene);

    public void Load(VilleLoad load)
    {
        _load = load;
        _mirror = load.Light ? new VilleMirrorReflections(load) : null;
        _lamps = load.Device.CreatePipeline(new GraphicsPipelineDesc(
            "Ville : reflets des feux", load.Shader("ville_reflections_lamps.hlsl", "LampVS", "vs_5_0"), load.Shader("ville_reflections_lamps.hlsl", "LampPS", "ps_5_0"),
            [], BlendMode.Additive, DepthMode.None, CullMode.None, load.Light ? [PixelFormat.Rgba16Float] : [PixelFormat.Rgba16Float, VilleRayReflections.LampMotionFormat]));

        // Vasques au début du tampon, une fois pour toutes ; les feux des voitures après elles, à chaque image.
        var fixedSources = _withLamps ? LampSources(load.Layout, load.Light) : [];
        _fixedCount = fixedSources.Length;
        _lampData = new VilleCarLamp[_fixedCount + VilleTraffic.MaxLamps];
        fixedSources.CopyTo(_lampData, 0);
        _lampBuffer = load.Device.CreateBuffer(
            new BufferDesc(_lampData.Length * (long)VilleCarLamp.Stride, BufferUsage.Structured, VilleCarLamp.Stride, "Ville : sources reflétées"),
            MemoryMarshal.AsBytes(_lampData.AsSpan()));
    }

    public void Compute(VilleFrame frame)
    {
        // Les mêmes feux que VilleLighting, d'après le temps seul ; les faisceaux des phares ne se reflètent pas.
        var cars = _withLamps ? VilleTraffic.Fill(frame.Constants.Time, _lampData.AsSpan(_fixedCount), _beamData, out _) : 0;
        _lampCount = _fixedCount + cars;
        if (cars > 0)
        {
            frame.Commands.UpdateBuffer<VilleCarLamp>(_lampBuffer!, _lampData.AsSpan(_fixedCount, cars), _fixedCount * VilleCarLamp.Stride);
        }
    }

    /// <summary>
    /// Vasque de chaque lampadaire, tournée vers le bas : 0,62 × 0,28 m (<c>VilleProps</c>), à la place de sa lumière. Sa luminance part de
    /// la source qui éclaire la rue (<see cref="VilleLightList"/>), répartie sur sa surface (la vasque dessinée garde 34, un compromis
    /// pour le halo) ; le facteur 6 / π garde l'énergie d'une boîte rendue par une tache de Gauss. Puis <see cref="LampReflectionShare"/>.
    /// </summary>
    internal static VilleCarLamp[] LampSources(VilleLayout layout, bool light)
    {
        const float HalfWidth = 0.31f;
        const float HalfDepth = 0.14f;
        const float Area = 4f * HalfWidth * HalfDepth;
        const float Luminance = 6f / MathF.PI / Area * LampReflectionShare;
        var lamps = new List<VilleCarLamp>();
        foreach (var source in VilleLightList.Create(layout, light).Lights)
        {
            if (source.Kind.X == VilleLightKind.Lamp)
            {
                var color = new Vector3(source.Color.X, source.Color.Y, source.Color.Z) * Luminance;
                var position = new Vector3(source.PositionRadius.X, source.PositionRadius.Y, source.PositionRadius.Z);
                lamps.Add(new VilleCarLamp(new Vector4(position, HalfWidth), new Vector4(color, 2f), new Vector4(0f, -1f, 0f, HalfDepth)));
            }
        }

        return [.. lamps];
    }

    public void Resolve(VilleFrame frame)
    {
        _mirror?.Resolve(frame);
        _rays?.Resolve(frame);
        DrawLamps(frame);
        _rays?.Compose(frame);
    }

    /// <summary>
    /// Une tache par source, dans l'image HDR. En mode normal, son mouvement va à part, pesé par sa lumière : la pose des rayons en fait une
    /// moyenne avec le leur. En mode léger, il reste celui du sol.
    /// </summary>
    private void DrawLamps(VilleFrame frame)
    {
        if (_lampCount == 0)
        {
            return;
        }

        var cmd = frame.Commands;
        cmd.SetRenderTargets(_rays is null ? [frame.Post.HdrColor] : [frame.Post.HdrColor, _rays.LampMotion], null);
        cmd.SetPipeline(_lamps!);
        frame.SetModuleConstants();
        cmd.SetTexture(frame.Light ? 0 : 3, frame.Targets.Albedo);
        cmd.SetTexture(1, frame.Targets.Normal);
        cmd.SetBuffer(2, _lampBuffer);
        cmd.SetTexture(8, frame.Post.Depth);
        _rays?.Scene.Bind(cmd);
        cmd.Draw(6, _lampCount);
        cmd.SetBuffer(2, null);
        cmd.SetTexture(0, null);
        cmd.SetTexture(3, null);
    }

    public void Dispose()
    {
        _mirror?.Dispose();
        _rays?.Dispose();
        _lamps?.Dispose();
        _lampBuffer?.Dispose();
    }
}
