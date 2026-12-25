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

            uint what = 2u + i * 49932u + (j & 1u);     // jusqu'au dernier triangle permis (VilleRayScene.TrianglesMost)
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
    /// Des listes de 0 à 203 lignes, une par rangée de pixels, coupées en deux à quatre bandes : un pixel par ligne, vert si un seul fil d'une
    /// seule bande la prend, ou aucun au-delà de la dernière.
    /// </summary>
    private const string BandShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            uint wanted = (uint)input.Position.x;
            uint kind = (uint)input.Position.y;
            uint lines = kind * 29u;
            uint bands = 2u + kind % 3u;
            uint found = 0u;
            [loop]
            for (uint band = 0u; band < bands; band++)
            {
                [loop]
                for (uint thread = 0u; thread < 128u; thread++)
                {
                    uint place;
                    found += BandLine(thread, lines, (float)(band + 16u * bands), place) && place == wanted ? 1u : 0u;
                }
            }

            return found == (wanted < lines ? 1u : 0u) ? float4(0.0, 1.0, 0.0, 1.0) : float4(1.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>
    /// Un point du sol par pixel, la caméra ayant avancé : le mouvement du reflet d'une source, 9 m plus loin. Rouge : dans une flaque, ce
    /// n'est pas celui de son image sous le sol ; vert : sur le bitume, ce n'est pas celui du sol ; bleu : l'essai ne prouve rien, les deux
    /// se valant.
    /// </summary>
    private const string MotionShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float3 down = normalize(float3(input.UV.x - 0.5, -0.1 - 0.3 * input.UV.y, -1.0));
            float3 world = CameraPos + down * (CameraPos.y / -down.y);
            float3 view = -down;
            float2 ground = ScreenVelocity(world);
            float2 mirrored = ScreenVelocity(world + down * 9.0);
            bool puddle = all(abs(ground + ReflectedVelocity(world, view, 9.0, 0.06) - mirrored) < 1e-5);
            bool grain = all(ReflectedVelocity(world, view, 9.0, 0.35) == 0.0);
            return float4(puddle ? 0.0 : 1.0, grain ? 0.0 : 1.0, distance(ground, mirrored) > 1e-4 ? 0.0 : 1.0, 1.0);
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

    /// <summary>
    /// La marche des shaders : un rayon par pixel d'un carré de 64, et cinq carrés l'un sous l'autre, un nombre de quatre octets par pixel :
    /// distance, triangle, poids de ses deux derniers sommets, puis 1 si un obstacle quelconque arrête le rayon.
    /// </summary>
    private const string MarchShader = """

        StructuredBuffer<float4> Shots : register(t1);      // départ d'un rayon et sa portée, puis sa direction

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            uint2 at = (uint2)input.Position.xy;
            uint i = 2u * (at.x + 64u * (at.y % 64u));
            uint square = at.y / 64u;
            uint bits;
            [branch]
            if (square == 4u)
            {
                bits = RayBlocked(Shots[i].xyz, Shots[i + 1u].xyz, Shots[i].w) ? 1u : 0u;
            }
            else
            {
                RayHit hit = RayMarch(Shots[i].xyz, Shots[i + 1u].xyz, Shots[i].w, true);
                bits = square == 0u ? asuint(hit.Distance) : square == 1u ? hit.Triangle : asuint(square == 2u ? hit.Weight.x : hit.Weight.y);
            }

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

    /// <summary>
    /// La marche des shaders, sur le tampon que la carte reçoit et par les deux interfaces, trouve ce que trouve la même marche en C#, que
    /// l'essai précédent compare à tous les triangles : distance, poids des sommets, et réponse d'un rayon qu'un obstacle quelconque arrête.
    /// </summary>
    [WarpFact]
    public void The_march_of_the_shaders_finds_what_the_march_in_csharp_finds()
    {
        const int Side = 64;
        const int Count = Side * Side;
        var street = Loaded.Value;
        var random = new Random(20261225);
        var shots = new Vector4[2 * Count];
        for (var i = 0; i < Count; i++)
        {
            Vector3 d;
            do
            {
                d = new Vector3((random.NextSingle() * 2f) - 1f, (random.NextSingle() * 2f) - 1f, (random.NextSingle() * 2f) - 1f);
            }
            while (d.LengthSquared() is < 0.01f or > 1f);

            d = i % 60 == 0 ? new Vector3(i % 180 == 0 ? 1f : 0f, i % 180 == 60 ? 1f : 0f, i % 180 == 120 ? 1f : 0f) : Vector3.Normalize(d);
            var start = new Vector3((random.NextSingle() * 14f) - 7f, 0.05f + (random.NextSingle() * 14f), random.NextSingle() * 300f);

            // Un rayon sur quatre porte moins loin : ce qui est au-delà ne compte pas, comme la façade derrière une lampe.
            shots[2 * i] = new Vector4(start, i % 4 == 0 ? random.NextSingle() * 30f : Far);
            shots[(2 * i) + 1] = new Vector4(d, 0f);
        }

        var expected = new VilleRayHit[Count];
        Parallel.For(0, Count, i =>
            expected[i] = street.Tree.Cast(street.Ordered, shots[2 * i].AsVector3(), shots[(2 * i) + 1].AsVector3(), shots[2 * i].W));
        Assert.InRange(expected.Count(hit => hit.Triangle >= 0), Count / 2, Count * 9 / 10);

        var data = street.Bytes();
        var tree = new BufferDesc(data.Length, BufferUsage.Structured, 16, "Essai : arbre");
        var rays = new BufferDesc(shots.Length * 16L, BufferUsage.Structured, 16, "Essai : rayons");
        Warp.Run(() =>
        {
            var source = ShaderLibrary.Resolve("ville_rays.hlsli", 0) + MarchShader;
            var vs = Warp.Compile(source, "FullscreenVS", "vs_5_0");
            var ps = Warp.Compile(source, "CheckPS", "ps_5_0");
            foreach (var api in new[] { GpuApi.Direct3D11, GpuApi.Direct3D12 })
            {
                using var device = Warp.Device(api, Side, 5 * Side);
                using var pipeline = device.CreatePipeline(PostProcess.Fullscreen("Essai", vs, ps, PixelFormat.Rgba8Unorm, BlendMode.Opaque));
                using var treeBuffer = device.CreateBuffer(tree, data);
                using var rayBuffer = device.CreateBuffer(rays, MemoryMarshal.AsBytes(shots.AsSpan()));
                device.BeginFrame();
                var cmd = device.Commands;
                cmd.SetRenderTarget(device.BackBuffer);
                cmd.SetPipeline(pipeline);
                cmd.SetBuffer(0, treeBuffer);
                cmd.SetBuffer(1, rayBuffer);
                cmd.Draw(3);
                var found = MemoryMarshal.Cast<byte, uint>(device.ReadTexture(device.BackBuffer)).ToArray();
                device.Present();
                device.WaitIdle();
                Compare(api, found);
            }
        });

        void Compare(GpuApi api, uint[] found)
        {
            Assert.Equal(5 * Count, found.Length);
            var same = 0;
            for (var i = 0; i < Count; i++)
            {
                var hit = expected[i];
                var distance = Number(i);
                var triangle = (int)found[Count + i];
                var weights = new Vector2(Number((2 * Count) + i), Number((3 * Count) + i));
                var ray = $"{api}, rayon {i}, triangle {hit.Triangle} à {hit.Distance} m en C#, {triangle} à {distance} m dans le shader";
                Assert.True(MathF.Abs(distance - hit.Distance) <= 1e-4f * hit.Distance, ray);
                Assert.True((triangle >= 0) == (hit.Triangle >= 0), ray);
                Assert.True((found[(4 * Count) + i] != 0) == (hit.Triangle >= 0), ray + ", mauvaise réponse du rayon qu'un obstacle arrête");
                if (triangle == hit.Triangle)
                {
                    same++;
                    var gap = Vector2.Distance(weights, new Vector2(hit.U, hit.V));
                    Assert.True(gap <= 1e-3f, $"{ray}, poids {hit.U} et {hit.V} en C#, {weights.X} et {weights.Y} dans le shader");
                }
            }

            // Là où deux triangles se touchent, un arrondi suffit à changer de triangle, à la même distance.
            Assert.InRange(same, Count - (Count / 100), Count);

            float Number(int place) => BitConverter.UInt32BitsToSingle(found[place]);
        }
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

    /// <summary>Un triangle ou un octet de trop, et le chargement s'arrête : les shaders montreraient autre chose que ce que le rayon touche.</summary>
    [Fact]
    public void Too_much_geometry_is_refused_at_loading()
    {
        VilleRayScene.Check(VilleRayScene.TrianglesMost, VilleRayScene.SizeMost);
        Assert.Throws<InvalidOperationException>(() => VilleRayScene.Check(VilleRayScene.TrianglesMost + 1, 0));
        Assert.Throws<InvalidOperationException>(() => VilleRayScene.Check(1, VilleRayScene.SizeMost + 1));
    }

    /// <summary>De 720p à la plus grande image, une bande de liste tient dans une commande de calcul, et à elles toutes elles couvrent la liste.</summary>
    [Theory]
    [InlineData(1280 * 720)]
    [InlineData(2560 * 1440)]
    [InlineData(3840 * 2160)]
    [InlineData(16_000_000)]
    public void The_bands_of_a_list_cover_it_within_the_limits_of_a_dispatch(int lines)
    {
        var (bands, groups) = VilleRayReflections.ListBands(lines);
        Assert.InRange(bands, 2, 15);
        Assert.InRange(groups, 1, 65535);
        Assert.True(groups * 64L >= (lines + bands - 1) / bands);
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
    /// comme la table que son lot emporte. Celui du sol recopie la place de la ruelle, pour y voir du ciment.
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
        const float Half = (VilleAlley.ZMax - VilleAlley.ZMin) / 2f;
        var ground = string.Create(CultureInfo.InvariantCulture, $"static const float2 StreetAlley = float2({Middle:0.0##}, {Half:0.0##});");
        Assert.Contains(ground, ShaderLibrary.Resolve("ville_rays_ground.hlsl", 0), StringComparison.Ordinal);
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

    /// <summary>Les bandes d'un calcul se partagent la liste : aucune ligne oubliée, aucune éclairée deux fois.</summary>
    [WarpFact]
    public void Each_line_of_a_list_belongs_to_a_single_band()
    {
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_rays_list.hlsli", 0) + BandShader, 224, 8);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            Assert.True(pixels[i + 1] == 255, $"liste de {i / 4 / 224 * 29} lignes, ligne {i / 4 % 224}");
        }
    }

    /// <summary>L'anticrénelage suit l'image d'une source dans une flaque, et les graviers sur le bitume : l'inverse étalait leur grain en hachures.</summary>
    [WarpFact]
    public void A_reflection_moves_with_its_image_in_a_puddle_and_with_the_ground_on_bitumen()
    {
        const int Width = 32;
        const int Height = 18;
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(33f * MathF.PI / 180f, (float)Width / Height, VilleCamera.NearPlane, VilleCamera.FarPlane);
        var eye = new Vector3(0f, 1.6f, 0f);
        var before = Matrix4x4.CreateLookTo(eye + new Vector3(0.01f, 0f, 0.05f), -Vector3.UnitZ, Vector3.UnitY) * proj;
        var now = Matrix4x4.CreateLookTo(eye, -Vector3.UnitZ, Vector3.UnitY) * proj;
        var constants = new FrameConstants { ViewProjNoJitter = now, PrevViewProjNoJitter = before, CameraPos = eye, Resolution = new Vector2(Width, Height), InvResolution = new Vector2(1f / Width, 1f / Height) };
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_reflections_common.hlsli", 0) + MotionShader, Width, Height, constants);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            Assert.True(pixels[i] == 0 && pixels[i + 1] == 0 && pixels[i + 2] == 0, $"pixel {i / 4 % Width}, {i / 4 / Width} : {pixels[i]}, {pixels[i + 1]}, {pixels[i + 2]}");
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
