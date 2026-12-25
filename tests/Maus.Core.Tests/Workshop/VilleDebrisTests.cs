using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;
using Vortice.D3DCompiler;

namespace Maus.Core.Tests.Workshop;

/// <summary>Déchets et débris de la ville (module debris) : toujours les mêmes, posés sur le sol ou sur un autre, et jamais là où ils gêneraient.</summary>
[Collection(WarpAlone.Name)]
public class VilleDebrisTests
{
    private static readonly Lazy<Litter> s_normal = new(() => Litter.Create(light: false));
    private static readonly Lazy<Litter> s_light = new(() => Litter.Create(light: true));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_same_litter_lies_there_at_every_load(bool light)
    {
        var first = Of(light);
        var second = Litter.Create(light);
        Assert.Equal(first.Pieces, second.Pieces);
        Assert.Equal(first.Flat.Pending().ToArray(), second.Flat.Pending().ToArray());
        Assert.Equal(first.Solid.Pending().ToArray(), second.Solid.Pending().ToArray());
    }

    [Fact]
    public void The_light_mode_keeps_a_third_of_the_pieces_with_simpler_shapes()
    {
        var normal = Of(false);
        var light = Of(true);
        Assert.InRange(normal.Pieces.Count, 400, 1200);
        Assert.InRange(light.Pieces.Count, 80, normal.Pieces.Count / 3);
        Assert.True(light.Vertices(0) * 4 < normal.Vertices(0), $"{light.Vertices(0)} sommets en mode léger, {normal.Vertices(0)} sinon");

        // Ce qui est posé à la main reste, même si un trou ou un meuble a pris sa place : il va juste à côté.
        foreach (var shape in new[] { "sac-poubelle", "carton aplati", "carton éventré", "cartons adossés", "palette", "planche", "parapluie", "journal", "journal froissé", "sac noué", "feuille", "bouteille cassée", "éclats de verre" })
        {
            Assert.Contains(light.Pieces, piece => piece.Shape == shape);
            Assert.Contains(normal.Pieces, piece => piece.Shape == shape);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_piece_touches_what_carries_it(bool light)
    {
        // Ni flottant, ni enfoncé : le point le plus bas des vrais sommets est au sol, à quelques millimètres près ; les formes simples du
        // lointain, au centimètre. Un sac posé sur d'autres s'y enfonce de sept centimètres : ses formes lointaines ont plus de marge.
        var litter = Of(light);
        foreach (var piece in litter.Pieces)
        {
            Assert.Equal(VilleDebrisGround.FloorAt(new Vector2(piece.Center.X, piece.Center.Y)), piece.Floor);
            for (var level = 0; level < 3; level++)
            {
                var points = litter.World(piece, level).ToArray();
                if (points.Length == 0)
                {
                    continue;
                }

                var gap = points.Min(p => p.Y) - piece.Floor - piece.Support;
                Assert.True(MathF.Abs(gap) < (level == 0 ? 0.004f : piece.Support > 0f ? 0.03f : 0.01f), $"{Name(piece)}, détail {level} : {gap * 1000f:0.0} mm entre la pièce et son appui");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_lies_on_a_pile_is_held_from_both_sides(bool light)
    {
        // Posé sur d'autres volumes : ils montent plus haut que son point le plus bas, et il ne dépasse pas tout d'un seul côté.
        var litter = Of(light);
        var piled = litter.Pieces.Where(piece => piece.Support > 0f).ToArray();
        Assert.NotEmpty(piled);
        foreach (var piece in piled)
        {
            var below = litter.Pieces.Where(other => other.Solid && other.Support == 0f && Overlap(other, piece) && other.Max.Y > piece.Min.Y).ToArray();
            Assert.True(below.Length > 0, $"{Name(piece)} : rien dessous");
            Assert.InRange(piece.Support, 0.1f, 0.45f);
            var under = new Vector2(below.Average(other => other.Center.X), below.Average(other => other.Center.Y));
            Assert.True(Vector2.Distance(under, piece.Center) < 0.3f, $"{Name(piece)} : à {Vector2.Distance(under, piece.Center):0.00} m de ses appuis");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nothing_lies_in_the_way_of_the_camera(bool light)
    {
        var path = Enumerable.Range(0, 961).Select(t => VilleCamera.At(t * 0.1).Position).Select(p => new Vector2(p.X, p.Z)).ToArray();
        var litter = Of(light);
        foreach (var piece in litter.Pieces)
        {
            var apart = path.Min(p => Vector2.Distance(p, Vector2.Clamp(p, new Vector2(piece.Min.X, piece.Min.Z), new Vector2(piece.Max.X, piece.Max.Z))));
            Assert.True(apart > (piece.Max.Y - piece.Floor > 0.25f ? 0.75f : 0.35f), $"{Name(piece)} : à {apart:0.00} m du trajet");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nothing_leaves_the_street_nor_enters_a_wall(bool light)
    {
        // Entière sur la chaussée, sur un trottoir (bordure exclue : elle dépasse) ou dans la ruelle. Au pied d'un rideau baissé, en retrait de
        // la façade, un carton adossé va jusqu'aux lames.
        var litter = Of(light);
        foreach (var piece in litter.Pieces)
        {
            var alley = piece.Min.X > VilleLayout.FacadeX;
            var recess = !alley && litter.Shut.Any(s => s.Side == MathF.Sign(piece.Center.X) && piece.Min.Z > s.A - 0.05f && piece.Max.Z < s.B + 0.05f) ? 0.06f : 0f;
            foreach (var p in litter.World(piece, 0))
            {
                var x = MathF.Abs(p.X);
                var inside = alley
                    ? p.X < VilleAlley.XEnd && p.Z > VilleAlley.ZMin && p.Z < VilleAlley.ZMax
                    : piece.Floor > 0f ? x > VilleLayout.RoadHalfWidth + 0.175f && x < VilleLayout.FacadeX + recess : x < VilleLayout.RoadHalfWidth;
                Assert.True(inside, $"{Name(piece)} : sommet en {p}");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nothing_lies_over_a_hole(bool light)
    {
        var holes = VilleGroundDamage.Holes.Where(hole => !VilleDebrisGround.IsChip(hole)).ToArray();
        Assert.NotEmpty(holes);
        foreach (var piece in Of(light).Pieces)
        {
            Assert.False(holes.Any(hole => VilleDebrisGround.HoleDistance(hole, piece.Center) < 1f), $"{Name(piece)} : au-dessus d'un trou");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_edge_of_a_piece_hangs_over_a_hole(bool light)
    {
        // Pas seulement son milieu : chacun de ses sommets. Le gravier et les morceaux arrachés mordent sur le bord, d'où ils viennent.
        var holes = VilleGroundDamage.Holes.Where(hole => !VilleDebrisGround.IsChip(hole)).ToArray();
        var litter = Of(light);
        foreach (var piece in litter.Pieces.Where(piece => piece.Shape is not ("motte" or "éclat de béton" or "gravier" or "gravillons")))
        {
            var near = holes.Where(hole => Vector2.Distance(hole.Center, piece.Center) < 3f).ToArray();
            Assert.False(near.Length > 0 && litter.World(piece, 0).Any(p => near.Any(hole => VilleDebrisGround.HoleDistance(hole, new Vector2(p.X, p.Z)) < 1f)), $"{Name(piece)} : un bord au-dessus d'un trou");
        }
    }

    [Fact]
    public void There_is_always_some_litter_to_see()
    {
        // Le trajet entier, seconde par seconde, dans une image de 2560 pixels de large : à moins de seize mètres, trois pièces au moins de plus de
        // soixante pixels, dont une de plus de cent. Un trottoir filmé sans rien dessus se voit avant tout le reste.
        var litter = Of(false);
        for (var second = 0; second <= 96; second++)
        {
            var pose = VilleCamera.At(second);
            var ahead = Vector3.Normalize(pose.Target - pose.Position);
            var right = Vector3.Normalize(Vector3.Cross(ahead, Vector3.UnitY));
            var up = Vector3.Cross(right, ahead);
            var zoom = 720f / MathF.Tan(pose.FovYDegrees * MathF.PI / 360f);
            var sizes = new List<float>();
            foreach (var piece in litter.Pieces)
            {
                var middle = (piece.Min + piece.Max) / 2f;
                var depth = Vector3.Dot(middle - pose.Position, ahead);
                if (depth is < 1f or > 16f || !IsInSight(pose.Position, middle))
                {
                    continue;
                }

                var min = new Vector2(float.MaxValue);
                var max = new Vector2(float.MinValue);
                for (var corner = 0; corner < 8; corner++)
                {
                    var d = new Vector3((corner & 1) == 0 ? piece.Min.X : piece.Max.X, (corner & 2) == 0 ? piece.Min.Y : piece.Max.Y, (corner & 4) == 0 ? piece.Min.Z : piece.Max.Z) - pose.Position;
                    var at = new Vector2(1280f + (Vector3.Dot(d, right) * zoom / Vector3.Dot(d, ahead)), 720f - (Vector3.Dot(d, up) * zoom / Vector3.Dot(d, ahead)));
                    min = Vector2.Min(min, at);
                    max = Vector2.Max(max, at);
                }

                var center = (min + max) / 2f;
                if (center.X is > 0f and < 2560f && center.Y is > 0f and < 1440f)
                {
                    sizes.Add(MathF.Max(max.X - min.X, max.Y - min.Y));
                }
            }

            Assert.True(sizes.Count(size => size > 60f) >= 3 && sizes.Any(size => size > 100f), $"à {second} s : {sizes.Count(size => size > 60f)} pièces de plus de 60 pixels, la plus grande de {sizes.DefaultIfEmpty().Max():0}");
        }

        // De la rue, la ruelle ne se voit que par son ouverture ; de la ruelle, la rue aussi.
        static bool IsInSight(Vector3 eye, Vector3 p)
        {
            if ((p.X > VilleLayout.FacadeX) == (eye.X > VilleLayout.FacadeX))
            {
                return true;
            }

            var z = float.Lerp(eye.Z, p.Z, (VilleLayout.FacadeX - eye.X) / (p.X - eye.X));
            return z > VilleAlley.ZMin && z < VilleAlley.ZMax;
        }
    }

    [Fact]
    public void A_missing_slab_is_square_and_a_pothole_round()
    {
        var pothole = new VilleHole(new Vector2(1f, 20f), new Vector2(0.6f, 0.4f), 0.5f, 0.05f, 1u, VilleHoleKind.Road);
        var slab = pothole with { Kind = VilleHoleKind.Slab };
        for (var k = 0; k < 16; k++)
        {
            var angle = MathF.Tau * k / 16f;
            Assert.Equal(1.2f, VilleDebrisGround.HoleDistance(pothole, VilleDebrisGround.HoleRim(pothole, angle, 1.2f)), 1e-4f);
            Assert.Equal(1.2f, VilleDebrisGround.HoleDistance(slab, VilleDebrisGround.HoleRim(slab, angle, 1.2f)), 1e-4f);
        }

        // Le coin d'une dalle manquante est encore du vide ; à la même place, un nid-de-poule est fini.
        var corner = slab.Center + Vector2.Transform(slab.Half * 0.9f, Matrix3x2.CreateRotation(slab.Turn));
        Assert.True(VilleDebrisGround.HoleDistance(slab, corner) < 1f);
        Assert.True(VilleDebrisGround.HoleDistance(pothole, corner) > 1f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Doors_and_windows_stay_clear_and_furniture_keeps_its_place(bool light)
    {
        var litter = Of(light);
        var ground = new VilleDebrisGround(litter.Layout, light);

        // Les portes d'immeuble, lues des pièces de VilleBuildings : leur marche de pierre, haute de 17 cm et large de 1,44 m, au bord de la rue.
        using var kit = VilleBuildings.Build(litter.Layout, light, out _, out _);
        var doors = kit.Pending().Select(p => p.Instance)
            .Where(i => i.Params.Y == VilleMat.Stone && MathF.Abs(i.AxisY.Y - 0.17f) < 1e-3f && MathF.Abs(MathF.Abs(i.AxisX.Z) - 1.44f) < 1e-3f)
            .Where(i => MathF.Abs(i.AxisX.W) < 10f).Select(i => (Side: MathF.Sign(i.AxisX.W), Z: i.AxisZ.W)).ToArray();
        Assert.True(doors.Length > 40, $"{doors.Length} portes seulement");
        Assert.Equal(doors.Length, ground.Doors.Count);
        Assert.All(doors, door => Assert.Contains(ground.Doors, d => d.Side == door.Side && MathF.Abs(d.Z - door.Z) < 0.01f));
        foreach (var piece in litter.Pieces)
        {
            Assert.DoesNotContain(ground.Blocks, block => block.Low && block.Distance(piece.Center) <= 0f);
            var tall = piece.Max.Y - piece.Floor;
            if (tall < 0.26f || piece.Min.X > VilleLayout.FacadeX || MathF.Abs(piece.Center.X) < 6.6f)
            {
                continue;
            }

            var side = MathF.Sign(piece.Center.X);
            Assert.False(litter.Open.Any(s => s.Side == side && piece.Max.Z > s.A && piece.Min.Z < s.B), $"{Name(piece)} : {tall:0.00} m de haut devant une vitrine ouverte");
            Assert.False(doors.Any(d => d.Side == side && MathF.Abs(d.Z - piece.Center.Y) < 0.6f), $"{Name(piece)} : devant une porte");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_piece_is_pierced_by_a_downpipe(bool light)
    {
        // Lues des pièces de VilleBuildings : ce qui est mince, haut, et descend jusqu'au trottoir devant une façade.
        var litter = Of(light);
        using var kit = VilleBuildings.Build(litter.Layout, light, out _, out _);
        var known = new Dictionary<int, Vector3[]>();
        var pipes = new List<(Vector3 Min, Vector3 Max)>();
        foreach (var (kind, _, i) in kit.Pending())
        {
            if (!known.TryGetValue(kind, out var points))
            {
                points = [.. kit.Positions(kind, 0)];
                known[kind] = points;
            }

            var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var p in points)
            {
                var at = new Vector3(i.AxisX.W, i.AxisY.W, i.AxisZ.W) + (new Vector3(i.AxisX.X, i.AxisX.Y, i.AxisX.Z) * p.X)
                    + (new Vector3(i.AxisY.X, i.AxisY.Y, i.AxisY.Z) * p.Y) + (new Vector3(i.AxisZ.X, i.AxisZ.Y, i.AxisZ.Z) * p.Z);
                min = Vector3.Min(min, at);
                max = Vector3.Max(max, at);
            }

            var size = max - min;
            if (size.Y > 2.5f && min.Y < 0.5f && size.X < 0.3f && size.Z < 0.3f && MathF.Abs(min.X + max.X) is > 15.4f and < 16.1f)
            {
                pipes.Add((min, max));
            }
        }

        Assert.True(pipes.Count > 10, $"{pipes.Count} descentes d'eau");
        foreach (var piece in litter.Pieces)
        {
            Assert.False(pipes.Any(p => piece.Max.X > p.Min.X && piece.Min.X < p.Max.X && piece.Max.Z > p.Min.Z && piece.Min.Z < p.Max.Z && piece.Max.Y > p.Min.Y), $"{Name(piece)} : une descente d'eau au travers");
        }
    }

    [Fact]
    public void Two_neighbours_never_look_the_same()
    {
        // Même forme côte à côte : autre rotation, et autre teinte, autre motif ou autre tirage de saleté.
        var pieces = Of(false).Pieces;
        for (var i = 0; i < pieces.Count; i++)
        {
            for (var j = i + 1; j < pieces.Count; j++)
            {
                var (a, b) = (pieces[i], pieces[j]);
                if (a.Kind == b.Kind && a.Solid == b.Solid && Vector2.Distance(a.Center, b.Center) < 3f)
                {
                    Assert.False(a.Instance.Params.X == b.Instance.Params.X && a.Instance.Color == b.Instance.Color, $"{Name(a)} : deux fois la même");
                    Assert.True(MathF.Abs(Vector4.Dot(a.Instance.Trim, b.Instance.Trim)) < 0.99995f, $"{Name(a)} : deux fois dans le même sens");
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nothing_goes_out_of_its_group(bool light)
    {
        // Hors de la boîte de son groupe, une pièce disparaîtrait au bord de l'image.
        var litter = Of(light);
        foreach (var kit in new[] { litter.Flat, litter.Solid })
        {
            foreach (var (kind, group, instance) in kit.Pending())
            {
                var (min, max) = kit.GroupBounds(group);
                for (var level = 0; level < 3; level++)
                {
                    foreach (var p in kit.Positions(kind, level))
                    {
                        var world = Place(instance, p);
                        Assert.True(Vector3.Max(world, min - new Vector3(0.05f)) == world && Vector3.Min(world, max + new Vector3(0.05f)) == world, $"hors du groupe : {world}, boîte {min} à {max}");
                    }
                }
            }
        }
    }

    [Fact]
    public void Every_shape_is_real_up_close_and_simple_from_afar()
    {
        // Trois sommets par triangle au plus : deux mille triangles au plus pour un objet vu de deux à cinq mètres, un peu plus pour un tas de
        // feuilles ou de gravier, qui en compte plusieurs. Toute la rue vue de loin pèse dix fois moins, et aucune forme ne garde de loin son
        // maillage de près.
        var litter = Of(false);
        foreach (var piece in litter.Pieces.DistinctBy(piece => (piece.Solid, piece.Kind)))
        {
            var counts = Enumerable.Range(0, 3).Select(level => litter.Count(piece, level)).ToArray();
            Assert.InRange(counts[0], 60, piece.Solid ? 6000 : 7800);
            Assert.True(counts[1] < counts[0] && counts[2] <= counts[1] && counts[2] * 2 < counts[0], $"{piece.Shape} : {string.Join(", ", counts)} sommets");
        }

        Assert.True(litter.Vertices(2) * 10 < litter.Vertices(0), $"{litter.Vertices(2)} sommets de loin, {litter.Vertices(0)} de près");
    }

    [Fact]
    public void No_shape_lets_the_ground_show_through()
    {
        // La carte cache les faces arrière : une forme mal fermée ou une face à l'envers y fait un trou. Vue de huit côtés et de haut, la
        // silhouette des seules faces avant doit remplir celle de toutes les faces ; ce qui roule est aussi vu d'en dessous.
        var angles = Enumerable.Range(0, 8).Select(k => k * MathF.Tau / 8f).ToArray();
        Vector3[] above = [.. angles.Select(a => new Vector3(MathF.Cos(a), 0.45f, MathF.Sin(a))), new Vector3(0.05f, 1f, 0.05f)];
        Vector3[] around = [.. above, .. above.Select(d => d with { Y = -d.Y })];
        foreach (var (name, rolls, make) in Shapes())
        {
            for (var detail = 0; detail < 3; detail++)
            {
                var vertices = new List<float>();
                var indices = new List<uint>();
                make(new VilleMeshBuilder(vertices, indices), detail);
                foreach (var from in rolls ? around : above)
                {
                    var filled = Filled(vertices, indices, Vector3.Normalize(from));
                    Assert.True(filled > (detail < 2 ? 0.93f : 0.85f), $"{name}, détail {detail}, vu de {from} : {filled:P0} de sa silhouette");
                }
            }
        }
    }

    [Fact]
    public void A_dead_leaf_is_whole_at_every_distance()
    {
        // Une pointe ratée emporte ses faces sans rien dire : la feuille est coupée de près, et n'existe plus de loin. Dans ses coordonnées, u
        // porte le numéro de la feuille et v une place le long d'elle, de 0,5 à 1,5 (VilleDebrisMeshes.Leaves).
        const int Count = 46;
        for (var detail = 0; detail < 3; detail++)
        {
            var vertices = new List<float>();
            VilleDebrisMeshes.Leaves(new VilleMeshBuilder(vertices, []), detail, 241, Count, new Vector2(0.34f, 0.12f), 1f);
            var leaves = vertices.Chunk(9).GroupBy(v => (int)(v[6] / 4f), v => v[7] % 2f).ToArray();
            Assert.Equal(Count, leaves.Length);
            Assert.All(leaves, leaf => Assert.True(leaf.Min() < 0.51f && leaf.Max() > 1.49f, $"détail {detail} : {leaf.Min()} à {leaf.Max()}"));
        }
    }

    [Fact]
    public void A_scrap_of_paper_never_passes_for_a_smooth_surface()
    {
        // Au-delà de 1,5, le shader lit dans u une normale rangée (DebrisSurface.Pack) : un papier aux vraies coordonnées reste en dessous.
        foreach (var (name, _, make) in Shapes().Where(s => s.Name is "miettes de papier" or "gobelet"))
        {
            for (var detail = 0; detail < 3; detail++)
            {
                var vertices = new List<float>();
                make(new VilleMeshBuilder(vertices, []), detail);
                var papers = vertices.Chunk(9).Where(v => v[8] == VilleDebrisMat.Paper).ToArray();
                Assert.NotEmpty(papers);
                Assert.All(papers, v => Assert.True(v[6] < 1.5f, $"{name}, détail {detail} : u = {v[6]}"));
            }
        }
    }

    [Fact]
    public void The_debris_materials_have_the_same_numbers_in_csharp_and_in_the_shader()
    {
        var source = ShaderLibrary.Resolve("ville_debris.hlsl", 0);
        var numbers = Regex.Matches(source, @"#define DEBRIS_(\w+) (\d+)").ToDictionary(match => match.Groups[1].Value, match => float.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
        var constants = typeof(VilleDebrisMat).GetFields().ToDictionary(field => field.Name.ToUpperInvariant(), field => (float)field.GetRawConstantValue()!);
        Assert.Equal(30f, numbers["FIRST"]);
        Assert.Equal(constants.Values.Max(), numbers["LAST"]);
        Assert.Equal(constants.OrderBy(pair => pair.Value), numbers.Where(pair => pair.Key is not ("FIRST" or "LAST")).OrderBy(pair => pair.Value));

        // Les numéros du mobilier ne les croisent pas.
        Assert.DoesNotContain(typeof(VilleMat).GetFields(), field => constants.ContainsValue((float)field.GetRawConstantValue()!));
    }

    /// <summary>La même matière sert au point touché par un rayon : elle compile sans dérivée d'écran, avec la largeur du rayon.</summary>
    [Fact]
    public void The_debris_material_compiles_for_a_ray_too()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Une unité de calcul, sans écran : la moindre dérivée y est une erreur.
        const string Ray = """

            RWStructuredBuffer<float4> Result : register(u0);

            [numthreads(8, 8, 1)]
            void CheckCS(uint3 id : SV_DispatchThreadID)
            {
                KitPixel p = (KitPixel)0;
                p.World = float3(id.xy, 40.0);
                p.Normal = float3(0.0, 1.0, 0.0);
                p.Trim = float4(0.0, 0.0, 0.0, 1.0);
                p.Material = DEBRIS_FIRST + id.x + 8 * (id.y % 2);
                MatRayFootprint = 0.004;
                VilleMaterial m = DebrisMaterial(p);
                Result[id.y * 8 + id.x] = float4(m.Albedo + m.Emissive + m.Normal, m.Roughness + m.Wet + m.Metallic);
            }
            """;
        var source = "#define MAUS_RAYS\n" + ShaderLibrary.Resolve("ville_debris.hlsl", 0);
        var flags = ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor;
        Assert.NotEmpty(Compiler.Compile(source + Ray, "CheckCS", "test", "cs_5_0", flags).ToArray());
    }

    [WarpFact]
    public void Paper_and_bags_are_lighter_than_the_wet_pavement_and_broken_asphalt_is_no_black_hole()
    {
        // Le journal, la feuille et le sac de caisse sont ce qu'il y a de plus clair sur un trottoir mouillé, même détrempés et sales : au moins une
        // fois et demie une dalle moyenne, trempée elle aussi. Un morceau de bitume, lui, garde au moins les six dixièmes de la
        // clarté de la chaussée. Seize tirages par matière (x), quatre degrés d'eau bue (y) ; le papier se juge sur toute sa page, encre comprise ;
        // sans texture, la photo du bitume vaut sa moyenne.
        const string Check = """

            float4 CheckPS(FullscreenOut input) : SV_Target
            {
                int look = (int)input.Position.x / 16;
                DebrisPoint s = (DebrisPoint)0;
                s.World = float3(6.0, 0.145, 90.0);
                s.Normal = float3(0.0, 1.0, 0.0);
                s.Turn = float4(0.0, 0.0, 0.0, 1.0);
                s.Seed = floor(input.Position.x) * 7.0;
                s.Random = Hash33(float3(s.Seed, 3.0, 57.0));
                s.Local = s.Random * 0.2;
                s.Style = look == 0 ? 0.0 : 3.0;
                s.Pixel = 0.004;
                s.Low = 1.0;
                s.Cloud = floor(input.Position.y) / 3.0;
                DebrisRelief r = (DebrisRelief)0;
                VilleMaterial ground = DebrisMake(0.26, 0.86, s.Normal, 0.0);
                MatDampen(ground, 1.0, 0.9, 0.29);
                VilleMaterial m;
                if (look < 2)
                {
                    float3 page = 0.0;
                    [loop]
                    for (int i = 0; i < 100; i++)
                    {
                        s.UV = float2(i % 10, i / 10) * 0.0407 + 0.003;
                        m = DebrisPaper(s, r);
                        DebrisGrime(m, s, DebrisWear[DEBRIS_PAPER - DEBRIS_FIRST].x);
                        page += m.Albedo / 100.0;
                    }

                    m.Albedo = page;
                }
                else if (look < 3)
                {
                    m = DebrisBag(s, r);
                    DebrisGrime(m, s, DebrisWear[DEBRIS_BAG - DEBRIS_FIRST].x);
                }
                else
                {
                    m = DebrisMake(DebrisTar(0.06, 0.06, s), 0.62, s.Normal, 0.0);
                    MatDampen(m, 1.0, DebrisTarPores, 0.2);
                    DebrisGrime(m, s, DebrisWear[DEBRIS_ASPHALT - DEBRIS_FIRST].x);

                    // Chaussée moyenne : un liant gris et un tiers de cailloux.
                    ground.Albedo = lerp(0.045, 0.16, 0.33) * 0.71;
                }

                return float4(Luminance(m.Albedo) / Luminance(ground.Albedo) / 8.0, 0.0, 0.0, 1.0);
            }
            """;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_debris.hlsl", 0) + Check, 64, 4);
        string[] names = ["journal", "feuille", "sac de caisse", "bitume cassé"];
        float[] least = [1.5f, 1.8f, 1.8f, 0.6f];
        for (var i = 0; i < 64 * 4; i++)
        {
            var look = i % 64 / 16;
            var ratio = pixels[i * 4] * 8f / 255f;
            Assert.True(ratio > least[look], $"{names[look]}, tirage {i % 16}, eau {i / 64} sur 3 : {ratio:0.00} fois la clarté du sol");
        }
    }

    [WarpFact]
    public void A_smooth_normal_survives_its_trip_through_the_coordinates()
    {
        // Rangée par le C# dans les coordonnées du sommet, relue par le shader ; la facette n'en est jamais à plus d'un angle droit.
        const int Count = 256;
        var random = new Random(7);
        var normals = new StringBuilder();
        var packed = new StringBuilder();
        for (var i = 0; i < Count; i++)
        {
            var facet = Vector3.Normalize(new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
            var normal = Vector3.Normalize(facet + (new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 0.6f));
            var uv = DebrisSurface.Pack(normal, facet);
            Assert.True(uv.X > 1.5f, "une normale rangée se reconnaît à u > 1,5");
            normals.Append(CultureInfo.InvariantCulture, $"float3({normal.X:R}, {normal.Y:R}, {normal.Z:R}),");
            packed.Append(CultureInfo.InvariantCulture, $"float2({uv.X:R}, {uv.Y:R}),");
        }

        var shader = $$"""

            static const float3 Normals[{{Count}}] = { {{normals.ToString().TrimEnd(',')}} };
            static const float2 Packed[{{Count}}] = { {{packed.ToString().TrimEnd(',')}} };
            float4 CheckPS(FullscreenOut input) : SV_Target
            {
                int i = (int)input.Position.x;
                return float4(length(DebrisSmooth(Packed[i]) - Normals[i]) > 0.004 ? 1.0 : 0.0, 0.0, 0.0, 1.0);
            }
            """;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_debris.hlsl", 0) + shader, Count, 1);
        for (var i = 0; i < Count; i++)
        {
            Assert.True(pixels[i * 4] == 0 && pixels[(i * 4) + 3] == 255, $"normale {i}");
        }
    }

    private static Litter Of(bool light) => (light ? s_light : s_normal).Value;

    /// <summary>Une forme de chaque sorte ; Rolls : elle tombe dans n'importe quel sens. Les mégots, de quatre millimètres, n'ont pas de bouts de loin.</summary>
    private static IEnumerable<(string Name, bool Rolls, Action<VilleMeshBuilder, int> Make)> Shapes() =>
    [
        ("sac-poubelle", false, (b, d) => VilleDebrisMeshes.TrashBag(b, d, 11)),
        ("sac-poubelle couché", true, (b, d) => VilleDebrisMeshes.TrashBag(b, d, 17, lying: true)),
        ("carton aplati", false, (b, d) => VilleDebrisMeshes.FlatBox(b, d, 21)),
        ("cartons adossés", false, (b, d) => VilleDebrisMeshes.LeaningBoxes(b, d, 31)),
        ("carton éventré", false, (b, d) => VilleDebrisMeshes.OpenBox(b, d, 41)),
        ("canette", true, (b, d) => VilleDebrisMeshes.Can(b, d, false)),
        ("canette ouverte", true, (b, d) => VilleDebrisMeshes.Can(b, d, true)),
        ("canette pliée", true, (b, d) => VilleDebrisMeshes.CrushedCan(b, d, 51, 0)),
        ("canette tassée", true, (b, d) => VilleDebrisMeshes.CrushedCan(b, d, 61, 1)),
        ("canette aplatie", true, (b, d) => VilleDebrisMeshes.CrushedCan(b, d, 65, 2)),
        ("gobelet couvert", true, (b, d) => VilleDebrisMeshes.Cup(b, d, true)),
        ("gobelet", true, (b, d) => VilleDebrisMeshes.Cup(b, d, false)),
        ("couvercle", true, (b, d) => VilleDebrisMeshes.FallenLid(b, d)),
        ("gobelet écrasé", true, (b, d) => VilleDebrisMeshes.CrushedCup(b, d, 71)),
        ("bouteille", true, (b, d) => VilleDebrisMeshes.PlasticBottle(b, d, 0)),
        ("bouteille écrasée", true, (b, d) => VilleDebrisMeshes.PlasticBottle(b, d, 81)),
        ("bouteille de verre", true, (b, d) => VilleDebrisMeshes.GlassBottle(b, d, false)),
        ("bouteille cassée", true, (b, d) => VilleDebrisMeshes.GlassBottle(b, d, true)),
        ("sac de caisse", false, (b, d) => VilleDebrisMeshes.CarrierBag(b, d, 91)),
        ("sac noué", false, (b, d) => VilleDebrisMeshes.TrashBag(b, d, 311, mat: VilleDebrisMat.Bag)),
        ("barquette", false, (b, d) => VilleDebrisMeshes.Tray(b, d, 101)),
        ("boule de papier", true, (b, d) => VilleDebrisMeshes.PaperBall(b, d, 111)),
        ("journal froissé", false, (b, d) => VilleDebrisMeshes.Wad(b, d, 115)),
        ("paquet", false, (b, d) => VilleDebrisMeshes.Pack(b, d, 121)),
        ("motte", true, (b, d) => VilleDebrisMeshes.Chunk(b, d, 131, 0.1f, VilleDebrisMat.Asphalt)),
        ("planche", false, (b, d) => VilleDebrisMeshes.Plank(b, d, 151, new Vector3(0.62f, 0.019f, 0.095f), true)),
        ("palette", false, (b, d) => VilleDebrisMeshes.Pallet(b, d, 161)),
        ("parapluie", false, (b, d) => VilleDebrisMeshes.Umbrella(b, d, 171)),
        ("feuille", false, (b, d) => VilleDebrisMeshes.PaperSheet(b, d, 201, new Vector2(0.21f, 0.297f), true)),
        ("miettes de papier", false, (b, d) => VilleDebrisMeshes.Scraps(b, d, 261, 14, 0.15f)),
        ("éclats de verre", false, (b, d) => VilleDebrisMeshes.Shards(b, d, 271, 20, 0.1f)),
        ("feuilles mortes", false, (b, d) => VilleDebrisMeshes.Leaves(b, d, 231, 14, new Vector2(0.24f, 0.09f), 0.1f)),
        ("gravier", false, (b, d) => VilleDebrisMeshes.Rubble(b, d, 281, 24, new Vector2(0.14f, 0.1f), 0.03f, VilleDebrisMat.Asphalt)),
    ];

    /// <summary>Part de la silhouette d'un maillage que ses faces avant couvrent, vu de loin dans cette direction.</summary>
    private static float Filled(List<float> vertices, List<uint> indices, Vector3 from)
    {
        const int Side = 96;
        var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(from.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, from));
        var up = Vector3.Cross(from, right);
        var points = Enumerable.Range(0, vertices.Count / 9).Select(i => new Vector3(vertices[i * 9], vertices[(i * 9) + 1], vertices[(i * 9) + 2])).Select(p => new Vector2(Vector3.Dot(p, right), Vector3.Dot(p, up))).ToArray();
        if (points.Length == 0)
        {
            return 1f;
        }

        var min = points.Aggregate(Vector2.Min);
        var scale = (Side - 1) / MathF.Max((points.Aggregate(Vector2.Max) - min).X, (points.Aggregate(Vector2.Max) - min).Y);
        var any = new bool[Side * Side];
        var front = new bool[Side * Side];
        for (var t = 0; t < indices.Count; t += 3)
        {
            var (a, b, c) = ((points[(int)indices[t]] - min) * scale, (points[(int)indices[t + 1]] - min) * scale, (points[(int)indices[t + 2]] - min) * scale);
            var area = Turn(b - a, c - a);
            for (var y = (int)MathF.Ceiling(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))); y <= MathF.Max(a.Y, MathF.Max(b.Y, c.Y)); y++)
            {
                for (var x = (int)MathF.Ceiling(MathF.Min(a.X, MathF.Min(b.X, c.X))); x <= MathF.Max(a.X, MathF.Max(b.X, c.X)); x++)
                {
                    var p = new Vector2(x, y);
                    if (Turn(b - a, p - a) * area >= 0f && Turn(c - b, p - b) * area >= 0f && Turn(a - c, p - c) * area >= 0f)
                    {
                        any[(y * Side) + x] = true;
                        front[(y * Side) + x] |= area < 0f; // Sens horaire vu de dehors (VilleMeshBuilder).
                    }
                }
            }
        }

        return front.Count(seen => seen) / (float)Math.Max(1, any.Count(seen => seen));

        static float Turn(Vector2 u, Vector2 v) => (u.X * v.Y) - (u.Y * v.X);
    }

    private static string Name(VilleDebrisPiece piece) => $"{piece.Shape} en ({piece.Center.X:0.00} ; {piece.Center.Y:0.00})";

    private static bool Overlap(VilleDebrisPiece a, VilleDebrisPiece b) => a.Min.X < b.Max.X && a.Max.X > b.Min.X && a.Min.Z < b.Max.Z && a.Max.Z > b.Min.Z;

    private static Vector3 Place(in VilleInstance i, Vector3 p) => new(
        (p.X * i.AxisX.X) + (p.Y * i.AxisY.X) + (p.Z * i.AxisZ.X) + i.AxisX.W,
        (p.X * i.AxisX.Y) + (p.Y * i.AxisY.Y) + (p.Z * i.AxisZ.Y) + i.AxisY.W,
        (p.X * i.AxisX.Z) + (p.Y * i.AxisY.Z) + (p.Z * i.AxisZ.Z) + i.AxisZ.W);

    /// <summary>Une rue garnie, faite une fois pour tous les essais.</summary>
    private sealed class Litter
    {
        private readonly Dictionary<(bool Solid, int Kind, int Level), Vector3[]> _shapes = [];

        public required VilleLayout Layout { get; init; }

        public required VilleKitBatch Flat { get; init; }

        public required VilleKitBatch Solid { get; init; }

        public required IReadOnlyList<VilleDebrisPiece> Pieces { get; init; }

        /// <summary>Vitrines ouvertes et rideaux baissés, lus dans le plan de la rue : côté, début et fin.</summary>
        public required (float Side, float A, float B)[] Open { get; init; }

        public required (float Side, float A, float B)[] Shut { get; init; }

        public static Litter Create(bool light)
        {
            var layout = VilleLayout.Create(light);
            var (flat, solid, pieces) = VilleDebris.Build(layout, light);
            (float, float, float)[] Fronts(bool open) => [.. layout.Shops.Where(s => s.Open == open).Select(s => (layout.Lots[s.Lot].Side, s.Center.Z - (s.Size.X / 2f), s.Center.Z + (s.Size.X / 2f)))];
            return new Litter { Layout = layout, Flat = flat, Solid = solid, Pieces = pieces, Open = Fronts(true), Shut = Fronts(false) };
        }

        public IEnumerable<Vector3> World(VilleDebrisPiece piece, int level) => Shape(piece, level).Select(p => Place(piece.Instance, p));

        public int Count(VilleDebrisPiece piece, int level) => Shape(piece, level).Length;

        /// <summary>Sommets de toutes les pièces, si toutes étaient vues à ce niveau de détail.</summary>
        public long Vertices(int level) => Pieces.Sum(piece => (long)Count(piece, level));

        private Vector3[] Shape(VilleDebrisPiece piece, int level)
        {
            if (!_shapes.TryGetValue((piece.Solid, piece.Kind, level), out var points))
            {
                points = [.. (piece.Solid ? Solid : Flat).Positions(piece.Kind, level)];
                _shapes[(piece.Solid, piece.Kind, level)] = points;
            }

            return points;
        }
    }
}
