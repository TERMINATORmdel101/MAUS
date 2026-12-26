using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;
using Vortice.D3DCompiler;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Murs et métal de la ville : deux voisins ne se ressemblent jamais, le shader relit exactement ce que le programme lui écrit, un panneau
/// reste lisible, et la ruelle tient dans ses boîtes.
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

    /// <summary>
    /// Un aménagement de magasin par colonne ; par ligne, le même rayon avec des pixels de 2 mm, puis de 12 cm. Rouge : sa lumière moyenne ; vert :
    /// de combien elle change d'un pas de 5 cm au suivant, le long des planches.
    /// </summary>
    private const string ShelfShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            int2 at = (int2)input.Position.xy;
            float mean = 0.0;
            float change = 0.0;
            [loop]
            for (int j = 0; j < 40; j++)
            {
                float before = 0.0;
                [loop]
                for (int i = 0; i < 120; i++)
                {
                    float2 here = float2(i * 0.05, 0.12 + 1.93 * (j + 0.5) / 40.0);
                    float light = Luminance(ShelfAlbedo(here, float2(0.3, 0.05), at.y % 2 == 0 ? 0.002 : 0.12, at.x, 1000.0 + 77.0 * (at.y / 2)));
                    mean += light / 4800.0;
                    change += i > 0 ? abs(light - before) / 4760.0 : 0.0;
                    before = light;
                }
            }

            return float4(mean, change, 0.0, 1.0);
        }
        """;

    /// <summary>L'aménagement que chaque magasin tire de sa graine.</summary>
    private const string ArrangementShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            return float4(ShelfArrangement(Seeds[(int)input.Position.x]) / 255.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>Cinq panneaux très vieux côte à côte : leur encre, et ce que l'âge en laisse (alpha).</summary>
    private const string SignShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            static const float Kinds[5] = { 0.0, 1.0, 2.0, 30.0, 40.0 };
            float2 at = input.Position.xy / 48.0;
            KitPixel p = (KitPixel)0;
            p.World = float3(at.x, 2.5 - at.y, 3.0);
            p.Normal = float3(0.0, 0.0, -1.0);
            p.UV = float2(frac(at.x), 1.0 - at.y);
            p.Material = MAT_ROADSIGN;
            p.Seed = 5.0 + floor(at.x);
            p.Trim = 0.97;
            p.Extra = float2(PaintSign, Kinds[(int)at.x]);
            PropSheet s = PaintedSheet(p);
            return float4(s.Coat, s.Kept);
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

    /// <summary>
    /// Un mur par ligne ; un étage, une travée et une place (dans l'axe, à côté) par colonne : blanc si le mur porte de la rouille ou de l'algue
    /// juste sous cette place.
    /// </summary>
    private const string TrailShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            int2 at = (int2)input.Position.xy;
            float4 grid = Walls[at.y * 3];
            float4 rest = Walls[at.y * 3 + 1];
            float4 place = Walls[at.y * 3 + 2];
            MatOpenings g;
            MatReadOpenings(grid.xyz, rest.xy, g);

            // Sous l'une des deux équerres, dix centimètres plus bas que le début de la trace.
            bool beside = at.x % 2 == 1;
            uint bay = (uint)at.x / 2;
            float along = place.x + place.y * (bay % Across + (beside ? 1.0 : 0.5)) + 0.335;
            float y = (beside ? place.w : place.z) + bay / Across * g.FloorHeight - 0.1;
            float2 trail = WallUnitTrails(g, (int)grid.w, along, y, rest.z, rest.w, 0.004);
            return float4(trail.x + trail.y > 0.0 ? 1.0 : 0.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>
    /// Lumière de chaque fenêtre dont la lampe est allumée, peinte ou vraie, sur deux octets ; bleu : sa case sur la façade, 255 pour le
    /// rez-de-chaussée.
    /// </summary>
    private const string BayShader = """

        // Params1 : normale de la façade ; Params2 : début et pas (signé) des travées, plancher du premier étage, hauteur d'étage.
        float4 BayPS(KitPixel p) : SV_Target
        {
            VilleMaterial m = (VilleMaterial)0;
            m.Normal = p.Normal;
            [branch]
            if ((int)(p.Material + 0.5) == MAT_GLASS)
            {
                m = MatGlass(p.World, p.Normal, p.Seed, RoomRadiance(p, p.UV, p.Color.xy, p.Color.z, p.Extra.x, p.Extra.y), Time);
            }
            else
            {
                PaintFacade(m, p);
            }

            float along = abs(p.Normal.x) >= abs(p.Normal.z) ? p.World.z : p.World.x;
            float2 cell = floor((float2(p.World.y, along) - Params2.zx) / Params2.wy);
            float bay = cell.x < 0.0 ? 255.0 : (RoomState(p.Seed, cell.x, cell.y).x == 1.0 ? cell.x * 16.0 + cell.y + 1.0 : 0.0);
            uint light = (uint)round(sqrt(saturate(Luminance(m.Emissive) / 8.0)) * 65535.0);
            return float4(light & 255u, light >> 8, dot(p.Normal, Params1.xyz) > 0.9 ? bay : 0.0, 255.0) / 255.0;
        }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_wall_looks_like_one_already_built_near_it(bool light)
    {
        // Le choix d'un mur s'arrête après soixante-quatre tirages et garde le dernier : c'est ici qu'un échec se voit.
        var layout = VilleLayout.Create(light);
        var rows = VilleBuildings.WallRows(layout);
        Assert.True(rows.Count > 2 && rows.Sum(r => r.Count) > 40, $"{rows.Count} rangées, {rows.Sum(r => r.Count)} murs");
        Assert.Equal(rows.SelectMany(r => r), VilleBuildings.WallRows(layout).SelectMany(r => r));
        for (var r = 0; r < rows.Count; r++)
        {
            for (var i = 1; i < rows[r].Count; i++)
            {
                var wall = rows[r][i];
                for (var k = Math.Max(0, i - 3); k < i; k++)
                {
                    Assert.False(wall.SameWall(rows[r][k]) || wall.SameTint(rows[r][k]), $"rangée {r} : les murs {k} et {i} se ressemblent");
                }

                Assert.True(Math.Abs(wall.Wear - rows[r][i - 1].Wear) >= 2, $"rangée {r} : les murs {i - 1} et {i} ont le même âge");
                Assert.DoesNotContain(rows[r].Take(i), other => wall.SameWall(other) && wall.SameTint(other));
            }
        }

        // Des briques rapportées de la même photo ne se verraient pas : le shader ramène ces deux nombres à cinq photos (WallAmong).
        Assert.All(rows.SelectMany(r => r).Where(w => w.Material == VilleMat.Brick), w => Assert.NotEqual(w.Skin % 5, w.Other % 5));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_street_has_walls_of_every_kind_and_every_age(bool light)
    {
        var walls = VilleBuildings.StreetWalls(VilleLayout.Create(light));
        Assert.True(walls.Count > 20, $"{walls.Count} murs seulement");

        // Des murs presque sains, d'autres en ruine ; et assez de photos et de coffrages pour ne pas s'y retrouver.
        Assert.Contains(walls, w => w.Wall.Wear <= 2);
        Assert.Contains(walls, w => w.Wall.Wear >= 6);
        Assert.All(walls, w => Assert.InRange(w.Wall.Wear, 1, 7));
        Assert.True(walls.Select(w => (w.Wall.Material, w.Wall.Skin)).Distinct().Count() >= 10);
        Assert.Equal(4, walls.Select(w => w.Wall.Material).Distinct().Count());
    }

    [Fact]
    public void A_course_of_bricks_is_as_high_as_a_real_one()
    {
        // À l'échelle de leur photo, certaines briques auraient neuf centimètres de haut : la rue en paraîtrait plus petite.
        var source = ShaderLibrary.Resolve("ville_materials.hlsli", 0);
        var courses = Table(source, "WallCourse");
        var rows = Table(source, "WallRows");
        var sizes = Table(source, "ScanSize");
        Assert.Equal(5, courses.Length);
        Assert.Equal(5, rows.Length);
        for (var i = 0; i < courses.Length; i++)
        {
            Assert.InRange(courses[i], 0.065f, 0.08f);

            // Une photo trop agrandie serait floue, trop réduite elle se répéterait plus vite.
            Assert.InRange(courses[i] / (sizes[i] / rows[i]), 0.75f, 1.35f);
        }
    }

    [WarpFact]
    public void A_road_sign_stays_readable_however_old_it_is()
    {
        const int Side = 48;
        float[] kinds = [0f, 1f, 2f, 30f, 40f];
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_props.hlsl", 0) + SignShader, Side * kinds.Length, Side);
        for (var k = 0; k < kinds.Length; k++)
        {
            // Loin du bord et des deux boulons, rien n'efface plus de quatre dixièmes de l'encre.
            for (var y = 0; y < Side; y++)
            {
                for (var x = 0; x < Side; x++)
                {
                    var at = new Vector2((x + 0.5f) / Side - 0.5f, 0.5f - ((y + 0.5f) / Side)) * 0.6f;
                    if (at.Length() < 0.255f && new Vector2(at.X, MathF.Abs(at.Y) - 0.252f).Length() > 0.03f)
                    {
                        Assert.True(Read(k, at)[3] >= 152, $"panneau {kinds[k]}, {at} : {Read(k, at)[3]}");
                    }
                }
            }

            Assert.True(Red(Read(k, new(0.252f, 0f))) || k == 0, $"l'anneau du panneau {kinds[k]} n'est pas rouge");
        }

        // La barre blanche du sens interdit ; la croix de l'arrêt interdit, la barre seule du stationnement, qui descend vers la droite.
        Assert.True(Read(0, Vector2.Zero)[2] > 150 && Red(Read(0, new(0.1f, 0.12f))));
        Assert.True(Red(Read(1, new(0.1f, 0.1f))) && Red(Read(1, new(-0.1f, 0.1f))) && Blue(Read(1, new(0.13f, 0f))));
        Assert.True(Blue(Read(2, new(0.1f, 0.1f))) && Red(Read(2, new(-0.1f, 0.1f))) && Blue(Read(2, new(0.13f, 0f))));

        ReadOnlySpan<byte> Read(int sign, Vector2 at)
        {
            var x = (int)(((at.X / 0.6f) + 0.5f) * Side) + (sign * Side);
            var y = (int)((0.5f - (at.Y / 0.6f)) * Side);
            return pixels.AsSpan(((y * Side * kinds.Length) + x) * 4, 4);
        }

        static bool Red(ReadOnlySpan<byte> c) => c[0] > 70 && c[2] < 30;

        static bool Blue(ReadOnlySpan<byte> c) => c[2] > 70 && c[0] < 30;
    }

    [WarpFact]
    public void Shop_shelves_keep_their_light_far_away_and_lose_their_detail()
    {
        const int Arrangements = 5;
        const int Seeds = 4;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_buildings.hlsl", 0) + ShelfShader, Arrangements, Seeds * 2);
        for (var i = 0; i < Arrangements * Seeds; i++)
        {
            var (style, row) = (i % Arrangements, i / Arrangements * 2);
            var near = pixels.AsSpan(((row * Arrangements) + style) * 4, 2);
            var far = pixels.AsSpan((((row + 1) * Arrangements) + style) * 4, 2);

            // La même lumière à un cinquième près : la vitrine ne change pas d'éclat quand la caméra avance. Et plus de quoi scintiller.
            Assert.InRange(near[0], 15, 120);
            Assert.InRange(far[0], near[0] * 0.8f, near[0] * 1.2f);
            Assert.True(far[1] * 3 < near[1], $"aménagement {style}, tirage {row / 2} : {far[1]} contre {near[1]}");
        }
    }

    [WarpFact]
    public void Shops_of_the_street_do_not_all_sell_from_the_same_shelves()
    {
        var shops = VilleLayout.Create(light: false).Shops.Where(s => s.Open && s.Kind is 0 or 2 && s.Center.Z is > 0f and < 125f).ToArray();
        var table = $"\nstatic const float Seeds[{shops.Length}] = {List(shops.Select(s => s.Seed + ".0"))};\n";
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_buildings.hlsl", 0) + table + ArrangementShader, shops.Length, 2);
        var chosen = shops.Select((shop, i) => (shop.Center.X, Kind: pixels[i * 4])).ToArray();
        Assert.Equal(4, chosen.Select(c => c.Kind).Distinct().Count());

        // Du trottoir où marche la caméra, deux vitrines de suite ne se ressemblent pas.
        var near = chosen.Where(c => c.X > 0f).Select(c => c.Kind).ToArray();
        Assert.All(near.Zip(near.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
    }

    [Fact]
    public void In_light_mode_the_two_long_fronts_beside_the_walk_are_lit()
    {
        var shops = VilleLayout.Create(light: true).Shops.Where(s => s.Center.X > 0f).ToArray();

        // À gauche au début de la marche, puis contre la ruelle : sans ces deux vitrines, tout un bord de l'image serait noir.
        foreach (var z in new[] { 42f, 115f })
        {
            var shop = Assert.Single(shops, s => MathF.Abs(s.Center.Z - z) < s.Size.X / 2f);
            Assert.True(shop.Open && shop.Color.Length() > 1f && shop.Size.X > 6f, $"z {z} : {shop}");
        }

        // Il reste des rideaux baissés : une rue où tout est ouvert ne serait pas vraie.
        Assert.Contains(shops, s => !s.Open);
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
    public void Rust_runs_down_a_wall_only_where_an_air_conditioner_can_hang()
    {
        // Les façades de la rue, telles que VilleBuildings les pose. Le mur ne sait pas quelle enseigne ou quel balcon a pris la place d'un
        // climatiseur ; mais aux places où il en attend, chaque appareil posé a sa trace, et rien ne coule dans une baie étroite, sous un appui
        // trop bas ni au-dessus des dernières fenêtres. Aucun immeuble n'a de baie si étroite : chaque mur de brique ou d'enduit a donc ici un
        // double, à un kilomètre des appareils, dont les baies font 0,8 m.
        var pieces = VilleBuildings.Build(VilleLayout.Create(light: false), false, out _, out var parts).Pending().ToArray();
        var units = pieces.Where(p => p.Kind == parts.AirUnit).Select(p => p.Instance).ToArray();
        var storeys = pieces.Where(p => IsBay(p.Instance)).ToLookup(p => p.Instance.Params.X, p => (int)p.Instance.Params.Z);
        var attics = pieces.Where(p => p.Kind == parts.Mansard).Select(p => p.Group).ToHashSet();
        var street = pieces.Where(p => p.Kind == parts.Proxy && p.Instance.AxisZ.X != 0f).ToArray();
        var walls = street.Select(p => (p.Group, Own: p.Instance))
            .Concat(street.Where(p => !Outside(p.Instance)).Select(p => (p.Group, Own: Narrow(p.Instance))))
            .Select(w => (w.Own, Grid: BayGrid.Of(w.Own), Attic: attics.Contains(w.Group))).ToArray();

        // Deux étages de plus que l'immeuble le plus haut, et deux places par travée.
        var (floors, across) = (storeys.Max(s => s.Max()) + 3, walls.Max(w => w.Grid.Bays));
        var width = floors * across * 2;

        // Sous l'équerre de l'appareil : la hauteur où commence sa trace, dans l'axe d'une baie puis à côté.
        static bool Outside(in VilleInstance wall) => wall.Params.Y is VilleMat.Concrete or VilleMat.Tile;
        static VilleInstance Narrow(VilleInstance wall)
        {
            wall.Params.W -= MathF.Floor(wall.Params.W - 100f + 0.001f) - 8f;
            wall.Params.Z += 1000f;
            return wall;
        }

        static Vector4 Places(in VilleInstance wall, BayGrid g) =>
            new(g.Origin, g.Pitch * g.Direction, g.Ground + (Outside(wall) ? 0.02f : g.Sill - 0.02f), g.Ground + g.Sill - 0.15f);
        var numbers = walls.SelectMany(w => new[]
        {
            new Vector4(w.Own.Trim.X, w.Own.Trim.Y, w.Own.Trim.Z, w.Own.Params.Y),
            new Vector4(w.Own.Params.Z, w.Own.Params.W, w.Own.Params.X, w.Own.Color.W),
            Places(w.Own, w.Grid),
        }).Select(v => string.Create(CultureInfo.InvariantCulture, $"float4({v.X:R}, {v.Y:R}, {v.Z:R}, {v.W:R})"));
        var tables = $"\n\nstatic const uint Across = {across};\nstatic const float4 Walls[{walls.Length * 3}] = {List(numbers)};\n";
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_materials.hlsli", 0) + tables + TrailShader, width, walls.Length);

        var (hung, refused) = (0, 0);
        for (var i = 0; i < walls.Length; i++)
        {
            // Le mur ne sait pas non plus qu'un toit à la Mansart prend l'étage du haut.
            var (wall, g, attic) = walls[i];
            var (places, last) = (Places(wall, g), storeys[wall.Params.X].Max() + (attic ? 1 : 0));
            for (var x = 0; x < width; x++)
            {
                var (k, j, beside) = (x / 2 / across, x / 2 % across, x % 2 == 1);
                if (j >= g.Bays || (beside && !Outside(wall)))
                {
                    continue;
                }

                var along = places.X + (places.Y * (j + (beside ? 1f : 0.5f)));
                var from = (beside ? places.W : places.Z) + (k * g.Floor);
                var trail = pixels[((i * width) + x) * 4] != 0;
                var unit = units.Any(u => u.AxisX.W * wall.AxisX.W > 0f
                    && MathF.Abs(u.AxisZ.W - along) < 0.05f && u.AxisY.W > from && u.AxisY.W < from + 0.35f);
                var impossible = k > last || (Outside(wall) ? !beside && g.Sill <= 0.95f : g.Width < 0.85f);
                Assert.False(impossible ? unit || trail : unit && !trail, $"mur {i}, étage {k}, travée {j} : climatiseur {unit}, trace {trail}");
                hung += unit ? 1 : 0;
                refused += impossible ? 1 : 0;
            }
        }

        Assert.True(hung > 50 && refused > 500, $"{hung} climatiseurs et {refused} places refusées seulement");
    }

    [WarpTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_painted_facade_shines_like_the_windows_that_take_its_place(bool light)
    {
        // Au loin, un immeuble n'est qu'une boîte peinte ; quand la caméra approche, ses vraies baies la remplacent en une seule image. Chaque
        // façade du trajet est dessinée des deux façons à cet instant : ses fenêtres allumées donnent la même lumière, à un quart près. Ses
        // vitrines peintes, vives de loin, sont alors éteintes : les vraies, que la rue montre de biais, n'y donnent presque rien.
        const int Side = 512;
        var shape = VilleBuildings.Build(VilleLayout.Create(light), light, out _, out var parts).Shape();
        var pieces = Array.ConvertAll(shape.Pieces, p => p.Instance);
        var limit = VilleBuildings.MidDistance * (light ? 0.7f : 1f);
        var path = VilleRayGeometry.CameraPath();
        var facades = new List<(float Z, float Time, int Lamps, double Painted, double Real, double Shops, double ShopsAfar)>();
        Warp.Run(() =>
        {
            var source = (light ? "#define MAUS_LIGHT\n" : "") + ShaderLibrary.Resolve("ville_buildings.hlsl", 0) + BayShader;
            var (vs, ps) = (Warp.Compile(source, "KitVS", "vs_5_0"), Warp.Compile(source, "BayPS", "ps_5_0"));
            using var device = Warp.Device(GpuApi.Direct3D11, Side, Side);
            using var pipeline = device.CreatePipeline(new GraphicsPipelineDesc("Baies", vs, ps, VilleKitBatch.Layout,
                BlendMode.Opaque, DepthMode.TestWrite, CullMode.Back, [PixelFormat.Rgba8Unorm], PixelFormat.D32Float));
            using var depth = device.CreateTexture(TextureDesc.DepthTarget(Side, Side, "Profondeur"));
            using var vertices = Upload(device, shape.Vertices, BufferUsage.Vertex, 36);
            using var indices = Upload(device, shape.Indices, BufferUsage.Index, 4);
            using var instances = Upload(device, pieces, BufferUsage.Vertex, VilleInstance.Stride);
            foreach (var group in Enumerable.Range(0, pieces.Length).GroupBy(i => shape.Pieces[i].Group))
            {
                var (min, max) = shape.Groups[group.Key];
                var time = Array.FindIndex(path, at => Vector3.Distance(at, Vector3.Clamp(at, min, max)) < limit);
                var box = group.Where(i => shape.Pieces[i].Kind == parts.Proxy).ToArray();
                if (time < 1 || box.Length == 0)
                {
                    continue;
                }

                var (eye, wall) = (path[time], pieces[box[0]]);
                var (along, up, outward) = (Axis(wall.AxisX), Axis(wall.AxisY), Axis(wall.AxisZ));
                var center = new Vector3(wall.AxisX.W, wall.AxisY.W, wall.AxisZ.W) + (outward / 2f);
                if (Vector3.Dot(eye - center, outward) <= 0f)
                {
                    continue;
                }

                // La boîte peinte, puis les vraies baies et leurs murs : ni balcon, ni escalier, ni climatiseur, ni descente d'eau devant elles.
                // Et la boîte encore, vue de 90 m plus loin.
                var grid = BayGrid.Of(wall);
                var bays = group.Where(i => IsBay(pieces[i]) && pieces[i].Params.X == wall.Params.X).ToArray();
                var painted = Lamps(eye, box, kind => kind.Far);
                var afar = Lamps(eye - new Vector3(0f, 0f, 90f), box, kind => kind.Far);
                var real = Lamps(eye, [.. bays, .. group.Where(i => shape.Pieces[i].Kind == parts.Facade)], kind => kind.Mid);
                var lit = bays.Select(i => (int)((pieces[i].Params.Z * 16f) + pieces[i].Params.W + 1f)).Where(real.ContainsKey).ToArray();
                facades.Add((center.Z, time * 0.25f, lit.Length, lit.Sum(painted.GetValueOrDefault), lit.Sum(real.GetValueOrDefault),
                    painted.GetValueOrDefault(255), afar.GetValueOrDefault(255)));

                Dictionary<int, double> Lamps(Vector3 from, int[] drawn, Func<(int Near, int Mid, int Far), int> level)
                {
                    // L'image ne montre que cette façade, si étroite qu'elle paraisse de biais.
                    var view = Matrix4x4.CreateLookAt(from, center, Vector3.UnitY);
                    var half = Vector2.Zero;
                    foreach (var corner in new[] { along + up, along - up, up - along, -along - up })
                    {
                        var at = Vector3.Transform(center + (corner / 2f), view);
                        half = Vector2.Max(half, Vector2.Abs(new Vector2(at.X, at.Y) / at.Z));
                    }

                    var proj = Matrix4x4.CreatePerspective(60f * half.X, 60f * half.Y, 30f, 1000f);
                    var constants = new FrameConstants
                    {
                        Proj = proj,
                        ViewProj = view * proj,
                        CameraPos = from,
                        Params1 = new Vector4(Vector3.Normalize(outward), 0f),
                        Params2 = new Vector4(grid.Origin, grid.Pitch * grid.Direction, grid.Ground, grid.Floor),
                    };
                    device.BeginFrame();
                    var cmd = device.Commands;
                    cmd.SetRenderTarget(device.BackBuffer, depth);
                    cmd.Clear(device.BackBuffer, ColorF.Transparent);
                    cmd.ClearDepth(depth, 1f);
                    cmd.SetPipeline(pipeline);
                    cmd.SetConstants(0, constants);
                    cmd.SetConstants(1, new VilleShared { Weather = new Vector4(1f, 1f, 1f, 0f) });
                    cmd.SetVertexBuffer(0, vertices, 36);
                    cmd.SetVertexBuffer(1, instances, VilleInstance.Stride);
                    cmd.SetIndexBuffer(indices);
                    foreach (var i in drawn)
                    {
                        var (first, count) = shape.Meshes[level(shape.Kinds[shape.Pieces[i].Kind])];
                        cmd.DrawIndexed(count, 1, first, 0, i);
                    }

                    var pixels = device.ReadTexture(device.BackBuffer);
                    device.Present();
                    device.WaitIdle();
                    var sums = new Dictionary<int, double>();
                    for (var i = 0; i < pixels.Length; i += 4)
                    {
                        if (pixels[i + 2] is var bay and not 0)
                        {
                            var root = (pixels[i] + (pixels[i + 1] * 256.0)) / 65535.0;
                            sums[bay] = sums.GetValueOrDefault(bay) + (root * root * 8.0 / (Side * Side));
                        }
                    }

                    return sums;
                }
            }
        });

        // Avec peu de fenêtres, le hasard d'une seule pièce compte trop ; vues de trop biais, elles ne montrent plus rien.
        var bright = facades.Where(f => f.Lamps >= 6 && f.Real > 1e-4).ToArray();
        Assert.True(bright.Length > 8, $"{bright.Length} façades seulement");
        Assert.All(bright, f => Assert.InRange(f.Painted / f.Real, 0.75, 1.25));
        Assert.InRange(facades.Sum(f => f.Painted) / facades.Sum(f => f.Real), 0.9, 1.1);
        Assert.True(facades.Sum(f => f.ShopsAfar) > 0.5, $"les vitrines peintes ne donnent que {facades.Sum(f => f.ShopsAfar)} de loin");
        Assert.All(facades, f => Assert.InRange(f.Shops, 0.0, 0.001));

        static Vector3 Axis(Vector4 axis) => new(axis.X, axis.Y, axis.Z);

        static IBuffer Upload<T>(IGpuDevice device, T[] data, BufferUsage usage, int stride)
            where T : unmanaged
        {
            var bytes = MemoryMarshal.AsBytes(data.AsSpan());
            return device.CreateBuffer(new BufferDesc(bytes.Length, usage, stride, "Pièces"), bytes);
        }
    }

    [WarpFact]
    public void The_depth_of_a_piece_is_exact_to_its_last_digits()
    {
        // Deux faces à un millimètre l'une de l'autre ne se séparent que si la profondeur de chacune est juste au dernier chiffre près.
        const int Count = 64;
        var random = new Random(1);
        var pose = VilleCamera.At(60.0);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(pose.FovYDegrees * MathF.PI / 180f, 16f / 9f, VilleCamera.NearPlane, VilleCamera.FarPlane);
        proj.M31 = 0.0003f;
        var constants = new FrameConstants { View = pose.ViewMatrix(), Proj = proj, ViewProj = pose.ViewMatrix() * proj };
        var forward = Vector3.Normalize(pose.Target - pose.Position);
        var cases = Enumerable.Range(0, Count).Select(i =>
        {
            var at = pose.Position + (forward * (3f + (25f * random.NextSingle()))) + new Vector3(random.NextSingle() - 0.5f, random.NextSingle(), random.NextSingle());
            var (dx, dy, dz) = ((double)pose.Position.X - pose.Target.X, (double)pose.Position.Y - pose.Target.Y, (double)pose.Position.Z - pose.Target.Z);
            var distance = -((((at.X - (double)pose.Position.X) * dx) + ((at.Y - (double)pose.Position.Y) * dy) + ((at.Z - (double)pose.Position.Z) * dz)) / Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz)));
            return (At: at, Depth: (float)((proj.M43 / distance) - proj.M33));
        }).ToArray();
        static string Bits(float value) => $"asfloat({BitConverter.SingleToUInt32Bits(value)}u)";
        var source = ShaderLibrary.Resolve("ville_kit.hlsli", 0) + $$"""

            static const float3 Points[{{Count}}] = {{List(cases.Select(c => $"float3({Bits(c.At.X)}, {Bits(c.At.Y)}, {Bits(c.At.Z)})"))}};
            static const float Depths[{{Count}}] = {{List(cases.Select(c => Bits(c.Depth)))}};

            float4 CheckPS(FullscreenOut input) : SV_Target
            {
                int i = (int)input.Position.x;
                KitVertex v = (KitVertex)0;
                v.Position = Points[i];
                v.Normal = float3(0.0, 1.0, 0.0);
                v.AxisX = float4(1.0, 0.0, 0.0, 0.0);
                v.AxisY = float4(0.0, 1.0, 0.0, 0.0);
                v.AxisZ = float4(0.0, 0.0, 1.0, 0.0);
                float4 clip = KitVS(v).Position;
                return float4(abs(clip.z / clip.w - Depths[i]) < 2.5e-7 ? 0.0 : 1.0, 0.0, 0.0, 1.0);
            }
            """;
        NoRed(Warp.Draw(source, Count, 2, constants), Count);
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
    public void From_afar_in_light_mode_only_the_entrance_of_the_alley_remains()
    {
        // Passé quarante-cinq mètres, la ruelle ne se voit plus que par l'arête de ses deux murs et l'enseigne qui en dépasse.
        var kit = VilleAlley.Build(light: true).Kit;
        var far = kit.Pending().Where(p => kit.Positions(p.Kind, 2).Any()).ToArray();
        Assert.Single(far.Select(p => p.Group).Where(g => kit.GroupBounds(g).Max.X > 12f).Distinct());
        Assert.InRange(far.Length, 4, 24);
        Assert.Contains(far, p => p.Instance.AxisZ.W < VilleAlley.ZMin + 1.2f && p.Instance.Params.Y <= VilleMat.Tile);
        Assert.Contains(far, p => p.Instance.AxisZ.W > VilleAlley.ZMax - 1.2f && p.Instance.Params.Y <= VilleMat.Tile);
    }

    /// <summary>
    /// De loin, la profondeur ne sépare plus deux faces trop proches : elles passent l'une devant l'autre d'une image à la suivante. La vitrine des
    /// distributeurs, le ventilateur des climatiseurs et la vasque des lampadaires clignotaient ainsi.
    /// </summary>
    [Fact]
    public void Meshes_seen_from_afar_keep_their_materials_a_centimetre_apart()
    {
        var close = new List<string>();
        var layout = VilleLayout.Create(false);
        foreach (var shape in new[] { VilleProps.Build(layout, false).Shape(), VilleBuildings.Build(layout, false, out _, out _).Shape() })
        {
            foreach (var mesh in shape.Kinds.SelectMany(k => new[] { k.Mid, k.Far }).Where(m => m >= 0).Distinct())
            {
                Vector3 At(uint vertex, int from) => new(shape.Vertices[(vertex * 9) + from], shape.Vertices[(vertex * 9) + from + 1], shape.Vertices[(vertex * 9) + from + 2]);
                var (first, count) = shape.Meshes[mesh];
                var faces = shape.Indices.Skip(first).Take(count).Chunk(3)
                    .Select(v => (A: At(v[0], 0), B: At(v[1], 0), C: At(v[2], 0), Normal: At(v[0], 3), Mat: shape.Vertices[(v[0] * 9) + 8])).ToArray();
                foreach (var f in faces)
                {
                    var center = (f.A + f.B + f.C) / 3f;
                    foreach (var g in faces.Where(g => g.Mat != f.Mat && Vector3.Dot(g.Normal, f.Normal) > 0.999f))
                    {
                        var gap = MathF.Abs(Vector3.Dot(center - g.A, g.Normal));
                        if (gap < 0.009f && Inside(center, g.A, g.B, g.C, g.Normal))
                        {
                            close.Add($"matières {f.Mat} et {g.Mat} à {gap * 1000f:0.0} mm, vers {center}");
                        }
                    }
                }
            }
        }

        Assert.True(close.Count == 0, string.Join("\n", close.Distinct()));

        static bool Inside(Vector3 p, Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
        {
            var x = Vector3.Dot(Vector3.Cross(b - a, p - a), normal);
            var y = Vector3.Dot(Vector3.Cross(c - b, p - b), normal);
            var z = Vector3.Dot(Vector3.Cross(a - c, p - c), normal);
            return (x > 0f && y > 0f && z > 0f) || (x < 0f && y < 0f && z < 0f);
        }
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
        Assert.Equal(VilleProps.Face.Sign, VilleMateriauxTests.Constant(props, "PaintSign"));
        Assert.Equal(VilleProps.Face.Hours, VilleMateriauxTests.Constant(props, "PaintHours"));
        Assert.Equal(VilleProps.Face.Menu, VilleMateriauxTests.Constant(props, "PaintMenu"));
        Assert.Equal(VilleProps.Face.Guard, VilleMateriauxTests.Constant(props, "PaintGuard"));
        Assert.Equal(VilleProps.Face.Manhole, VilleMateriauxTests.Constant(props, "IronManhole"));
        Assert.Equal(VilleProps.Face.Drain, VilleMateriauxTests.Constant(props, "IronDrain"));
        Assert.Equal(VilleProps.Face.Cover, VilleMateriauxTests.Constant(props, "IronCover"));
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
        Assert.Equal(VilleAlley.Clutter, again.Builder.Clutter);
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
    public void The_sill_ends_seen_from_the_walk_catch_the_lamps_of_the_alley(bool light)
    {
        // Les lampes effleurent un bout tourné droit vers l'entrée de la ruelle : presque noir, il se voit comme un trou dans le mur.
        var shape = VilleAlley.Build(light).Kit.Shape();
        var stone = new Vector4(0f, 0f, 0f, 0.7f);
        var sills = shape.Pieces.Where(p => p.Instance.Params.Y == VilleMat.Stone && p.Instance.Trim == stone).ToArray();
        Assert.True(sills.Length >= 3, $"{sills.Length} appuis");
        foreach (var (kind, _, i) in sills)
        {
            var (first, count) = shape.Meshes[shape.Kinds[kind].Near];
            var ends = 0;
            for (var t = first; t < first + count; t += 3)
            {
                Vector3 Read(int corner, int field) => new(shape.Vertices.AsSpan((9 * (int)shape.Indices[t + corner]) + field, 3));
                Vector4 World(Vector3 v) => (v.X * i.AxisX) + (v.Y * i.AxisY) + (v.Z * i.AxisZ);

                // Une face hors du mur (l'origine de la pièce est à son nu) et tournée vers la caméra, qui marche vers x.
                var center = (Read(0, 0) + Read(1, 0) + Read(2, 0)) / 3f;
                var turned = World(Read(0, 3));
                var normal = Vector3.Normalize(new Vector3(turned.X, turned.Y, turned.Z));
                if (center.Z <= 0f || normal.X > -0.2f)
                {
                    continue;
                }

                // Même calcul que LightAt (ville_alley.hlsl), sans la couleur.
                var place = World(center);
                var point = new Vector3(place.X + i.AxisX.W, place.Y + i.AxisY.W, place.Z + i.AxisZ.W);
                var received = VilleAlley.Lights.Sum(l =>
                {
                    var to = l.Position - point;
                    var fade = MathF.Max(0f, 1f - (to.LengthSquared() / (l.Radius * l.Radius)));
                    return MathF.Max(0f, Vector3.Dot(normal, Vector3.Normalize(to))) * l.Intensity * fade * fade / (1f + to.LengthSquared());
                });
                Assert.True(received > 0.1f, $"bout d'appui dans le noir en {point} : {received}");
                ends++;
            }

            Assert.Equal(2, ends);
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

    private static float[] Table(string source, string name) =>
        [.. Regex.Match(source, $@"static const float {name}\[\d+\] = \{{([^}}]*)\}}").Groups[1].Value.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture))];

    private static string List(IEnumerable<string> values) => "{ " + string.Join(", ", values) + " }";

    /// <summary>Une vraie baie : Color porte sa largeur, sa hauteur et la profondeur de sa pièce, Params.zw son étage et sa travée.</summary>
    private static bool IsBay(in VilleInstance i) =>
        i.Params.W < 100f && i.Params.Y is VilleMat.Stone or VilleMat.Concrete or VilleMat.Trim && i.Color.W > 5f && i.Color.Z is >= 3f and <= 6.6f;

    /// <summary>La grille des baies d'une façade, relue de ce que porte sa boîte peinte (comme MatReadOpenings).</summary>
    private readonly record struct BayGrid(float Pitch, float Floor, float Ground, int Bays, float Origin, float Direction, float Width, float Sill)
    {
        public static BayGrid Of(in VilleInstance wall)
        {
            var (bays, turned) = (MathF.Floor((wall.Trim.Z / 10f) + 0.001f), wall.Params.Z > 5000f);
            var code = wall.Params.W - 100f;
            var width = MathF.Floor(code + 0.001f);
            var sill = VilleBuildings.SillRise(wall.Trim.Y, MathF.Round((code - width) * 100f) / 10f);
            var origin = wall.Params.Z - (turned ? 10000f : 0f);
            return new(wall.Trim.X, wall.Trim.Y, wall.Trim.Z - (bays * 10f), (int)bays, origin, turned ? -1f : 1f, width / 10f, sill);
        }
    }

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
