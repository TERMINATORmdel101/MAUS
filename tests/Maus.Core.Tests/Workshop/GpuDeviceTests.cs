using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.Bench;
using Maus.Bench.Gpu;
using Maus.Bench.Gpu.D3D11;
using Maus.Bench.Gpu.D3D12;
using Maus.Bench.Render;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Vortice.DXGI;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Les deux moteurs Direct3D du benchmark, sur le rendu logiciel de Windows : chaque essai attend les mêmes pixels, à l'unité près, en
/// Direct3D 11 et en Direct3D 12. Trois images de suite : Direct3D 12 en prépare deux d'avance et réemploie ensuite leur mémoire.
/// </summary>
[Collection(WarpAlone.Name)]
public class GpuDeviceTests
{
    /// <summary>Largeur dont les lignes (80 octets) ne tombent pas sur les 256 octets qu'aligne Direct3D 12 : une copie de travers se voit.</summary>
    private const int Width = 20;
    private const int Height = 8;
    private const int Frames = 3;

    private const string FullscreenVS = """
        float4 FullscreenVS(uint id : SV_VertexID) : SV_Position
        {
            return float4(float2((id << 1) & 2, id & 2) * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
        }

        """;

    /// <summary>Les huit premières colonnes montrent le niveau 0 de la texture, les suivantes son niveau 1, agrandi deux fois.</summary>
    private const string TextureShader = FullscreenVS + """
        Texture2D<float4> Picture : register(t0);

        float4 CheckPS(float4 position : SV_Position) : SV_Target
        {
            int2 at = (int2)position.xy;
            return at.x < 8 ? Picture.Load(int3(at, 0)) : Picture.Load(int3((at.x - 8) / 2 % 4, at.y / 2, 1));
        }
        """;

    /// <summary>Deux calculs sur le même tampon : le second relit ce que le premier a écrit. Le dessin lit ensuite le résultat.</summary>
    private const string ComputeShader = FullscreenVS + """
        cbuffer Settings : register(b0)
        {
            uint Start;
            uint Columns;
            uint2 Unused;
        };

        RWStructuredBuffer<uint> Output : register(u0);
        StructuredBuffer<uint> Input : register(t0);

        [numthreads(16, 1, 1)]
        void FillCS(uint3 id : SV_DispatchThreadID)
        {
            Output[id.x] = Start + id.x;
        }

        [numthreads(16, 1, 1)]
        void DoubleCS(uint3 id : SV_DispatchThreadID)
        {
            Output[id.x] = Output[id.x] * 2;
        }

        float4 CheckPS(float4 position : SV_Position) : SV_Target
        {
            uint value = Input[(uint)position.y * Columns + (uint)position.x];
            return float4((value & 255) / 255.0, (value >> 8) / 255.0, 0.0, 1.0);
        }
        """;

    /// <summary>Un triangle qui couvre tout, par un tampon de sommets, avec sa couleur en constante.</summary>
    private const string VertexShader = """
        cbuffer Settings : register(b0)
        {
            float4 Color;
        };

        float4 CornerVS(float2 corner : CORNER) : SV_Position
        {
            return float4(corner, 0.0, 1.0);
        }

        float4 CheckPS() : SV_Target
        {
            return Color;
        }
        """;

    private static readonly Vector2[] Corners = [new(-1f, 1f), new(3f, 1f), new(-1f, -3f)];

    [WarpTheory]
    [InlineData(GpuApi.Direct3D11)]
    [InlineData(GpuApi.Direct3D12)]
    public void A_cleared_image_is_read_back_with_its_color(GpuApi api) => Warp.Run(() =>
    {
        using var device = Warp.Device(api, Width, Height);
        Assert.Equal(api, device.Api);
        for (var frame = 1; frame <= Frames; frame++)
        {
            device.BeginFrame();
            device.Commands.Clear(device.BackBuffer, new ColorF(1f, 0f, 51 * frame / 255f, 1f));
            var pixels = device.CaptureBackBuffer(out var width, out var height);
            device.Present();

            Assert.Equal((Width, Height), (width, height));
            AssertPixels(pixels, (_, _) => (255, 0, 51 * frame, 255));
        }

        device.WaitIdle();
    });

    [WarpTheory]
    [InlineData(GpuApi.Direct3D11)]
    [InlineData(GpuApi.Direct3D12)]
    public void A_texture_sent_to_the_card_is_read_the_same_by_a_shader(GpuApi api) => Warp.Run(() =>
    {
        // Lignes plus longues que l'image dans la mémoire de départ : le surplus (255) ne doit jamais arriver sur la carte.
        const int Pitch = 48;
        var large = new byte[Pitch * 8];
        var small = new byte[Pitch * 4];
        Fill(large, 8, 8, Pitch, 0);
        Fill(small, 4, 4, Pitch, 100);

        using var device = Warp.Device(api, Width, Height);
        using var pipeline = device.CreatePipeline(PostProcess.Fullscreen("Texture", Warp.Compile(TextureShader, "FullscreenVS", "vs_5_0"), Warp.Compile(TextureShader, "CheckPS", "ps_5_0"), PixelFormat.Rgba8Unorm, BlendMode.Opaque));
        using var picture = device.CreateTexture(TextureDesc.Image(8, 8, PixelFormat.Rgba8Unorm, "Image d'essai", mips: 2));
        device.UploadTexture(picture, 0, large, Pitch);
        device.UploadTexture(picture, 1, small, Pitch);
        for (var frame = 0; frame < Frames; frame++)
        {
            device.BeginFrame();
            var cmd = device.Commands;
            cmd.SetRenderTarget(device.BackBuffer);
            cmd.SetPipeline(pipeline);
            cmd.SetTexture(0, picture);
            cmd.Draw(3);
            var drawn = device.ReadTexture(device.BackBuffer);
            var direct = device.ReadTexture(picture);
            device.Present();

            AssertPixels(drawn, (x, y) => x < 8 ? Texel(x, y, 0) : Texel((x - 8) / 2 % 4, y / 2, 100));
            Assert.Equal(8 * 8 * 4, direct.Length);
            for (var y = 0; y < 8; y++)
            {
                Assert.Equal(large.AsSpan(y * Pitch, 32), direct.AsSpan(y * 32, 32));
            }
        }

        device.WaitIdle();

        static (int R, int G, int B, int A) Texel(int x, int y, int start) => (start + x, start + (10 * y), 7, 200);

        static void Fill(byte[] data, int width, int height, int pitch, int start)
        {
            Array.Fill(data, (byte)255);
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var (r, g, b, a) = Texel(x, y, start);
                    new[] { (byte)r, (byte)g, (byte)b, (byte)a }.CopyTo(data, (y * pitch) + (x * 4));
                }
            }
        }
    });

    [WarpTheory]
    [InlineData(GpuApi.Direct3D11)]
    [InlineData(GpuApi.Direct3D12)]
    public void A_drawing_reads_what_two_computations_have_just_written(GpuApi api) => Warp.Run(() =>
    {
        const int Values = Width * Height;
        using var device = Warp.Device(api, Width, Height);
        using var fill = device.CreateComputePipeline(Warp.Compile(ComputeShader, "FillCS", "cs_5_0"));
        using var twice = device.CreateComputePipeline(Warp.Compile(ComputeShader, "DoubleCS", "cs_5_0"));
        using var pipeline = device.CreatePipeline(PostProcess.Fullscreen("Calcul", Warp.Compile(ComputeShader, "FullscreenVS", "vs_5_0"), Warp.Compile(ComputeShader, "CheckPS", "ps_5_0"), PixelFormat.Rgba8Unorm, BlendMode.Opaque));
        using var buffer = device.CreateBuffer(new BufferDesc(Values * sizeof(uint), BufferUsage.Structured | BufferUsage.Storage, sizeof(uint), "Tampon d'essai"));
        for (var frame = 0; frame < Frames; frame++)
        {
            var start = 40 + (frame * 1000);
            device.BeginFrame();
            var cmd = device.Commands;
            cmd.SetConstants(0, new ComputeSettings((uint)start, Width, 0, 0));
            cmd.SetStorageBuffer(0, buffer);
            cmd.SetComputePipeline(fill);
            cmd.Dispatch(Values / 16, 1, 1);
            cmd.SetComputePipeline(twice);
            cmd.Dispatch(Values / 16, 1, 1);

            cmd.SetRenderTarget(device.BackBuffer);
            cmd.SetPipeline(pipeline);
            cmd.SetBuffer(0, buffer);
            cmd.Draw(3);
            var pixels = device.ReadTexture(device.BackBuffer);
            device.Present();

            AssertPixels(pixels, (x, y) =>
            {
                var value = (start + (y * Width) + x) * 2;
                return (value & 255, value >> 8, 0, 255);
            });
        }

        device.WaitIdle();
    });

    /// <summary>
    /// L'envoi au milieu d'une image garde tout ce que la scène a réglé : cible, découpe, pipeline, sommets et constantes. Le dessin est
    /// refait sans rien redire, et sa couleur s'ajoute à la première, dans la moitié gauche seulement.
    /// </summary>
    [WarpTheory]
    [InlineData(GpuApi.Direct3D11)]
    [InlineData(GpuApi.Direct3D12)]
    public void Sending_the_work_in_the_middle_of_an_image_keeps_everything_set(GpuApi api) => Warp.Run(() =>
    {
        var description = PostProcess.Fullscreen("Envoi", Warp.Compile(VertexShader, "CornerVS", "vs_5_0"), Warp.Compile(VertexShader, "CheckPS", "ps_5_0"), PixelFormat.Rgba8Unorm, BlendMode.Additive)
            with { Layout = [new VertexElement("CORNER", 0, VertexFormat.Float2, 0)] };
        using var device = Warp.Device(api, Width, Height);
        using var pipeline = device.CreatePipeline(description);
        for (var frame = 0; frame < Frames; frame++)
        {
            device.BeginFrame();
            var cmd = device.Commands;
            cmd.SetRenderTarget(device.BackBuffer);
            cmd.Clear(device.BackBuffer, ColorF.Black);
            cmd.SetScissor(0, 0, Width / 2, Height);
            cmd.SetPipeline(pipeline);
            cmd.SetTransientVertices<Vector2>(0, Corners);
            cmd.SetConstants(0, new Vector4(51 / 255f, 0f, 102 / 255f, 0f));
            cmd.Draw(3);
            cmd.Flush();
            cmd.Draw(3);
            var pixels = device.ReadTexture(device.BackBuffer);
            device.Present();

            AssertPixels(pixels, (x, _) => x < Width / 2 ? (102, 0, 204, 255) : (0, 0, 0, 255));
        }

        device.WaitIdle();
    });

    [Fact]
    public void A_drawing_that_never_ends_fails_instead_of_blocking_the_others()
    {
        using var never = new ManualResetEventSlim();
        try
        {
            var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => Warp.Run(never.Wait, TimeSpan.FromMilliseconds(50)));
            Assert.Contains("n'a pas fini dans le temps prévu", failure.Message, StringComparison.Ordinal);
        }
        finally
        {
            never.Set();
        }

        Assert.Throws<InvalidOperationException>(() => Warp.Run(() => throw new InvalidOperationException("essai")));
    }

    /// <summary>Un essai qui oublie de demander le rendu logiciel échoue avant de créer quoi que ce soit sur la carte.</summary>
    [Fact]
    public void A_test_never_uses_the_real_graphics_card()
    {
        // En premier : si le refus manquait, les lignes suivantes se serviraient de la carte.
        Assert.Throws<NotSupportedException>(GraphicsCardAccess.ThrowIfRefused);

        Assert.Throws<NotSupportedException>(() => new D3D11GpuDevice(0, 16, 16));
        Assert.Throws<NotSupportedException>(() => new D3D12GpuDevice(0, 16, 16));
        Assert.Throws<NotSupportedException>(() => BenchmarkProgram.CreateDevice(GpuApi.Direct3D11, 0, 16, 16));
        Assert.Throws<NotSupportedException>(() => BenchmarkProgram.CreateDevice(GpuApi.Direct3D12, 0, 16, 16, "AMD"));
        Assert.Throws<NotSupportedException>(() => new D3D11GpuMemoryProvider().Open(new GpuAdapterInfo(0, "Carte d'essai", 0)));
    }

    /// <summary>
    /// Le refus est branché dans chaque série de tests, et rien ne passe à côté : un périphérique ne se crée que dans trois fichiers de
    /// MAUS, qui demandent tous la permission, et dans <see cref="Warp"/>.
    /// </summary>
    [Fact]
    public void Every_direct3d_device_is_created_behind_the_same_refusal()
    {
        var root = Root();
        var creators = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(file => (Name: Path.GetRelativePath(root, file).Replace('\\', '/'), File: file))
            .Where(f => (f.Name.StartsWith("src/", StringComparison.Ordinal) || f.Name.StartsWith("tests/", StringComparison.Ordinal))
                && !f.Name.Contains("/obj/", StringComparison.Ordinal) && !f.Name.Contains("/bin/", StringComparison.Ordinal))
            .Where(f => DeviceCreation().IsMatch(File.ReadAllText(f.File)))
            .Select(f => f.Name)
            .Order(StringComparer.Ordinal);
        Assert.Equal(
            [
                "src/Maus.Bench/Gpu/D3D11/D3D11GpuDevice.cs", "src/Maus.Bench/Gpu/D3D12/D3D12GpuDevice.cs",
                "src/Maus.Core/Workshop/D3D11GpuMemory.cs", "tests/Maus.Core.Tests/Workshop/Warp.cs",
            ],
            creators);

        var projects = Directory.GetFiles(Path.Combine(root, "tests"), "*.Tests.csproj", SearchOption.AllDirectories);
        Assert.NotEmpty(projects);
        Assert.Contains("GraphicsCardAccess.Refuse();", File.ReadAllText(Path.Combine(root, "tests", "UserDataOfTests.cs")), StringComparison.Ordinal);
        Assert.All(projects, project => Assert.True(File.ReadAllText(project).Contains("<Compile Include=\"..\\UserDataOfTests.cs\"", StringComparison.Ordinal),
            $"{Path.GetFileName(project)} : ajouter UserDataOfTests.cs, comme dans les autres séries, pour que ces essais ne se servent jamais de la vraie carte graphique."));
    }

    /// <summary>Le nom est coupé en deux ici : ce fichier ne crée aucun périphérique, et la garde lit aussi les tests.</summary>
    [Theory]
    [InlineData("D3D12.D3D12", "CreateDevice(adapter, level, out ID3D12Device? device)")]
    [InlineData("D3D12.D3D12", "CreateDevice<ID3D12Device>(null, level, out var device)")]
    [InlineData("D3D11.D3D11", "CreateDeviceAndSwapChain(adapter, type)")]
    public void Every_way_to_write_a_device_creation_is_seen(string start, string end) => Assert.Matches(DeviceCreation(), start + end);

    /// <summary>La règle seule : le cas d'un PC sans pilote graphique vient de la documentation de Microsoft, il n'a pas été vu en vrai.</summary>
    [Theory]
    [InlineData(AdapterFlags.Software, 0x1414u, 0x8Cu, true)]
    [InlineData(AdapterFlags.None, 0x1414u, 0x8Cu, true)]
    [InlineData(AdapterFlags.Software, 0x10DEu, 0x1E07u, true)]
    [InlineData(AdapterFlags.None, 0x10DEu, 0x8Cu, false)]
    [InlineData(AdapterFlags.None, 0x1414u, 0x8Du, false)]
    public void The_fallback_renderer_of_windows_is_not_a_graphics_card(AdapterFlags flags, uint vendor, uint device, bool software) =>
        Assert.Equal(software, GpuAdapters.IsSoftware(flags, vendor, device));

    /// <summary>Choisir sa carte ne sert qu'aux images de contrôle : jamais à une passe mesurée, ni avec les droits administrateur.</summary>
    [Fact]
    public void Another_card_is_only_chosen_for_captures()
    {
        Assert.True(BenchOptions.TryParse(["--capture", "x", "--card", "AMD"], elevated: false, out var options, out _));
        Assert.Equal("AMD", options!.Card);
        Assert.True(BenchOptions.TryParse(["--capture", "x"], elevated: false, out options, out _));
        Assert.Null(options!.Card);

        AssertRefused(["--card", "AMD"], elevated: false);
        AssertRefused(["--card", "AMD"], elevated: true);
        AssertRefused(["--capture", "x", "--card"], elevated: false);
        AssertRefused(["--card", "--capture", "x"], elevated: false);
        Assert.False(BenchOptions.TryParse(["--capture", "x", "--card", "AMD"], elevated: true, out _, out _));

        static void AssertRefused(string[] args, bool elevated)
        {
            Assert.False(BenchOptions.TryParse(args, elevated, out _, out var reason));
            Assert.Contains("--card", reason, StringComparison.Ordinal);
        }
    }

    private static void AssertPixels(byte[] pixels, Func<int, int, (int R, int G, int B, int A)> expected)
    {
        Assert.Equal(Width * Height * 4, pixels.Length);
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var at = ((y * Width) + x) * 4;
                var found = ((int)pixels[at], (int)pixels[at + 1], (int)pixels[at + 2], (int)pixels[at + 3]);
                Assert.True(expected(x, y) == found, $"colonne {x}, ligne {y} : {found} au lieu de {expected(x, y)}");
            }
        }
    }

    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    /// <summary>Le nom de la fonction suffit : avec ou sans type entre chevrons, par Vortice ou par un appel direct à Windows.</summary>
    private static Regex DeviceCreation() => new("D3D1[012]CreateDevice");

    private readonly record struct ComputeSettings(uint Start, uint Columns, uint UnusedX, uint UnusedY);
}
