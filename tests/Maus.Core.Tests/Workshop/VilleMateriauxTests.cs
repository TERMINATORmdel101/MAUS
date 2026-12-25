using System.Globalization;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;
using Vortice.D3DCompiler;

namespace Maus.Core.Tests.Workshop;

/// <summary>Matériaux de la ville (module materiaux) : le sol et les murs compilent, et le sol tient les mêmes places que le plan et le processeur.</summary>
public class VilleMateriauxTests
{
    /// <summary>Murs, coulures sous les baies, néon éteint : assez pour compiler toutes les fonctions des murs.</summary>
    private const string WallShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float3 w = float3(8.0, input.UV.y * 20.0, input.UV.x * 20.0);
            float3 n = float3(-1.0, 0.0, 0.0);
            WallSite site = WallSiteUnknown(20.0);
            VilleMaterial m = MatWall(WALL_PLASTER, w, n, 3.0, WallReadRecipe(0.5, 3.0), site, float3(0.9, 0.8, 0.7));
            VilleMaterial t = MatWall(WALL_TILE, w, n, 5.0, WallReadRecipe(0.4, 5.0), site, float3(0.6, 0.3, 0.2));
            VilleMaterial b = MatWall(WALL_BRICK, w, float3(0.0, 1.0, 0.0), 7.0, WallReadRecipe(0.6, 7.0), site, 1.0);
            VilleMaterial neon = MatNeon(n, float3(0.0, 1.0, 0.0), input.UV.x, float3(1.0, 0.2, 0.4), 8.0, 0.0);
            MatOpenings g;
            if (MatReadOpenings(float3(2.6, 3.1, 34.2), float2(12.0, -115.14), g))
            {
                MatOpeningStreaks(m, w, n, g, 3.0, 20.0, 0.5);
            }

            return float4(m.Albedo + t.Albedo + b.Albedo + neon.Albedo, 1.0);
        }
        """;

    [Fact]
    public void The_street_and_the_walls_compile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var flags = ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor;
        var street = ShaderLibrary.Resolve("ville_street.hlsl", 0);
        Assert.NotEmpty(Compiler.Compile(street, "BoxVS", "test", "vs_5_0", flags).ToArray());
        Assert.NotEmpty(Compiler.Compile(street, "OpaquePS", "test", "ps_5_0", flags).ToArray());

        var walls = ShaderLibrary.Resolve("ville_materials.hlsli", 0) + WallShader;
        Assert.NotEmpty(Compiler.Compile(walls, "CheckPS", "test", "ps_5_0", flags).ToArray());
    }

    [Fact]
    public void The_street_marks_and_grates_sit_where_the_plan_and_the_water_put_them()
    {
        var source = ShaderLibrary.Resolve("ville_street.hlsl", 0);
        var crossings = Regex.Match(source, @"StreetCrossings = float2\(([\d.]+), ([\d.]+)\)");
        Assert.True(crossings.Success);
        float[] fromShader = [Number(crossings.Groups[1].Value), Number(crossings.Groups[2].Value)];
        Assert.Equal(VilleLayout.CrossStreets, fromShader);
        Assert.Equal(VilleLayout.RoadHalfWidth, Constant(source, "StreetCrossHalf"));
        Assert.Equal(VilleLayout.CrossStreetWidth / 2f, Constant(source, "StreetCrossBand"));
        Assert.Equal(VilleCpuGround.GrateX, Constant(source, "StreetDrainX"));
        Assert.Equal(VilleCpuGround.GrateStart, Constant(source, "StreetDrainFirst"));
        Assert.Equal(VilleCpuGround.GrateSpacing, Constant(source, "StreetDrainStep"));
        Assert.Equal(VilleLayout.RoadHalfWidth, Constant(source, "MatRoadHalf"));
        Assert.Equal(VilleCpuGround.GutterWidth, Constant(source, "MatGutterWidth"));
        Assert.Equal(VilleCpuGround.SlabSize, Constant(source, "MatSlabSize"));
    }

    [Fact]
    public void The_ground_is_never_displaced_by_the_rain_only_the_water_of_a_puddle_is()
    {
        // Déplacer l'image du sol (marquages, bordures, pieds des poteaux) la montre comme sous une eau profonde : la rue a l'air inondée.
        var rain = ShaderLibrary.Resolve("ville_rain_ground.hlsl", 0);
        var runoff = Body(rain, "float4 RunoffPS(");
        var street = runoff[..runoff.IndexOf("// Sur les façades", StringComparison.Ordinal)];
        Assert.DoesNotContain("RippleSlope(", runoff, StringComparison.Ordinal);
        Assert.Contains("SceneCopy.Load(pixel)", street, StringComparison.Ordinal);
        Assert.DoesNotContain("SceneCopy.Sample", street, StringComparison.Ordinal);
        Assert.Matches(@"abs\(n\.x\) <= 0\.7[^{]*\{\s*return float4\(fizz, 0\.0\);", street);

        // Un anneau ne déplace que l'eau d'une flaque, et ne va pas chercher la bordure voisine.
        var ring = Body(rain, "float4 RingPS(");
        Assert.Matches(@"float puddle = RingWater\(pixel\);\s*if \(puddle <= 0\.0\)\s*\{\s*return 0\.0;", ring);
        Assert.True(ring.IndexOf("shift *= RingWater(", StringComparison.Ordinal) < ring.IndexOf("SceneCopy.Sample", StringComparison.Ordinal));
        Assert.InRange(Constant(rain, "RingFadeEnd"), Constant(rain, "RingFadeStart"), 16f);

        // Les ronds serrés d'une flaque non plus : le point qu'ils vont lire doit être de l'eau.
        const string Guard = "shift *= RingWater(int3((uv + shift) / InvResolution, 0));";
        var rings = Body(rain, "float4 WaterRings(");
        Assert.InRange(rings.IndexOf(Guard, StringComparison.Ordinal), 0, rings.IndexOf("SceneCopy.Sample", StringComparison.Ordinal));
    }

    [Fact]
    public void The_road_gets_the_warmth_of_the_steaming_mouths()
    {
        var street = ShaderLibrary.Resolve("ville_street.hlsl", 0);
        Assert.Contains("float warmth = StreetWarmth(input.World.xz);", street, StringComparison.Ordinal);
        Assert.Matches(@"MatAsphaltPainted\(input\.World, Time, [^;]*, warmth\);", street);
        Assert.Contains("MatSidewalk(input.World, Time, warmth);", street, StringComparison.Ordinal);
        Assert.Contains("{ Module0, Module1, Module2, Module3 }", Body(street, "float StreetWarmth("), StringComparison.Ordinal);
        Assert.InRange(Constant(street, "WarmEnd"), 1.2f, 1.7f);
    }

    /// <summary>Le texte d'une fonction d'un shader, de son nom à l'accolade qui la ferme en début de ligne.</summary>
    private static string Body(string source, string start)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, start);
        return source[from..source.IndexOf("\n}", from, StringComparison.Ordinal)];
    }

    internal static float Constant(string source, string name)
    {
        var match = Regex.Match(source, $@"static const float {name} = ([\d.]+);");
        Assert.True(match.Success, name);
        return Number(match.Groups[1].Value);
    }

    private static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);
}
