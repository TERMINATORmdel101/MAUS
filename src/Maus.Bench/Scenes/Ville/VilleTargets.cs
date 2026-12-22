using System.Numerics;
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

        // L'image dans le sol en pleine résolution : une flaque calme montre le texte d'une enseigne, à l'envers, aussi net que l'enseigne
        // elle-même. Un niveau de plus : le niveau n + 1 a la taille qu'avait le niveau n en demi-résolution. Mode léger : demi-résolution.
        // Hors mode léger, un bord de garde à gauche, à droite et en bas (VilleReflections.MirrorGuard), à la même densité de pixels.
        var frame = light ? half : size;
        MirrorFrame = frame;
        var (side, bottom) = light ? (0, 0) : VilleReflections.MirrorGuard(frame);
        var mirror = new RenderSize(frame.Width + (2 * side), frame.Height + bottom);
        MirrorSize = mirror;
        MirrorWindow = WindowOf(frame, side, bottom);
        Mirror = device.CreateTexture(TextureDesc.Target(mirror.Width, mirror.Height, MirrorFormat, "Ville : image dans le sol", mips: light ? 5 : 6));
        MirrorDepth = device.CreateTexture(TextureDesc.DepthTarget(mirror.Width, mirror.Height, "Ville : profondeur dans le sol"));
        HalfA = device.CreateTexture(TextureDesc.Target(half.Width, half.Height, PixelFormat.Rgba16Float, "Ville : demi-image A"));
        HalfB = device.CreateTexture(TextureDesc.Target(half.Width, half.Height, PixelFormat.Rgba16Float, "Ville : demi-image B"));

        // Atlas d'ombres commun : seulement en mode léger, où le module des lumières s'en sert. Sinon il a le sien (8192), et celui-ci
        // ne servirait à rien (64 Mo).
        if (light)
        {
            ShadowAtlasSize = 2048;
            ShadowAtlas = device.CreateTexture(TextureDesc.DepthTarget(ShadowAtlasSize, ShadowAtlasSize, "Ville : atlas des ombres"));
        }
    }

    public RenderSize Size { get; }

    public RenderSize HalfSize { get; }

    /// <summary>Taille de l'image dans le sol, bord de garde compris.</summary>
    public RenderSize MirrorSize { get; }

    /// <summary>Partie de l'image dans le sol qui correspond au cadre : celle de l'image, la moitié en mode léger.</summary>
    public RenderSize MirrorFrame { get; }

    /// <summary>
    /// Passage des coordonnées d'écran à celles de l'image dans le sol : uv × (x, y) + (z, w). Identité en mode léger, sans bord de garde.
    /// </summary>
    public Vector4 MirrorWindow { get; }

    /// <summary>G-buffer : albédo encodé en racine carrée (rgb), rugosité (a).</summary>
    public ITexture Albedo { get; }

    /// <summary>G-buffer : normale octaédrique (rg), mouillé (b), métal (a).</summary>
    public ITexture Normal { get; }

    /// <summary>La ville vue dans le sol (six niveaux, cinq en mode léger : plus l'eau est agitée, plus la lecture est floue).</summary>
    public ITexture Mirror { get; }

    public ITexture MirrorDepth { get; }

    /// <summary>Demi-image libre, pour la passe qui s'en sert : son contenu ne survit pas à la passe.</summary>
    public ITexture HalfA { get; }

    /// <summary>Seconde demi-image libre, dans les mêmes conditions.</summary>
    public ITexture HalfB { get; }

    /// <summary>Côté de l'atlas d'ombres commun ; 0 hors du mode léger, où il n'existe pas.</summary>
    public int ShadowAtlasSize { get; }

    /// <summary>Atlas d'ombres commun, mode léger seulement (nul sinon : le module des lumières a le sien).</summary>
    public ITexture? ShadowAtlas { get; }

    /// <summary>
    /// La caméra symétrique élargie au bord de garde : le cadre de l'écran tombe sur <see cref="MirrorWindow"/> de l'image dans le sol, le
    /// reste montre ce qui est juste à côté. Profondeur inchangée ; résolution, celle de l'image dans le sol.
    /// </summary>
    public FrameConstants GuardMirror(FrameConstants c)
    {
        if (MirrorWindow == new Vector4(1f, 1f, 0f, 0f))
        {
            return c;
        }

        var s = GuardMatrix(MirrorWindow);
        c.Proj *= s;
        c.ViewProj *= s;
        c.ViewProjNoJitter *= s;
        c.PrevViewProjNoJitter *= s;
        Matrix4x4.Invert(c.ViewProj, out c.InvViewProj);
        c.Resolution = new Vector2(MirrorSize.Width, MirrorSize.Height);
        c.InvResolution = new Vector2(1f / MirrorSize.Width, 1f / MirrorSize.Height);
        return c;
    }

    /// <summary>Fenêtre du cadre dans l'image du sol, pour un bord de garde de <paramref name="side"/> pixels de chaque côté et <paramref name="bottom"/> en bas.</summary>
    internal static Vector4 WindowOf(RenderSize frame, int side, int bottom)
    {
        float width = frame.Width + (2 * side);
        float height = frame.Height + bottom;
        return new Vector4(frame.Width / width, frame.Height / height, side / width, 0f);
    }

    /// <summary>
    /// Matrice à poser après la projection : clip × S. x' = a.x x + (a.x + 2 b.x - 1) w ; y' = a.y y + (1 - a.y - 2 b.y) w (l'axe v de
    /// l'écran descend). Un point vu en uv à l'écran tombe en uv × a + b dans l'image du sol.
    /// </summary>
    internal static Matrix4x4 GuardMatrix(Vector4 window) => new(
        window.X, 0f, 0f, 0f,
        0f, window.Y, 0f, 0f,
        0f, 0f, 1f, 0f,
        window.X + (2f * window.Z) - 1f, 1f - window.Y - (2f * window.W), 0f, 1f);

    public void Dispose()
    {
        Albedo.Dispose();
        Normal.Dispose();
        Mirror.Dispose();
        MirrorDepth.Dispose();
        HalfA.Dispose();
        HalfB.Dispose();
        ShadowAtlas?.Dispose();
    }
}
