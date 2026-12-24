using System.Numerics;
using System.Security.Cryptography;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>Les rayons de la ville, sans carte graphique : la rue mise en triangles, l'arbre des boîtes et le lancer.</summary>
public sealed class VilleRayonsTests
{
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

    private static VilleRayBox Left(in VilleRayNode n) => new(new Vector3(n.LeftXY.X, n.LeftXY.Z, n.Z.X), new Vector3(n.LeftXY.Y, n.LeftXY.W, n.Z.Y));

    private static VilleRayBox Right(in VilleRayNode n) => new(new Vector3(n.RightXY.X, n.RightXY.Z, n.Z.Z), new Vector3(n.RightXY.Y, n.RightXY.W, n.Z.W));

    private static bool Inside(in VilleRayBox a, in VilleRayBox b) => Vector3.Max(a.Min, b.Min) == a.Min && Vector3.Min(a.Max, b.Max) == a.Max;

    // La rue entière, comme VilleRayScene la prépare : immeubles, mobilier, enseignes.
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
            ];
            var geometry = VilleRayGeometry.Create(shapes, VilleRayGeometry.CameraPath(), [], VilleRayScene.NearDistance, VilleRayScene.MidDistance);
            var tree = VilleRayTree.Build(geometry.Boxes());
            return new Street(geometry, tree, Array.ConvertAll(tree.Order, i => geometry.Triangles[i]));
        }

        public byte[] Bytes() => VilleRayScene.Pack(Geometry, Tree, []);
    }
}
