using Maus.Bench.Gpu;
using Maus.Bench.Gpu.D3D12;
using Maus.Bench.Render;
using SharpGen.Runtime;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Les pipelines de Direct3D 12 se préparent à côté pendant le chargement d'une scène : ce que voit la scène ne change pas, ni les erreurs, ni la
/// fermeture. Avec le vrai Direct3D, sur le rendu logiciel de Windows ; l'ordre et les limites sont dans <see cref="PipelineBuildsTests"/>.
/// </summary>
[Collection(WarpAlone.Name)]
public class GpuPipelineTests
{
    private const int Side = 16;

    private const string Shader = """
        float4 FullscreenVS(uint id : SV_VertexID) : SV_Position
        {
            return float4(float2((id << 1) & 2, id & 2) * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
        }

        float4 CheckPS() : SV_Target
        {
            return float4(1.0, 0.0, 1.0, 1.0);
        }
        """;

    /// <summary>Un programme que le pilote refuse.</summary>
    private static ShaderCode Damaged { get; } = new("Programme abîmé", new byte[64]);

    /// <summary>À l'ouverture du benchmark, l'erreur sort de la demande elle-même ; pendant un chargement, à la fin, avec le nom et le même code.</summary>
    [WarpFact]
    public void A_pipeline_refused_during_a_loading_is_named_when_the_loading_ends() => Warp.Run(() =>
    {
        using var device = Warp.Device(GpuApi.Direct3D12, Side, Side);
        var immediate = Assert.Throws<SharpGenException>(() => device.CreateComputePipeline(Damaged));
        device.WaitIdle();
        device.BeginFrame();
        using var good = device.CreatePipeline(Magenta());
        using var bad = device.CreateComputePipeline(Damaged);
        device.Present();

        var error = Assert.Throws<SharpGenException>(device.WaitIdle);

        Assert.Contains("pipeline « Programme abîmé »", error.Message, StringComparison.Ordinal);
        Assert.Equal(immediate.Message, error.Message);
        Assert.Equal(immediate.ResultCode, error.ResultCode);

        // Dite une fois ; la carte, elle, marche toujours.
        device.WaitIdle();
        AssertMagenta(device, good);
    });

    /// <summary>Le benchmark attend la carte même quand un chargement échoue : la cause ne doit pas être remplacée par une erreur qui en découle.</summary>
    [WarpFact]
    public void A_loading_that_fails_keeps_its_own_error() => Warp.Run(() =>
    {
        using var device = Warp.Device(GpuApi.Direct3D12, Side, Side);
        Assert.Equal("fichier manquant", Assert.Throws<InvalidOperationException>(Load).Message);

        void Load()
        {
            device.BeginFrame();
            try
            {
                device.CreateComputePipeline(Damaged);
                throw new InvalidOperationException("fichier manquant");
            }
            finally
            {
                device.WaitIdle();
            }
        }
    });

    [WarpFact]
    public void A_pipeline_used_before_it_is_ready_draws_all_the_same() => Warp.Run(() =>
    {
        using var device = Warp.Device(GpuApi.Direct3D12, Side, Side);
        for (var round = 0; round < 10; round++)
        {
            device.BeginFrame();
            var others = AskMany(device, 8);
            using var pipeline = device.CreatePipeline(Magenta());
            Draw(device, pipeline);
            others.ForEach(other => other.Dispose());
        }
    });

    /// <summary>Une scène quittée en plein chargement, puis la carte fermée, sans avoir rien attendu : ni plantage, ni erreur, ni attente sans fin.</summary>
    [WarpFact]
    public void A_card_closed_in_the_middle_of_a_loading_closes_cleanly() => Warp.Run(() =>
    {
        for (var round = 0; round < 6; round++)
        {
            using var device = Warp.Device(GpuApi.Direct3D12, Side, Side);
            device.BeginFrame();
            var asked = AskMany(device, 24);
            if (round % 3 > 0)
            {
                // Une scène libère ce qu'elle a demandé, prêt ou non ; une scène en panne n'en libère parfois qu'une partie.
                asked.Skip(round % 3 == 1 ? 0 : 7).ToList().ForEach(pipeline => pipeline.Dispose());
            }
        }
    });

    /// <summary>Tant qu'une préparation n'est pas finie, un fil du pilote se sert de la carte : elle ne se ferme qu'après.</summary>
    [WarpFact]
    public void A_card_is_never_closed_under_a_preparation() => Warp.Run(() =>
    {
        var device = (D3D12GpuDevice)Warp.Device(GpuApi.Direct3D12, Side, Side);
        using var started = new ManualResetEventSlim();
        var ended = false;
        device.BeginFrame();
        device.Prepare("Long", 1, () =>
        {
            started.Set();
            Thread.Sleep(300);
            Volatile.Write(ref ended, true);
            throw new SharpGenException(Result.Fail);
        });
        Assert.True(started.Wait(TimeSpan.FromSeconds(30)));

        device.Dispose();

        Assert.True(Volatile.Read(ref ended));
    });

    /// <summary>
    /// Une carte perdue pendant une préparation se reconnaît comme partout ailleurs, pour que le benchmark dise la bonne phrase. Le code est donné à la
    /// main : retirer vraiment la carte logicielle la retirerait aussi aux essais suivants, Direct3D 12 n'en garde qu'une par programme.
    /// </summary>
    [WarpFact]
    public void A_card_lost_while_preparing_is_recognized() => Warp.Run(() =>
    {
        using var device = (D3D12GpuDevice)Warp.Device(GpuApi.Direct3D12, Side, Side);
        device.BeginFrame();
        device.Prepare("Perdu", 1, () => throw new SharpGenException(new Result(unchecked((int)0x887A0005))));
        device.Present();

        Assert.True(DeviceLost.IsLoss(Assert.Throws<SharpGenException>(device.WaitIdle)));
    });

    /// <summary>De vrais programmes du benchmark, assez longs à préparer pour que certains le soient encore à la ligne suivante.</summary>
    private static List<IComputePipeline> AskMany(IGpuDevice device, int count)
    {
        var shaders = new ShaderLibrary();
        return [.. ShaderManifest.All.Where(shader => shader.Profile == "cs_5_0").Take(count)
            .Select(shader => device.CreateComputePipeline(shaders.Get(shader.File, shader.Entry, shader.Profile, shader.Defines)))];
    }

    private static GraphicsPipelineDesc Magenta() =>
        PostProcess.Fullscreen("Magenta", Warp.Compile(Shader, "FullscreenVS", "vs_5_0"), Warp.Compile(Shader, "CheckPS", "ps_5_0"), PixelFormat.Rgba8Unorm, BlendMode.Opaque);

    private static void AssertMagenta(IGpuDevice device, IPipeline pipeline)
    {
        device.BeginFrame();
        Draw(device, pipeline);
    }

    /// <summary>Finit l'image commencée avec ce pipeline, et vérifie ce qu'il a dessiné.</summary>
    private static void Draw(IGpuDevice device, IPipeline pipeline)
    {
        var cmd = device.Commands;
        cmd.Clear(device.BackBuffer, ColorF.Black);
        cmd.SetRenderTarget(device.BackBuffer);
        cmd.SetPipeline(pipeline);
        cmd.Draw(3);
        var pixels = device.ReadTexture(device.BackBuffer);
        device.Present();
        device.WaitIdle();

        Assert.Equal(Side * Side * 4, pixels.Length);
        Assert.All(pixels.Chunk(4), pixel => Assert.Equal<byte>([255, 0, 255, 255], pixel));
    }
}
