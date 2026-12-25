using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;
using Xunit.Abstractions;

namespace Maus.Core.Tests.Workshop;

/// <summary>Le sol abîmé de la ville : le shader, la carte des dégâts et l'eau du processeur parlent du même sol.</summary>
public class VilleSolTests(ITestOutputHelper output)
{
    private static readonly VilleHole[] Road = [.. VilleGroundDamage.Holes.Where(hole => hole.Kind == VilleHoleKind.Road)];

    /// <summary>Les nids-de-poule assez grands pour garder de l'eau (m).</summary>
    private static readonly VilleHole[] Potholes = [.. Road.Where(hole => hole.Depth >= VilleGroundDamage.PlateDepth && MathF.Min(hole.Half.X, hole.Half.Y) > 0.2f)];

    [Fact]
    public void The_shader_reads_the_damage_map_where_it_is_baked()
    {
        var source = ShaderLibrary.Resolve("ville_street.hlsl", 0);
        var place = Regex.Match(source, @"GroundMapPlace = float4\((-?[\d.]+), (-?[\d.]+), ([\d.]+), ([\d.]+)\)");
        Assert.True(place.Success);
        float[] expected = [VilleGroundShape.MapMinX, VilleGroundShape.MapMinZ, VilleGroundShape.MapWidth, VilleGroundShape.MapLength];
        Assert.Equal(expected, place.Groups.Values.Skip(1).Select(group => float.Parse(group.Value, CultureInfo.InvariantCulture)));
        Assert.Equal(VilleGroundShape.DepthRange, VilleMateriauxTests.Constant(source, "GroundDepthRange"));
        Assert.Equal(VilleGroundShape.LevelRange, VilleMateriauxTests.Constant(source, "GroundLevelRange"));
        Assert.Equal(VilleGroundShape.EdgeRange, VilleMateriauxTests.Constant(source, "GroundEdgeRange"));
        Assert.Equal(VilleGroundShape.StateStep, VilleMateriauxTests.Constant(source, "WalkStateStep"));

        // La taille d'une case, mode léger d'abord : trop petite, la paroi des trous est lue trop floue et disparaît.
        var texels = Regex.Matches(source, @"GroundTexel = ([\d.]+);").Select(match => float.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(2, texels.Length);
        Assert.InRange(texels[0], 0.95f * Texel(true), 1.05f * Texel(true));
        Assert.InRange(texels[1], 0.95f * Texel(false), 1.05f * Texel(false));

        // Les trous finissent de se remplir en même temps que les flaques du processeur.
        Assert.Equal(VilleCpuStreetWater.FillDuration, VilleMateriauxTests.Constant(source, "GroundFillTime"));

        var states = Enum.GetValues<VilleSlabState>();
        Assert.All(states, state => Assert.Matches($@"#define WALK_{state.ToString().ToUpperInvariant()} {(int)state}\r?\n", source));
        Assert.Equal(states.Length, Regex.Count(source, "#define WALK_"));
        Assert.InRange(states.Length * VilleGroundShape.StateStep, 1, 255);

        static float Texel(bool light) =>
            MathF.Sqrt(VilleGroundShape.MapWidth / VilleGroundShape.MapColumns(light) * VilleGroundShape.MapLength / VilleGroundShape.MapRows(light));
    }

    [Fact]
    public void The_holes_are_real_potholes_and_leave_the_covers_and_the_gutter_alone()
    {
        output.WriteLine($"{Road.Length} trous dans la chaussée, dont {Potholes.Length} grands nids-de-poule ; {VilleGroundDamage.Holes.Count - Road.Length} dans le trottoir");
        Assert.InRange(Potholes.Length, 25, 80);
        Assert.All(Potholes, hole => Assert.InRange(hole.Depth, 0.03f, 0.082f));
        Assert.All(Road, hole =>
        {
            Assert.InRange(MathF.Abs(hole.Center.X) + hole.Half.X, 0f, VilleLayout.RoadHalfWidth - VilleCpuGround.GutterWidth);
            Assert.InRange(hole.Center.Y, VilleGroundDamage.First, VilleGroundDamage.Last);
            Assert.False(VilleGroundShape.OnCover(hole.Center, MathF.Max(hole.Half.X, hole.Half.Y)));
        });

        // Jamais deux fois le même contour.
        Assert.Equal(VilleGroundDamage.Holes.Count, VilleGroundDamage.Holes.Select(hole => hole.Seed).Distinct().Count());
    }

    [Fact]
    public void Nothing_stands_over_a_missing_slab()
    {
        var voids = VilleGroundDamage.Holes.Where(hole => hole.Kind == VilleHoleKind.Slab).ToArray();
        Assert.InRange(voids.Length, 10, 60);
        foreach (var (kind, _, instance) in VilleProps.Build(VilleLayout.Create(false), false).Pending())
        {
            var at = new Vector3(instance.AxisX.W, instance.AxisY.W, instance.AxisZ.W);
            if (MathF.Abs(at.X) is < VilleLayout.RoadHalfWidth or > VilleLayout.FacadeX || at.Y is < 0.05f or > 0.5f)
            {
                continue;
            }

            Assert.DoesNotContain(voids, hole => MathF.Abs(hole.Center.X - at.X) < hole.Half.X && MathF.Abs(hole.Center.Y - at.Z) < hole.Half.Y && Explain(kind, at, hole));
        }

        bool Explain(int kind, Vector3 at, VilleHole hole)
        {
            output.WriteLine($"pièce {kind} en {at} au-dessus du vide {hole}");
            return true;
        }
    }

    [Fact]
    public void The_map_digs_the_holes_of_the_list_and_nothing_stands_above_the_street()
    {
        // La carte du mode léger : la même forme, en plus petit.
        var width = VilleGroundShape.MapColumns(true);
        var length = VilleGroundShape.MapRows(true);
        var map = VilleMaterialBake.Damage(width, length);
        Assert.Equal(map, VilleMaterialBake.Damage(width, length));

        (float Depth, float Level) Read(Vector2 at)
        {
            var column = (int)((at.X - VilleGroundShape.MapMinX) / VilleGroundShape.MapWidth * width);
            var row = (int)((at.Y - VilleGroundShape.MapMinZ) / VilleGroundShape.MapLength * length);
            var texel = map.AsSpan(((row * width) + column) * 4, 4);
            var root = texel[0] / 255f;
            return (root * root * VilleGroundShape.DepthRange, texel[1] > 5 ? (1f - (texel[1] / 255f)) * VilleGroundShape.LevelRange : VilleGroundShape.Dry);
        }

        Assert.All(Potholes, hole => Assert.InRange(Read(hole.Center).Depth, hole.Depth * 0.6f, VilleGroundShape.DepthRange));
        Assert.All(VilleGroundDamage.Holes.Where(hole => hole.Kind == VilleHoleKind.Slab), hole => Assert.InRange(Read(hole.Center).Depth, 0.004f, VilleGroundShape.DepthRange));

        // Les grands trous posés devant la caméra montrent leur eau, relue comme le shader la lit : le premier du film était sec à l'image.
        Assert.All(VilleGroundDamage.Placed.Where(placed => placed.Depth >= VilleGroundDamage.PlateDepth), placed =>
        {
            var (depth, level) = Read(new Vector2(placed.X, placed.Z));
            Assert.InRange(depth - level, 0.008f, VilleGroundShape.DepthRange);
            Assert.InRange(level, 0.01f, VilleGroundShape.LevelMax);
        });

        // L'eau d'un creux reste sous le plan de la rue, et assez haut pour que la carte sache l'écrire.
        var (flooded, cells) = (0, 0);
        for (var z = VilleGroundDamage.First; z < VilleGroundDamage.Last; z += 0.11f)
        {
            for (var x = -VilleLayout.FacadeX + 0.02f; x < VilleLayout.FacadeX; x += 0.11f)
            {
                var point = VilleGroundShape.At(x, z);
                Assert.InRange(point.Depth, 0f, VilleGroundShape.DepthRange);
                Assert.True(point.Level is > 0f and (<= VilleGroundShape.LevelMax or >= VilleGroundShape.Dry), $"({x}, {z}) : eau à {point.Level} m sous la rue");
                if (MathF.Abs(x) < VilleLayout.RoadHalfWidth)
                {
                    flooded += point.Level < point.Depth ? 1 : 0;
                    cells++;
                }
            }
        }

        var share = 100.0 * flooded / cells;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"chaussée : {share:0.0} % sous l'eau d'un trou"));
        Assert.InRange(share, 1.0, 9.0);
    }

    [Fact]
    public void The_processor_gathers_water_in_the_holes_and_does_not_flood_around_them()
    {
        using var pool = new VilleCpuPool(4, new VilleCpuLoad()) { LimitSeconds = 60 };
        var water = new VilleCpuStreetWater();
        var frame = new VilleCpuFrame();
        water.Prepare(pool);
        foreach (var time in new[] { 0.0, 96.0 })
        {
            water.Reset(time, pool);
            water.Publish(pool, frame);
            var kept = Potholes.Count(hole => Depth(hole.Center) > 0.008f);
            var published = Potholes.Select(hole => Published(hole.Center)).Order().ToArray();
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"t = {time:0} s : {kept} nids-de-poule sur {Potholes.Length} gardent plus de 8 mm ; au-dessus de la rue, {published[published.Length / 2] * 1000f:0.0} mm au milieu du lot"));

            // Tous gardent leur eau : c'est dans les trous qu'elle doit se voir, pas sur le plat.
            Assert.Equal(Potholes.Length, kept);
            Assert.InRange(published[published.Length / 2], 0f, 0.003f);

            // L'eau publiée est dessinée au plan de la rue et cache le relief : au-dessus d'une dalle enfoncée, elle flotterait. Il en reste
            // quelques points au bord des arêtes écornées.
            const float Step = 0.06f;
            var floating = 0;
            for (var z = VilleGroundDamage.First; z < VilleGroundDamage.Last; z += Step)
            {
                for (var x = -VilleLayout.FacadeX + 0.1f; x < VilleLayout.FacadeX - 0.1f; x += Step)
                {
                    var point = VilleGroundShape.At(x, z);
                    floating += point.Level >= VilleGroundShape.Dry && point.Depth > 0.015f && Published(new Vector2(x, z)) > 0.0004f ? 1 : 0;
                }
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"eau au plan de la rue au-dessus d'un creux de plus de 15 mm : {floating * Step * Step:0.00} m²"));
            Assert.InRange(floating * Step * Step, 0f, 0.2f);
        }

        float Depth(Vector2 at) => water.Grid.Depth[water.Grid.CellOf(at.X, at.Y)];

        float Published(Vector2 at)
        {
            var column = (int)((at.X - VilleWaterSpec.WaterMinX) / VilleWaterSpec.WaterCell);
            var row = (int)((at.Y - VilleWaterSpec.WaterMinZ) / VilleWaterSpec.WaterCell);
            return frame.Water[(row * VilleWaterSpec.WaterWidth) + column].A * VilleWaterSpec.WaterUnit;
        }
    }

    [Fact]
    public void The_alley_floor_keeps_the_trail_of_the_bar_sign_until_the_walk_stops()
    {
        // Le sol reprend la lumière du néon et le hublot de la porte : ceux de la ruelle, pas une copie qui aurait vieilli.
        var source = ShaderLibrary.Resolve("ville_alley.hlsl", 0);
        float[] Numbers(string pattern) =>
            [.. Regex.Match(source, pattern).Groups.Values.Skip(1).Select(group => float.Parse(group.Value, CultureInfo.InvariantCulture))];
        var bar = VilleAlley.Lights[^1];
        var light = Numbers(@"AlleyBarLight = float4\(([\d.]+), ([\d.]+), ([\d.]+), ([\d.]+)\)");
        Assert.Equal([VilleAlley.XEnd - bar.Position.X, bar.Position.Y, bar.Intensity, bar.Flicker], light);
        Assert.Equal(VilleAlleySigns.Palette[0], bar.Color);
        Assert.Equal(0.13f + VilleAlleyMeshes.PortholeHeight, Numbers(@"AlleyPorthole = float3\([\d.]+, ([\d.]+),")[0], 3);

        // Tant que les rayons montrent le néon dans le sol, rien ne s'y ajoute ; à l'arrêt, la traînée est entière.
        var reach = Numbers(@"near = smoothstep\(([\d.]+), ([\d.]+), CameraPos\.x\)");
        Assert.InRange(VilleCamera.At(90.5).Position.X, 0f, reach[0]);
        Assert.InRange(VilleCamera.At(94).Position.X, reach[1], VilleAlley.XEnd);
    }

    [Fact]
    public void A_ray_that_hits_the_ground_can_shade_it()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Dans un shader de calcul : la moindre dérivée d'écran du sol y serait une erreur.
        var source = ShaderLibrary.Resolve("ville_street.hlsl", 0);
        source = source[..source.IndexOf("GBufferOut OpaquePS(", StringComparison.Ordinal)] + """

            RWTexture2D<float4> Seen : register(u0);

            [numthreads(8, 8, 1)]
            void GroundCS(uint3 id : SV_DispatchThreadID)
            {
                MatRayFootprint = 0.02;
                VilleMaterial m = StreetMaterial(float3(id.x * 0.1 - 6.0, id.y < 64u ? 0.0 : 0.15, id.y * 0.1), float3(0.0, 1.0, 0.0));
                Seen[id.xy] = float4(m.Albedo * m.Normal.y, m.Roughness + m.Wet);
            }
            """;
        Assert.NotEmpty(ShaderCompiler.Compile(source, "ville_street.hlsl", "GroundCS", "cs_5_0", [("MAUS_RAYS", "1")]));
    }
}
