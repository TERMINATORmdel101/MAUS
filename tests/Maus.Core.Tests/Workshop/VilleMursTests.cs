using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;
using Vortice.D3DCompiler;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Murs et métal de la ville : deux voisins ne se ressemblent jamais, le shader relit exactement ce que le programme lui écrit, et la ruelle
/// tient dans ses boîtes.
/// </summary>
[Collection(WarpAlone.Name)]
public class VilleMursTests
{
    /// <summary>Un cas par colonne de pixels : rouge si la recette relue n'est pas celle qui a été écrite.</summary>
    private const string RecipeShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            int i = (int)input.Position.x;
            WallRecipe w = WallReadRecipe(asfloat(Codes[i]), 3.0);
            bool ok = all(int4(w.Skin, w.Other, w.Coat, w.Paint) == First[i])
                && all(int4((int)round(w.Wear * 7.0), (int)w.PipeAtEnd, (int)w.Posters, (int)w.Base) == Second[i])
                && (int)w.FacesZ == (int)(Dirt[i].x + 0.5) && w.Alone == 0.0 && abs(w.Dirt - Dirt[i].y) < 1e-4;
            return float4(ok ? 0.0 : 1.0, 0.0, 0.0, 1.0);
        }
        """;

    private const string DrawShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            int i = (int)input.Position.x;
            uint4 k = Keys[i];
            return float4(WallHash01(k.x, k.y, k.z, k.w) == asfloat(Expected[i]) ? 0.0 : 1.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>Rayon d'une pièce ronde, d'après ce que l'instance porte. Un mur y met la grille de ses fenêtres.</summary>
    private const string RadiusShader = """

        bool Case(int i)
        {
            switch (i)
            {
                case 0: return KitRadius(float2(0.055, 0.0), 50.0) == 0.055;
                case 1: return KitRadius(float2(0.09, 0.6), 50.0) == 0.09;
                case 2: return KitRadius(float2(0.055, 0.4), float2(0.01, 50.0)) == 0.0;
                case 3: return KitRadius(0.0, 50.0) == 0.0;
                case 4: return KitRadius(float2(15.9, -110.2), 50.0) == 0.0;
                case 5: return KitRadius(float2(0.3, -108.13), 50.0) == 0.0;
                case 6: return KitRadius(float2(0.3, 108.13), 50.0) == 0.0;
                case 7: return KitRadius(float2(10000.2, 112.15), 50.0) == 0.0;
                case 8: return KitRadius(float2(-2.0, 1.0), 50.0) == 0.0;
                default: return true;
            }
        }

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            return float4(Case((int)input.Position.x) ? 0.0 : 1.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>Toute la table des matières dans une unité de calcul, sans écran : la moindre dérivée ou lecture ordinaire y est une erreur.</summary>
    private const string RayShader = """

        RWStructuredBuffer<float4> Result : register(u0);

        [numthreads(8, 1, 1)]
        void CheckCS(uint3 id : SV_DispatchThreadID)
        {
            KitPixel p = (KitPixel)0;
            p.World = float3(8.0, 0.3 * id.x, 0.7 * id.x);
            p.Normal = float3(-1.0, 0.0, 0.0);
            p.Material = id.x;
            MatRayFootprint = 0.004;
            VilleMaterial m = KitMaterial(p);
            Result[id.x] = float4(m.Albedo + m.Emissive + m.Normal, m.Roughness + m.Wet + m.Metallic);
        }
        """;

    [Fact]
    public void Two_neighbours_never_share_a_wall_and_the_street_has_every_age()
    {
        var layout = VilleLayout.Create(light: false);
        var walls = VilleBuildings.StreetWalls(layout);
        Assert.True(walls.Count > 20, $"{walls.Count} murs seulement");
        Assert.Equal(walls, VilleBuildings.StreetWalls(layout));
        foreach (var row in walls.GroupBy(w => w.Side))
        {
            var street = row.OrderBy(w => w.ZMin).ToArray();
            for (var i = 1; i < street.Length; i++)
            {
                Assert.False(street[i].Wall.SameWall(street[i - 1].Wall), $"même mur des deux côtés de z = {street[i].ZMin}");
            }
        }

        // Des murs presque sains, d'autres en ruine ; et assez de photos et de coffrages pour ne pas s'y retrouver.
        Assert.Contains(walls, w => w.Wall.Wear <= 2);
        Assert.Contains(walls, w => w.Wall.Wear >= 6);
        Assert.All(walls, w => Assert.InRange(w.Wall.Wear, 1, 7));
        Assert.True(walls.Select(w => (w.Wall.Material, w.Wall.Skin)).Distinct().Count() >= 10);
        Assert.Equal(4, walls.Select(w => w.Wall.Material).Distinct().Count());
    }

    [WarpFact]
    public void The_shader_reads_back_every_wall_recipe()
    {
        const int Count = 96;
        var random = new Random(20261224);
        var recipes = Enumerable.Range(0, Count).Select(i =>
        {
            // Les deux premières : tous les bits à zéro sauf l'âge, puis tous à un.
            int Draw(int bits) => i switch
            {
                0 => 0,
                1 => (1 << bits) - 1,
                _ => random.Next(1 << bits),
            };
            var wall = new VilleWallRecipe(VilleMat.Brick, Draw(3), Draw(3), (VilleWallCoat)Draw(2), Draw(3), Math.Max(1, Draw(3)), Vector3.One)
            {
                PipeAtEnd = Draw(1) == 1,
                Posters = Draw(1) == 1,
                Base = Draw(1) == 1,
                FacesZ = Draw(1) == 1,
            };
            return (Wall: wall, Dirt: Draw(6) / 64f);
        }).ToArray();
        var tables = $"""

            static const uint Codes[{Count}] = {List(recipes.Select(r => BitConverter.SingleToUInt32Bits(r.Wall.Code(r.Dirt)) + "u"))};
            static const int4 First[{Count}] = {List(recipes.Select(r => $"int4({r.Wall.Skin}, {r.Wall.Other}, {(int)r.Wall.Coat}, {r.Wall.Paint})"))};
            static const int4 Second[{Count}] = {List(recipes.Select(r => $"int4({r.Wall.Wear}, {One(r.Wall.PipeAtEnd)}, {One(r.Wall.Posters)}, {One(r.Wall.Base)})"))};
            static const float2 Dirt[{Count}] = {List(recipes.Select(r => string.Create(CultureInfo.InvariantCulture, $"float2({One(r.Wall.FacesZ)}, {r.Dirt})")))};
            """;
        NoRed(Warp.Draw(ShaderLibrary.Resolve("ville_materials.hlsli", 0) + tables + RecipeShader, Count, 2), Count);

        static int One(bool value) => value ? 1 : 0;
    }

    [WarpFact]
    public void The_draw_that_hangs_the_air_conditioners_is_the_same_in_the_shader()
    {
        // Le mur garde les coulures de chaque climatiseur : le shader doit savoir où ils sont, au bit près.
        const int Count = 128;
        var random = new Random(7);
        var keys = Enumerable.Range(0, Count).Select(i => (Seed: random.Next(VilleLayout.SeedMask + 1), A: random.Next(14), B: random.Next(9), Salt: 11 + (i % 2))).ToArray();
        var tables = $"""

            static const uint4 Keys[{Count}] = {List(keys.Select(k => $"uint4({k.Seed}u, {k.A}u, {k.B}u, {k.Salt}u)"))};
            static const uint Expected[{Count}] = {List(keys.Select(k => BitConverter.SingleToUInt32Bits(VilleBuildings.Hash01(k.Seed, k.A, k.B, k.Salt)) + "u"))};
            """;
        NoRed(Warp.Draw(ShaderLibrary.Resolve("ville_materials.hlsli", 0) + tables + DrawShader, Count, 2), Count);
    }

    [WarpFact]
    public void Only_a_round_piece_is_unrolled_like_a_pole() =>
        NoRed(Warp.Draw(ShaderLibrary.Resolve("ville_kit.hlsli", 0) + RadiusShader, 16, 2), 16);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_wall_carries_the_numbers_of_a_round_piece(bool light)
    {
        // Un mur dont la grille tomberait dans les bornes de KitRadius serait déroulé comme un poteau : de longues stries.
        var layout = VilleLayout.Create(light);
        var walls = VilleBuildings.Build(layout, light, out _, out _).Pending().Concat(VilleAlley.Build(light).Kit.Pending())
            .Select(p => p.Instance).Where(i => i.Params.Y <= VilleMat.Tile && i.Trim.X != 0f).ToArray();
        Assert.True(walls.Length > 200, $"{walls.Length} murs seulement");
        Assert.All(walls, i => Assert.False(i.Params.Z is > 0f and < 0.5f && i.Params.W is >= 0f and < 1f, $"grille ({i.Params.Z} ; {i.Params.W})"));
    }

    [Fact]
    public void Every_material_can_be_read_where_a_ray_lands()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var source = "#define MAUS_RAYS\n" + ShaderLibrary.Resolve("ville_kit.hlsli", 0) + RayShader;
        Assert.NotEmpty(Compiler.Compile(source, "CheckCS", "test", "cs_5_0", ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor).ToArray());
    }

    [Fact]
    public void Numbers_written_in_both_languages_agree()
    {
        var walls = ShaderLibrary.Resolve("ville_materials.hlsli", 0);
        foreach (var coat in Enum.GetValues<VilleWallCoat>())
        {
            Assert.Equal((int)coat, Define(walls, "WALL_COAT_" + coat.ToString().ToUpperInvariant()));
        }

        Assert.Equal(VilleBuildingParts.CollarFirst, VilleMateriauxTests.Constant(walls, "WallCollarFirst"));
        Assert.Equal(VilleBuildingParts.CollarStep, VilleMateriauxTests.Constant(walls, "WallCollarStep"));

        var alley = ShaderLibrary.Resolve("ville_alley.hlsl", 0);
        Assert.Equal(VilleAlleyBuilder.Rust, Define(alley, "TRACE_RUST"));
        Assert.Equal(VilleAlleyBuilder.Damp, Define(alley, "TRACE_DAMP"));
        Assert.Equal(VilleAlleyBuilder.Soot, Define(alley, "TRACE_SOOT"));
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"static const int AlleyTraceCells = {VilleAlley.TraceCells};"), alley, StringComparison.Ordinal);
        Assert.Equal(VilleAlley.TraceCell, VilleMateriauxTests.Constant(alley, "AlleyTraceCell"));

        var props = ShaderLibrary.Resolve("ville_props.hlsl", 0);
        Assert.Equal(VilleProps.Face.Speed, VilleMateriauxTests.Constant(props, "PaintSpeed"));
        Assert.Equal(VilleProps.Face.Hours, VilleMateriauxTests.Constant(props, "PaintHours"));
        Assert.Equal(VilleProps.Face.Menu, VilleMateriauxTests.Constant(props, "PaintMenu"));
        Assert.Equal(VilleProps.Face.Guard, VilleMateriauxTests.Constant(props, "PaintGuard"));
        Assert.Equal(VilleProps.Face.Disc, VilleMateriauxTests.Constant(props, "PaintDisc"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_alley_is_the_same_at_every_build_and_stays_in_its_boxes(bool light)
    {
        var (kit, ground, _, data) = VilleAlley.Build(light);
        var again = VilleAlley.Build(light);
        Assert.Equal(kit.Pending().ToArray(), again.Kit.Pending().ToArray());
        Assert.Equal(ground.Pending().ToArray(), again.Ground.Pending().ToArray());
        Assert.Equal(data, again.Data);
        Assert.NotEmpty(VilleAlley.Clutter);
        Assert.All(VilleAlley.Clutter, box => Assert.True(box.Min.X >= 8f && box.Max.X <= VilleAlley.XEnd && box.Min.Z >= VilleAlley.ZMin - 0.01f && box.Max.Z <= VilleAlley.ZMax + 0.01f, $"{box}"));

        // Sous y = 0, l'image du sol le verrait ; hors de la boîte de son groupe, une pièce disparaîtrait au bord de l'image.
        foreach (var (group, world) in Corners(kit))
        {
            var (min, max) = kit.GroupBounds(group);
            Assert.True(world.Y > -0.005f, $"sous le sol : {world}");
            Assert.True(Vector3.Max(world, min - new Vector3(0.05f)) == world && Vector3.Min(world, max + new Vector3(0.05f)) == world, $"hors du groupe : {world}, boîte {min} à {max}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_black_planes_are_behind_all_of_the_alley_and_before_its_neighbours(bool light)
    {
        // Une fenêtre ou une porte derrière ces plans serait noire ; un volume voisin devant eux serait calculé pour rien.
        const float behind = VilleAlleyBacking.Depth;
        Assert.InRange(behind, 0.25f, VilleBuildings.AlleyInset);
        foreach (var (_, world) in Corners(VilleAlley.Build(light).Kit).Where(c => c.World.X > VilleLayout.FacadeX + behind && c.World.Y < VilleAlley.WallsTop))
        {
            Assert.True(world.X < VilleAlley.XEnd + behind && world.Z > VilleAlley.ZMin - behind && world.Z < VilleAlley.ZMax + behind, $"derrière les plans noirs : {world}");
        }

        foreach (var (_, world) in Corners(VilleAlleyBacking.Build()))
        {
            Assert.True(world.Y <= VilleAlley.WallsTop, $"plus haut que les murs : {world}");
            Assert.True(world.X >= VilleLayout.FacadeX + behind, $"dans la rue : {world}");
        }
    }

    // Les sommets de toutes les pièces d'un lot, de près et de moyenne distance, à leur place dans le monde.
    private static IEnumerable<(int Group, Vector3 World)> Corners(VilleKitBatch kit)
    {
        var cache = new Dictionary<(int, int), Vector3[]>();
        foreach (var (kind, group, i) in kit.Pending())
        {
            for (var level = 0; level < 2; level++)
            {
                if (!cache.TryGetValue((kind, level), out var positions))
                {
                    cache[(kind, level)] = positions = [.. kit.Positions(kind, level)];
                }

                foreach (var p in positions)
                {
                    var world = (p.X * i.AxisX) + (p.Y * i.AxisY) + (p.Z * i.AxisZ);
                    yield return (group, new Vector3(world.X + i.AxisX.W, world.Y + i.AxisY.W, world.Z + i.AxisZ.W));
                }
            }
        }
    }

    [Fact]
    public void The_street_is_skipped_only_when_the_alley_hides_all_of_it()
    {
        var random = new Random(3);
        var skipped = 0;
        for (var t = 60.0; t <= 96.0; t += 0.5)
        {
            var pose = VilleCamera.At(t);
            var viewProj = Matrix4x4.CreateLookAt(pose.Position, pose.Target, Vector3.UnitY)
                * Matrix4x4.CreatePerspectiveFieldOfView(pose.FovYDegrees * MathF.PI / 180f, 16f / 9f, VilleCamera.NearPlane, VilleCamera.FarPlane);
            if (!VilleAlley.HidesStreet(pose.Position, viewProj))
            {
                Assert.True(t < 90.0, $"la rue est encore dessinée à t = {t}");
                continue;
            }

            skipped++;
            for (var i = 0; i < 400; i++)
            {
                // Un point de la rue, et le rayon qui en vient : s'il entre par l'ouverture de la ruelle, il doit tomber hors de l'image.
                var point = new Vector3(7.4f - (15f * random.NextSingle()), 25f * random.NextSingle(), 200f * random.NextSingle());
                var toward = point - pose.Position;
                var gate = pose.Position + (toward * ((8f - pose.Position.X) / toward.X));
                if (gate.Z < VilleAlley.ZMin || gate.Z > VilleAlley.ZMax || gate.Y > 17.9f)
                {
                    continue;
                }

                var clip = Vector4.Transform(new Vector4(point, 1f), viewProj);
                Assert.False(clip.W > 0f && MathF.Abs(clip.X) < clip.W && MathF.Abs(clip.Y) < clip.W, $"{point} se voit à t = {t}");
            }
        }

        Assert.True(skipped > 5, $"{skipped} instants seulement");
    }

    private static string List(IEnumerable<string> values) => "{ " + string.Join(", ", values) + " }";

    private static int Define(string source, string name)
    {
        var match = Regex.Match(source, $@"#define {name} (\d+)");
        Assert.True(match.Success, name);
        return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>Un cas par colonne : aucune ne doit être rouge, et toutes doivent avoir été dessinées.</summary>
    private static void NoRed(byte[] pixels, int count)
    {
        for (var x = 0; x < count; x++)
        {
            Assert.True(pixels[x * 4] == 0 && pixels[(x * 4) + 3] == 255, $"cas {x}");
        }
    }
}
