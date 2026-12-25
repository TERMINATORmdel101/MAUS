using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

// Contrats entre la route de rendu et les modules de la ville (voir PLAN.md). Un module implémente IVilleModule et
// seulement les passes où il a quelque chose à dessiner ; la route appelle chaque passe dans un ordre fixe.

/// <summary>Une partie de la ville : ses ressources, ses shaders, ses passes.</summary>
internal interface IVilleModule : IDisposable
{
    /// <summary>Nom court et stable (notes, et liste MAUS_VILLE_SANS pour mesurer le coût d'un module en l'enlevant).</summary>
    string Name { get; }

    /// <summary>Chargement (non mesuré), à l'intérieur d'une image : crée les ressources et les pipelines.</summary>
    void Load(VilleLoad load);
}

/// <summary>Passe 1 : calcul sur la carte et envoi des données du processeur, avant tout dessin.</summary>
internal interface IVilleCompute
{
    void Compute(VilleFrame frame);
}

/// <summary>Passe 2, côté source : le module qui possède les vues d'ombre (les lumières).</summary>
internal interface IVilleShadowSource
{
    /// <summary>Nombre de vues d'ombre de cette image, lu une fois au début de la passe. Ombres fixes : une vue au début, puis 0.</summary>
    int ShadowViewCount { get; }

    /// <summary>
    /// Prépare la vue <paramref name="view"/> : cible et zone de l'atlas, et la matrice de la lumière dans b0, par
    /// <see cref="VilleFrame.ShadowConstants"/>. Jamais dans Module0 à Module3 : les objets y dessinent avec leur ViewProj ordinaire.
    /// La route remet les constantes de la caméra après la passe.
    /// </summary>
    void BeginShadowView(VilleFrame frame, int view);
}

/// <summary>Passe 2, côté objets : ce qui porte une ombre, dessiné une fois par vue d'ombre, avec le ViewProj de b0.</summary>
internal interface IVilleShadowCaster
{
    void DrawShadow(VilleFrame frame);
}

/// <summary>Passe 3 : la ville vue dans le sol mouillé (caméra symétrique, cible <see cref="VilleTargets.Mirror"/>).</summary>
internal interface IVilleMirrored
{
    void DrawMirrored(VilleFrame frame);
}

/// <summary>
/// Passe 3 bis : plein écran dans l'image du sol, après ses objets, sans profondeur attachée ; t8 = profondeur du miroir et b0 =
/// caméra symétrique. C'est là que se dessinent le ciel et la brume de l'image dans le sol.
/// </summary>
internal interface IVilleMirroredResolve
{
    void ResolveMirrored(VilleFrame frame);
}

/// <summary>Le module qui possède le tampon des lumières : la route le pose en t9 pour la passe 3, qui n'a pas de G-buffer.</summary>
internal interface IVilleLightSource
{
    /// <summary>Nombre de lumières du tampon (<c>LightInfo.x</c> dans les shaders).</summary>
    int LightCount { get; }

    /// <summary>Pose le tampon au registre t9.</summary>
    void BindLights(VilleFrame frame);
}

/// <summary>Passe 4 : objets opaques, vers le G-buffer (lumière propre, mouvement, albédo, normale).</summary>
internal interface IVilleOpaque
{
    void DrawOpaque(VilleFrame frame);
}

/// <summary>
/// Passes 5, 6 et 7 : plein écran, dans l'image HDR, d'après le G-buffer et la profondeur (lumières, reflets, atmosphère).
/// La route les appelle dans l'ordre de <see cref="VilleRoute"/>.
/// </summary>
internal interface IVilleResolve
{
    void Resolve(VilleFrame frame);
}

/// <summary>
/// Module dont les pièces se voient dans les reflets calculés par rayons : la géométrie des rayons en est faite une fois, au chargement, après
/// le <c>Load</c> de tous les modules.
/// </summary>
internal interface IVilleTraced
{
    IEnumerable<VilleKitBatch> TracedBatches { get; }
}

/// <summary>
/// Passe 8, d'abord : l'eau posée sur le sol et sur les murs. Avant le flou de l'objectif, qui la floute avec ce qui la porte : dessinée
/// après lui, elle s'arrêtait net au contour d'un poteau proche, au milieu de son bord doux.
/// </summary>
internal interface IVilleGroundOverlay
{
    void DrawGroundOverlay(VilleFrame frame, ITexture target);
}

/// <summary>Passe 8, ensuite : après l'anticrénelage, dans l'image HDR (objectif, pluie, film) : pas de traînée dans l'historique.</summary>
internal interface IVilleOverlay
{
    void DrawOverlay(VilleFrame frame, ITexture target);
}

/// <summary>
/// Constantes communes de la ville (registre b1, pour tous les modules). Même ordre que le cbuffer VilleShared de
/// ville_common.hlsli. Les quatre champs Module sont libres : un module les remplit avec « with » juste avant son dessin.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal record struct VilleShared(
    Vector4 Weather,
    Vector4 StreetShape,
    Vector4 CpuInfo,
    Vector4 WaterWindow,
    Vector4 RippleWindow,
    Vector4 LightInfo,
    Vector4 Module0,
    Vector4 Module1,
    Vector4 Module2,
    Vector4 Module3);

/// <summary>Tout ce qu'un module reçoit pour dessiner une image. Un seul objet, réutilisé : aucune allocation par image.</summary>
internal sealed class VilleFrame(SceneContext context, VilleLayout layout, VilleTargets targets)
{
    public SceneContext Context { get; } = context;

    public ICommandList Commands => Context.Commands;

    public PostProcess Post => Context.Post;

    public VilleLayout Layout { get; } = layout;

    public VilleTargets Targets { get; } = targets;

    public bool Light => Context.Light;

    /// <summary>Constantes de la caméra (registre b0).</summary>
    public FrameConstants Constants { get; set; }

    /// <summary>Les mêmes pour la caméra symétrique par rapport au sol (passe 3).</summary>
    public FrameConstants MirrorConstants { get; set; }

    /// <summary>Constantes communes (registre b1).</summary>
    public VilleShared Shared { get; set; }

    /// <summary>Dernier résultat publié par le fil du processeur (jamais d'attente) ; à lire seulement pendant cette image.</summary>
    public VilleCpuFrame Cpu { get; set; } = VilleCpuFrame.Empty;

    /// <summary>Les constantes de la caméra, regardant depuis une lumière : à poser en b0 pour une vue d'ombre.</summary>
    public FrameConstants ShadowConstants(Matrix4x4 viewProj, Vector3 position)
    {
        var c = Constants;
        c.ViewProj = viewProj;
        c.ViewProjNoJitter = viewProj;
        c.PrevViewProjNoJitter = viewProj;
        Matrix4x4.Invert(viewProj, out c.InvViewProj);
        c.CameraPos = position;
        return c;
    }

    /// <summary>Constantes communes avec les paramètres du module.</summary>
    public void SetModuleConstants(Vector4 module0 = default, Vector4 module1 = default, Vector4 module2 = default, Vector4 module3 = default) =>
        Commands.SetConstants(1, Shared with { Module0 = module0, Module1 = module1, Module2 = module2, Module3 = module3 });
}

/// <summary>Ce qu'un module reçoit au chargement, avec les descriptions de pipeline de chaque passe : formats au même endroit.</summary>
internal sealed class VilleLoad(SceneContext context, VilleLayout layout, VilleTargets targets)
{
    public IGpuDevice Device => context.Device;

    public bool Light => context.Light;

    public VilleLayout Layout { get; } = layout;

    public VilleTargets Targets { get; } = targets;

    /// <summary>Shader embarqué (fichier de Scenes/Ville/Shaders), avec MAUS_LIGHT en mode léger.</summary>
    public ShaderCode Shader(string file, string entry, string profile) => context.Shaders.Get(file, entry, profile, context.Defines);

    /// <summary>Passe 4 : G-buffer (GBufferOut de ville_common.hlsli).</summary>
    public static GraphicsPipelineDesc Opaque(string name, ShaderCode vs, ShaderCode ps, IReadOnlyList<VertexElement> layoutElements, CullMode cull = CullMode.Back) => new(
        name, vs, ps, layoutElements, BlendMode.Opaque, DepthMode.TestWrite, cull,
        [PixelFormat.Rgba16Float, PixelFormat.Rg16Float, VilleTargets.AlbedoFormat, VilleTargets.NormalFormat], PixelFormat.D32Float);

    /// <summary>Passe 3 : image symétrique. Faces avant inversées : le miroir retourne le sens des triangles.</summary>
    public static GraphicsPipelineDesc Mirrored(string name, ShaderCode vs, ShaderCode ps, IReadOnlyList<VertexElement> layoutElements, BlendMode blend = BlendMode.Opaque) => new(
        name, vs, ps, layoutElements, blend, blend == BlendMode.Opaque ? DepthMode.TestWrite : DepthMode.TestOnly, CullMode.Front,
        [VilleTargets.MirrorFormat], PixelFormat.D32Float);

    /// <summary>Passe 2 : profondeur seule.</summary>
    public static GraphicsPipelineDesc Shadow(string name, ShaderCode vs, IReadOnlyList<VertexElement> layoutElements, int depthBias = 800, float slopeBias = 2f) => new(
        name, vs, null, layoutElements, BlendMode.Opaque, DepthMode.TestWrite, CullMode.Back, [], PixelFormat.D32Float, depthBias, slopeBias);

    /// <summary>Passes 5 à 7 : plein écran dans l'image HDR.</summary>
    public GraphicsPipelineDesc Resolve(string name, ShaderCode ps, BlendMode blend) =>
        PostProcess.Fullscreen(name, Shader("common.hlsli", "FullscreenVS", "vs_5_0"), ps, PixelFormat.Rgba16Float, blend);

    /// <summary>Passe 6 : plein écran additif dans l'image HDR et dans le mouvement (SceneOut) ; le module pose lui-même ces deux cibles.</summary>
    public GraphicsPipelineDesc ResolveWithVelocity(string name, ShaderCode ps) => new(
        name, Shader("common.hlsli", "FullscreenVS", "vs_5_0"), ps, [], BlendMode.Additive, DepthMode.None, CullMode.None, [PixelFormat.Rgba16Float, PixelFormat.Rg16Float]);

    /// <summary>Passe 8 : transparents testés contre la profondeur de la scène.</summary>
    public static GraphicsPipelineDesc Overlay(string name, ShaderCode vs, ShaderCode ps, IReadOnlyList<VertexElement> layoutElements, BlendMode blend) => new(
        name, vs, ps, layoutElements, blend, DepthMode.TestOnly, CullMode.None, [PixelFormat.Rgba16Float], PixelFormat.D32Float);
}

/// <summary>
/// Clignotement d'une enseigne, même formule que VilleSignFlicker de ville_common.hlsli : le panneau, sa lumière et son reflet s'éteignent
/// ensemble. Ne dépend que du tirage de l'enseigne et du temps : la plupart restent stables, quelques-unes faiblissent par instants.
/// </summary>
internal static class VilleSignLight
{
    public static float Flicker(uint seed, float time)
    {
        var sign = Hash(seed ^ 0x51ED270Bu);
        if (sign % 100u >= 14u)
        {
            return 1f;
        }

        var dip = Hash(sign ^ ((uint)MathF.Floor(time * 12f) * 2654435761u));
        return dip % 100u >= 7u ? 1f : 0.2f + (0.6f * ((dip >> 8) & 255u) / 255f);
    }

    private static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }
}
