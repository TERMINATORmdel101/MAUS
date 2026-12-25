using System.Diagnostics;
using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using static Maus.Core.Localization.Texts;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Reflets du mode normal (passe 6) : des rayons lancés dans la vraie géométrie de la rue, par les unités de calcul ordinaires de la carte,
/// sans unité dédiée. Dans l'ordre, pour chaque rayon d'un pixel : le lancer (<c>ville_rays_trace.hlsl</c>), qui lit la lumière de l'image
/// quand elle montre le point touché ; le second rebond, là où le rayon a touché une vitre ou le sol mouillé
/// (<c>ville_rays_bounce.hlsl</c>) ; l'éclairage des points que l'image ne montre pas, rangés par sorte de matière
/// (<c>ville_rays_sort.hlsl</c>), une passe par famille ; et la réunion avec les rayons des voisins. Puis la pose dans l'image, mouvement du
/// reflet compris (<c>ville_rays_resolve.hlsl</c>). Tout dépend du temps, de tirages fixes et du rang de l'image, qui change les tirages pour
/// que l'anticrénelage en réunisse plusieurs : deux passages qui dessinent les mêmes instants donnent les mêmes images, à l'octet près.
/// </summary>
internal sealed class VilleRayReflections : IDisposable
{
    /// <summary>Format de <see cref="LampMotion"/>, pour la passe des feux.</summary>
    public const PixelFormat LampMotionFormat = PixelFormat.Rgba16Float;

    /// <summary>Niveaux flous de l'image éclairée : un reflet large lit une seule fois, au bon niveau.</summary>
    private const int LitLevels = 8;

    /// <summary>Un shader de plusieurs millisecondes part en bandes : sur une carte dix fois plus lente, Windows la croirait bloquée.</summary>
    private const int TraceBands = 4;
    private const int ShadeBands = 2;

    /// <summary>Lignes qu'une seule commande de calcul peut traiter : 65 535 groupes de 64 fils, limite de Direct3D.</summary>
    private const int DispatchLines = 65535 * 64;

    /// <summary>Tampon des comptes remis à zéro : trois fois seize places (COUNT_START, COUNT_NEXT dans ville_rays_list.hlsli).</summary>
    private static readonly uint[] NoCounts = new uint[48];

    // Réglages d'essai. MAUS_VILLE_RAYONS : rayons par pixel (1, 2 ou 4), hors eau calme et vitres, qui n'en lancent qu'un.
    // MAUS_VILLE_RAYONS_SANS retire des étapes pour en mesurer le temps, séparées par des virgules : sol, immeubles, mobilier, enseignes, ruelle,
    // debris (l'éclairage de ces points), rebond, reunion.
    // MAUS_VILLE_RAYONS_VUE : camera compare les rayons de la caméra à la profondeur dessinée ; boites montre le nombre de noeuds lus,
    // touche ce que touche le premier rayon (l'image du rapport remplace la scène, et les pourcentages s'écrivent dans la console).
    private static readonly int Rays = Environment.GetEnvironmentVariable("MAUS_VILLE_RAYONS")?.Trim() switch { "2" => 2, "4" => 4, _ => 1 };
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_VILLE_RAYONS_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    private static readonly string View = (Environment.GetEnvironmentVariable("MAUS_VILLE_RAYONS_VUE") ?? string.Empty).Trim();

    private readonly VilleMaterialBank _bank;
    private readonly ITexture _labels;
    private readonly ITexture _glyphs;
    private readonly ITexture _lit;
    private readonly RenderSize _raySize;

    // Ce que le premier rayon de chaque pixel rapporte : point touché et code ; lumière et densité du tirage ; direction et distance.
    private readonly ITexture _hits;
    private readonly ITexture _lights;
    private readonly ITexture _paths;

    /// <summary>Pixels dont le rayon repart, puis ce qu'il touche alors : une ligne de seize octets chacun.</summary>
    private readonly IBuffer _bounces;
    private readonly IBuffer _bounceRows;

    /// <summary>Points à éclairer, rangés par sorte : une ligne de seize octets chacun, autant que de pixels, pour les deux rebonds ensemble.</summary>
    private readonly IBuffer _list;

    /// <summary>Nombre et place de chaque sorte dans la liste, nombre de seconds rebonds.</summary>
    private readonly IBuffer _counts;

    /// <summary>Lumière rendue à chaque rayon : quatre octets pour chacun des deux rebonds.</summary>
    private readonly IBuffer _shaded;

    // Le rayon de chaque pixel, complet, remis à la place de ce pixel : point touché et densité, lumière.
    private readonly ITexture _samples;
    private readonly ITexture _sampleLights;
    private readonly ITexture _gathered;
    private readonly ITexture _gatheredFar;

    // Au premier lancement, le pilote de la carte traduit chaque shader, jusqu'à une demi-seconde pour ceux qui éclairent : tous à la fois,
    // chacun sur son fil. Direct3D 11 : le constructeur les attend. Direct3D 12 : ils se traduisent pendant le reste du chargement ;
    // WaitIdle, à sa fin, les attend tous et signale un refus. Aucun ne reste à traduire pendant une image.
    private readonly List<Task<IPipeline>> _pipelines = [];
    private readonly Task<IPipeline> _copy;
    private readonly Task<IPipeline> _down;
    private readonly Task<IPipeline> _store;
    private readonly Task<IPipeline> _sample;
    private readonly Task<IPipeline> _gather;
    private readonly Task<IPipeline> _compose;
    private readonly List<Task<IComputePipeline>> _computes = [];
    private readonly Task<IComputePipeline> _trace;
    private readonly Task<IComputePipeline> _plan;
    private readonly Task<IComputePipeline> _bounce;
    private readonly Task<IComputePipeline> _start;
    private readonly Task<IComputePipeline> _sort;
    private readonly Task<IComputePipeline> _sortBounces;
    private readonly Task<IComputePipeline> _ground;
    private readonly Task<IComputePipeline> _buildings;
    private readonly Task<IComputePipeline> _props;
    private readonly Task<IComputePipeline> _signs;
    private readonly Task<IComputePipeline>? _debris;
    private readonly Task<IComputePipeline>? _alley;
    private readonly Task<IPipeline>? _view;
    private readonly ITexture? _viewTarget;

    public VilleRayReflections(VilleLoad load, VilleRayScene scene)
    {
        var device = load.Device;
        var size = load.Targets.Size;
        Scene = scene;
        try
        {
            _bank = VilleMaterialBank.Acquire(load);
            var clock = Stopwatch.StartNew();
            _labels = VilleKitLabels.Create(device, VilleProps.Labels, "Ville : rayons, textes du mobilier");
            _glyphs = VilleSignFont.CreateTexture(device, "Ville : rayons, signes");
            VilleKitStats.Report($"rayons : textes faits en {clock.ElapsedMilliseconds} ms");

            _lit = Target(PixelFormat.Rgba16Float, "image éclairée", LitLevels);

            // Seize petites images de même taille, une par place du tirage : arrondies au-dessus quand l'image n'est pas un multiple de quatre.
            _raySize = new RenderSize((size.Width + 3) / 4 * 4, (size.Height + 3) / 4 * 4);
            _hits = Stored(PixelFormat.Rgba32Float, "points touchés");
            _lights = Stored(PixelFormat.Rgba16Float, "lumière");
            _paths = Stored(PixelFormat.Rgba16Float, "trajets");
            var pixels = (long)_raySize.Width * _raySize.Height;
            _bounces = Storage(pixels, 4, "seconds rebonds");
            _bounceRows = Storage(pixels, 16, "points des seconds rebonds");
            _list = Storage(pixels, 16, "points à éclairer");
            _counts = Storage(NoCounts.Length, 4, "comptes");
            _shaded = Storage(pixels * 2, 4, "points éclairés");
            _samples = Target(PixelFormat.Rgba32Float, "rayons complets, points");
            _sampleLights = Target(PixelFormat.Rgba16Float, "rayons complets, lumière");
            _gathered = Target(PixelFormat.Rgba16Float, "lumières réunies");
            _gatheredFar = Target(PixelFormat.R16Float, "distances réunies");
            LampMotion = Target(LampMotionFormat, "mouvement des feux reflétés");

            PixelFormat[] light = [PixelFormat.Rgba16Float];
            PixelFormat[] segment = [PixelFormat.Rgba32Float, PixelFormat.Rgba16Float, PixelFormat.Rgba16Float];
            _copy = Pass("image éclairée", "ville_rays_trace.hlsl", "LitPS", BlendMode.Opaque, light);
            _down = Pass("image éclairée, réduction", "ville_rays_trace.hlsl", "LitDownPS", BlendMode.Opaque, light);
            _store = Pass("rayons en images", "ville_rays_trace.hlsl", "StorePS", BlendMode.Opaque, segment);
            _sample = Pass(
                "rayons complets", "ville_rays_trace.hlsl", "SamplePS", BlendMode.Opaque, [PixelFormat.Rgba32Float, PixelFormat.Rgba16Float]);
            _trace = Compute("ville_rays_trace.hlsl", "TraceCS");
            _plan = Compute("ville_rays_sort.hlsl", "PlanCS");
            _bounce = Compute("ville_rays_bounce.hlsl", "BounceCS");
            _start = Compute("ville_rays_sort.hlsl", "StartCS");
            _sort = Compute("ville_rays_sort.hlsl", "ListCS");
            _sortBounces = Compute("ville_rays_sort.hlsl", "ListBounceCS");
            _ground = Compute("ville_rays_ground.hlsl", "TouchedCS");
            _buildings = Compute("ville_rays_buildings.hlsl", "TouchedCS");
            _props = Compute("ville_rays_props.hlsl", "TouchedCS");
            _signs = Compute("ville_rays_signs.hlsl", "TouchedCS");
            _debris = scene.HasDebris ? Compute("ville_rays_debris.hlsl", "TouchedCS") : null;
            _alley = scene.Alley is not null ? Compute("ville_rays_alley.hlsl", "TouchedCS") : null;
            _gather = Pass("réunion", "ville_rays_resolve.hlsl", "GatherPS", BlendMode.Additive, [PixelFormat.Rgba16Float, PixelFormat.R16Float]);
            _compose = Pass("pose", "ville_rays_resolve.hlsl", "ComposePS", BlendMode.Additive, [PixelFormat.Rgba16Float, PixelFormat.Rg16Float]);
            if (View is "camera" or "boites" or "touche")
            {
                _viewTarget = Target(PixelFormat.Rgba8Unorm, "vue d'essai");
                var shown = View switch { "camera" => "CameraPS", "boites" => "VisitedPS", _ => "KindPS" };
                _view = Pass("vue d'essai", "ville_rays_view.hlsl", shown, BlendMode.Opaque, [PixelFormat.Rgba16Float, PixelFormat.Rgba8Unorm]);
            }

            Task.WhenAll(_pipelines.Concat<Task>(_computes)).GetAwaiter().GetResult();
        }
        catch
        {
            // Une création a échoué ou, en Direct3D 11, la carte a refusé un shader : personne d'autre ne connaît ce qui est déjà fait.
            Dispose();
            throw;
        }

        ITexture Target(PixelFormat format, string name, int mips = 1) =>
            device.CreateTexture(TextureDesc.Target(size.Width, size.Height, format, "Ville : rayons, " + name, mips));

        ITexture Stored(PixelFormat format, string name) =>
            device.CreateTexture(TextureDesc.Target(_raySize.Width, _raySize.Height, format, "Ville : rayons, " + name));

        IBuffer Storage(long count, int stride, string name) =>
            device.CreateBuffer(new BufferDesc(count * stride, BufferUsage.Structured | BufferUsage.Storage, stride, "Ville : rayons, " + name));

        // La carte fabrique depuis n'importe quel fil ; la bibliothèque des shaders se lit d'un seul, celui-ci.
        Task<IPipeline> Pass(string name, string file, string entry, BlendMode blend, PixelFormat[] formats)
        {
            var desc = new GraphicsPipelineDesc(
                "Ville : rayons, " + name, load.Shader("common.hlsli", "FullscreenVS", "vs_5_0"), load.Shader(file, entry, "ps_5_0"),
                [], blend, DepthMode.None, CullMode.None, formats);
            var pipeline = Task.Run(() => device.CreatePipeline(desc));
            _pipelines.Add(pipeline);
            return pipeline;
        }

        Task<IComputePipeline> Compute(string file, string entry)
        {
            var shader = load.Shader(file, entry, "cs_5_0");
            var pipeline = Task.Run(() => device.CreateComputePipeline(shader));
            _computes.Add(pipeline);
            return pipeline;
        }
    }

    /// <summary>La rue en triangles, pour qui lance d'autres rayons.</summary>
    public VilleRayScene Scene { get; }

    /// <summary>
    /// Mouvement des feux et des vasques reflétés à part, pesé par leur lumière, puis cette lumière : leur passe (LampPS) l'écrit entre
    /// <see cref="Resolve"/> et <see cref="Compose"/>.
    /// </summary>
    public ITexture LampMotion { get; }

    /// <summary>Lance, éclaire et réunit les rayons ; l'image n'est pas encore touchée.</summary>
    public void Resolve(VilleFrame frame)
    {
        var cmd = frame.Commands;
        CopyLit(frame);
        cmd.Clear(_gathered, ColorF.Transparent);
        cmd.Clear(_gatheredFar, ColorF.Transparent);
        cmd.Clear(LampMotion, ColorF.Transparent);
        for (var ray = 0; ray < Rays; ray++)
        {
            var constants = new Vector4(ray, Rays, 0f, 0f);
            Trace(frame, constants);
            Shade(frame);
            Collect(frame);
            if (!Removed.Contains("reunion"))
            {
                Gather(frame, constants);
            }
        }
    }

    /// <summary>La pose, dans l'image HDR et dans le mouvement.</summary>
    public void Compose(VilleFrame frame)
    {
        var cmd = frame.Commands;
        var post = frame.Post;
        cmd.SetRenderTargets([post.HdrColor, post.Velocity], null);
        cmd.SetPipeline(_compose.Result);
        frame.SetModuleConstants();
        cmd.SetTexture(0, frame.Targets.Albedo);
        cmd.SetTexture(1, frame.Targets.Normal);
        cmd.SetTexture(2, _gathered);
        cmd.SetTexture(3, _gatheredFar);
        cmd.SetTexture(4, _lit);
        cmd.SetTexture(5, LampMotion);
        cmd.SetTexture(8, post.Depth);
        cmd.Draw(3);
        Unbind(cmd, 0, 5);

        if (_view is not null)
        {
            ShowView(frame);
        }

        cmd.Flush();
    }

    /// <summary>L'image éclairée avant tout reflet, puis ses niveaux flous.</summary>
    private void CopyLit(VilleFrame frame)
    {
        var cmd = frame.Commands;
        cmd.SetRenderTarget(_lit, null, 0);
        cmd.SetPipeline(_copy.Result);
        cmd.SetTexture(3, frame.Post.HdrColor);
        cmd.Draw(3);
        for (var mip = 1; mip < _lit.Desc.MipLevels; mip++)
        {
            float width = _lit.Desc.MipWidth(mip - 1);
            float height = _lit.Desc.MipHeight(mip - 1);
            cmd.SetRenderTarget(_lit, null, mip);
            cmd.SetPipeline(_down.Result);
            cmd.SetTexture(3, _lit, mip - 1);
            frame.SetModuleConstants(new Vector4(width, height, 1f / width, 1f / height));
            cmd.Draw(3);
        }

        cmd.SetTexture(3, null);
    }

    /// <summary>
    /// Un rayon par pixel, depuis la surface vue par la caméra. Un calcul n'écrit que dans des tampons : celui-ci emprunte ceux de la liste et
    /// des seconds rebonds, vides à ce moment de l'image, et une passe remet ses rayons en images.
    /// </summary>
    private void Trace(VilleFrame frame, Vector4 constants)
    {
        var cmd = frame.Commands;
        cmd.SetComputePipeline(_trace.Result);
        Scene.Bind(cmd);
        cmd.SetTexture(1, frame.Targets.Albedo);
        cmd.SetTexture(2, frame.Targets.Normal);
        cmd.SetTexture(3, _lit);
        cmd.SetTexture(8, frame.Post.Depth);
        cmd.SetStorageBuffer(0, _list);
        cmd.SetStorageBuffer(1, _bounceRows);
        var rows = (_raySize.Height + 7) / 8;
        for (var i = 0; i < TraceBands; i++)
        {
            var first = rows * i / TraceBands;
            frame.SetModuleConstants(constants with { Z = 8 * first });
            cmd.Dispatch((_raySize.Width + 7) / 8, (rows * (i + 1) / TraceBands) - first, 1);
            cmd.Flush();
        }

        cmd.SetStorageBuffer(0, null);
        cmd.SetStorageBuffer(1, null);
        Unbind(cmd, 1, 3);

        cmd.SetRenderTargets([_hits, _lights, _paths], null);
        cmd.SetPipeline(_store.Result);
        cmd.SetBuffer(1, _list);
        cmd.SetBuffer(2, _bounceRows);
        cmd.Draw(3);
        Unbind(cmd, 1, 2);
    }

    /// <summary>
    /// Le second rebond, puis les points touchés que l'image ne montre pas, des deux rebonds à la fois : rangés par sorte de matière, et
    /// éclairés sorte par sorte, chaque famille par son shader. Le nombre de points n'est connu que de la carte : chaque calcul est lancé
    /// pour le pire des cas, et les groupes au bout de sa part s'arrêtent aussitôt.
    /// </summary>
    private void Shade(VilleFrame frame)
    {
        var cmd = frame.Commands;
        var lines = _raySize.Width * _raySize.Height;
        cmd.UpdateBuffer<uint>(_counts, NoCounts);

        // Compter, et dresser la liste des rayons qui repartent.
        Scene.Bind(cmd);
        cmd.SetTexture(1, _hits);
        cmd.SetTexture(2, _paths);
        cmd.SetStorageBuffer(0, _bounces);
        cmd.SetStorageBuffer(1, _counts);
        cmd.SetStorageBuffer(2, _shaded);
        OverImage(_plan.Result);

        // Les lancer.
        cmd.SetStorageBuffer(0, _bounceRows);
        cmd.SetTexture(3, _lit);
        cmd.SetTexture(4, _hits);
        cmd.SetTexture(5, _paths);
        cmd.SetBuffer(6, _bounces);
        cmd.SetTexture(8, frame.Post.Depth);
        if (!Removed.Contains("rebond"))
        {
            OverList(_bounce.Result);
        }

        // Ranger les points touchés.
        cmd.SetStorageBuffer(0, _list);
        cmd.SetStorageBuffer(2, null);
        OverImage(_start.Result, single: true);
        OverImage(_sort.Result);
        cmd.SetBuffer(3, _bounceRows);
        if (!Removed.Contains("rebond"))
        {
            OverList(_sortBounces.Result);
        }

        Unbind(cmd, 1, 8);

        // Les éclairer.
        cmd.SetStorageBuffer(0, _shaded);
        _bank.Bind(cmd);
        cmd.SetBuffer(8, _list);
        Family("sol", _ground.Result);
        Family("immeubles", _buildings.Result);
        cmd.SetTexture(1, _labels);
        Family("mobilier", _props.Result);
        cmd.SetTexture(1, _glyphs);
        Family("enseignes", _signs.Result);
        cmd.SetBuffer(1, Scene.Alley);
        Family("ruelle", _alley?.Result);
        Family("debris", _debris?.Result);

        cmd.SetStorageBuffer(0, null);
        cmd.SetStorageBuffer(1, null);
        Unbind(cmd, 1, 8);

        // Une famille de matières ; son shader lit ses propres données en t1. Sans shader, la rue n'en a pas.
        void Family(string name, IComputePipeline? pipeline)
        {
            if (pipeline is not null && !Removed.Contains(name))
            {
                OverList(pipeline);
            }
        }

        // Un calcul sur toute l'image des rayons, par carrés de huit.
        void OverImage(IComputePipeline pipeline, bool single = false)
        {
            cmd.SetComputePipeline(pipeline);
            frame.SetModuleConstants(new Vector4(_raySize.Width, _raySize.Height, lines, 0f));
            cmd.Dispatch(single ? 1 : (_raySize.Width + 7) / 8, single ? 1 : (_raySize.Height + 7) / 8, 1);
        }

        // Un calcul sur une liste, en bandes d'autant de lignes chacune (BandLine dans ville_rays_list.hlsli).
        void OverList(IComputePipeline pipeline)
        {
            var (bands, groups) = ListBands(lines);
            cmd.SetComputePipeline(pipeline);
            for (var band = 0; band < bands; band++)
            {
                frame.SetModuleConstants(new Vector4(_raySize.Width, _raySize.Height, lines, band + (16 * bands)));
                cmd.Dispatch(groups, 1, 1);
                cmd.Flush();
            }
        }
    }

    /// <summary>
    /// Bandes d'un calcul sur une liste de <paramref name="lines"/> lignes au plus, et groupes de chacune : une très grande image en demande
    /// davantage, une commande n'ayant que <see cref="DispatchLines"/> lignes au plus.
    /// </summary>
    internal static (int Bands, int Groups) ListBands(int lines)
    {
        var bands = Math.Max(ShadeBands, (lines + DispatchLines - 1) / DispatchLines);
        return (bands, (((lines + bands - 1) / bands) + 63) / 64);
    }

    /// <summary>Les rayons complets, remis à la place de leur pixel.</summary>
    private void Collect(VilleFrame frame)
    {
        var cmd = frame.Commands;
        cmd.SetRenderTargets([_samples, _sampleLights], null);
        cmd.SetPipeline(_sample.Result);
        frame.SetModuleConstants(new Vector4(_raySize.Width, 0f, 0f, 0f));
        cmd.SetBuffer(0, _shaded);
        cmd.SetTexture(1, _hits);
        cmd.SetTexture(2, _lights);
        cmd.Draw(3);
        Unbind(cmd, 0, 2);
    }

    /// <summary>La réunion : chaque pixel relit les rayons de ses voisins.</summary>
    private void Gather(VilleFrame frame, Vector4 constants)
    {
        var cmd = frame.Commands;
        cmd.SetRenderTargets([_gathered, _gatheredFar], null);
        cmd.SetPipeline(_gather.Result);
        frame.SetModuleConstants(constants);
        cmd.SetTexture(0, frame.Targets.Albedo);
        cmd.SetTexture(1, frame.Targets.Normal);
        cmd.SetTexture(2, _samples);
        cmd.SetTexture(3, _sampleLights);
        cmd.SetTexture(8, frame.Post.Depth);
        frame.Context.DrawFullscreenInBands(ShadeBands);
        cmd.Flush();
        Unbind(cmd, 0, 3);
    }

    private static void Unbind(ICommandList cmd, int first, int last)
    {
        for (var slot = first; slot <= last; slot++)
        {
            cmd.SetTexture(slot, null);
        }
    }

    private void ShowView(VilleFrame frame)
    {
        var cmd = frame.Commands;
        cmd.SetRenderTargets([frame.Post.HdrColor, _viewTarget!], null);
        cmd.SetPipeline(_view!.Result);
        frame.SetModuleConstants();
        Scene.Bind(cmd);
        cmd.SetTexture(1, _hits);
        cmd.SetTexture(8, frame.Post.Depth);
        frame.Context.DrawFullscreenInBands(TraceBands);
        cmd.SetBuffer(0, null);
        Report(frame);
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

        if (View == "touche")
        {
            var kinds = new int[8];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                kinds[(pixels[i] > 127 ? 1 : 0) + (pixels[i + 1] > 127 ? 2 : 0) + (pixels[i + 2] > 127 ? 4 : 0)]++;
            }

            Console.WriteLine($"rayons, t = {frame.Constants.Time:F2} : aucun {Part(kinds[0])}, image {Part(kinds[7])}, ciel {Part(kinds[6])}, sol {Part(kinds[4])}, immeuble {Part(kinds[1])}, mobilier {Part(kinds[2])}, enseigne {Part(kinds[3])}");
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
        string Part(int n) => T("{0} %", $"{100.0 * n / total:F2}");
    }

    public void Dispose()
    {
        _pipelines.FindAll(p => p.IsCompletedSuccessfully).ForEach(p => p.Result.Dispose());
        _computes.FindAll(p => p.IsCompletedSuccessfully).ForEach(p => p.Result.Dispose());
        IDisposable?[] targets = [_labels, _glyphs, _lit, _hits, _lights, _paths, _bounces, _bounceRows, _list, _counts, _shaded, _samples, _sampleLights, _gathered, _gatheredFar, LampMotion, _viewTarget];
        Array.ForEach(targets, t => t?.Dispose());
        _bank?.Dispose();
        Scene.Dispose();
    }
}
