using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;
using Vortice.D3DCompiler;

namespace Maus.Core.Tests.Workshop;

/// <summary>Vérifie le vrai code HLSL de la ville, exécuté par le rendu logiciel de Windows, hors écran (aucune fenêtre).</summary>
[Collection(WarpAlone.Name)]
public class VilleShaderTests
{
    /// <summary>Un pixel par direction de la sphère : rouge si la normale ne revient pas identique après codage et décodage.</summary>
    private const string RoundTrip = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float theta = input.UV.x * TAU;
            float phi = input.UV.y * PI;
            float3 n = float3(sin(phi) * cos(theta), cos(phi), sin(phi) * sin(theta));
            float3 back = DecodeNormal(EncodeNormal(n));
            return float4(length(back - n) > 2e-3 ? 1.0 : 0.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>Clignotement d'après la place du pixel : x = tirage, y = temps.</summary>
    private const string FlickerShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            uint seed = (uint)input.Position.x * 131u;
            float time = floor(input.Position.y) * 0.05;
            return float4(VilleSignFlicker(seed, time).xxx, 1.0);
        }
        """;

    /// <summary>Une seule matière d'après son numéro : assez pour compiler toute la table et pour lire chaque résultat.</summary>
    private const string KitShader = """

        GBufferOut CheckPS(KitPixel input)
        {
            VilleMaterial m = KitMaterial(input);
            return PackMaterial(m, input.World);
        }

        float4 MirrorCheckPS(KitPixel input) : SV_Target
        {
            VilleMaterial m = KitMaterial(input);
            return float4(KitMirrorColor(m, input.World), 1.0);
        }
        """;

    /// <summary>Un cas de netteté par colonne de pixels : rouge si le cas échoue. Les valeurs sont celles de l'échelle de lumière (PLAN.md).</summary>
    private const string SharpenShader = """

        bool Close(float3 a, float3 b, float tolerance)
        {
            return all(abs(a - b) <= b * tolerance + 1e-5);
        }

        bool SameHue(float3 a, float3 b)
        {
            return Close(a / Peak(a), b / Peak(b), 2e-3);
        }

        float3 Flat(float3 c)
        {
            return Sharpened(c, c, c, c, c, 0.22);
        }

        float3 Alone(float3 c)
        {
            return Sharpened(c, 0.0, 0.0, 0.0, 0.0, 0.22);
        }

        // Pixel sombre, un tube à sa droite.
        float3 Beside(float3 c, float3 tube)
        {
            return Sharpened(c, tube, c, c, c, 0.22);
        }

        bool Case(int i)
        {
            float3 rose = float3(8.0, 1.28, 3.36);
            float3 violet = float3(5.6, 2.4, 8.0);
            float3 orange = float3(8.0, 4.4, 0.96);
            float3 warm = float3(3.5, 3.0, 2.3);
            float3 shadow = float3(0.02, 0.03, 0.05);
            float3 white = float3(6.0, 6.0, 6.0);
            float3 lamp = float3(60.0, 55.0, 45.0);
            float3 dark = float3(0.1, 0.1, 0.1);
            float3 blue = float3(1.0, 1.0, 8.0);
            switch (i)
            {
                case 0: return Close(Flat(rose), rose, 2e-3);
                case 1: return Close(Flat(violet), violet, 2e-3);
                case 2: return Close(Flat(orange), orange, 2e-3);
                case 3: return Close(Flat(warm), warm, 2e-3);
                case 4: return Close(Flat(shadow), shadow, 2e-3);
                case 5: return Close(Flat(0.0), 0.0, 0.0);
                case 6: return SameHue(Alone(rose), rose);
                case 7: return Peak(Alone(white)) > 6.0 && Peak(Alone(white)) < 6.0 * 1.5;
                case 8: return Peak(Alone(lamp)) > 60.0 && Peak(Alone(lamp)) < 60.0 * 1.5;
                case 9: return SameHue(Beside(dark, blue), dark);
                case 10: return Peak(Beside(dark, blue)) >= 0.1 * 0.7 && Peak(Beside(dark, blue)) < 0.1;
                case 11: return all(Beside(rose * 0.1, blue) > 0.0);
                case 12: return Peak(Sharpened(1e9, 0.0, 0.0, 0.0, 0.0, 0.22)) < 1e10;
                default: return true;
            }
        }

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            return float4(Case((int)input.Position.x) ? 0.0 : 1.0, 0.0, 0.0, 1.0);
        }
        """;

    [WarpFact]
    public void The_film_sharpening_keeps_flat_colors_and_hues_and_stays_bounded()
    {
        const int Size = 16;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_lens_film.hlsl", 0) + SharpenShader, Size, Size);

        for (var x = 0; x < Size; x++)
        {
            Assert.True(pixels[x * 4] == 0 && pixels[(x * 4) + 3] == 255, $"cas {x}");
        }
    }

    [WarpFact]
    public void The_sign_flicker_is_the_same_in_csharp_and_in_the_shader()
    {
        const int Size = 256;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_common.hlsli", 0) + FlickerShader, Size, Size);

        var dips = 0;
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var expected = VilleSignLight.Flicker((uint)x * 131u, y * 0.05f);
                dips += expected < 1f ? 1 : 0;
                Assert.InRange(pixels[((y * Size) + x) * 4] / 255f, expected - 0.01f, expected + 0.01f);
            }
        }

        Assert.True(dips > 0, "aucune enseigne ne faiblit jamais");
    }

    [Fact]
    public void The_material_table_compiles_and_matches_the_numbers_in_csharp()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var source = ShaderLibrary.Resolve("ville_kit.hlsli", 0) + KitShader;
        var flags = ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor;
        Assert.NotEmpty(Compiler.Compile(source, "KitVS", "test", "vs_5_0", flags).ToArray());
        Assert.NotEmpty(Compiler.Compile(source, "KitShadowVS", "test", "vs_5_0", flags).ToArray());
        Assert.NotEmpty(Compiler.Compile(source, "CheckPS", "test", "ps_5_0", flags).ToArray());
        Assert.NotEmpty(Compiler.Compile(source, "MirrorCheckPS", "test", "ps_5_0", flags).ToArray());

        var numbers = System.Text.RegularExpressions.Regex.Matches(source, @"#define MAT_(\w+) (\d+)")
            .ToDictionary(match => match.Groups[1].Value, match => float.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        foreach (var field in typeof(VilleMat).GetFields().Where(field => field.Name != nameof(VilleMat.Own)))
        {
            Assert.Equal((float)field.GetRawConstantValue()!, numbers[field.Name.ToUpperInvariant()]);
        }

        Assert.Equal(typeof(VilleMat).GetFields().Length - 1, numbers.Count);
    }

    /// <summary>Les photographies ont le même numéro, le même côté et la même profondeur dans le programme et dans le shader.</summary>
    [Fact]
    public void The_photographed_materials_are_the_same_in_csharp_and_in_the_shader()
    {
        var source = ShaderLibrary.Resolve("ville_materials.hlsli", 0);
        var numbers = System.Text.RegularExpressions.Regex.Matches(source, @"#define SCAN_(\w+) (\d+)")
            .ToDictionary(match => match.Groups[1].Value, match => int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        var constants = typeof(VilleScans).GetFields().Where(field => field.IsLiteral && field.Name is not (nameof(VilleScans.Side) or nameof(VilleScans.LightSide))).ToList();
        Assert.Equal(VilleScans.All.Length, constants.Count);
        Assert.Equal(VilleScans.All.Length, numbers.Count);
        Assert.All(constants, field => Assert.Equal((int)field.GetRawConstantValue()!, numbers[field.Name.ToUpperInvariant()]));
        Assert.Equal(Enumerable.Range(0, VilleScans.All.Length), numbers.Values.Order());

        Assert.Equal(VilleScans.All.Select(scan => scan.Size), Table(source, "ScanSize"));
        Assert.Equal(VilleScans.All.Select(scan => scan.Depth), Table(source, "ScanDepth"));

        static IEnumerable<float> Table(string source, string name) =>
            System.Text.RegularExpressions.Regex.Match(source, "static const float " + name + @"\[\d+\] = \{([^}]*)\}").Groups[1].Value
                .Split(',').Select(value => float.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>L'usure d'une photo est un rang : la part de surface demandée est celle qu'on obtient, et la rouille vient avant la peinture.</summary>
    [Fact]
    public void The_wear_of_a_photograph_is_a_rank()
    {
        const int Size = 1024;
        var color = new byte[Size * Size * 4];
        var shape = new byte[Size * Size * 4];
        for (var i = 0; i < Size * Size; i++)
        {
            // À gauche la rouille, à droite une peinture grise ; un dégradé de relief de haut en bas.
            var rusty = i % Size < Size / 4;
            color[i * 4] = (byte)(rusty ? 120 : 128);
            color[(i * 4) + 2] = (byte)(rusty ? 30 : 128);
            shape[(i * 4) + 2] = (byte)(i / Size / 4);
        }

        var order = VilleScans.Order(color, shape, Size, VilleScanOrder.Warm);
        Assert.InRange(order.Count(rank => rank > 191) / (float)order.Length, 0.2f, 0.3f);
        Assert.True(order[(512 * Size) + 128] > order[(512 * Size) + 700]);
        var cold = VilleScans.Order(color, shape, Size, VilleScanOrder.Cold);
        Assert.True(cold[(512 * Size) + 128] < cold[(512 * Size) + 700]);
    }

    [WarpFact]
    public void Normals_come_back_identical_in_every_direction()
    {
        const int Size = 256;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_common.hlsli", 0) + RoundTrip, Size, Size);

        var wrong = 0;
        var drawn = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            wrong += pixels[i] != 0 ? 1 : 0;
            drawn += pixels[i + 3] == 255 ? 1 : 0;
        }

        Assert.Equal(Size * Size, drawn);
        Assert.Equal(0, wrong);
    }
}
