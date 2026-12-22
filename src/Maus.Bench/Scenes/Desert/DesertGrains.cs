using System.Numerics;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Grains de sable en l'air devant l'objectif, un par grain calculé par le processeur (desert_grains.hlsl) : traits du flou de mouvement,
/// disques flous hors du plan net, éclairés par le soleil voilé. Après le flou de l'objectif (ils portent le leur), avant le film.
/// </summary>
internal sealed class DesertGrains : IDesertModule
{
    private IBuffer? _grains;
    private IPipeline? _pipeline;
    private float _strength;

    public string Name => "grains";

    public void Load(DesertLoad load)
    {
        _grains = load.Device.CreateBuffer(new BufferDesc(DesertCpuFrame.MaxGrains * 32L, BufferUsage.Structured, 32, "Désert : grains devant l'objectif"));
        _pipeline = load.Device.CreatePipeline(new GraphicsPipelineDesc(
            "Désert : grains", load.Shader("desert_grains.hlsl", "GrainVS", "vs_5_0"), load.Shader("desert_grains.hlsl", "GrainPS", "ps_5_0"), [],
            BlendMode.Premultiplied, DepthMode.TestOnly, CullMode.None, [PixelFormat.Rgba16Float], PixelFormat.D32Float));
        // Un grain de 0,3 à 0,6 mm reste sous le pixel : sa lumière est comptée sur un demi-pixel au moins, et renforcée par le reflet des
        // faces de quartz (les grains qui filent se lisent un à un dans le contre-jour).
        _strength = 2.5f;
    }

    public void Draw(DesertFrame frame, ITexture target)
    {
        var cpu = frame.Cpu;
        if (!cpu.HasFields || cpu.GrainCount == 0)
        {
            return;
        }

        var cmd = frame.Commands;
        var c = frame.Constants;
        cmd.UpdateBuffer<DesertGrain>(_grains!, cpu.Grains.AsSpan(0, cpu.GrainCount));
        cmd.SetRenderTarget(target, frame.Post.Depth);
        cmd.SetPipeline(_pipeline!);
        var onPath = DesertCamera.IsOnPath(c.CameraPos, c.Time);
        var blur = onPath ? BlurAtInfinity(c.Time, frame.Targets.Size) : 0f;
        frame.SetModuleConstants(new Vector4(blur, DesertCamera.FocusAt(c.Time), onPath ? DesertCamera.Shutter : 0f, _strength));
        frame.BindCommon();
        cmd.SetBuffer(0, _grains);
        cmd.Draw(6, cpu.GrainCount);
        cmd.SetBuffer(0, null);
        frame.ClearBindings();
    }

    public void Dispose()
    {
        _grains?.Dispose();
        _pipeline?.Dispose();
    }

    // Diamètre du disque de confusion d'un point à l'infini, en pixels de l'image (même objectif mince que DesertLens).
    private static float BlurAtInfinity(double time, RenderSize size)
    {
        var pose = DesertCamera.At(time);
        var focal = DesertCamera.SensorHeight / (2f * MathF.Tan(pose.FovYDegrees * MathF.PI / 360f));
        var focus = MathF.Max(DesertCamera.FocusAt(time), focal * 4f);
        var sensorWidth = DesertCamera.SensorHeight * size.Width / size.Height;
        return focal / DesertCamera.Aperture * focal / (focus - focal) / sensorWidth * size.Width;
    }
}
