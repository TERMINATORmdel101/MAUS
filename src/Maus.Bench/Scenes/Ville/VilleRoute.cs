using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Route de rendu de la ville, dans l'ordre d'une image :
/// 0 reprise du résultat du processeur (jamais d'attente), 1 champs d'eau puis calculs sur la carte, 2 ombres, 3 image dans le
/// sol (objets, puis ciel et brume, puis niveaux flous), 4 G-buffer, 5 lumières, 6 reflets, 7 atmosphère ; puis l'anticrénelage
/// commun ; 8 eau au sol, puis objectif, pluie et film ; puis halo et image finale communs. Les registres de textures sont vidés entre les
/// passes, sauf t14 et t15 (champs d'eau), reposés par la route : un module n'a rien à défaire.
/// </summary>
internal sealed class VilleRoute
{
    private const int ModuleSlots = VilleWaterFields.WaterSlot;
    private readonly VilleFrame _frame;
    private readonly VilleMirrorChain _mirrorChain;
    private readonly VilleWaterFields _water;
    private readonly IVilleLightSource? _lightSource;
    private readonly IVilleMirroredResolve[] _mirroredResolve;
    private readonly IVilleCompute[] _compute;
    private readonly IVilleShadowSource? _shadowSource;
    private readonly IVilleShadowCaster[] _shadowCasters;
    private readonly IVilleMirrored[] _mirrored;
    private readonly IVilleOpaque[] _opaque;
    private readonly IVilleResolve[] _resolve;
    private readonly IVilleGroundOverlay[] _groundOverlay;
    private readonly IVilleOverlay[] _overlay;
    private readonly bool _withMirror;

    /// <param name="frame">Objet de l'image, réutilisé.</param>
    /// <param name="modules">Modules, dans l'ordre où ils sont appelés à l'intérieur de chaque passe.</param>
    /// <param name="mirrorChain">Réduction de l'image dans le sol, appartient à la route.</param>
    /// <param name="water">Champs d'eau envoyés à la carte, appartiennent à la route.</param>
    public VilleRoute(VilleFrame frame, IReadOnlyList<IVilleModule> modules, VilleMirrorChain mirrorChain, VilleWaterFields water)
    {
        _frame = frame;
        _mirrorChain = mirrorChain;
        _water = water;
        _lightSource = modules.OfType<IVilleLightSource>().FirstOrDefault();
        _mirroredResolve = [.. modules.OfType<IVilleMirroredResolve>()];
        _compute = [.. modules.OfType<IVilleCompute>()];
        _shadowSource = modules.OfType<IVilleShadowSource>().FirstOrDefault();
        _shadowCasters = [.. modules.OfType<IVilleShadowCaster>()];
        _mirrored = [.. modules.OfType<IVilleMirrored>()];
        _opaque = [.. modules.OfType<IVilleOpaque>()];
        _resolve = [.. modules.OfType<IVilleResolve>()];
        _groundOverlay = [.. modules.OfType<IVilleGroundOverlay>()];
        _overlay = [.. modules.OfType<IVilleOverlay>()];
        _withMirror = frame.Light;
        BuildRays(frame, modules);
    }

    /// <summary>
    /// La géométrie des rayons, une fois tous les modules chargés : les lots que chacun montre aux reflets (<see cref="IVilleTraced"/>). La
    /// copie des autres est rendue (sol de la ruelle, déchets à plat, plans noirs derrière les murs) ; toutes en mode léger.
    /// </summary>
    private static void BuildRays(VilleFrame frame, IReadOnlyList<IVilleModule> modules)
    {
        var tracer = frame.Light ? null : modules.OfType<IVilleRayTracer>().FirstOrDefault();
        VilleKitBatch[] traced = tracer is null ? [] : [.. modules.OfType<IVilleTraced>().SelectMany(m => m.TracedBatches)];
        foreach (var batch in VilleKitBatch.TakeSent(frame.Context.Device).Except(traced))
        {
            batch.ReleaseShape();
        }

        tracer?.SetRayScene(VilleRayScene.Create(frame.Context.Device, frame.Layout, traced));
    }

    /// <summary>Vues d'ombre réellement dessinées depuis le chargement : le bilan le dit, car une capture peut n'en montrer aucune.</summary>
    public int ShadowViewsDrawn { get; private set; }

    /// <summary>Tout ce qui précède l'anticrénelage.</summary>
    public void Render(FrameConstants constants, VilleShared shared, VilleCpuFrame cpu)
    {
        var frame = _frame;
        var cmd = frame.Commands;
        frame.Constants = constants;
        frame.MirrorConstants = Mirrored(constants);
        frame.Cpu = cpu;
        frame.Shared = shared with { LightInfo = new Vector4(_lightSource?.LightCount ?? 0, 0f, 0f, 0f) };
        cmd.SetConstants(1, frame.Shared);

        _water.Update(frame);
        ClearBindings(cmd);
        foreach (var module in _compute)
        {
            module.Compute(frame);
            ClearBindings(cmd);
        }

        Shadows(frame, cmd);
        if (_withMirror)
        {
            Mirror(frame, cmd);
        }

        GBuffer(frame, cmd);

        var post = frame.Post;
        foreach (var module in _resolve)
        {
            cmd.SetRenderTarget(post.HdrColor);
            _lightSource?.BindLights(frame);
            module.Resolve(frame);
            ClearBindings(cmd);
        }

        VilleWaterFields.Unbind(cmd);
        cmd.Flush();
    }

    /// <summary>Après l'anticrénelage, dans l'image HDR <paramref name="target"/>.</summary>
    public void Overlay(ITexture target)
    {
        var frame = _frame;
        var cmd = frame.Commands;
        cmd.SetConstants(0, frame.Constants);
        _water.Bind(cmd);
        foreach (var module in _groundOverlay)
        {
            Prepare();
            module.DrawGroundOverlay(frame, target);
            ClearBindings(cmd);
        }

        foreach (var module in _overlay)
        {
            Prepare();
            module.DrawOverlay(frame, target);
            ClearBindings(cmd);
        }

        VilleWaterFields.Unbind(cmd);

        void Prepare()
        {
            cmd.SetRenderTarget(target, frame.Post.Depth);
            _lightSource?.BindLights(frame);
        }
    }

    private void Shadows(VilleFrame frame, ICommandList cmd)
    {
        if (_shadowSource is not { } source || source.ShadowViewCount == 0)
        {
            return;
        }

        // Une vue d'ombre peut mettre la vue de sa lampe dans frame.Constants (niveaux de détail choisis depuis la lampe) : la caméra est gardée ici.
        var camera = frame.Constants;
        if (frame.Targets.ShadowAtlas is { } common)
        {
            cmd.ClearDepth(common, 1f);
        }
        var views = source.ShadowViewCount;
        for (var view = 0; view < views; view++)
        {
            source.BeginShadowView(frame, view);
            foreach (var module in _shadowCasters)
            {
                module.DrawShadow(frame);
            }

            ShadowViewsDrawn++;
        }

        // Chaque vue a mis la matrice de sa lumière en b0 : la caméra revient pour tout ce qui suit.
        frame.Constants = camera;
        cmd.SetConstants(0, frame.Constants);
        ClearBindings(cmd);
        cmd.Flush();
    }

    private void Mirror(VilleFrame frame, ICommandList cmd)
    {
        var targets = frame.Targets;
        cmd.Clear(targets.Mirror!, ColorF.Transparent);
        cmd.ClearDepth(targets.MirrorDepth!, 1f);
        if (VilleDevelopment.IsRemoved("miroir"))
        {
            return;
        }

        cmd.SetRenderTarget(targets.Mirror, targets.MirrorDepth);
        cmd.SetConstants(0, frame.MirrorConstants);
        _lightSource?.BindLights(frame);
        foreach (var module in _mirrored)
        {
            module.DrawMirrored(frame);
        }

        // Ciel et brume, d'après la profondeur du miroir : elle ne peut plus être attachée pendant qu'on la lit.
        cmd.SetRenderTarget(targets.Mirror);
        cmd.SetTexture(8, targets.MirrorDepth);
        foreach (var module in _mirroredResolve)
        {
            module.ResolveMirrored(frame);
        }

        cmd.SetConstants(0, frame.Constants);
        ClearBindings(cmd);
        _mirrorChain.Build(frame);
        ClearBindings(cmd);
        cmd.Flush();
    }

    private void GBuffer(VilleFrame frame, ICommandList cmd)
    {
        var post = frame.Post;
        var targets = frame.Targets;
        cmd.Clear(post.HdrColor, ColorF.Transparent);
        cmd.Clear(post.Velocity, ColorF.Transparent);
        cmd.Clear(targets.Albedo, ColorF.Transparent);
        cmd.Clear(targets.Normal, ColorF.Transparent);
        cmd.ClearDepth(post.Depth, 1f);
        cmd.SetRenderTargets([post.HdrColor, post.Velocity, targets.Albedo, targets.Normal], post.Depth);
        foreach (var module in _opaque)
        {
            module.DrawOpaque(frame);
        }

        ClearBindings(cmd);
        cmd.Flush();
    }

    /// <summary>Caméra symétrique par rapport au sol (y = 0) : même image à l'écran, sans décalage de lecture.</summary>
    private static FrameConstants Mirrored(FrameConstants c)
    {
        var flip = Matrix4x4.CreateReflection(new Plane(Vector3.UnitY, 0f));
        c.View = flip * c.View;
        c.ViewProj = flip * c.ViewProj;
        c.ViewProjNoJitter = flip * c.ViewProjNoJitter;
        c.PrevViewProjNoJitter = flip * c.PrevViewProjNoJitter;
        Matrix4x4.Invert(c.ViewProj, out c.InvViewProj);
        Matrix4x4.Invert(c.View, out c.InvView);
        c.CameraPos = new Vector3(c.CameraPos.X, -c.CameraPos.Y, c.CameraPos.Z);
        return c;
    }

    private void ClearBindings(ICommandList cmd)
    {
        for (var slot = 0; slot < ModuleSlots; slot++)
        {
            cmd.SetTexture(slot, null);
        }

        _water.Bind(cmd);
    }
}
