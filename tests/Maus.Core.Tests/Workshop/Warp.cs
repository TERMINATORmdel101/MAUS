using Maus.Bench;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Rendu logiciel de Windows (WARP) : il exécute les vrais shaders et les deux moteurs Direct3D sur le processeur, sans toucher à la
/// carte graphique (learn.microsoft.com, « Windows Advanced Rasterization Platform (WARP) Guide »). En petites tailles seulement.
/// </summary>
internal static class Warp
{
    /// <summary>Largement au-dessus d'un essai normal, qui dure une seconde ou deux.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    private static readonly Lazy<string?> s_missing = new(FindMissing);

    /// <summary>Pourquoi ce Windows n'a pas de rendu logiciel, ou <c>null</c> s'il en a un. Ne passe pas par les moteurs du benchmark : une panne chez eux est un échec, jamais une excuse.</summary>
    public static string? Missing => s_missing.Value;

    /// <summary>Un moteur du benchmark sur le rendu logiciel, hors écran.</summary>
    public static IGpuDevice Device(GpuApi api, int width, int height) => BenchmarkProgram.CreateDevice(api, 0, width, height, GpuAdapters.Warp);

    /// <summary>Un essai sur son propre fil : s'il attend une réponse qui n'arrive pas, il échoue au lieu de bloquer toute la série.</summary>
    public static void Run(Action test, TimeSpan? limit = null)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception ex)
            {
                failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Rendu logiciel",
        };
        thread.Start();
        Assert.True(thread.Join(limit ?? Limit), "Le rendu logiciel de Windows n'a pas fini dans le temps prévu : chercher ce que l'essai attend.");
        failure?.Throw();
    }

    /// <summary>Dessine « CheckPS » en plein cadre par Direct3D 11 et rend l'image (RVBA, 8 bits).</summary>
    /// <param name="source">Code HLSL, includes résolus, avec « FullscreenVS » et « CheckPS ».</param>
    /// <param name="constants">Constantes du registre b0, si le shader en lit.</param>
    public static byte[] Draw(string source, int width, int height, FrameConstants? constants = null)
    {
        byte[] pixels = [];
        Run(() =>
        {
            var vs = Compile(source, "FullscreenVS", "vs_5_0");
            var ps = Compile(source, "CheckPS", "ps_5_0");
            using var device = Device(GpuApi.Direct3D11, width, height);
            using var pipeline = device.CreatePipeline(PostProcess.Fullscreen("Essai", vs, ps, PixelFormat.Rgba8Unorm, BlendMode.Opaque));
            device.BeginFrame();
            var cmd = device.Commands;
            cmd.SetRenderTarget(device.BackBuffer);
            cmd.SetPipeline(pipeline);
            if (constants is { } values)
            {
                cmd.SetConstants(0, values);
            }

            cmd.Draw(3);
            pixels = device.ReadTexture(device.BackBuffer);
            device.Present();
            device.WaitIdle();
        });
        Assert.Equal(width * height * 4, pixels.Length);
        return pixels;
    }

    public static ShaderCode Compile(string source, string entry, string profile) =>
        new(entry, Compiler.Compile(source, entry, "test", profile, ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor).ToArray());

    private static string? FindMissing()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "Le rendu logiciel de Direct3D n'existe que sous Windows.";
        }

        try
        {
            using var factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(false);
            using var adapter = factory.EnumWarpAdapter<IDXGIAdapter1>();
            D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None, [FeatureLevel.Level_11_0], out ID3D11Device? device11, out ID3D11DeviceContext? context).CheckError();
            context?.Dispose();
            device11?.Dispose();
            D3D12.D3D12CreateDevice(adapter, FeatureLevel.Level_11_0, out ID3D12Device? device12).CheckError();
            device12?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is SharpGenException or DllNotFoundException or EntryPointNotFoundException)
        {
            return "Ce Windows n'a pas de rendu logiciel Direct3D 11 et 12 (WARP) : " + ex.Message;
        }
    }
}

/// <summary>Essai sur le rendu logiciel : laissé de côté, avec la raison, seulement si ce Windows n'en a pas.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class WarpFactAttribute : FactAttribute
{
    public WarpFactAttribute() => Skip = Warp.Missing;
}

/// <inheritdoc cref="WarpFactAttribute"/>
[AttributeUsage(AttributeTargets.Method)]
public sealed class WarpTheoryAttribute : TheoryAttribute
{
    public WarpTheoryAttribute() => Skip = Warp.Missing;
}

/// <summary>Collection jouée sans aucun autre test en parallèle : le rendu logiciel prend tous les cœurs.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class WarpAlone
{
    public const string Name = "Rendu logiciel de Windows, seul";
}
