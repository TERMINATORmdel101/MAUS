using System.Numerics;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Reflets du mode léger : le sol mouillé d'après l'image symétrique de la rue (passe 3 et <see cref="VilleMirrorChain"/>), et les vitres
/// d'après l'image elle-même. Dans l'ordre, tout en demi-image : l'image éclairée ; quatre traînées de plus en plus longues, tirées de
/// l'image du sol au niveau 0 (la réduction de la route éteint les tubes fins) ; le reflet du sol, net dans une flaque calme, en longue
/// traînée verticale sur le bitume mouillé, faible et sans forme sur le bitume humide, déformé par les rides, avec le Fresnel exact de
/// l'eau ; puis les vitres et les murs ruisselants, par une marche dans l'image. Les deux reflets ajoutent leur mouvement à celui de la
/// surface.
/// </summary>
internal sealed class VilleMirrorReflections : IDisposable
{
    /// <summary>Écart type de chaque traînée, en pixels d'une demi-image : un rapport de 3 d'un niveau au suivant (lu par <c>MirrorAt</c>).</summary>
    internal static readonly float[] StreakSigmas = [2f, 6f, 18f, 54f];

    private readonly ITexture _lit;
    private readonly ITexture[] _streaks;
    private readonly IPipeline _copy;
    private readonly IPipeline _streak;
    private readonly IPipeline _ground;
    private readonly IPipeline _glass;

    public VilleMirrorReflections(VilleLoad load)
    {
        var device = load.Device;
        var size = load.Targets.HalfSize;
        _lit = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, "Ville : reflets, image éclairée"));
        _streaks = [.. StreakSigmas.Select((_, i) => device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, $"Ville : traînée {i + 1}")))];
        _copy = device.CreatePipeline(load.Resolve("Ville : reflets, image éclairée", load.Shader("ville_reflections_streak.hlsl", "CopyPS", "ps_5_0"), BlendMode.Opaque));
        _streak = device.CreatePipeline(load.Resolve("Ville : reflets, traînée", load.Shader("ville_reflections_streak.hlsl", "StreakPS", "ps_5_0"), BlendMode.Opaque));
        _ground = device.CreatePipeline(load.ResolveWithVelocity("Ville : reflets du sol", load.Shader("ville_reflections.hlsl", "GroundPS", "ps_5_0")));
        _glass = device.CreatePipeline(load.ResolveWithVelocity("Ville : reflets des vitres", load.Shader("ville_reflections_glass.hlsl", "GlassPS", "ps_5_0")));
    }

    public void Resolve(VilleFrame frame)
    {
        var cmd = frame.Commands;
        var targets = frame.Targets;
        var post = frame.Post;
        var size = targets.HalfSize;
        var mirrorSize = new Vector4(size.Width, size.Height, 1f / size.Width, 1f / size.Height);

        // L'image éclairée, avant tout reflet : la vitre ne montre pas le reflet du sol, et le mouvement sait la part du reflet.
        cmd.SetRenderTarget(_lit);
        cmd.SetPipeline(_copy);
        frame.SetModuleConstants(mirrorSize);
        cmd.SetTexture(0, post.HdrColor);
        cmd.Draw(3);

        // Traînées : chaque niveau ajoute ce qu'il faut au précédent pour atteindre son écart type.
        cmd.SetPipeline(_streak);
        cmd.SetTexture(1, _lit);
        var previous = 0f;
        for (var i = 0; i < _streaks.Length; i++)
        {
            var sigma = StreakSigmas[i];
            cmd.SetTexture(0, i == 0 ? targets.Mirror : _streaks[i - 1]);
            cmd.SetRenderTarget(_streaks[i]);
            frame.SetModuleConstants(mirrorSize, new Vector4(MathF.Sqrt((sigma * sigma) - (previous * previous)), i == 0 ? 1f : 0f, 0f, 0f));
            cmd.Draw(3);
            previous = sigma;
        }

        cmd.SetTexture(0, null);
        cmd.SetTexture(1, null);

        // Le sol, puis les vitres : dans l'image HDR et dans le mouvement, en ajout.
        cmd.SetRenderTargets([post.HdrColor, post.Velocity], null);
        cmd.SetPipeline(_ground);
        frame.SetModuleConstants(mirrorSize, new Vector4(StreakSigmas[0], StreakSigmas[1], StreakSigmas[2], StreakSigmas[3]));
        cmd.SetTexture(0, targets.Albedo);
        cmd.SetTexture(1, targets.Normal);
        cmd.SetTexture(2, targets.Mirror);
        cmd.SetTexture(3, targets.MirrorDepth);
        for (var i = 0; i < _streaks.Length; i++)
        {
            cmd.SetTexture(4 + i, _streaks[i]);
        }

        cmd.SetTexture(8, post.Depth);
        frame.Context.DrawFullscreenInBands(2);

        cmd.SetPipeline(_glass);
        cmd.SetTexture(2, _lit);
        cmd.SetTexture(3, targets.Mirror);
        cmd.SetTexture(4, targets.MirrorDepth);
        for (var slot = 5; slot < 8; slot++)
        {
            cmd.SetTexture(slot, null);
        }

        frame.Context.DrawFullscreenInBands(2);
        for (var slot = 2; slot < 5; slot++)
        {
            cmd.SetTexture(slot, null);
        }
    }

    public void Dispose()
    {
        _lit.Dispose();
        Array.ForEach(_streaks, s => s.Dispose());
        _copy.Dispose();
        _streak.Dispose();
        _ground.Dispose();
        _glass.Dispose();
    }
}
