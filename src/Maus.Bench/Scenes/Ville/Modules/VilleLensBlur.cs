using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Objectif, première partie : profondeur de champ (mise au point de <see cref="VilleCamera"/>, objectif de cinéma calculé d'après le
/// champ de vision), flou de l'air qui grandit avec la distance (<see cref="LensLook"/>) et flou de mouvement sur le temps de pose. Avant la pluie, après l'anticrénelage : rien de flou dans l'historique.
/// Le flou de mouvement vient de la caméra elle-même, évaluée à l'ouverture et à la fermeture de l'obturateur : même longueur à toute
/// cadence, et aucun état d'une image à l'autre. Sans effet avec une caméra imposée (--camera) : un repérage reste net.
/// Un objet proche et flou (poteau, auvent) est ôté du décor, flouté à part, puis posé par-dessus avec la part qu'il couvre : son bord fond
/// dans le décor des deux côtés du contour.
/// </summary>
internal sealed class VilleLensBlur : IVilleModule, IVilleOverlay
{
    /// <summary>Rayon maximal du flou, en pixels de la demi-image, à 1440 lignes.</summary>
    private const float MaxRadiusAt1440 = 9f;

    /// <summary>Côté d'un bloc, en pixels de la demi-image : BLOCK_SIZE du shader. Loin des objets proches et flous, un bloc ne coûte rien.</summary>
    private const int BlockSize = 16;

    private ITexture? _sharp;
    private ITexture? _blocks;
    private ITexture? _near;
    private ITexture? _behind;
    private ITexture? _smoothed;
    private IPipeline? _prefilter;
    private IPipeline? _findNear;
    private IPipeline? _splitNear;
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
        ITexture Target(int width, int height, string name, PixelFormat format = PixelFormat.Rgba16Float) =>
            load.Device.CreateTexture(TextureDesc.Target(width, height, format, name));
        _sharp = Target(size.Width, size.Height, "Ville : image avant l'objectif");
        _blocks = Target(Blocks(half.Width), Blocks(half.Height), "Ville : blocs des objets proches", PixelFormat.Rg16Float);
        _near = Target(half.Width, half.Height, "Ville : objets proches et flous");
        _behind = Target(half.Width, half.Height, "Ville : décor sans les objets proches");
        _smoothed = Target(half.Width, half.Height, "Ville : flou adouci");
        _prefilter = Pass(load, "préparation", "StreetPrefilterPS", PixelFormat.Rgba16Float);
        _findNear = Pass(load, "blocs des objets proches", "NearBlockPS", PixelFormat.Rg16Float);
        _splitNear = Pass(load, "objets proches", "NearPS", PixelFormat.Rgba16Float, PixelFormat.Rgba16Float);
        _gather = Pass(load, "flou", "GatherPS", PixelFormat.Rgba16Float);
        _smooth = Pass(load, "flou adouci", "SmoothPS", PixelFormat.Rgba16Float);
        _compose = Pass(load, "composition", "StreetPS", PixelFormat.Rgba16Float);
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

        Render(frame.Commands, target, frame.Post.Depth, frame.Targets, Build(c.Time, frame.Targets.Size, frame.Targets.HalfSize));

        // Le module suivant retrouve les constantes communes de la ville.
        frame.Commands.SetConstants(1, frame.Shared);
    }

    /// <summary>L'image <paramref name="target"/> vue à travers l'objectif, sur place ; b0 porte déjà les constantes de l'image.</summary>
    internal void Render(ICommandList cmd, ITexture target, ITexture depth, VilleTargets targets, in LensConstants constants)
    {
        cmd.SetRenderTarget(targets.HalfA);
        cmd.CopyTexture(_sharp!, target);
        cmd.SetPipeline(_prefilter!);
        cmd.SetConstants(1, constants);
        cmd.SetTexture(0, _sharp);
        cmd.SetTexture(8, depth);
        cmd.Draw(3);

        // Les objets proches et flous d'un côté, le décor sans eux de l'autre.
        cmd.SetRenderTarget(_blocks!);
        cmd.SetPipeline(_findNear!);
        cmd.SetTexture(2, targets.HalfA);
        cmd.Draw(3);
        cmd.SetRenderTargets([_near!, _behind!], null);
        cmd.SetPipeline(_splitNear!);
        cmd.SetTexture(4, _blocks);
        cmd.Draw(3);

        cmd.SetRenderTarget(targets.HalfB);
        cmd.SetPipeline(_gather!);
        cmd.SetTexture(0, _behind);
        cmd.Draw(3);

        // Les dents de la spirale adoucies, dans une demi-image à part : la composition relit encore l'image préparée.
        cmd.SetRenderTarget(_smoothed!);
        cmd.SetPipeline(_smooth!);
        cmd.SetTexture(0, targets.HalfB);
        cmd.SetTexture(2, _behind);
        cmd.Draw(3);

        cmd.SetRenderTarget(target);
        cmd.SetPipeline(_compose!);
        cmd.SetTexture(0, _sharp);
        cmd.SetTexture(1, _smoothed);
        cmd.SetTexture(3, _near);
        cmd.Draw(3);
    }

    public void Dispose()
    {
        _sharp?.Dispose();
        _blocks?.Dispose();
        _near?.Dispose();
        _behind?.Dispose();
        _smoothed?.Dispose();
        _prefilter?.Dispose();
        _findNear?.Dispose();
        _splitNear?.Dispose();
        _gather?.Dispose();
        _smooth?.Dispose();
        _compose?.Dispose();
    }

    private static int Blocks(int pixels) => (pixels + BlockSize - 1) / BlockSize;

    private static IPipeline Pass(VilleLoad load, string name, string entry, params PixelFormat[] targets)
    {
        var vs = load.Shader("common.hlsli", "FullscreenVS", "vs_5_0");
        var ps = load.Shader("ville_lens_blur.hlsl", entry, "ps_5_0");
        return load.Device.CreatePipeline(new GraphicsPipelineDesc(
            "Ville : objectif, " + name, vs, ps, [], BlendMode.Opaque, DepthMode.None, CullMode.None, targets));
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
