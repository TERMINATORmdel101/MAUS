using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Objectif, seconde partie, après la pluie : voile et éblouissement autour des néons, reflets internes de la lentille, balance des
/// blancs et couleurs de nuit, halo rouge des hautes lumières, grain du film.
/// Le halo, le vignettage, l'aberration, la courbe de type ACES et l'anticrénelage temporel restent ceux de la chaîne commune
/// (<see cref="Render.PostProcess"/>), réglés dans <see cref="VilleLook"/>. Aucun état d'une image à l'autre : l'exposition ne dépend que du temps.
/// </summary>
internal sealed class VilleLensFilm : IVilleModule, IVilleOverlay
{
    private readonly ITexture[] _down = new ITexture[4];
    private ITexture? _ghosts;
    private ITexture? _flare;
    private ITexture? _copy;
    private IPipeline? _downFirst;
    private IPipeline? _downNext;
    private IPipeline? _ghostSource;
    private IPipeline? _flarePipeline;
    private IPipeline? _film;

    public string Name => "film";

    public void Load(VilleLoad load)
    {
        var device = load.Device;
        var size = load.Targets.Size;
        for (var i = 0; i < _down.Length; i++)
        {
            var shift = i + 2;
            _down[i] = device.CreateTexture(TextureDesc.Target(Math.Max(1, size.Width >> shift), Math.Max(1, size.Height >> shift), PixelFormat.Rgba16Float, "Ville : film, réduction " + i));
        }

        var least = _down[^1].Desc;
        _ghosts = device.CreateTexture(TextureDesc.Target(least.Width, least.Height, PixelFormat.Rgba16Float, "Ville : sources des reflets de lentille"));
        _flare = device.CreateTexture(TextureDesc.Target(Math.Max(1, size.Width >> 2), Math.Max(1, size.Height >> 2), PixelFormat.Rgba16Float, "Ville : reflets de lentille"));
        _copy = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, "Ville : image avant le film"));
        _downFirst = Pipeline(load, "première réduction", "DownFirstPS");
        _downNext = Pipeline(load, "réduction", "DownNextPS");
        _ghostSource = Pipeline(load, "sources des reflets", "GhostSourcePS");
        _flarePipeline = Pipeline(load, "reflets", "SoftFlarePS");
        _film = Pipeline(load, "image", "FilmPS");
    }

    public void DrawOverlay(VilleFrame frame, ITexture target)
    {
        var cmd = frame.Commands;

        // Réductions successives : voile et reflets lisent tous ces images très réduites.
        var half = frame.Targets.HalfA;
        Draw(cmd, half, _downFirst!, target, target);
        var source = half;
        foreach (var level in _down)
        {
            Draw(cmd, level, _downNext!, source, source);
            source = level;
        }

        // Reflets internes et traînées, au quart de la taille : ils sont flous par nature. Taches et anneau lisent les sources de la plus
        // petite réduction, étalées une fois.
        Draw(cmd, _ghosts!, _ghostSource!, _down[3], _down[3]);
        Draw(cmd, _flare!, _flarePipeline!, _down[1], _down[1], _ghosts);

        // Image complète. La copie se fait cible détachée : la lecture et l'écriture ne se croisent jamais.
        cmd.CopyTexture(_copy!, target);
        cmd.SetRenderTarget(target);
        cmd.SetPipeline(_film!);
        cmd.SetConstants(1, Constants(target));
        cmd.SetTexture(0, _copy);
        cmd.SetTexture(1, _flare);
        cmd.SetTexture(2, _down[1]);
        cmd.SetTexture(3, _down[3]);
        cmd.Draw(3);
        cmd.SetConstants(1, frame.Shared);
    }

    public void Dispose()
    {
        foreach (var texture in _down)
        {
            texture?.Dispose();
        }

        _ghosts?.Dispose();
        _flare?.Dispose();
        _copy?.Dispose();
        _downFirst?.Dispose();
        _downNext?.Dispose();
        _ghostSource?.Dispose();
        _flarePipeline?.Dispose();
        _film?.Dispose();
    }

    private static IPipeline Pipeline(VilleLoad load, string name, string entry) =>
        load.Device.CreatePipeline(load.Resolve("Ville : film, " + name, load.Shader("ville_lens_film.hlsl", entry, "ps_5_0"), BlendMode.Opaque));

    private static void Draw(ICommandList cmd, ITexture output, IPipeline pipeline, ITexture input, ITexture sizeOf, ITexture? second = null)
    {
        cmd.SetRenderTarget(output);
        cmd.SetPipeline(pipeline);
        cmd.SetConstants(1, Constants(sizeOf));
        cmd.SetTexture(0, input);
        cmd.SetTexture(1, second);
        cmd.Draw(3);
    }

    private static FilmConstants Constants(ITexture source)
    {
        var look = VilleLook.Film;
        return new FilmConstants(
            new Vector4(source.Desc.Width, source.Desc.Height, 1f / source.Desc.Width, 1f / source.Desc.Height),
            new Vector4(look.FlareThreshold, look.Ghosts, look.Streak, look.Halo),
            new Vector4(look.Grain, look.Sharpen, look.Veil, look.ShadowGrain),
            new Vector4(look.Crosstalk, look.SurfaceSaturation, look.ColdShadows, look.SourceSaturation),
            Balance(look.WhiteBalance, look.Halation));
    }

    // Balance des blancs ramenée à luminance égale : elle change la teinte, jamais l'exposition.
    private static Vector4 Balance(Vector3 white, float halation)
    {
        var luminance = Vector3.Dot(white, new Vector3(0.2126f, 0.7152f, 0.0722f));
        var balance = white / MathF.Max(luminance, 1e-3f);
        return new Vector4(balance, halation);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FilmConstants(Vector4 SourceSize, Vector4 Flare, Vector4 Film, Vector4 Extra, Vector4 Balance);
}
