using System.Diagnostics;
using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Reflets du mode normal (passe 6) : des rayons lancés dans la vraie géométrie de la rue, par les unités de calcul ordinaires de la carte,
/// sans unité dédiée. Dans l'ordre, pour chaque rayon d'un pixel : le lancer (<c>ville_rays_trace.hlsl</c>), qui lit la lumière de l'image
/// quand elle montre le point touché ; l'éclairage des autres points, une passe par famille de matières ; le second rebond, là où le
/// rayon a touché une vitre ou le sol mouillé, par les mêmes passes ; et la réunion avec les rayons des voisins. Puis l'historique, qui suit
/// le point reflété, et la pose dans l'image, mouvement compris (<c>ville_rays_resolve.hlsl</c>). Tout dépend du temps et de tirages fixes.
/// </summary>
internal sealed class VilleRayReflections : IDisposable
{
    /// <summary>Niveaux flous de l'image éclairée : un reflet large lit une seule fois, au bon niveau.</summary>
    private const int LitLevels = 8;

    /// <summary>Un shader de plusieurs millisecondes part en bandes : sur une carte dix fois plus lente, Windows la croirait bloquée.</summary>
    private const int TraceBands = 4;
    private const int ShadeBands = 2;

    /// <summary>Tampon des comptes remis à zéro : trois fois seize places (COUNT_START, COUNT_NEXT dans ville_rays_list.hlsli).</summary>
    private static readonly uint[] NoCounts = new uint[48];

    /// <summary>Images d'avant gardées dans l'historique, au plus.</summary>
    private const float HistoryMost = 15f;

    // Réglages d'essai. MAUS_VILLE_RAYONS : rayons par pixel (1, 2 ou 4), hors eau calme et vitres, qui n'en lancent qu'un.
    // MAUS_VILLE_RAYONS_VUE : camera compare les rayons de la caméra à la profondeur dessinée ; boites montre le nombre de noeuds lus (l'image
    // du rapport remplace la scène, et les pourcentages s'écrivent dans la console) ; brut retire l'historique.
    private static readonly int Rays = Environment.GetEnvironmentVariable("MAUS_VILLE_RAYONS")?.Trim() switch { "1" => 1, "4" => 4, _ => 2 };
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_VILLE_RAYONS_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    private static readonly string View = (Environment.GetEnvironmentVariable("MAUS_VILLE_RAYONS_VUE") ?? string.Empty).Trim();

    private readonly VilleMaterialBank _bank;
    private readonly ITexture _labels;
    private readonly ITexture _glyphs;
    private readonly ITexture _lit;
    private readonly RenderSize _raySize;
    private readonly Segment _first;
    private readonly Segment _second;

    /// <summary>Points à éclairer, rangés par sorte : une ligne de seize octets chacun, autant que de pixels, pour les deux rebonds ensemble.</summary>
    private readonly IBuffer _list;

    /// <summary>Nombre et place de chaque sorte dans la liste.</summary>
    private readonly IBuffer _counts;

    /// <summary>Lumière rendue à chaque rayon : quatre octets pour chacun des deux rebonds.</summary>
    private readonly IBuffer _shaded;
    private readonly ITexture _gathered;
    private readonly ITexture _gatheredFar;
    private readonly ITexture[] _history;
    private readonly ITexture[] _historyInfo;
    private readonly List<IPipeline> _pipelines = [];
    private readonly IPipeline _copy;
    private readonly IPipeline _down;
    private readonly IPipeline _trace;
    private readonly IPipeline _bounce;
    private readonly IPipeline _merge;
    private readonly IPipeline _gather;
    private readonly IPipeline _settle;
    private readonly IPipeline _compose;
    private readonly List<IComputePipeline> _computes = [];
    private readonly IComputePipeline _count;
    private readonly IComputePipeline _start;
    private readonly IComputePipeline _sort;
    private readonly IComputePipeline _ground;
    private readonly IComputePipeline _buildings;
    private readonly IComputePipeline _props;
    private readonly IComputePipeline _signs;
    private readonly IComputePipeline? _debris;
    private readonly IPipeline? _view;
    private readonly ITexture? _viewTarget;
    private int _current;
    private bool _historyValid;
    private float _historyTime;

    public VilleRayReflections(VilleLoad load, VilleRayScene scene)
    {
        var device = load.Device;
        var size = load.Targets.Size;
        Scene = scene;
        _bank = VilleMaterialBank.Acquire(load);
        var clock = Stopwatch.StartNew();
        _labels = VilleKitLabels.Create(device, VilleProps.Labels, "Ville : rayons, textes du mobilier");
        _glyphs = VilleSignFont.CreateTexture(device, "Ville : rayons, signes");
        VilleKitStats.Report($"rayons : textes faits en {clock.ElapsedMilliseconds} ms");

        _lit = Target(PixelFormat.Rgba16Float, "image éclairée", LitLevels);

        // Seize petites images de même taille, une par place du tirage : arrondies au-dessus quand l'image n'est pas un multiple de quatre.
        _raySize = new RenderSize((size.Width + 3) / 4 * 4, (size.Height + 3) / 4 * 4);
        _first = new Segment(device, _raySize, "premier rayon");
        _second = new Segment(device, _raySize, "second rebond");
        var pixels = (long)_raySize.Width * _raySize.Height;
        _list = device.CreateBuffer(new BufferDesc(pixels * 16, BufferUsage.Structured | BufferUsage.Storage, 16, "Ville : rayons, points à éclairer"));
        _counts = device.CreateBuffer(new BufferDesc(NoCounts.Length * 4, BufferUsage.Structured | BufferUsage.Storage, 4, "Ville : rayons, comptes"));
        _shaded = device.CreateBuffer(new BufferDesc(pixels * 8, BufferUsage.Structured | BufferUsage.Storage, 4, "Ville : rayons, points éclairés"));
        _gathered = Target(PixelFormat.Rgba16Float, "lumières réunies");
        _gatheredFar = Target(PixelFormat.R16Float, "distances réunies");
        _history = [Target(PixelFormat.Rgba16Float, "historique A"), Target(PixelFormat.Rgba16Float, "historique B")];
        _historyInfo = [Target(PixelFormat.Rg16Float, "historique A, suivi"), Target(PixelFormat.Rg16Float, "historique B, suivi")];

        PixelFormat[] light = [PixelFormat.Rgba16Float];
        PixelFormat[] segment = [PixelFormat.Rgba32Float, PixelFormat.Rgba16Float, PixelFormat.Rgba16Float];
        _copy = Pass("image éclairée", "ville_rays_trace.hlsl", "LitPS", BlendMode.Opaque, light);
        _down = Pass("image éclairée, réduction", "ville_rays_trace.hlsl", "LitDownPS", BlendMode.Opaque, light);
        _trace = Pass("lancer", "ville_rays_trace.hlsl", "TracePS", BlendMode.Opaque, segment);
        _bounce = Pass("second rebond", "ville_rays_trace.hlsl", "BouncePS", BlendMode.Opaque, segment);
        _merge = Pass("second rebond, ajout", "ville_rays_trace.hlsl", "MergePS", BlendMode.Additive, light);
        _count = Compute("ville_rays_sort.hlsl", "CountCS");
        _start = Compute("ville_rays_sort.hlsl", "StartCS");
        _sort = Compute("ville_rays_sort.hlsl", "ListCS");
        _ground = Compute("ville_rays_ground.hlsl", "TouchedCS");
        _buildings = Compute("ville_rays_buildings.hlsl", "TouchedCS");
        _props = Compute("ville_rays_props.hlsl", "TouchedCS");
        _signs = Compute("ville_rays_signs.hlsl", "TouchedCS");
        _debris = scene.HasDebris ? Compute("ville_rays_debris.hlsl", "TouchedCS") : null;
        _gather = Pass("réunion", "ville_rays_resolve.hlsl", "GatherPS", BlendMode.Additive, [PixelFormat.Rgba16Float, PixelFormat.R16Float]);
        _settle = Pass("historique", "ville_rays_resolve.hlsl", "SettlePS", BlendMode.Opaque, [PixelFormat.Rgba16Float, PixelFormat.Rg16Float]);
        _compose = Pass("pose", "ville_rays_resolve.hlsl", "ComposePS", BlendMode.Additive, [PixelFormat.Rgba16Float, PixelFormat.Rg16Float]);
        if (View is "camera" or "boites" or "touche" or "touche2")
        {
            _viewTarget = Target(PixelFormat.Rgba8Unorm, "vue d'essai");
            _view = Pass("vue d'essai", "ville_rays_view.hlsl", View switch { "camera" => "CameraPS", "boites" => "VisitedPS", _ => "KindPS" }, BlendMode.Opaque, [PixelFormat.Rgba16Float, PixelFormat.Rgba8Unorm]);
        }

        ITexture Target(PixelFormat format, string name, int mips = 1) =>
            device.CreateTexture(TextureDesc.Target(size.Width, size.Height, format, "Ville : rayons, " + name, mips));

        IPipeline Pass(string name, string file, string entry, BlendMode blend, PixelFormat[] formats)
        {
            var pipeline = device.CreatePipeline(new GraphicsPipelineDesc(
                "Ville : rayons, " + name, load.Shader("common.hlsli", "FullscreenVS", "vs_5_0"), load.Shader(file, entry, "ps_5_0"),
                [], blend, DepthMode.None, CullMode.None, formats));
            _pipelines.Add(pipeline);
            return pipeline;
        }

        IComputePipeline Compute(string file, string entry)
        {
            var pipeline = device.CreateComputePipeline(load.Shader(file, entry, "cs_5_0"));
            _computes.Add(pipeline);
            return pipeline;
        }
    }

    /// <summary>La rue en triangles, pour qui lance d'autres rayons.</summary>
    public VilleRayScene Scene { get; }

    public void Resolve(VilleFrame frame)
    {
        var cmd = frame.Commands;
        var post = frame.Post;
        var time = frame.Constants.Time;

        // L'historique ne sert que d'une image à la suivante : après un saut du temps, il montrerait un autre endroit.
        var keep = _historyValid && View != "brut" && time > _historyTime && time - _historyTime < 0.25f ? HistoryMost : 0f;
        _historyValid = true;
        _historyTime = time;
        var previous = _current;
        _current = 1 - _current;

        CopyLit(frame);
        cmd.Clear(_gathered, ColorF.Transparent);
        cmd.Clear(_gatheredFar, ColorF.Transparent);
        for (var ray = 0; ray < Rays; ray++)
        {
            var constants = new Vector4(ray, Rays, keep, 0f);
            Trace(frame, _first, null, constants);
            if (Removed.Contains("rebond"))
            {
                cmd.Clear(_second.Hits, ColorF.Transparent);
            }
            else
            {
                Trace(frame, _second, _first, constants);
            }

            Shade(frame);
            Merge(frame);

            if (!Removed.Contains("reunion"))
            {
                Gather(frame, constants);
            }
        }

        // L'historique, puis la pose dans l'image HDR et dans le mouvement.
        cmd.SetRenderTargets([_history[_current], _historyInfo[_current]], null);
        cmd.SetPipeline(_settle);
        frame.SetModuleConstants(new Vector4(0f, Rays, keep, 0f));
        cmd.SetTexture(0, frame.Targets.Albedo);
        cmd.SetTexture(1, frame.Targets.Normal);
        cmd.SetTexture(2, _gathered);
        cmd.SetTexture(3, _gatheredFar);
        cmd.SetTexture(4, _history[previous]);
        cmd.SetTexture(5, _historyInfo[previous]);
        cmd.SetTexture(8, post.Depth);
        cmd.Draw(3);
        Unbind(cmd, 2, 5);

        cmd.SetRenderTargets([post.HdrColor, post.Velocity], null);
        cmd.SetPipeline(_compose);
        cmd.SetTexture(2, _history[_current]);
        cmd.SetTexture(3, _lit);
        cmd.SetTexture(4, _historyInfo[_current]);
        cmd.Draw(3);
        Unbind(cmd, 0, 4);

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
        cmd.SetPipeline(_copy);
        cmd.SetTexture(3, frame.Post.HdrColor);
        cmd.Draw(3);
        for (var mip = 1; mip < _lit.Desc.MipLevels; mip++)
        {
            float width = _lit.Desc.MipWidth(mip - 1);
            float height = _lit.Desc.MipHeight(mip - 1);
            cmd.SetRenderTarget(_lit, null, mip);
            cmd.SetPipeline(_down);
            cmd.SetTexture(3, _lit, mip - 1);
            frame.SetModuleConstants(new Vector4(width, height, 1f / width, 1f / height));
            cmd.Draw(3);
        }

        cmd.SetTexture(3, null);
    }

    /// <summary>Un rayon par pixel : depuis la surface vue par la caméra, ou depuis ce que <paramref name="from"/> a touché.</summary>
    private void Trace(VilleFrame frame, Segment to, Segment? from, Vector4 constants)
    {
        var cmd = frame.Commands;
        cmd.SetRenderTargets([to.Hits, to.Lights, to.Paths], null);
        cmd.SetPipeline(from is null ? _trace : _bounce);
        frame.SetModuleConstants(constants);
        Scene.Bind(cmd);
        cmd.SetTexture(1, frame.Targets.Albedo);
        cmd.SetTexture(2, frame.Targets.Normal);
        cmd.SetTexture(3, _lit);
        cmd.SetTexture(4, from?.Hits);
        cmd.SetTexture(5, from?.Paths);
        cmd.SetTexture(8, frame.Post.Depth);
        DrawInBands(cmd, from is null ? TraceBands : ShadeBands);
        cmd.Flush();
        Unbind(cmd, 1, 5);
    }

    /// <summary>
    /// Les points touchés que l'image ne montre pas, des deux rebonds à la fois : rangés par sorte de matière, puis éclairés sorte par
    /// sorte, chaque famille par son shader. Le nombre de points n'est connu que de la carte : chaque calcul est lancé pour le pire des
    /// cas, et les groupes au bout de la liste s'arrêtent aussitôt.
    /// </summary>
    private void Shade(VilleFrame frame)
    {
        var cmd = frame.Commands;
        var lines = _raySize.Width * _raySize.Height;
        cmd.UpdateBuffer<uint>(_counts, NoCounts);
        frame.SetModuleConstants(new Vector4(_raySize.Width, _raySize.Height, lines, 0f));
        Scene.Bind(cmd);
        cmd.SetTexture(1, _first.Hits);
        cmd.SetTexture(2, _first.Paths);
        cmd.SetTexture(3, _second.Hits);
        cmd.SetTexture(4, _second.Paths);
        cmd.SetStorageBuffer(0, _list);
        cmd.SetStorageBuffer(1, _counts);
        cmd.SetComputePipeline(_count);
        cmd.Dispatch((_raySize.Width + 7) / 8, (_raySize.Height + 7) / 8, 1);
        cmd.SetComputePipeline(_start);
        cmd.Dispatch(1, 1, 1);
        cmd.SetComputePipeline(_sort);
        cmd.Dispatch((_raySize.Width + 7) / 8, (_raySize.Height + 7) / 8, 1);
        Unbind(cmd, 1, 4);

        cmd.SetStorageBuffer(0, _shaded);
        _bank.Bind(cmd);
        cmd.SetBuffer(8, _list);
        Family("sol", _ground, null);
        Family("immeubles", _buildings, null);
        Family("mobilier", _props, _labels);
        Family("enseignes", _signs, _glyphs);
        if (_debris is not null)
        {
            Family("debris", _debris, null);
        }

        cmd.SetStorageBuffer(0, null);
        cmd.SetStorageBuffer(1, null);
        cmd.Flush();
        Unbind(cmd, 1, 8);

        void Family(string name, IComputePipeline pipeline, ITexture? texts)
        {
            if (Removed.Contains(name))
            {
                return;
            }

            // En bandes, comme le dessin plein écran ; les premières portent tout le travail.
            var groups = (lines + 63) / 64;
            cmd.SetComputePipeline(pipeline);
            cmd.SetTexture(1, texts);
            for (var band = 0; band < ShadeBands; band++)
            {
                var from = groups * band / ShadeBands;
                frame.SetModuleConstants(new Vector4(from, lines, 0f, 0f));
                cmd.Dispatch((groups * (band + 1) / ShadeBands) - from, 1, 1);
                cmd.Flush();
            }
        }
    }

    private void Merge(VilleFrame frame)
    {
        var cmd = frame.Commands;
        cmd.SetRenderTarget(_first.Lights);
        cmd.SetPipeline(_merge);
        frame.SetModuleConstants(new Vector4(_raySize.Width, 0f, 0f, 0f));
        cmd.SetTexture(1, _second.Hits);
        cmd.SetTexture(2, _second.Lights);
        cmd.SetBuffer(3, _shaded);
        cmd.SetTexture(4, _first.Hits);
        cmd.SetTexture(5, _first.Paths);
        cmd.Draw(3);
        Unbind(cmd, 1, 5);
    }

    private void Gather(VilleFrame frame, Vector4 constants)
    {
        var cmd = frame.Commands;
        cmd.SetBuffer(0, null);
        cmd.SetRenderTargets([_gathered, _gatheredFar], null);
        cmd.SetPipeline(_gather);
        frame.SetModuleConstants(constants);
        cmd.SetTexture(0, frame.Targets.Albedo);
        cmd.SetTexture(1, frame.Targets.Normal);
        cmd.SetTexture(2, _first.Hits);
        cmd.SetTexture(3, _first.Lights);
        cmd.SetTexture(8, frame.Post.Depth);
        frame.Context.DrawFullscreenInBands(ShadeBands);
        cmd.Flush();
        Unbind(cmd, 0, 3);
    }

    /// <summary>Comme <see cref="SceneContext.DrawFullscreenInBands"/>, à la taille des rayons.</summary>
    private void DrawInBands(ICommandList cmd, int bands)
    {
        for (var i = 0; i < bands; i++)
        {
            cmd.SetScissor(0, _raySize.Height * i / bands, _raySize.Width, _raySize.Height * (i + 1) / bands);
            cmd.Draw(3);
            if (i < bands - 1)
            {
                cmd.Flush();
            }
        }

        cmd.SetScissor(0, 0, _raySize.Width, _raySize.Height);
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
        cmd.SetPipeline(_view!);
        frame.SetModuleConstants();
        Scene.Bind(cmd);
        cmd.SetTexture(1, View == "touche2" ? _second.Hits : _first.Hits);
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

        if (View is "touche" or "touche2")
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
        string Part(int n) => $"{100.0 * n / total:F2} %";
    }

    public void Dispose()
    {
        _pipelines.ForEach(p => p.Dispose());
        _computes.ForEach(p => p.Dispose());
        _list.Dispose();
        _counts.Dispose();
        _shaded.Dispose();
        ITexture?[] textures = [_labels, _glyphs, _lit, _gathered, _gatheredFar, .. _history, .. _historyInfo, _viewTarget];
        Array.ForEach(textures, t => t?.Dispose());
        _first.Dispose();
        _second.Dispose();
        _bank.Dispose();
        Scene.Dispose();
    }

    /// <summary>Ce qu'un lancer rapporte pour chaque pixel : point touché et code, lumière, direction et distance.</summary>
    private sealed class Segment(IGpuDevice device, RenderSize size, string name) : IDisposable
    {
        public ITexture Hits { get; } = Target(device, size, PixelFormat.Rgba32Float, name + ", points");

        public ITexture Lights { get; } = Target(device, size, PixelFormat.Rgba16Float, name + ", lumière");

        public ITexture Paths { get; } = Target(device, size, PixelFormat.Rgba16Float, name + ", trajet");

        private static ITexture Target(IGpuDevice device, RenderSize size, PixelFormat format, string name) =>
            device.CreateTexture(TextureDesc.Target(size.Width, size.Height, format, "Ville : rayons, " + name));

        public void Dispose()
        {
            Hits.Dispose();
            Lights.Dispose();
            Paths.Dispose();
        }
    }
}
