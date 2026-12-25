using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using Maus.Bench.Cpu;
using Maus.Bench.Gpu;
using Maus.Bench.Gpu.D3D11;
using Maus.Bench.Gpu.D3D12;
using Maus.Bench.Render;
using Maus.Bench.Scenes;
using Maus.Bench.Scenes.TrouNoir;
using Maus.Bench.Scenes.Desert;
using Maus.Bench.Scenes.Terre;
using Maus.Bench.Scenes.Montagne;
using Maus.Bench.Scenes.Gouttes;
using Maus.Bench.Scenes.Ville;
using Maus.Core.Workshop.Benchmark;

namespace Maus.Bench;

/// <summary>
/// Point d'entrée du benchmark visuel (MAUS.exe --benchmark, ou maus --benchmark pour les essais) :
///   --api d3d11|d3d12        interface graphique (par défaut : Direct3D 12)
///   --resolution 720p|1080p|1440p|4k   résolution de calcul (par défaut : 1080p)
///   --only gpu|cpu|demo      seulement la carte graphique, le processeur, ou les scènes en démonstration (sans score)
///   --raytracing off         sans le test du lancer de rayons (Direct3D 12, cartes compatibles)
///   --scene ID[,ID]          seulement ces scènes
///   --capture DOSSIER        rendu hors écran de quelques images (--times 5,20,40 ; --size 1920x1080) en PNG
///   --sequence N             avec --capture : N images consécutives à chaque instant, dans le même historique, pour voir le scintillement
///   --card NOM               avec --capture seulement : la carte graphique dont le nom contient NOM (« --card AMD »), au lieu de la plus
///                            performante ; « --card warp » : le rendu logiciel de Windows, sans carte, pour savoir si un défaut vient du pilote
///   --duration-scale X       durées multipliées par X (essais rapides)
///   --result FICHIER         résultats en JSON
///   --output DOSSIER         dossier de sortie créé par le moteur : la passe (report.json) et son image (share.png), rien d'autre
/// Avec les droits administrateur, le benchmark n'écrit rien dans le profil de l'utilisateur : --result, --screenshots et
/// --capture y sont refusés, et sans --output la passe n'est pas gardée (0.8.6).
/// </summary>
public static partial class BenchmarkProgram
{
    /// <summary>E_OUTOFMEMORY (learn.microsoft.com, « Common HRESULT Values ») : Direct3D ou Windows n'a pas pu réserver la mémoire demandée.</summary>
    private const int OutOfMemory = unchecked((int)0x8007000E);

    public static int Run(string[] args)
    {
        _ = SetProcessDpiAwarenessContext(-4);

        // Sur un PC lent, une scène se charge plusieurs secondes sans que la fenêtre réponde : Windows la remplacerait par une copie
        // blanchie, « Ne répond pas ». Seul ce processus est concerné ; Alt+Tab et le Gestionnaire des tâches marchent toujours.
        DisableProcessWindowsGhosting();

        // Une passe dure une douzaine de minutes sans clavier ni souris : l'écran et le PC restent éveillés, jusqu'au bilan (AllowSleep).
        _ = SetThreadExecutionState(0x80000003);
        if (!BenchOptions.TryParse(args, out var options, out var invalid))
        {
            Console.Error.WriteLine(invalid);
            return 2;
        }

        Maus.Core.Localization.Texts.Use(options.Language);
        return Start(options, SceneFiles.Folder, options.CaptureFolder is null ? Pass : Capture);
    }

    /// <summary>Contrôle les fichiers des scènes, puis fait la passe ou les captures ; une panne avant la fin rend un code que l'Atelier explique.</summary>
    /// <param name="sceneFolder"><see cref="SceneFiles.Folder"/> ; un autre dossier seulement dans les tests.</param>
    /// <param name="work"><see cref="Pass"/> ou <see cref="Capture"/> : ni fenêtre ni carte graphique avant elle.</param>
    internal static int Start(BenchOptions options, string sceneFolder, Func<BenchOptions, int> work)
    {
        try
        {
            CheckFiles(options, sceneFolder);
            return work(options);
        }
        catch (Exception ex) when (StartFailureCode(ex) is { } code)
        {
            // Un code de sortie que l'Atelier explique, au lieu d'un plantage muet. MAUS.exe n'a pas de console : la raison va aussi
            // dans le journal.
            Maus.Core.Diagnostics.CrashLog.Write(ex, "démarrage du benchmark");
            Console.Error.WriteLine(ex is SharpGen.Runtime.SharpGenException lost && DeviceLost.IsLoss(lost) ? DeviceLost.From(lost).Message : ex.Message);
            return code;
        }
    }

    /// <summary>La passe, dans sa fenêtre en plein écran.</summary>
    private static int Pass(BenchOptions options)
    {
        BenchmarkReport report;
        int exitCode;
        using (var runner = new BenchmarkRunner(options))
        {
            report = runner.Run();
            exitCode = ExitCode(runner.StoppedForSafety, runner.DeviceWasLost, runner.Interrupted, report.Error, runner.MemoryWasFull);
        }

        if (options.ResultFile is { } file)
        {
            File.WriteAllText(file, BenchmarkHistoryStore.Serialize(report));
        }

        return exitCode;
    }

    /// <summary>
    /// Code de sortie d'une panne avant la passe : 3 = carte perdue, 7 = aucune carte graphique utilisable, 8 = image des
    /// scènes absente, illisible ou abîmée, 9 = mémoire pleine, 4 = autre refus de Direct3D ou de Windows ; <c>null</c> : une erreur du
    /// programme, laissée à Windows.
    /// </summary>
    internal static int? StartFailureCode(Exception exception) => exception switch
    {
        DeviceLostException => 3,
        SharpGen.Runtime.SharpGenException ex when DeviceLost.IsLoss(ex) => 3,
        NoGraphicsCardException => BenchmarkOutcome.NoGraphicsCard,
        SceneFileException => BenchmarkOutcome.MissingFiles,
        _ when IsMemoryFull(exception) => BenchmarkOutcome.MemoryFull,
        SharpGen.Runtime.SharpGenException or InvalidOperationException or IOException or UnauthorizedAccessException => 4,
        _ => null,
    };

    /// <summary>
    /// Code de sortie d'une passe : 5 = arrêt de sécurité (chaleur, ou température qui n'est plus lue), 3 = carte perdue, et elle
    /// seule, 6 = mesure interrompue (PC mis en veille, par exemple), 9 = mémoire pleine, 4 = toute autre panne (la raison est dans
    /// la passe), 0 = passe finie ou arrêtée par Échap.
    /// </summary>
    internal static int ExitCode(bool stoppedForSafety, bool deviceLost, bool interrupted, string? error, bool memoryFull = false) =>
        stoppedForSafety ? 5
        : deviceLost ? 3
        : interrupted ? BenchmarkOutcome.Interrupted
        : memoryFull ? BenchmarkOutcome.MemoryFull
        : error is null ? 0 : 4;

    /// <summary>
    /// La raison d'une panne ordinaire, gardée avec la passe et montrée par la page Benchmark : une phrase traduite, sans message
    /// technique ni chemin (le détail est dans le journal des plantages). Un calcul fait sur plusieurs cœurs (test du processeur,
    /// surtout) rend ses erreurs groupées : la première compte, et Direct3D n'est cité que si l'erreur est la sienne.
    /// Une mémoire pleine se dit pareil, qu'elle vienne de .NET, de Direct3D ou du lecteur d'images de Windows.
    /// </summary>
    internal static string FailureText(Exception exception)
    {
        var first = First(exception);
        return first switch
        {
            _ when IsMemoryFull(exception) => BenchmarkTexts.MemoryFull,
            InvalidOperationException when exception is AggregateException =>
                Maus.Core.Localization.Texts.T("Un calcul du benchmark s'est arrêté sur une erreur. Que faire : relancez le benchmark ; si cela continue, réinstallez MAUS."),
            // Une image des scènes illisible arrive aussi par là : d'où la réinstallation.
            SharpGen.Runtime.SharpGenException or InvalidOperationException =>
                Maus.Core.Localization.Texts.T("Direct3D ou Windows a refusé une opération. Que faire : essayez l'autre version de DirectX (11 ou 12) ou une résolution plus basse ; si cela continue, réinstallez MAUS."),
            _ => Maus.Core.Diagnostics.ErrorText.For(first),
        };
    }

    /// <summary>La mémoire a manqué, que l'erreur vienne de .NET, de Direct3D ou du lecteur d'images de Windows.</summary>
    internal static bool IsMemoryFull(Exception exception) =>
        First(exception) is OutOfMemoryException or SharpGen.Runtime.SharpGenException { ResultCode.Code: OutOfMemory };

    /// <summary>La première des erreurs groupées d'un calcul fait sur plusieurs cœurs ; sinon, l'erreur elle-même.</summary>
    private static Exception First(Exception exception) =>
        (exception as AggregateException)?.Flatten().InnerExceptions.FirstOrDefault() ?? exception;

    /// <summary>
    /// Toutes les scènes du programme : celles des deux suites (<see cref="BenchmarkSuite"/>), et celles qui ne viennent que si on les
    /// demande par leur nom (--scene) : une scène sortie d'une suite, le trou noir, le désert et les gouttes d'eau.
    /// </summary>
    private static readonly (string Id, Func<BenchScene> Create)[] AllScenes =
    [
        ("ring", () => new RingScene()),
        ("battle", () => new BattleScene()),
        ("galaxy", () => new GalaxyScene()),
        ("materials", () => new MaterialsScene()),
        ("fractal", () => new FractalScene()),
        (VilleScene.SceneId, () => new VilleScene()),
        (TerreScene.SceneId, () => new TerreScene()),
        (MontagneScene.SceneId, () => new MontagneScene()),
        ("raytracing", () => new MirrorHallScene()),
        (TrouNoirScene.SceneId, () => new TrouNoirScene()),
        (DesertScene.SceneId, () => new DesertScene()),
        (GouttesScene.SceneId, () => new GouttesScene()),
    ];

    /// <summary>Les scènes demandées par leur nom ; sans nom, les scènes notées de la suite en service, dans son ordre.</summary>
    internal static IReadOnlyList<BenchScene> CreateScenes(IReadOnlyCollection<string> only) => only.Count == 0
        ? ScenesOf(BenchmarkSuite.Current.Scored)
        : [.. AllScenes.Where(s => only.Contains(s.Id)).Select(s => s.Create())];

    /// <summary>Les scènes de la passe demandée, avant de savoir si la carte gère le lancer de rayons.</summary>
    internal static IReadOnlyList<BenchScene> ScenesFor(BenchOptions options) => options.Only == "cpu" ? []
        : options.Demonstration ? ScenesOf(BenchmarkSuite.Current.Demonstrations)
        : CreateScenes(options.Scenes);

    /// <summary>Avant la première image : les fichiers des scènes demandées sont tous là et entiers, sinon rien ne commence.</summary>
    /// <exception cref="SceneFileException">Un fichier est absent, illisible ou abîmé.</exception>
    private static void CheckFiles(BenchOptions options, string sceneFolder)
    {
        foreach (var scene in options.CaptureFolder is null ? ScenesFor(options) : CreateScenes(options.Scenes))
        {
            using (scene)
            {
                SceneFiles.Check(sceneFolder, scene.Files);
            }
        }
    }

    /// <summary>Les scènes de ces fiches, dans leur ordre ; les calculs du processeur sont faits à part (<see cref="CreateCpuTests"/>).</summary>
    internal static IReadOnlyList<BenchScene> ScenesOf(IEnumerable<BenchmarkItem> items) =>
        [.. items.Where(i => i.Device != "cpu").Select(i => AllScenes.First(s => s.Id == i.Id).Create())];

    internal static IReadOnlyList<CpuBenchTest> CreateCpuTests(IReadOnlyCollection<string> only)
    {
        CpuBenchTest[] all = [new PathTracerTest(singleCore: false), new PathTracerTest(singleCore: true), new MandelbrotTest()];
        return only.Count == 0 ? all : all.Where(t => only.Contains(t.Id)).ToArray();
    }

    /// <param name="card">Carte voulue (<see cref="GpuAdapters.Choose"/>) ; par défaut, la plus performante.</param>
    internal static IGpuDevice CreateDevice(GpuApi api, nint window, int width, int height, string? card = null) => api switch
    {
        GpuApi.Direct3D11 => new D3D11GpuDevice(window, width, height, card),
        _ => new D3D12GpuDevice(window, width, height, card),
    };

    /// <summary>Rendu hors écran de quelques instants de chaque scène (contrôle visuel, sans fenêtre).</summary>
    private static int Capture(BenchOptions options)
    {
        using var device = CreateDevice(options.Api, 0, options.OutputWidth, options.OutputHeight, options.Card);
        Console.WriteLine($"{device.Api} : {device.AdapterName} ({device.DedicatedVideoMemory / (1024 * 1024)} Mo)");
        var shaders = new ShaderLibrary();
        using var post = new PostProcess(device, shaders, options.RenderSize);
        var context = new SceneContext(device, shaders, post) { Light = options.Light };
        var builder = new FrameBuilder();
        foreach (var scene in CreateScenes(options.Scenes))
        {
            using (scene)
            {
                var watch = Stopwatch.StartNew();
                device.BeginFrame();
                scene.Load(context);
                device.Present();
                device.WaitIdle();
                Console.WriteLine($"{scene.Id} : chargée en {watch.Elapsed.TotalSeconds:0.0} s");
                foreach (var time in options.Times)
                {
                    post.ResetHistory();
                    builder.Reset();
                    const int warmup = 16;
                    var gpu = new List<double>();
                    for (var k = 0; k < warmup; k++)
                    {
                        var t = Math.Max(0, time - ((warmup - 1 - k) / 60.0));
                        var frameWatch = Stopwatch.StartNew();
                        RenderFrame(device, context, post, builder, scene, t, options.CameraOverride);
                        if (k < warmup - 1)
                        {
                            device.Present();
                            device.WaitIdle();
                            gpu.Add(frameWatch.Elapsed.TotalMilliseconds);
                        }
                    }

                    var median = gpu.Skip(4).Order().ElementAt((gpu.Count - 4) / 2);
                    for (var image = 0; image < options.Sequence; image++)
                    {
                        if (image > 0)
                        {
                            RenderFrame(device, context, post, builder, scene, time + (image / 60.0), options.CameraOverride);
                        }

                        var pixels = device.CaptureBackBuffer(out var w, out var h);
                        device.Present();
                        device.WaitIdle();
                        var suffix = options.Sequence > 1 ? $"-{image:000}" : string.Empty;
                        var file = Path.Combine(options.CaptureFolder!, $"{scene.Id}-{device.Api}-{time:000}{suffix}.png");
                        ImageFile.SavePng(file, pixels, w, h);
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  t = {time} s : {file} ({median:0.0} ms par image, attente comprise)"));
                    }
                }
            }
        }

        return 0;
    }

    internal static void RenderFrame(IGpuDevice device, SceneContext context, PostProcess post, FrameBuilder builder, BenchScene scene, double time, CameraPose? cameraOverride = null, float fade = 0f, ITexture? snapshot = null)
    {
        var state = scene.Evaluate(time);
        if (fade > 0f)
        {
            state = state with { Grade = state.Grade with { Fade = MathF.Max(state.Grade.Fade, fade) } };
        }

        if (cameraOverride is { } camera)
        {
            state = state with { Camera = camera };
        }

        device.BeginFrame();
        var frame = builder.Build(state, context.Size, time);
        context.Frame = frame;
        var cmd = device.Commands;
        cmd.SetConstants(0, frame);
        scene.Render(context);
        cmd.SetConstants(0, frame);
        post.Run(cmd, state.Grade, state.Temporal, scene.HasOverlay ? target => scene.RenderOverlay(context, target) : null, snapshot);
    }

    /// <summary>Mesures finies : l'écran et la veille suivent de nouveau les réglages de Windows. À appeler sur le fil de <see cref="Run"/>.</summary>
    internal static void AllowSleep() => _ = SetThreadExecutionState(0x80000000);

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessDpiAwarenessContext(nint value);

    [LibraryImport("user32.dll")]
    private static partial void DisableProcessWindowsGhosting();
}

/// <summary>Options de la ligne de commande du benchmark.</summary>
internal sealed record BenchOptions
{
    public GpuApi Api { get; init; } = GpuApi.Direct3D12;

    public IReadOnlyCollection<string> Scenes { get; init; } = [];

    public string? CaptureFolder { get; init; }

    public IReadOnlyList<double> Times { get; init; } = [10];

    /// <summary>Images consécutives capturées à chaque instant (1/60 s d'écart, même historique), au moins une.</summary>
    public int Sequence { get; init; } = 1;

    /// <summary>Carte graphique des captures, par une partie de son nom, ou « warp » ; <c>null</c> pour la plus performante.</summary>
    public string? Card { get; init; }

    public int OutputWidth { get; init; } = 1920;

    public int OutputHeight { get; init; } = 1080;

    /// <summary>Résolution de calcul des scènes : 1080p par défaut (recommandé), 720p léger, 1440p ou 4K au choix.</summary>
    public RenderSize RenderSize { get; init; } = new(1920, 1080);

    /// <summary>Mode léger : 720p et scènes allégées (cartes intégrées, petits portables).</summary>
    public bool Light => RenderSize.Height < 1080;

    public double DurationScale { get; init; } = 1;

    public string? ResultFile { get; init; }

    public string? Language { get; init; }

    /// <summary>« gpu » : seulement les scènes de la carte graphique ; « cpu » : seulement les tests du processeur ; « demo » : <see cref="Demonstration"/>.</summary>
    public string? Only { get; init; }

    /// <summary>Les scènes de la suite qui se regardent sans score : aucun résultat, donc ni bilan, ni historique, ni image à partager.</summary>
    public bool Demonstration => Only == BenchmarkSuite.DemonstrationScope;

    /// <summary>Bilan fermé tout seul après 4 secondes (essais automatiques).</summary>
    public bool AutoClose { get; init; }

    /// <summary>Test du lancer de rayons (Direct3D 12, cartes compatibles, score à part) : oui, sauf avec « --raytracing off ».</summary>
    public bool RayTracing { get; init; } = true;

    /// <summary>Passe d'essai (accélérée, fermée automatiquement ou en démonstration) : rien n'est gardé dans l'historique de l'utilisateur.</summary>
    public bool IsTrial => DurationScale < 1 || AutoClose || Scenes.Count > 0 || Demonstration;

    /// <summary>Dossier des captures de contrôle prises pendant une vraie passe (une par test et le bilan).</summary>
    public string? ScreenshotFolder { get; init; }

    /// <summary>Caméra imposée (repérages pour les captures) : x,y,z,cibleX,cibleY,cibleZ[,champ].</summary>
    public CameraPose? CameraOverride { get; init; }

    /// <summary>
    /// Dossier de sortie créé par le moteur (<see cref="BenchmarkOutput"/>) : la passe et son image y vont, et nulle part ailleurs.
    /// </summary>
    public string? OutputFolder { get; init; }

    /// <summary>Lit les options ; une option mal écrite (nombre, taille, caméra) rend faux et la raison, jamais un plantage.</summary>
    public static bool TryParse(string[] args, [NotNullWhen(true)] out BenchOptions? options, out string? error) =>
        TryParse(args, Environment.IsPrivilegedProcess, out options, out error);

    /// <param name="elevated">Droits administrateur du processus, injectés pour les tests.</param>
    internal static bool TryParse(string[] args, bool elevated, [NotNullWhen(true)] out BenchOptions? options, out string? error)
    {
        BenchOptions parsed;
        try
        {
            parsed = Parse(args);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or IndexOutOfRangeException)
        {
            options = null;
            error = ex.Message;
            return false;
        }

        if (parsed.Refusal(args.Contains("--output", StringComparer.OrdinalIgnoreCase), elevated) is { } refusal)
        {
            options = null;
            error = refusal;
            return false;
        }

        options = parsed;
        error = null;
        return true;
    }

    /// <summary>
    /// Dossier de sortie mal formé, ou écriture demandée ailleurs que dans ce dossier alors qu'il est donné ou que le processus a
    /// les droits administrateur : aucun processus élevé n'écrit dans le profil de l'utilisateur.
    /// </summary>
    private string? Refusal(bool output, bool elevated)
    {
        if (output && !BenchmarkOutput.IsValidFolder(OutputFolder))
        {
            return Maus.Core.Localization.Texts.T("Dossier de sortie du benchmark refusé : seul un dossier créé par MAUS sous {0} est accepté.", BenchmarkOutput.Root);
        }

        if ((output || elevated) && (ResultFile is not null || ScreenshotFolder is not null || CaptureFolder is not null))
        {
            return Maus.Core.Localization.Texts.T("Avec les droits administrateur ou un dossier de sortie, le benchmark n'écrit nulle part ailleurs : --result, --screenshots et --capture sont refusés.");
        }

        // Une passe mesurée se fait toujours sur la carte la plus performante : son score ne se comparerait pas.
        if (Card is not null && (string.IsNullOrWhiteSpace(Card) || Card.StartsWith("--", StringComparison.Ordinal) || CaptureFolder is null))
        {
            return Maus.Core.Localization.Texts.T("L'option --card demande le nom d'une carte graphique et ne sert qu'avec --capture.");
        }

        return null;
    }

    private static BenchOptions Parse(string[] args)
    {
        string? Value(string flag)
        {
            var i = Array.FindIndex(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        var options = new BenchOptions();
        if (Value("--api") is { } api)
        {
            options = options with { Api = api.Contains("11", StringComparison.Ordinal) ? GpuApi.Direct3D11 : GpuApi.Direct3D12 };
        }

        if (Value("--scene") is { } scenes)
        {
            options = options with { Scenes = scenes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase) };
        }

        if (Value("--capture") is { } capture)
        {
            options = options with { CaptureFolder = capture };
        }

        if (Value("--times") is { } times)
        {
            options = options with { Times = times.Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray() };
        }

        if (Value("--sequence") is { } sequence)
        {
            options = options with { Sequence = Math.Max(1, int.Parse(sequence, CultureInfo.InvariantCulture)) };
        }

        if (args.Contains("--card", StringComparer.OrdinalIgnoreCase))
        {
            options = options with { Card = Value("--card") ?? string.Empty };
        }

        if (Value("--size") is { } size && size.Split('x') is [var w, var h])
        {
            options = options with { OutputWidth = int.Parse(w, CultureInfo.InvariantCulture), OutputHeight = int.Parse(h, CultureInfo.InvariantCulture) };
        }

        if (Value("--resolution") is { } resolution)
        {
            options = options with
            {
                RenderSize = resolution.ToLowerInvariant() switch
                {
                    "720p" => new RenderSize(1280, 720),
                    "1440p" => new RenderSize(2560, 1440),
                    "4k" or "2160p" => new RenderSize(3840, 2160),
                    _ => new RenderSize(1920, 1080),
                },
            };
        }

        if (Value("--duration-scale") is { } scale)
        {
            options = options with { DurationScale = double.Parse(scale, CultureInfo.InvariantCulture) };
        }

        if (Value("--camera") is { } camera)
        {
            var v = camera.Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            options = options with
            {
                CameraOverride = new CameraPose(new System.Numerics.Vector3(v[0], v[1], v[2]), new System.Numerics.Vector3(v[3], v[4], v[5]), v.Length > 6 ? v[6] : 60f),
            };
        }

        return options with
        {
            ResultFile = Value("--result"),
            OutputFolder = Value("--output"),
            Language = Value("--lang"),
            ScreenshotFolder = Value("--screenshots"),
            Only = Value("--only")?.ToLowerInvariant(),
            AutoClose = args.Contains("--auto-close", StringComparer.OrdinalIgnoreCase),
            RayTracing = !string.Equals(Value("--raytracing"), "off", StringComparison.OrdinalIgnoreCase),
        };
    }
}
