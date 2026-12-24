using System.Numerics;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Reflets du mode normal : des rayons lancés dans la vraie géométrie de la rue (en construction).</summary>
internal sealed class VilleRayReflections : IDisposable
{
    // Réglage d'essai : MAUS_VILLE_RAYONS_VUE=camera compare les rayons de la caméra à la profondeur dessinée ; boites montre le nombre de
    // noeuds lus. L'image du rapport remplace la scène, et les pourcentages s'écrivent dans la console.
    private static readonly string View = (Environment.GetEnvironmentVariable("MAUS_VILLE_RAYONS_VUE") ?? string.Empty).Trim();

    private readonly VilleRayScene _scene;
    private readonly IPipeline? _view;
    private readonly ITexture? _viewTarget;

    public VilleRayReflections(VilleLoad load, VilleRayScene scene)
    {
        _scene = scene;
        var size = load.Targets.Size;
        if (View is "camera" or "boites")
        {
            _viewTarget = load.Device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba8Unorm, "Ville : rayons, vue d'essai"));
            _view = load.Device.CreatePipeline(new GraphicsPipelineDesc(
                "Ville : rayons, vue d'essai", load.Shader("common.hlsli", "FullscreenVS", "vs_5_0"), load.Shader("ville_rays_view.hlsl", View == "camera" ? "CameraPS" : "VisitedPS", "ps_5_0"),
                [], BlendMode.Opaque, DepthMode.None, CullMode.None, [PixelFormat.Rgba16Float, PixelFormat.Rgba8Unorm]));
        }
    }

    public void Resolve(VilleFrame frame)
    {
        var cmd = frame.Commands;
        if (_view is not null)
        {
            cmd.SetRenderTargets([frame.Post.HdrColor, _viewTarget!], null);
            cmd.SetPipeline(_view);
            frame.SetModuleConstants();
            _scene.Bind(cmd);
            cmd.SetTexture(8, frame.Post.Depth);
            frame.Context.DrawFullscreenInBands(4);
            cmd.SetBuffer(0, null);
            Report(frame);
        }
    }

    private void Report(VilleFrame frame)
    {
        var pixels = frame.Context.Device.ReadTexture(_viewTarget!);
        var total = pixels.Length / 4;
        if (View == "boites")
        {
            var counts = new int[256];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                counts[pixels[i]]++;
            }

            var mean = counts.Select((n, visited) => (long)n * visited).Sum() / (double)total;
            var high = Enumerable.Range(0, 256).First(v => counts.Take(v + 1).Sum() >= total * 0.99);
            Console.WriteLine($"rayons, t = {frame.Constants.Time:F2} : {mean:F1} noeuds lus par rayon en moyenne, 99 % sous {high}");
            return;
        }

        int same = 0, near = 0, farther = 0, closer = 0, sky = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            switch (pixels[i] > 127, pixels[i + 1] > 127, pixels[i + 2] > 127)
            {
                case (false, true, false): same++; break;
                case (true, true, false): near++; break;
                case (true, false, false): farther++; break;
                case (false, false, true): closer++; break;
                default: sky++; break;
            }
        }

        Console.WriteLine($"rayons, t = {frame.Constants.Time:F2} : même distance {Part(same)}, à quelques centimètres {Part(near)}, au travers {Part(farther)}, arrêtés avant {Part(closer)}, ciel {Part(sky)}");
        string Part(int n) => $"{100.0 * n / total:F2} %";
    }

    public void Dispose()
    {
        _scene.Dispose();
        _view?.Dispose();
        _viewTarget?.Dispose();
    }
}
