using System.Numerics;
using System.Runtime.InteropServices;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Un noeud de l'arbre, 64 octets : les boîtes de ses deux enfants, puis leurs numéros. Même ordre que RayNode dans ville_rays.hlsli. Un
/// numéro d'enfant est celui d'un noeud, ou, avec <see cref="VilleRayTree.LeafBit"/>, une feuille : nombre de triangles (bits 27 à 30) et
/// premier triangle (bits 0 à 26).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VilleRayNode
{
    /// <summary>Enfant de gauche : x min, x max, y min, y max.</summary>
    public Vector4 LeftXY;

    /// <summary>Enfant de droite : x min, x max, y min, y max.</summary>
    public Vector4 RightXY;

    /// <summary>z min et max de l'enfant de gauche, puis de celui de droite.</summary>
    public Vector4 Z;

    public uint Left;
    public uint Right;
    public uint Spare0;
    public uint Spare1;

    public const int Stride = 64;
}

/// <summary>
/// Arbre de boîtes (BVH) des triangles de la ville, pour les rayons lancés par la carte (ville_rays.hlsli) et, dans les tests, par le
/// processeur. Construit de haut en bas : à chaque noeud, la coupe la moins chère selon l'aire des boîtes (« surface area heuristic »,
/// I. Wald, 2007, par cases). Le haut de l'arbre se coupe en série, chaque coupe comptée sur tous les fils ; dessous, un fil par
/// sous-arbre. Rien ne dépend de l'ordre des fils : mêmes octets à chaque chargement.
/// </summary>
internal sealed class VilleRayTree
{
    /// <summary>Marque d'une feuille dans un numéro d'enfant.</summary>
    public const uint LeafBit = 0x80000000;

    /// <summary>Triangles d'une feuille, au plus.</summary>
    public const int LeafMost = 4;

    /// <summary>Profondeur la plus grande : celle de la pile des shaders (RAY_STACK). Au-delà de la moitié, les coupes se font au milieu.</summary>
    public const int DepthMost = 48;

    private const int Bins = 16;
    private const int SubtreeCount = 128;
    private const int ParallelFrom = 16_384;

    // Coût d'un noeud (deux boîtes) rapporté à celui d'un triangle.
    private const float NodeCost = 1.2f;

    private VilleRayTree(VilleRayNode[] nodes, int[] order, int depth, float cost)
    {
        Nodes = nodes;
        Order = order;
        Depth = depth;
        Cost = cost;
    }

    /// <summary>Les noeuds, la racine en premier, puis en profondeur d'abord : un noeud et son enfant de gauche se suivent en mémoire.</summary>
    public VilleRayNode[] Nodes { get; }

    /// <summary>Triangles dans l'ordre des feuilles : numéro d'origine de chacun.</summary>
    public int[] Order { get; }

    public int Depth { get; }

    /// <summary>Coût moyen attendu d'un rayon (boîtes et triangles), pour comparer deux constructions.</summary>
    public float Cost { get; }

    /// <summary>Construit l'arbre d'après la boîte de chaque triangle.</summary>
    public static VilleRayTree Build(ReadOnlySpan<VilleRayBox> boxes)
    {
        if (boxes.Length == 0)
        {
            throw new ArgumentException("Aucun triangle.", nameof(boxes));
        }

        var items = new Item[boxes.Length];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = new Item(boxes[i].Min, i, boxes[i].Max);
        }

        // Le haut de l'arbre : on coupe toujours le plus gros morceau, jusqu'à avoir de quoi occuper tous les fils.
        var top = new List<Branch> { Branch.Of(items, 0, items.Length, 0) };
        var open = new PriorityQueue<int, (int Size, int Index)>();
        open.Enqueue(0, (-items.Length, 0));
        while (open.Count is > 0 and < SubtreeCount)
        {
            var index = open.Dequeue();
            if (top[index].Count <= ParallelFrom / 4)
            {
                open.Enqueue(index, (-top[index].Count, index));
                break;
            }

            Cut(items, top, index);
            foreach (var child in new[] { top[index].Left, top[index].Right })
            {
                open.Enqueue(child, (-top[child].Count, child));
            }
        }

        var roots = open.UnorderedItems.Select(o => o.Element).Order().ToArray();
        var parts = new List<Branch>[roots.Length];
        Parallel.For(0, roots.Length, i =>
        {
            var part = new List<Branch> { top[roots[i]] };
            for (var k = 0; k < part.Count; k++)
            {
                if (part[k].Count > 1)
                {
                    Cut(items, part, k);
                }
            }

            parts[i] = part;
        });

        return Lay(items, top, roots, parts);
    }

    /// <summary>Le triangle le plus proche touché de face par un rayon, par l'arbre : même marche que ville_rays.hlsli.</summary>
    public VilleRayHit Cast(ReadOnlySpan<VilleRayTriangle> triangles, Vector3 origin, Vector3 direction, float most)
    {
        var inverse = new Vector3(Safe(direction.X), Safe(direction.Y), Safe(direction.Z));
        var hit = new VilleRayHit(most, -1, 0f, 0f, 0);
        Span<(uint Node, float Enter)> stack = stackalloc (uint, float)[DepthMost];
        var depth = 0;
        var node = Nodes.Length == 0 ? LeafBit : 0u;
        var visited = 0;
        while (true)
        {
            if ((node & LeafBit) == 0)
            {
                visited++;
                ref readonly var n = ref Nodes[node];
                var left = Enter(new Vector3(n.LeftXY.X, n.LeftXY.Z, n.Z.X), new Vector3(n.LeftXY.Y, n.LeftXY.W, n.Z.Y), origin, inverse, hit.Distance);
                var right = Enter(new Vector3(n.RightXY.X, n.RightXY.Z, n.Z.Z), new Vector3(n.RightXY.Y, n.RightXY.W, n.Z.W), origin, inverse, hit.Distance);
                if (left >= 0f && right >= 0f)
                {
                    stack[depth++] = left <= right ? (n.Right, right) : (n.Left, left);
                    node = left <= right ? n.Left : n.Right;
                    continue;
                }

                if (left >= 0f || right >= 0f)
                {
                    node = left >= 0f ? n.Left : n.Right;
                    continue;
                }
            }
            else
            {
                var first = (int)(node & 0x07FFFFFF);
                var count = (int)((node >> 27) & 15);
                for (var i = first; i < first + count; i++)
                {
                    if (triangles[i].Touch(origin, direction, hit.Distance, out var t, out var u, out var v))
                    {
                        hit = new VilleRayHit(t, i, u, v, 0);
                    }
                }
            }

            // Le noeud suivant ; ceux où le rayon entrerait plus loin que ce qu'il a déjà touché sont passés sans être lus.
            while (depth > 0 && stack[depth - 1].Enter >= hit.Distance)
            {
                depth--;
            }

            if (depth == 0)
            {
                return hit with { Visited = visited };
            }

            node = stack[--depth].Node;
        }
    }

    private static float Safe(float d) => 1f / (MathF.Abs(d) > 1e-9f ? d : d >= 0f ? 1e-9f : -1e-9f);

    // Distance d'entrée du rayon dans une boîte, ou -1 s'il la manque ou l'atteint trop loin.
    private static float Enter(Vector3 min, Vector3 max, Vector3 origin, Vector3 inverse, float most)
    {
        var a = (min - origin) * inverse;
        var b = (max - origin) * inverse;
        var lo = Vector3.Min(a, b);
        var hi = Vector3.Max(a, b);
        var enter = MathF.Max(MathF.Max(lo.X, lo.Y), MathF.Max(lo.Z, 0f));
        var leave = MathF.Min(MathF.Min(hi.X, hi.Y), MathF.Min(hi.Z, most));
        return enter <= leave ? enter : -1f;
    }

    // Coupe un morceau en deux, ou en fait une feuille. Les deux enfants s'ajoutent à la liste.
    private static void Cut(Item[] items, List<Branch> list, int index)
    {
        var branch = list[index];
        var middle = Choose(items, branch);
        if (middle < 0)
        {
            return;
        }

        var left = Branch.Of(items, branch.First, middle - branch.First, branch.Depth + 1);
        var right = Branch.Of(items, middle, branch.First + branch.Count - middle, branch.Depth + 1);
        list[index] = branch with { Left = list.Count, Right = list.Count + 1 };
        list.Add(left);
        list.Add(right);
    }

    // Range les triangles du morceau de part et d'autre de la meilleure coupe et rend la place de la première moitié ; -1 : une feuille.
    private static int Choose(Item[] items, in Branch branch)
    {
        var count = branch.Count;
        var span = branch.CenterMax - branch.CenterMin;
        if (count <= 1)
        {
            return -1;
        }

        // Trop profond, ou tous les centres au même endroit : au milieu, dans l'ordre du plus long côté.
        if (branch.Depth >= DepthMost / 2 && count > LeafMost)
        {
            return Halve(items, branch);
        }

        var scale = new Vector3(
            span.X > 0f ? Bins * 0.9999f / span.X : 0f,
            span.Y > 0f ? Bins * 0.9999f / span.Y : 0f,
            span.Z > 0f ? Bins * 0.9999f / span.Z : 0f);
        var bins = Count(items, branch, scale);

        var best = float.MaxValue;
        var bestAxis = -1;
        var bestBin = 0;
        Span<float> rightCost = stackalloc float[Bins];
        for (var axis = 0; axis < 3; axis++)
        {
            if (Get(scale, axis) == 0f)
            {
                continue;
            }

            var box = VilleRayBox.Empty;
            var n = 0;
            for (var b = Bins - 1; b > 0; b--)
            {
                ref readonly var bin = ref bins[(axis * Bins) + b];
                box = box.With(bin.Box);
                n += bin.Count;
                rightCost[b] = n > 0 ? box.Area * n : 0f;
            }

            box = VilleRayBox.Empty;
            n = 0;
            for (var b = 0; b + 1 < Bins; b++)
            {
                ref readonly var bin = ref bins[(axis * Bins) + b];
                box = box.With(bin.Box);
                n += bin.Count;
                if (n == 0 || n == count)
                {
                    continue;
                }

                var cost = (box.Area * n) + rightCost[b + 1];
                if (cost < best)
                {
                    best = cost;
                    bestAxis = axis;
                    bestBin = b;
                }
            }
        }

        if (bestAxis < 0)
        {
            return count <= LeafMost ? -1 : Halve(items, branch);
        }

        if (count <= LeafMost && count <= NodeCost + (best / MathF.Max(branch.Box.Area, 1e-12f)))
        {
            return -1;
        }

        // Partage sur place, comme un tri rapide : le résultat ne dépend que de l'ordre d'arrivée.
        var origin = Get(branch.CenterMin, bestAxis);
        var step = Get(scale, bestAxis);
        var i = branch.First;
        var j = branch.First + count - 1;
        while (i <= j)
        {
            if ((int)((Get(items[i].Center, bestAxis) - origin) * step) <= bestBin)
            {
                i++;
            }
            else
            {
                (items[i], items[j]) = (items[j], items[i]);
                j--;
            }
        }

        return i;
    }

    private static int Halve(Item[] items, in Branch branch)
    {
        var span = branch.CenterMax - branch.CenterMin;
        var axis = span.X >= span.Y && span.X >= span.Z ? 0 : span.Y >= span.Z ? 1 : 2;
        items.AsSpan(branch.First, branch.Count).Sort((a, b) =>
        {
            var order = Get(a.Center, axis).CompareTo(Get(b.Center, axis));
            return order != 0 ? order : a.Id.CompareTo(b.Id);
        });
        return branch.First + (branch.Count / 2);
    }

    private static Bin[] Count(Item[] items, in Branch branch, Vector3 scale)
    {
        var (first, count, from) = (branch.First, branch.Count, branch.CenterMin);
        if (count < ParallelFrom)
        {
            return Sort(items, first, count, from, scale);
        }

        // Une boîte et un nombre par case : réunir les parts de chaque fil donne le même résultat dans n'importe quel ordre.
        const int Parts = 16;
        var parts = new Bin[Parts][];
        Parallel.For(0, Parts, p =>
        {
            var a = first + (int)((long)count * p / Parts);
            var b = first + (int)((long)count * (p + 1) / Parts);
            parts[p] = Sort(items, a, b - a, from, scale);
        });
        var all = parts[0];
        for (var p = 1; p < Parts; p++)
        {
            for (var b = 0; b < all.Length; b++)
            {
                all[b] = new Bin(all[b].Box.With(parts[p][b].Box), all[b].Count + parts[p][b].Count);
            }
        }

        return all;
    }

    private static Bin[] Sort(Item[] items, int first, int count, Vector3 from, Vector3 scale)
    {
        var bins = new Bin[3 * Bins];
        Array.Fill(bins, new Bin(VilleRayBox.Empty, 0));
        for (var i = first; i < first + count; i++)
        {
            ref readonly var item = ref items[i];
            var place = (item.Center - from) * scale;
            Put(ref bins[(int)place.X], item);
            Put(ref bins[Bins + (int)place.Y], item);
            Put(ref bins[(2 * Bins) + (int)place.Z], item);
        }

        return bins;

        static void Put(ref Bin bin, in Item item) => bin = new Bin(new VilleRayBox(Vector3.Min(bin.Box.Min, item.Min), Vector3.Max(bin.Box.Max, item.Max)), bin.Count + 1);
    }

    // Écrit les noeuds en profondeur d'abord, le haut de l'arbre puis chaque sous-arbre à sa place, et l'ordre des triangles.
    private static VilleRayTree Lay(Item[] items, List<Branch> top, int[] roots, List<Branch>[] parts)
    {
        var owner = new Dictionary<int, int>();
        for (var i = 0; i < roots.Length; i++)
        {
            owner[roots[i]] = i;
        }

        var nodes = new List<VilleRayNode>(items.Length / 2);
        var order = new int[items.Length];
        var written = 0;
        var depth = 0;
        var cost = 0.0;
        var rootArea = MathF.Max(top[0].Box.Area, 1e-12f);

        // Une seule feuille : un noeud quand même, dont l'enfant de droite est une boîte vide.
        var first = Find(top, 0);
        if (first.List[first.Index].Left < 0)
        {
            var only = Leaf(first.List[first.Index]);
            var box = first.List[first.Index].Box;
            nodes.Add(Node(box, new VilleRayBox(new Vector3(float.MaxValue), new Vector3(float.MaxValue)), only, LeafBit));
            return new VilleRayTree([.. nodes], order, 1, only & 15);
        }

        var pending = new Stack<(List<Branch> List, int Index, int Parent, bool Right)>();
        pending.Push((first.List, first.Index, -1, false));
        while (pending.Count > 0)
        {
            var (list, index, parent, right) = pending.Pop();
            var branch = list[index];
            depth = Math.Max(depth, branch.Depth);
            uint code;
            if (branch.Left < 0)
            {
                code = Leaf(branch);
                cost += branch.Box.Area * branch.Count / rootArea;
            }
            else
            {
                code = (uint)nodes.Count;
                var l = Find(list, branch.Left);
                var r = Find(list, branch.Right);
                nodes.Add(Node(l.List[l.Index].Box, r.List[r.Index].Box, 0, 0));
                cost += branch.Box.Area * NodeCost / rootArea;
                pending.Push((r.List, r.Index, (int)code, true));
                pending.Push((l.List, l.Index, (int)code, false));
            }

            if (parent >= 0)
            {
                var node = nodes[parent];
                if (right)
                {
                    node.Right = code;
                }
                else
                {
                    node.Left = code;
                }

                nodes[parent] = node;
            }
        }

        return depth < DepthMost
            ? new VilleRayTree([.. nodes], order, depth, (float)cost)
            : throw new InvalidOperationException($"Arbre des rayons trop profond : {depth}.");

        // Une racine de sous-arbre se lit dans sa liste à elle.
        (List<Branch> List, int Index) Find(List<Branch> list, int index) =>
            ReferenceEquals(list, top) && owner.TryGetValue(index, out var part) ? (parts[part], 0) : (list, index);

        uint Leaf(in Branch branch)
        {
            var start = written;
            for (var i = 0; i < branch.Count; i++)
            {
                order[written++] = items[branch.First + i].Id;
            }

            return LeafBit | ((uint)branch.Count << 27) | (uint)start;
        }

        static VilleRayNode Node(in VilleRayBox l, in VilleRayBox r, uint left, uint right) => new()
        {
            LeftXY = new Vector4(l.Min.X, l.Max.X, l.Min.Y, l.Max.Y),
            RightXY = new Vector4(r.Min.X, r.Max.X, r.Min.Y, r.Max.Y),
            Z = new Vector4(l.Min.Z, l.Max.Z, r.Min.Z, r.Max.Z),
            Left = left,
            Right = right,
        };
    }

    private static float Get(Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    // Un triangle à ranger : sa boîte et son numéro, déplacés ensemble (la mémoire se lit alors dans l'ordre).
    private readonly record struct Item(Vector3 Min, int Id, Vector3 Max)
    {
        /// <summary>Deux fois le centre : la moitié ne change ni l'ordre ni les cases.</summary>
        public Vector3 Center => Min + Max;
    }

    private readonly record struct Bin(VilleRayBox Box, int Count);

    // Un morceau de l'arbre pendant la construction ; Left négatif : une feuille.
    private readonly record struct Branch(VilleRayBox Box, Vector3 CenterMin, Vector3 CenterMax, int First, int Count, int Depth, int Left, int Right)
    {
        public static Branch Of(Item[] items, int first, int count, int depth)
        {
            var box = VilleRayBox.Empty;
            var center = VilleRayBox.Empty;
            foreach (ref readonly var item in items.AsSpan(first, count))
            {
                box = new VilleRayBox(Vector3.Min(box.Min, item.Min), Vector3.Max(box.Max, item.Max));
                center = new VilleRayBox(Vector3.Min(center.Min, item.Center), Vector3.Max(center.Max, item.Center));
            }

            return new Branch(box, center.Min, center.Max, first, count, depth, -1, -1);
        }
    }
}

/// <summary>Une boîte alignée sur les axes.</summary>
internal readonly record struct VilleRayBox(Vector3 Min, Vector3 Max)
{
    public static readonly VilleRayBox Empty = new(new Vector3(float.MaxValue), new Vector3(float.MinValue));

    /// <summary>Demi-aire ; 0 pour une boîte vide.</summary>
    public float Area
    {
        get
        {
            var s = Max - Min;
            return s.X < 0f ? 0f : (s.X * s.Y) + (s.Y * s.Z) + (s.Z * s.X);
        }
    }

    public VilleRayBox With(in VilleRayBox other) => new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));
}

/// <summary>Ce qu'un rayon touche : distance, triangle (-1 : rien), place dans le triangle (poids du deuxième et du troisième sommet), noeuds lus.</summary>
internal readonly record struct VilleRayHit(float Distance, int Triangle, float U, float V, int Visited);
