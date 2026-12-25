using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Objectif, première partie : profondeur de champ (mise au point de <see cref="VilleCamera"/>, objectif de cinéma calculé d'après le
/// champ de vision), flou de l'air qui grandit avec la distance (<see cref="LensLook"/>) et flou de mouvement sur le temps de pose. Avant la pluie, après l'anticrénelage : rien de flou dans l'historique.
/// Le flou de mouvement vient de la caméra elle-même, évaluée à l'ouverture et à la fermeture de l'obturateur : même longueur à toute
/// cadence, et aucun état d'une image à l'autre. Sans effet avec une caméra imposée (--camera) : un repérage reste net.
/// </summary>
internal sealed class VilleLensBlur : IVilleModule, IVilleOverlay
{
    /// <summary>Rayon maximal du flou, en pixels de la demi-image, à 1440 lignes.</summary>
    private const float MaxRadiusAt1440 = 9f;

    private ITexture? _sharp;
    private ITexture? _smoothed;
    private IPipeline? _prefilter;
    private IPipeline? _gather;
    private IPipeline? _smooth;
    private IPipeline? _compose;
    private float _maxRadius;
    private float _spiralStep;

    public string Name => "flou";

    public void Load(VilleLoad load)
    {
        var size = load.Targets.Size;
        var half = load.Targets.HalfSize;
        _sharp = load.Device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, "Ville : image avant l'objectif"));
        _smoothed = load.Device.CreateTexture(TextureDesc.Target(half.Width, half.Height, PixelFormat.Rgba16Float, "Ville : flou adouci"));
        _prefilter = load.Device.CreatePipeline(load.Resolve("Ville : objectif, préparation", load.Shader("ville_lens_blur.hlsl", "PrefilterPS", "ps_5_0"), BlendMode.Opaque));
        _gather = load.Device.CreatePipeline(load.Resolve("Ville : objectif, flou", load.Shader("ville_lens_blur.hlsl", "GatherPS", "ps_5_0"), BlendMode.Opaque));
        _smooth = load.Device.CreatePipeline(
            load.Resolve("Ville : objectif, flou adouci", load.Shader("ville_lens_blur.hlsl", "SmoothPS", "ps_5_0"), BlendMode.Opaque));
        _compose = load.Device.CreatePipeline(load.Resolve("Ville : objectif, composition", load.Shader("ville_lens_blur.hlsl", "ComposePS", "ps_5_0"), BlendMode.Opaque));
        _maxRadius = MathF.Max(3f, MaxRadiusAt1440 * size.Height / 1440f);

        // Pas de la spirale : le nombre de lectures reste le même à toute résolution ; moitié moins en mode léger.
        _spiralStep = _maxRadius * _maxRadius / (load.Light ? 32f : 64f);
    }

    public void DrawOverlay(VilleFrame frame, ITexture target)
    {
        var c = frame.Constants;
        if (!VilleCamera.IsOnPath(c.CameraPos, c.Time))
        {
            return;
        }

        var cmd = frame.Commands;
        var half = frame.Targets.HalfSize;
        var size = frame.Targets.Size;
        var constants = Build(c.Time, size, half);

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

        // Les dents de la spirale adoucies, dans une demi-image à part : la composition relit encore l'image préparée.
        cmd.SetRenderTarget(_smoothed!);
        cmd.SetPipeline(_smooth!);
        cmd.SetTexture(0, frame.Targets.HalfB);
        cmd.SetTexture(2, frame.Targets.HalfA);
        cmd.Draw(3);

        cmd.SetRenderTarget(target);
        cmd.SetPipeline(_compose!);
        cmd.SetTexture(0, _sharp);
        cmd.SetTexture(1, _smoothed);
        cmd.Draw(3);

        // Le module suivant retrouve les constantes communes de la ville.
        cmd.SetConstants(1, frame.Shared);
    }

    public void Dispose()
    {
        _sharp?.Dispose();
        _smoothed?.Dispose();
        _prefilter?.Dispose();
        _gather?.Dispose();
        _smooth?.Dispose();
        _compose?.Dispose();
    }

    private LensConstants Build(double time, RenderSize size, RenderSize half)
    {
        var pose = VilleCamera.At(time);

        // Objectif mince : focale d'après le champ, diamètre d'ouverture, cercle de confusion proportionnel à |z - foyer| / z.
        var focal = VilleCamera.SensorHeight / (2f * MathF.Tan(pose.FovYDegrees * MathF.PI / 360f));
        var opening = focal / VilleCamera.Aperture;
        var focus = MathF.Max(VilleCamera.FocusAt(time), focal * 4f);
        var sensorWidth = VilleCamera.SensorHeight * size.Width / size.Height;
        var diameter = opening * focal / (focus - focal) / sensorWidth * size.Width;

        // Diamètre en pixels de l'image, rayon en pixels de la demi-image : quatre fois moins.
        return new LensConstants(
            ShutterMatrix(time - (VilleCamera.Shutter / 2f), size),
            ShutterMatrix(time + (VilleCamera.Shutter / 2f), size),
            new Vector4(focus, diameter / 4f, VilleCamera.NearPlane, VilleCamera.FarPlane),
            new Vector4(_maxRadius, _spiralStep, 1f / half.Width, 1f / half.Height),
            Air(size));
    }

    // Flou de l'air en pixels de la demi-image, à l'échelle de la définition, comme le rayon maximal.
    private static Vector4 Air(RenderSize size)
    {
        var look = VilleLook.Lens;
        return new Vector4(look.AirBlur * size.Height / 1440f, look.AirStart, 1f / look.AirScale, 0f);
    }

    private static Matrix4x4 ShutterMatrix(double time, RenderSize size)
    {
        var pose = VilleCamera.At(time);
        return pose.ViewMatrix() * Matrix4x4.CreatePerspectiveFieldOfView(pose.FovYDegrees * MathF.PI / 180f, size.Aspect, VilleCamera.NearPlane, VilleCamera.FarPlane);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct LensConstants(Matrix4x4 ShutterOpen, Matrix4x4 ShutterClose, Vector4 Lens, Vector4 Sizes, Vector4 Air);
}
