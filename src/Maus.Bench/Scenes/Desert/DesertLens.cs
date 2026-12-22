using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Objectif, première partie : profondeur de champ, flou de l'air qui grandit avec la distance, flou de mouvement sur le temps de pose.
/// Copie de <see cref="VilleLensBlur"/> réglée par <see cref="DesertCamera"/> et <see cref="DesertLook"/>, qui garde son shader tel quel
/// (ville_lens_blur.hlsl). À mettre en commun avec la ville : seule la source des réglages change (voir PLAN.md).
/// Ici, le flou de l'air grandit aussi avec la tempête : la poussière étale le fond.
/// </summary>
internal sealed class DesertLens : IDesertModule
{
    private const float MaxRadiusAt1440 = 9f;

    private ITexture? _sharp;
    private IPipeline? _prefilter;
    private IPipeline? _gather;
    private IPipeline? _compose;
    private float _maxRadius;
    private float _spiralStep;

    public string Name => "flou";

    public void Load(DesertLoad load)
    {
        var size = load.Targets.Size;
        _sharp = load.Device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, "Désert : image avant l'objectif"));
        _prefilter = load.Device.CreatePipeline(load.Fullscreen("Désert : objectif, préparation", load.Shader("ville_lens_blur.hlsl", "PrefilterPS", "ps_5_0")));
        _gather = load.Device.CreatePipeline(load.Fullscreen("Désert : objectif, flou", load.Shader("ville_lens_blur.hlsl", "GatherPS", "ps_5_0")));
        _compose = load.Device.CreatePipeline(load.Fullscreen("Désert : objectif, composition", load.Shader("ville_lens_blur.hlsl", "ComposePS", "ps_5_0")));
        _maxRadius = MathF.Max(3f, MaxRadiusAt1440 * size.Height / 1440f);
        _spiralStep = _maxRadius * _maxRadius / (load.Light ? 32f : 64f);
    }

    public void Draw(DesertFrame frame, ITexture target)
    {
        var c = frame.Constants;
        if (!DesertCamera.IsOnPath(c.CameraPos, c.Time))
        {
            return;
        }

        var cmd = frame.Commands;
        var size = frame.Targets.Size;
        var constants = Build(c.Time, size, frame.Targets.HalfSize);

        cmd.SetRenderTarget(frame.Targets.HalfA);
        cmd.CopyTexture(_sharp!, target);
        cmd.SetPipeline(_prefilter!);
        cmd.SetConstants(1, constants);
        cmd.SetTexture(0, _sharp);
        cmd.SetTexture(8, frame.Post.Depth);
        cmd.Draw(3);

        cmd.SetRenderTarget(frame.Targets.HalfB);
        cmd.SetPipeline(_gather!);
        cmd.SetTexture(0, frame.Targets.HalfA);
        cmd.Draw(3);

        cmd.SetRenderTarget(target);
        cmd.SetPipeline(_compose!);
        cmd.SetTexture(0, _sharp);
        cmd.SetTexture(1, frame.Targets.HalfB);
        cmd.SetTexture(2, frame.Targets.HalfA);
        cmd.Draw(3);
        frame.ClearBindings();
    }

    public void Dispose()
    {
        _sharp?.Dispose();
        _prefilter?.Dispose();
        _gather?.Dispose();
        _compose?.Dispose();
    }

    private LensConstants Build(double time, RenderSize size, RenderSize half)
    {
        var pose = DesertCamera.At(time);
        var focal = DesertCamera.SensorHeight / (2f * MathF.Tan(pose.FovYDegrees * MathF.PI / 360f));
        var opening = focal / DesertCamera.Aperture;
        var focus = MathF.Max(DesertCamera.FocusAt(time), focal * 4f);
        var sensorWidth = DesertCamera.SensorHeight * size.Width / size.Height;
        var diameter = opening * focal / (focus - focal) / sensorWidth * size.Width;
        return new LensConstants(
            ShutterMatrix(time - (DesertCamera.Shutter / 2f), size),
            ShutterMatrix(time + (DesertCamera.Shutter / 2f), size),
            new Vector4(focus, diameter / 4f, DesertCamera.NearPlane, DesertCamera.FarPlane),
            new Vector4(_maxRadius, _spiralStep, 1f / half.Width, 1f / half.Height),
            Air(time, size));
    }

    // Flou de l'air en pixels de la demi-image, à l'échelle de la définition ; plus fort et plus proche quand la tempête approche. Le mur
    // compte comme le ciel (l'infini) pour l'objectif : quand il arrive à moins de 500 m, le flou retombe, ses volutes passent nettes.
    private static Vector4 Air(double time, RenderSize size)
    {
        var look = DesertLook.Lens;
        var storm = DesertStorm.StrengthAt(time);
        var scale = look.AirScale * (1f - (0.6f * storm));
        var gap = DesertStorm.FrontAt(time) - Vector2.Dot(DesertCamera.GroundPoint(time), DesertStorm.Upwind);
        var wall = 0.3f + (0.7f * Math.Clamp((gap - 80f) / 420f, 0f, 1f));
        return new Vector4(look.AirBlur * (0.7f + (0.6f * storm)) * wall * size.Height / 1440f, look.AirStart, 1f / scale, 0f);
    }

    private static Matrix4x4 ShutterMatrix(double time, RenderSize size)
    {
        var pose = DesertCamera.At(time);
        return pose.ViewMatrix() * Matrix4x4.CreatePerspectiveFieldOfView(pose.FovYDegrees * MathF.PI / 180f, size.Aspect, DesertCamera.NearPlane, DesertCamera.FarPlane);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct LensConstants(Matrix4x4 ShutterOpen, Matrix4x4 ShutterClose, Vector4 Lens, Vector4 Sizes, Vector4 Air);
}
