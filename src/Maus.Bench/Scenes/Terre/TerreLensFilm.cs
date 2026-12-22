using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Terre;

/// <summary>
/// Objectif et film, après l'anticrénelage : voile, reflets internes, halo rouge, grain. Le shader est celui de la ville
/// (ville_lens_film.hlsl, inchangé) ; ce pilote est une copie de celui de <see cref="VilleLensFilm"/>, qui dépend des cibles et des
/// contrats de la ville, réglée par <see cref="TerreLook.Film"/> ; recopiée de celle du trou noir. À mettre en commun plus tard (voir PLAN.md).
/// </summary>
internal sealed class TerreLensFilm : IDisposable
{
    private readonly ITexture[] _down = new ITexture[4];
    private readonly ITexture _half;
    private readonly ITexture _flare;
    private readonly ITexture _copy;
    private readonly IPipeline _downFirst;
    private readonly IPipeline _downNext;
    private readonly IPipeline _flarePipeline;
    private readonly IPipeline _film;
    private FilmLook _look;

    public TerreLensFilm(SceneContext context, FilmLook look)
    {
        _look = look;
        var device = context.Device;
        var size = context.Size;
        _half = device.CreateTexture(TextureDesc.Target(Math.Max(1, size.Width >> 1), Math.Max(1, size.Height >> 1), PixelFormat.Rgba16Float, "Terre : film, demi-image"));
        for (var i = 0; i < _down.Length; i++)
        {
            var shift = i + 2;
            _down[i] = device.CreateTexture(TextureDesc.Target(Math.Max(1, size.Width >> shift), Math.Max(1, size.Height >> shift), PixelFormat.Rgba16Float, "Terre : film, réduction " + i));
        }

        _flare = device.CreateTexture(TextureDesc.Target(Math.Max(1, size.Width >> 2), Math.Max(1, size.Height >> 2), PixelFormat.Rgba16Float, "Terre : reflets de lentille"));
        _copy = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, "Terre : image avant le film"));
        _downFirst = Pipeline(context, "première réduction", "DownFirstPS");
        _downNext = Pipeline(context, "réduction", "DownNextPS");
        _flarePipeline = Pipeline(context, "reflets", "FlarePS");
        _film = Pipeline(context, "image", "FilmPS");
    }

    /// <summary>Réglages du moment (le grain des ombres suit l'exposition de la Terre, voir <see cref="TerreLook.FilmAt"/>).</summary>
    public FilmLook Look
    {
        get => _look;
        set => _look = value;
    }

    public void Draw(ICommandList cmd, ITexture target)
    {
        Draw(cmd, _half, _downFirst, target, target);
        var source = _half;
        foreach (var level in _down)
        {
            Draw(cmd, level, _downNext, source, source);
            source = level;
        }

        Draw(cmd, _flare, _flarePipeline, _down[1], _down[1], _down[3]);

        // Copie cible détachée : la lecture et l'écriture ne se croisent jamais.
        cmd.CopyTexture(_copy, target);
        cmd.SetRenderTarget(target);
        cmd.SetPipeline(_film);
        cmd.SetConstants(1, Constants(target));
        cmd.SetTexture(0, _copy);
        cmd.SetTexture(1, _flare);
        cmd.SetTexture(2, _down[1]);
        cmd.SetTexture(3, _down[3]);
        cmd.Draw(3);
        for (var slot = 0; slot < 4; slot++)
        {
            cmd.SetTexture(slot, null);
        }
    }

    public void Dispose()
    {
        foreach (var texture in _down)
        {
            texture.Dispose();
        }

        _half.Dispose();
        _flare.Dispose();
        _copy.Dispose();
        _downFirst.Dispose();
        _downNext.Dispose();
        _flarePipeline.Dispose();
        _film.Dispose();
    }

    private static IPipeline Pipeline(SceneContext context, string name, string entry) => context.Device.CreatePipeline(Render.PostProcess.Fullscreen(
        "Terre : film, " + name,
        context.Shaders.Get("common.hlsli", "FullscreenVS", "vs_5_0"),
        context.Shaders.Get("ville_lens_film.hlsl", entry, "ps_5_0", context.Defines),
        PixelFormat.Rgba16Float,
        BlendMode.Opaque));

    private void Draw(ICommandList cmd, ITexture output, IPipeline pipeline, ITexture input, ITexture sizeOf, ITexture? second = null)
    {
        cmd.SetRenderTarget(output);
        cmd.SetPipeline(pipeline);
        cmd.SetConstants(1, Constants(sizeOf));
        cmd.SetTexture(0, input);
        cmd.SetTexture(1, second);
        cmd.Draw(3);
    }

    private FilmConstants Constants(ITexture source)
    {
        var look = _look;
        var white = look.WhiteBalance;
        var balance = white / MathF.Max(Vector3.Dot(white, new Vector3(0.2126f, 0.7152f, 0.0722f)), 1e-3f);
        return new FilmConstants(
            new Vector4(source.Desc.Width, source.Desc.Height, 1f / source.Desc.Width, 1f / source.Desc.Height),
            new Vector4(look.FlareThreshold, look.Ghosts, look.Streak, look.Halo),
            new Vector4(look.Grain, look.Sharpen, look.Veil, look.ShadowGrain),
            new Vector4(look.Crosstalk, look.SurfaceSaturation, look.ColdShadows, look.SourceSaturation),
            new Vector4(balance, look.Halation));
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FilmConstants(Vector4 SourceSize, Vector4 Flare, Vector4 Film, Vector4 Extra, Vector4 Balance);
}
