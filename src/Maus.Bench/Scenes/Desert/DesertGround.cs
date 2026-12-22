using System.Numerics;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Le sol et le ciel : une passe plein écran qui marche sur le champ de dunes (desert_ground.hlsl), éclaire le sable et écrit la lumière,
/// le mouvement et la profondeur. Dessinée en bandes : aucune commande ne dure assez pour que Windows croie la carte bloquée.
/// </summary>
internal sealed class DesertGround : IDesertModule
{
    private const int Bands = 6;
    private IPipeline? _pipeline;
    private Vector4 _settings;

    public string Name => "sol";

    public void Load(DesertLoad load)
    {
        var vs = load.Shader("common.hlsli", "FullscreenVS", "vs_5_0");
        var ps = load.Shader("desert_ground.hlsl", "GroundPS", "ps_5_0");
        _pipeline = load.Device.CreatePipeline(new GraphicsPipelineDesc(
            "Désert : sol et ciel", vs, ps, [], BlendMode.Opaque, DepthMode.TestWrite, CullMode.None,
            [PixelFormat.Rgba16Float, PixelFormat.Rg16Float], PixelFormat.D32Float));

        // Pas au plus de la marche et de l'ombre, force des paillettes et des rides ; moitié moins de pas en mode léger.
        _settings = load.Light ? new Vector4(140f, 24f, 0f, 1f) : new Vector4(260f, 56f, 1f, 1f);
    }

    public void Draw(DesertFrame frame)
    {
        var cmd = frame.Commands;
        var post = frame.Post;
        cmd.Clear(post.HdrColor, ColorF.Transparent);
        cmd.Clear(post.Velocity, ColorF.Transparent);
        cmd.ClearDepth(post.Depth, 1f);
        cmd.SetRenderTargets([post.HdrColor, post.Velocity], post.Depth);
        cmd.SetPipeline(_pipeline!);
        frame.SetModuleConstants(_settings);
        frame.BindCommon();
        frame.Context.DrawFullscreenInBands(Bands);
        frame.ClearBindings();
        cmd.Flush();
    }

    public void Dispose() => _pipeline?.Dispose();
}
