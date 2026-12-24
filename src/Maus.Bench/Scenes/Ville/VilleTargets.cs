using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Cibles propres à la ville ; l'image HDR, le mouvement et la profondeur restent ceux de <see cref="Render.PostProcess"/>.</summary>
internal sealed class VilleTargets : IDisposable
{
    public const PixelFormat AlbedoFormat = PixelFormat.Rgba8Unorm;
    public const PixelFormat NormalFormat = PixelFormat.Rgba16Float;
    public const PixelFormat MirrorFormat = PixelFormat.Rgba16Float;

    public VilleTargets(IGpuDevice device, RenderSize size, bool light)
    {
        Size = size;
        Albedo = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, AlbedoFormat, "Ville : albédo"));
        Normal = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, NormalFormat, "Ville : normale"));

        var half = new RenderSize(Math.Max(1, size.Width / 2), Math.Max(1, size.Height / 2));
        HalfSize = half;

        HalfA = device.CreateTexture(TextureDesc.Target(half.Width, half.Height, PixelFormat.Rgba16Float, "Ville : demi-image A"));
        HalfB = device.CreateTexture(TextureDesc.Target(half.Width, half.Height, PixelFormat.Rgba16Float, "Ville : demi-image B"));

        // Mode léger seulement : l'image de la rue dans le sol, dont les reflets sont tirés (ailleurs, des rayons : VilleRayReflections), et
        // l'atlas d'ombres commun, dont le module des lumières se sert (ailleurs, il a le sien, en 8192).
        if (light)
        {
            Mirror = device.CreateTexture(TextureDesc.Target(half.Width, half.Height, MirrorFormat, "Ville : image dans le sol", mips: 5));
            MirrorDepth = device.CreateTexture(TextureDesc.DepthTarget(half.Width, half.Height, "Ville : profondeur dans le sol"));
            ShadowAtlasSize = 2048;
            ShadowAtlas = device.CreateTexture(TextureDesc.DepthTarget(ShadowAtlasSize, ShadowAtlasSize, "Ville : atlas des ombres"));
        }
    }

    public RenderSize Size { get; }

    public RenderSize HalfSize { get; }

    /// <summary>G-buffer : albédo encodé en racine carrée (rgb), rugosité (a).</summary>
    public ITexture Albedo { get; }

    /// <summary>G-buffer : normale octaédrique (rg), mouillé (b), métal (a).</summary>
    public ITexture Normal { get; }

    /// <summary>
    /// Mode léger seulement (nul sinon) : la ville vue dans le sol, demi-image à cinq niveaux ; plus l'eau est agitée, plus la lecture est
    /// floue.
    /// </summary>
    public ITexture? Mirror { get; }

    public ITexture? MirrorDepth { get; }

    /// <summary>Demi-image libre, pour la passe qui s'en sert : son contenu ne survit pas à la passe.</summary>
    public ITexture HalfA { get; }

    /// <summary>Seconde demi-image libre, dans les mêmes conditions.</summary>
    public ITexture HalfB { get; }

    /// <summary>Côté de l'atlas d'ombres commun ; 0 hors du mode léger, où il n'existe pas.</summary>
    public int ShadowAtlasSize { get; }

    /// <summary>Atlas d'ombres commun, mode léger seulement (nul sinon : le module des lumières a le sien).</summary>
    public ITexture? ShadowAtlas { get; }

    public void Dispose()
    {
        Albedo.Dispose();
        Normal.Dispose();
        Mirror?.Dispose();
        MirrorDepth?.Dispose();
        HalfA.Dispose();
        HalfB.Dispose();
        ShadowAtlas?.Dispose();
    }
}
