using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Les rayons de la ville : la rue mise en triangles, l'arbre des boîtes et le lancer, sans carte graphique ; puis les fonctions de leurs
/// shaders, exécutées par le rendu logiciel de Windows, hors écran (aucune fenêtre).
/// </summary>
[Collection(WarpAlone.Name)]
public sealed class VilleRayonsTests
{
    /// <summary>
    /// Ce que les passes se transmettent doit revenir intact : direction, lumière, code d'un point touché, place d'un rayon. Vert = juste.
    /// </summary>
    private const string PackShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            uint i = (uint)input.Position.x;
            uint j = (uint)input.Position.y;
            float3 v = normalize(float3(sin(i * 0.71 + j), cos(i * 1.37), sin(i * 2.13 + j * 0.31)));
            bool unit = distance(UnpackUnit(PackUnit(v)), v) < 1e-4;

            float3 light = float3(1.0, 0.31, 0.02 * i) * exp2((float)j - 9.0);
            float3 error = abs(UnpackLight(PackLight(light)) - light);
            bool lit = all(error <= max(light.r, max(light.g, light.b)) / 500.0) && all(UnpackLight(PackLight(0.0)) < 1e-4);

            uint what = 2u + i * 15873u;
            float width = RayWidthLeast * exp2((float)(1u + j % 15u));
            float code = PackHit(what, width, false);
            float known = PackHit(what, width, true);
            bool hit = code > 0.0 && known < 0.0 && HitWhat(code) == what && HitWhat(known) == what && abs(HitWidth(code) / width - 1.0) < 1e-3 && PackHit(0u, 0.0, false) != 0.0;

            int2 pixel = int2(input.Position.xy);
            int2 stored = RayOfPixel(pixel);
            bool place = all(PixelOfRay(stored) == pixel) && all(stored >= 0) && all(stored < RayTile() * 4);
            return float4(unit && lit ? 0.0 : 1.0, hit && place ? 1.0 : 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>
    /// Un lobe large, vu de biais : en haut, sa densité sommée sur toutes les directions ; en bas, autant de tirages. Chaque pixel rend un
    /// nombre (quatre octets) et, dans son signe, le côté où tombe la direction.
    /// </summary>
    private const string LobeShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            RaySurface s = (RaySurface)0;
            s.Normal = float3(0.0, 1.0, 0.0);
            s.View = normalize(float3(0.8, 0.45, 0.0));
            s.NoV = s.View.y;
            s.Alpha = float2(0.42, 0.16);
            s.Tangent = float3(1.0, 0.0, 0.0);
            s.Bitangent = cross(s.Normal, s.Tangent);
            float force;
            float3 l;
            float value;
            if (input.Position.y < 256.0)
            {
                float up = input.Position.y / 128.0 - 1.0;
                float around = input.Position.x / 256.0 * TAU;
                l = float3(sqrt(1.0 - up * up) * cos(around), up, sqrt(1.0 - up * up) * sin(around));
                value = s.View.y + l.y > 0.0 ? LobeDensity(s, l, force) * (2.0 / 256.0) * (TAU / 256.0) : 0.0;
            }
            else
            {
                uint i = (uint)input.Position.x + ((uint)input.Position.y - 256u) * 256u;
                uint2 u = i * uint2(3242174889u, 2447445414u) + 0x80000000u;
                l = reflect(-s.View, DrawFacet(s, u * (1.0 / 4294967296.0)));
                value = 1.0 / 65536.0;
            }

            uint bits = asuint(l.y + 0.7 * l.z > 0.5 ? value : -value);
            return float4(bits & 255u, (bits >> 8) & 255u, (bits >> 16) & 255u, bits >> 24) / 255.0;
        }
        """;

    private const float Far = 600f;

    private static readonly Lazy<Street> Loaded = new(Street.Load);

    /// <summary>
    /// Chaque triangle est dans une feuille et une seule, et chaque boîte contient tout ce qu'elle annonce : un rayon ne peut donc pas en
    /// manquer un. La pile des shaders suffit à l'arbre.
    /// </summary>
    [Fact]
    public void The_tree_holds_every_triangle_once_inside_its_boxes()
    {
        var (geometry, tree, ordered) = Loaded.Value;
        var seen = new bool[ordered.Length];
        var boxes = geometry.Boxes();
        var outside = 0;
        var pending = new Stack<(uint Child, VilleRayBox Box, int Depth)>();
        Push(0, 1);
        while (pending.Count > 0)
        {
            var (child, box, depth) = pending.Pop();
            Assert.InRange(depth, 0, VilleRayTree.DepthMost);
            if ((child & VilleRayTree.LeafBit) == 0)
            {
                Push(child, depth + 1);
                var node = tree.Nodes[child];
                outside += Inside(Left(node), box) && Inside(Right(node), box) ? 0 : 1;
                continue;
            }

            var first = (int)(child & 0x07FFFFFF);
            for (var i = first; i < first + ((child >> 27) & 15); i++)
            {
                Assert.False(seen[i], $"triangle {i} rangé deux fois");
                seen[i] = true;
                outside += Inside(boxes[tree.Order[i]], box) ? 0 : 1;
            }
        }

        Assert.Equal(0, outside);
        Assert.All(seen, Assert.True);
        Assert.Equal(Enumerable.Range(0, ordered.Length), tree.Order.Order());

        void Push(uint index, int depth)
        {
            var node = tree.Nodes[index];
            pending.Push((node.Left, Left(node), depth));
            pending.Push((node.Right, Right(node), depth));
        }
    }

    /// <summary>
    /// Le lancer par l'arbre, même marche que ville_rays.hlsli, trouve ce que trouve l'essai de tous les triangles un par un : même distance,
    /// sur des rayons tirés dans la rue, du sol au quatrième étage. Et il en lit très peu.
    /// </summary>
    [Fact]
    public void A_ray_through_the_tree_hits_what_trying_every_triangle_hits()
    {
        var (_, tree, ordered) = Loaded.Value;
        var random = new Random(20261224);
        var rays = new (Vector3 Origin, Vector3 Direction)[400];
        for (var i = 0; i < rays.Length; i++)
        {
            Vector3 d;
            do
            {
                d = new Vector3((random.NextSingle() * 2f) - 1f, (random.NextSingle() * 2f) - 1f, (random.NextSingle() * 2f) - 1f);
            }
            while (d.LengthSquared() is < 0.01f or > 1f);

            // Quelques rayons le long d'un axe : une division par zéro mal gardée se verrait là.
            d = i % 20 == 0 ? new Vector3(i % 60 == 0 ? 1f : 0f, i % 60 == 20 ? 1f : 0f, i % 60 == 40 ? 1f : 0f) : Vector3.Normalize(d);
            rays[i] = (new Vector3((random.NextSingle() * 14f) - 7f, 0.05f + (random.NextSingle() * 14f), random.NextSingle() * 300f), d);
        }

        var wrong = new string?[rays.Length];
        var hits = 0;
        var visited = 0;
        Parallel.For(0, rays.Length, i =>
        {
            var (origin, direction) = rays[i];
            var best = Far;
            foreach (ref readonly var triangle in ordered.AsSpan())
            {
                if (triangle.Touch(origin, direction, best, out var t, out _, out _))
                {
                    best = t;
                }
            }

            var hit = tree.Cast(ordered, origin, direction, Far);
            wrong[i] = MathF.Abs(hit.Distance - best) <= 1e-4f * best ? null : $"rayon {i} : {hit.Distance} par l'arbre, {best} en essayant tout";
            Interlocked.Add(ref visited, hit.Visited);
            Interlocked.Add(ref hits, hit.Triangle >= 0 ? 1 : 0);
        });

        Assert.All(wrong, Assert.Null);
        Assert.InRange(hits, rays.Length / 2, rays.Length);
        Assert.InRange(visited / rays.Length, 5, 150);
    }

    /// <summary>Deux chargements donnent les mêmes octets, sous les tailles promises : un million de triangles, 128 Mo.</summary>
    [Fact]
    public void Two_loadings_send_the_same_bytes()
    {
        var once = Loaded.Value.Bytes();
        var again = Street.Load().Bytes();
        Assert.Equal(Convert.ToHexString(SHA256.HashData(once)), Convert.ToHexString(SHA256.HashData(again)));
        Assert.InRange(once.LongLength, 1L << 20, VilleRayScene.SizeMost);
        Assert.InRange(Loaded.Value.Ordered.Length, 100_000, 1_000_000);
    }

    /// <summary>
    /// Une petite pièce ne garde son maillage fin que tout près du trajet, une grande le garde plus loin ; ce qui est posé à plat sur le sol n'est
    /// pas lancé. Sans cela, les cailloux et les papiers de la rue pèseraient autant que ses immeubles.
    /// </summary>
    [Fact]
    public void Small_pieces_keep_their_fine_mesh_only_near_the_path()
    {
        const int Fine = 24;
        const int Simple = 12;
        Assert.Equal([Fine, 0], Count(new Vector3(0.05f), 3f));
        Assert.Equal([0, Simple], Count(new Vector3(0.05f), 20f));
        Assert.Equal([Fine, 0], Count(new Vector3(0.6f), 20f));
        Assert.Equal([0, Simple], Count(new Vector3(0.6f), 60f));
        Assert.Equal([0, 0], Count(new Vector3(0.2f, 0.01f, 0.3f), 3f));
        Assert.Equal([Fine, 0], Count(new Vector3(0.2f, 0.01f, 0.3f), 3f, up: 2f));

        static int[] Count(Vector3 half, float away, float up = 0f)
        {
            var kit = new VilleKitBatch(48f, 165f);
            var low = new Vector3(away, up, 0f);
            var group = kit.Group(low, low + (half * 2f));
            var fine = kit.Mesh(b =>
            {
                b.Box(-half, half, VilleMat.Iron);
                b.Box(-half, half, VilleMat.Iron);
            });
            var simple = kit.Mesh(b => b.Box(-half, half, VilleMat.Brick));
            kit.Add(kit.Kind(fine, simple, -1), group, VilleInstance.Place(low + half, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, default, default, default));
            var geometry = VilleRayGeometry.Create([kit.Shape()], [Vector3.Zero], [], VilleRayScene.NearDistance, VilleRayScene.MidDistance);
            return [Sorted(VilleRaySort.Metal), Sorted(VilleRaySort.Brick)];

            int Sorted(VilleRaySort sort) => geometry.Triangles.Count(t => t.Flags >> VilleRayGeometry.SortShift == (uint)sort);
        }
    }

    /// <summary>Un arbre d'un seul triangle, ou de triangles tous au même endroit, se construit et se traverse.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(37)]
    public void A_tree_of_triangles_all_in_one_place_still_works(int count)
    {
        var one = new VilleRayTriangle { A = new Vector3(0f, 0f, 5f), AB = new Vector3(0f, 1f, 0f), AC = new Vector3(1f, 0f, 0f) };
        var triangles = Enumerable.Repeat(one, count).ToArray();
        var box = new VilleRayBox(new Vector3(0f, 0f, 5f), new Vector3(1f, 1f, 5f));
        var tree = VilleRayTree.Build(Enumerable.Repeat(box, count).ToArray());
        Assert.Equal(count, tree.Order.Distinct().Count());
        var hit = tree.Cast(triangles, new Vector3(0.2f, 0.2f, 0f), Vector3.UnitZ, 100f);
        Assert.Equal(5f, hit.Distance, 4);
        Assert.Equal(-1, tree.Cast(triangles, new Vector3(0.9f, 0.9f, 0f), Vector3.UnitZ, 100f).Triangle);
        Assert.Equal(-1, tree.Cast(triangles, new Vector3(0.2f, 0.2f, 9f), -Vector3.UnitZ, 100f).Triangle);
    }

    /// <summary>
    /// Les rayons s'arrêtent aux murs de la ruelle, et son shader lit ses néons et ses traces avec les bonnes places : ses murs y sont recopiés,
    /// comme la table que son lot emporte.
    /// </summary>
    [Fact]
    public void A_ray_that_enters_the_alley_stops_at_its_walls()
    {
        var (_, tree, ordered) = Loaded.Value;
        const float Middle = (VilleAlley.ZMin + VilleAlley.ZMax) / 2f;
        for (var y = 5f; y < 17f; y += 1.5f)
        {
            // Un tuyau devant le mur, une baie creusée dedans : à quelques décimètres près.
            var end = tree.Cast(ordered, new Vector3(2f, y, Middle), Vector3.UnitX, Far);
            Assert.InRange(2f + end.Distance, VilleAlley.XEnd - 0.6f, VilleAlley.XEnd + 0.4f);
            Assert.Equal((uint)VilleRaySort.Alley, ordered[end.Triangle].Flags >> VilleRayGeometry.SortShift);
            var inside = new Vector3(15f, y, Middle);
            Assert.InRange(Middle - tree.Cast(ordered, inside, -Vector3.UnitZ, Far).Distance, VilleAlley.ZMin - 0.4f, VilleAlley.ZMin + 0.6f);
            Assert.InRange(Middle + tree.Cast(ordered, inside, Vector3.UnitZ, Far).Distance, VilleAlley.ZMax - 0.6f, VilleAlley.ZMax + 0.4f);
        }

        var walls = string.Create(CultureInfo.InvariantCulture, $"static const float4 AlleyWalls = float4(0.0, {VilleAlley.ZMin}, {VilleAlley.ZMax}, {VilleAlley.XEnd:F1});");
        Assert.Contains(walls, ShaderLibrary.Resolve("ville_rays_alley.hlsl", 0), StringComparison.Ordinal);
        var alley = VilleAlley.Build(light: false);
        Assert.Equal(alley.Data, alley.Kit.Shape().Table);
    }

    /// <summary>Chaque matière du Kit va à la famille de shader qui sait la montrer ; les numéros des sortes sont les mêmes des deux côtés.</summary>
    [Fact]
    public void Every_material_goes_to_the_shader_that_knows_it()
    {
        var numbers = Regex.Matches(ShaderLibrary.Resolve("ville_rays_list.hlsli", 0), @"#define SORT_(\w+) (\d+)u")
            .ToDictionary(m => m.Groups[1].Value, m => uint.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        Assert.Equal((uint)VilleRaySort.Ground, numbers["GROUND"]);
        Assert.Equal((uint)VilleRaySort.Prop, numbers["PROP"]);
        Assert.Equal((uint)VilleRaySort.Sign, numbers["SIGN"]);
        Assert.Equal((uint)VilleRaySort.Debris, numbers["DEBRIS"]);
        Assert.Equal((uint)VilleRaySort.Alley, numbers["ALLEY"]);
        Assert.Equal((uint)Enum.GetValues<VilleRaySort>().Length, numbers["COUNT"]);
        for (var material = VilleMat.Brick; material <= VilleMat.Foliage; material++)
        {
            var sort = (uint)VilleRayGeometry.Sort(material);
            var family = material >= VilleMat.RoadSign ? "PROP" : "BUILDING_FIRST";
            Assert.InRange(sort, numbers[family], material >= VilleMat.RoadSign ? numbers["PROP"] : numbers["BUILDING_LAST"]);
        }

        Assert.Equal(VilleRaySort.Debris, VilleRayGeometry.Sort(VilleMat.Foliage + 1f));
    }

    [WarpFact]
    public void What_the_ray_passes_hand_over_comes_back_unchanged()
    {
        const int Width = 22;
        const int Height = 18;
        var constants = new FrameConstants { Resolution = new Vector2(Width, Height), InvResolution = new Vector2(1f / Width, 1f / Height) };
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_rays_list.hlsli", 0) + PackShader, Width, Height, constants);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            Assert.True(pixels[i] == 0 && pixels[i + 1] == 255, $"pixel {i / 4 % Width}, {i / 4 / Width} : {pixels[i]}, {pixels[i + 1]}");
        }
    }

    /// <summary>Les poids du débruitage supposent que les tirages suivent la densité annoncée : somme de 1, et même part d'un côté donné.</summary>
    [WarpFact]
    public void Drawn_directions_follow_the_announced_density()
    {
        const int Size = 256;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_rays_surface.hlsli", 0) + LobeShader, Size, 2 * Size);
        var values = MemoryMarshal.Cast<byte, float>(pixels);
        var all = new double[2];
        var side = new double[2];
        for (var i = 0; i < values.Length; i++)
        {
            all[i / (Size * Size)] += Math.Abs(values[i]);
            side[i / (Size * Size)] += Math.Max(values[i], 0f);
        }

        Assert.InRange(all[0], 0.99, 1.01);
        Assert.InRange(side[0], 0.2, 0.8);
        Assert.InRange(side[1], side[0] - 0.01, side[0] + 0.01);
    }

    private static VilleRayBox Left(in VilleRayNode n) => new(new Vector3(n.LeftXY.X, n.LeftXY.Z, n.Z.X), new Vector3(n.LeftXY.Y, n.LeftXY.W, n.Z.Y));

    private static VilleRayBox Right(in VilleRayNode n) => new(new Vector3(n.RightXY.X, n.RightXY.Z, n.Z.Z), new Vector3(n.RightXY.Y, n.RightXY.W, n.Z.W));

    private static bool Inside(in VilleRayBox a, in VilleRayBox b) => Vector3.Max(a.Min, b.Min) == a.Min && Vector3.Min(a.Max, b.Max) == a.Max;

    // La rue entière, comme VilleRayScene la prépare : ce que chaque module montre aux rayons (IVilleTraced).
    private sealed record Street(VilleRayGeometry Geometry, VilleRayTree Tree, VilleRayTriangle[] Ordered)
    {
        public static Street Load()
        {
            var layout = VilleLayout.Create(false);
            VilleKitShape[] shapes =
            [
                VilleBuildings.Build(layout, false, out _, out _).Shape(),
                VilleProps.Build(layout, false).Shape(),
                VilleSigns.Build(VilleSignDesign.For(layout), false).Shape(),
                VilleAlley.Build(light: false).Kit.Shape(),
                VilleDebris.Build(layout, light: false).Solid.Shape(),
            ];
            var geometry = VilleRayGeometry.Create(shapes, VilleRayGeometry.CameraPath(), [], VilleRayScene.NearDistance, VilleRayScene.MidDistance);
            var tree = VilleRayTree.Build(geometry.Boxes());
            return new Street(geometry, tree, Array.ConvertAll(tree.Order, i => geometry.Triangles[i]));
        }

        public byte[] Bytes() => VilleRayScene.Pack(Geometry, Tree, []);
    }
}
