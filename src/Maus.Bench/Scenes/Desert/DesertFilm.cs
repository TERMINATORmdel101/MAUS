using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Objectif, seconde partie : voile et éblouissement autour du soleil, reflets internes, balance des blancs, halo rouge des hautes
/// lumières, grain du film. Copie de <see cref="VilleLensFilm"/> qui reçoit ses réglages (<see cref="FilmLook"/>) au lieu de lire ceux de
/// la ville, et garde son shader tel quel (ville_lens_film.hlsl). À mettre en commun : voir PLAN.md.
/// </summary>
internal sealed class DesertFilm(FilmLook look) : IDesertModule
{
    private readonly ITexture[] _down = new ITexture[4];
    private ITexture? _flare;
    private ITexture? _copy;
    private IPipeline? _downFirst;
    private IPipeline? _downNext;
    private IPipeline? _flarePipeline;
    private IPipeline? _film;

    public string Name => "film";

    public void Load(DesertLoad load)
    {
        var device = load.Device;
        var size = load.Targets.Size;
        for (var i = 0; i < _down.Length; i++)
        {
            var shift = i + 2;
            _down[i] = device.CreateTexture(TextureDesc.Target(Math.Max(1, size.Width >> shift), Math.Max(1, size.Height >> shift), PixelFormat.Rgba16Float, "Désert : film, réduction " + i));
        }

        _flare = device.CreateTexture(TextureDesc.Target(Math.Max(1, size.Width >> 2), Math.Max(1, size.Height >> 2), PixelFormat.Rgba16Float, "Désert : reflets de lentille"));
        _copy = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, "Désert : image avant le film"));
        _downFirst = Pipeline(load, "première réduction", "DownFirstPS");
        _downNext = Pipeline(load, "réduction", "DownNextPS");
        _flarePipeline = Pipeline(load, "reflets", "FlarePS");
        _film = Pipeline(load, "image", "FilmPS");
    }

    public void Draw(DesertFrame frame, ITexture target)
    {
        var cmd = frame.Commands;
        var half = frame.Targets.HalfA;
        Draw(cmd, half, _downFirst!, target, target);
        var source = half;
        foreach (var level in _down)
        {
            Draw(cmd, level, _downNext!, source, source);
            source = level;
        }

        Draw(cmd, _flare!, _flarePipeline!, _down[1], _down[1], _down[3]);
        cmd.CopyTexture(_copy!, target);
        cmd.SetRenderTarget(target);
        cmd.SetPipeline(_film!);
        cmd.SetConstants(1, Constants(target));
        cmd.SetTexture(0, _copy);
        cmd.SetTexture(1, _flare);
        cmd.SetTexture(2, _down[1]);
        cmd.SetTexture(3, _down[3]);
        cmd.Draw(3);
        frame.ClearBindings();
    }

    public void Dispose()
    {
        foreach (var texture in _down)
        {
            texture?.Dispose();
        }

        _flare?.Dispose();
        _copy?.Dispose();
        _downFirst?.Dispose();
        _downNext?.Dispose();
        _flarePipeline?.Dispose();
        _film?.Dispose();
    }

    private static IPipeline Pipeline(DesertLoad load, string name, string entry) =>
        load.Device.CreatePipeline(load.Fullscreen("Désert : film, " + name, load.Shader("ville_lens_film.hlsl", entry, "ps_5_0")));

    private void Draw(ICommandList cmd, ITexture output, IPipeline pipeline, ITexture input, ITexture sizeOf, ITexture? second = null)
    {
        cmd.SetRenderTarget(output);
        cmd.SetPipeline(pipeline);
        cmd.SetConstants(1, Constants(sizeOf));
        cmd.SetTexture(0, input);
        cmd.SetTexture(1, second);
        cmd.Draw(3);
    }

    private FilmConstants Constants(ITexture source) => new(
        new Vector4(source.Desc.Width, source.Desc.Height, 1f / source.Desc.Width, 1f / source.Desc.Height),
        new Vector4(look.FlareThreshold, look.Ghosts, look.Streak, look.Halo),
        new Vector4(look.Grain, look.Sharpen, look.Veil, look.ShadowGrain),
        new Vector4(look.Crosstalk, look.SurfaceSaturation, look.ColdShadows, look.SourceSaturation),
        Balance(look.WhiteBalance, look.Halation));

    private static Vector4 Balance(Vector3 white, float halation)
    {
        var luminance = Vector3.Dot(white, new Vector3(0.2126f, 0.7152f, 0.0722f));
        return new Vector4(white / MathF.Max(luminance, 1e-3f), halation);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FilmConstants(Vector4 SourceSize, Vector4 Flare, Vector4 Film, Vector4 Extra, Vector4 Balance);
}
