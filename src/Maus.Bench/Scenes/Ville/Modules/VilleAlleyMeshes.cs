using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Pièces de la ruelle, en coordonnées de la pièce : benne, gaine de cuisine, coffrets, portes de service, lampes sous cage, auvent de tôle,
/// barreaux, ventilateur, palette, fûts, tuyaux et câbles. Une pièce murale a son dos en z = 0 et sort vers z. Elle a vécu : tôle pliée,
/// couvercle de travers, rebord voilé.
/// </summary>
internal static class VilleAlleyMeshes
{
    /// <summary>Demi-encombrement de la benne, couvercles compris (x, hauteur, z).</summary>
    public static readonly Vector3 DumpsterHalf = new(1.17f, 0.67f, 0.6f);

    /// <summary>Planche, tôle ou couvercle posés de travers : un parallélépipède depuis un coin et ses trois arêtes. Coordonnées en mètres.</summary>
    public static void Slab(VilleMeshBuilder b, Vector3 corner, Vector3 along, Vector3 up, Vector3 thick, float mat)
    {
        Face(corner, along, up, -thick);
        Face(corner + thick, along, up, thick);
        Face(corner, along, thick, -up);
        Face(corner + up, along, thick, up);
        Face(corner, thick, up, -along);
        Face(corner + along, thick, up, along);

        void Face(Vector3 o, Vector3 u, Vector3 v, Vector3 outward)
        {
            // Le bois suit sa longueur (v), et chaque planche est coupée ailleurs dans le tronc.
            var wood = mat == VilleMat.Wood;
            var from = wood ? VillePropMeshes.Trunk(corner) : default;
            if (wood && u.LengthSquared() > v.LengthSquared())
            {
                (u, v) = (v, u);
            }

            var n = Vector3.Normalize(Vector3.Cross(u, v));
            b.Quad(o, o + u, o + u + v, o + v, Vector3.Dot(n, outward) < 0f ? -n : n, mat, from, from + new Vector2(u.Length(), v.Length()));
        }
    }

    /// <summary>
    /// Tôle pliée : un profil (place le long de <paramref name="along"/>, saillie vers <paramref name="outward"/>) tiré sur la hauteur
    /// <paramref name="rise"/>. Les coordonnées suivent la tôle dépliée, en mètres : la rouille y connaît les bords.
    /// </summary>
    public static void Folded(VilleMeshBuilder b, Vector3 low, Vector3 rise, Vector3 along, Vector3 outward, IReadOnlyList<Vector2> profile, float mat)
    {
        var u = 0f;
        for (var k = 0; k + 1 < profile.Count; k++)
        {
            var a = low + (along * profile[k].X) + (outward * profile[k].Y);
            var c = low + (along * profile[k + 1].X) + (outward * profile[k + 1].Y);
            var n = Vector3.Normalize(Vector3.Cross(c - a, rise));
            var width = (c - a).Length();
            b.Quad(a, c, c + rise, a + rise, Vector3.Dot(n, outward) < 0f ? -n : n, mat, new Vector2(u, 0f), new Vector2(u + width, rise.Length()));
            u += width;
        }
    }

    /// <summary>
    /// Benne de 2 m sur roulettes, dos contre le mur, face vers z. Origine : milieu du sol. Caisse en tôle pliée (Trim : métal peint),
    /// rebord voilé, passages de fourches ; un couvercle fermé, l'autre tenu ouvert par un sac trop plein.
    /// </summary>
    public static void Dumpster(VilleMeshBuilder b, bool near)
    {
        const float hw = 1.03f;
        const float back = -0.5f;
        const float low = 0.17f;
        const float highFront = 1.07f;
        const float highBack = 1.24f;
        var footFront = new Vector3(0f, low, 0.42f);
        var face = new Vector3(0f, highFront - low, 0.1f);
        var outward = Vector3.Normalize(new Vector3(0f, -face.Z, face.Y));
        var hinge = new Vector3(0f, 1.27f, -0.53f);
        var shut = new Vector3(0f, -0.17f, 1.14f);
        var ajar = new Vector3(0f, 0.05f, 1.13f);
        if (!near)
        {
            Folded(b, footFront, face, Vector3.UnitX, outward, [new(-hw, 0f), new(hw, 0f)], VilleMat.Trim);
        }
        else
        {
            // La face : quatre nervures, et la tôle rentrée entre elles par les coups.
            var profile = new List<Vector2> { new(-hw, 0f) };
            float[] ribs = [-0.74f, -0.25f, 0.25f, 0.74f];
            float[] dents = [-0.006f, -0.016f, -0.009f, -0.021f, -0.004f];
            for (var k = 0; k < ribs.Length; k++)
            {
                profile.Add(new(((k == 0 ? -hw : ribs[k - 1]) + ribs[k]) / 2f, dents[k]));
                profile.Add(new(ribs[k] - 0.07f, dents[k] * 0.4f));
                profile.Add(new(ribs[k] - 0.045f, 0.036f));
                profile.Add(new(ribs[k] + 0.045f, 0.036f));
                profile.Add(new(ribs[k] + 0.07f, dents[k + 1] * 0.4f));
            }

            profile.Add(new((ribs[^1] + hw) / 2f, dents[^1]));
            profile.Add(new(hw, 0f));
            Folded(b, footFront, face, Vector3.UnitX, outward, profile, VilleMat.Trim);
        }

        foreach (var side in new[] { -1f, 1f })
        {
            var x = side * hw;
            b.Quad(new(x, low, back), footFront with { X = x }, footFront with { X = x } + face, new(x, highBack, back), Vector3.UnitX * side, VilleMat.Trim, default, new(0.95f, 1f));
            if (near)
            {
                // Passage des fourches : un fourreau ouvert aux deux bouts, et une nervure au-dessus.
                var x0 = side > 0f ? hw : -hw - 0.13f;
                var x1 = x0 + 0.13f;
                b.Box(new(x0, 0.74f, -0.4f), new(x1, 0.76f, 0.36f), VilleMat.Trim);
                b.Box(new(x0, 0.58f, -0.4f), new(x1, 0.6f, 0.36f), VilleMat.Trim);
                b.Box(new(side > 0f ? x1 - 0.015f : x0, 0.6f, -0.4f), new(side > 0f ? x1 : x0 + 0.015f, 0.74f, 0.36f), VilleMat.Trim);
                b.Quad(new(x0, 0.6f, 0.3f), new(x1, 0.6f, 0.3f), new(x1, 0.74f, 0.3f), new(x0, 0.74f, 0.3f), Vector3.UnitZ, VilleMat.Void);
                b.Box(new(side > 0f ? hw : -hw - 0.03f, 0.93f, -0.46f), new(side > 0f ? hw + 0.03f : -hw, 0.98f, 0.44f), VilleMat.Trim);
            }
            else
            {
                b.Box(new(side > 0f ? hw : -hw - 0.13f, 0.58f, -0.4f), new(side > 0f ? hw + 0.13f : -hw, 0.76f, 0.36f), VilleMat.Trim);
            }
        }

        b.Quad(new(-hw, low, back), new(hw, low, back), new(hw, highBack, back), new(-hw, highBack, back), -Vector3.UnitZ, VilleMat.Trim, default, new(2f * hw, 1.07f));
        b.Box(new(-0.97f, 0.13f, -0.46f), new(0.97f, low, 0.4f), VilleMat.Iron);

        // Couvercles de plastique : le gauche fermé, un peu bâillant ; le droit relevé.
        foreach (var (x0, reach) in new[] { (-1.05f, shut), (0.01f, ajar) })
        {
            var up = Vector3.Normalize(Vector3.Cross(reach, Vector3.UnitX));
            var corner = hinge with { X = x0 };
            Slab(b, corner, Vector3.UnitX * 1.04f, reach, up * 0.026f, VilleMat.Plastic);
            if (!near)
            {
                continue;
            }

            foreach (var f in new[] { 0.14f, 0.45f, 0.76f })
            {
                Slab(b, corner + (Vector3.UnitX * f) + (up * 0.026f) + (reach * 0.06f), Vector3.UnitX * 0.14f, reach * 0.86f, up * 0.014f, VilleMat.Plastic);
            }

            Slab(b, corner + (reach * 0.985f) - (up * 0.05f), Vector3.UnitX * 1.04f, reach * 0.018f, up * 0.05f, VilleMat.Plastic);
        }

        if (!near)
        {
            return;
        }

        // Ce qui dépasse : l'intérieur noir, un sac qui pousse le couvercle.
        b.Quad(new(-hw, 1.0f, back + 0.01f), new(hw, 1.0f, back + 0.01f), new(hw, 1.0f, 0.5f), new(-hw, 1.0f, 0.5f), Vector3.UnitY, VilleMat.Void);
        Sack(b, new(0.5f, 1.09f, 0.16f), new(0.42f, 0.17f, 0.34f), 7, 12, 11, VilleMat.Plastic);

        // Rebord : un tube voilé par les bras du camion.
        var rim = new[]
        {
            new Vector3(-hw, highFront, 0.53f), new Vector3(-0.6f, highFront - 0.012f, 0.545f), new Vector3(-0.1f, highFront + 0.004f, 0.53f),
            new Vector3(0.38f, highFront - 0.02f, 0.55f), new Vector3(hw, highFront, 0.53f),
        };
        for (var k = 0; k + 1 < rim.Length; k++)
        {
            b.Tube(rim[k], rim[k + 1], 0.024f, 0.024f, 8, VilleMat.Trim, uOffset: 0.2f);
        }

        foreach (var side in new[] { -1f, 1f })
        {
            b.Tube(new(side * hw, highFront, 0.53f), new(side * hw, highBack, back), 0.022f, 0.022f, 8, VilleMat.Trim);
        }

        b.Tube(new(-1.07f, 1.27f, -0.54f), new(1.07f, 1.27f, -0.54f), 0.017f, 0.017f, 7, VilleMat.Galvanized);

        // Plaque du ramassage, sans rien d'écrit, et ses deux rivets.
        var plate = footFront + (face * 0.62f) + (outward * 0.002f) + (Vector3.UnitX * 0.38f);
        Slab(b, plate, Vector3.UnitX * 0.24f, face * 0.13f, outward * 0.004f, VilleMat.Galvanized);

        foreach (var x in new[] { -0.82f, 0.82f })
        {
            foreach (var z in new[] { -0.36f, 0.3f })
            {
                b.Tube(new(x - 0.02f, 0.075f, z), new(x + 0.02f, 0.075f, z), 0.075f, 0.075f, 12, VilleMat.Void, caps: true);
                b.Box(new(x - 0.035f, 0.06f, z - 0.02f), new(x - 0.025f, 0.13f, z + 0.03f), VilleMat.Galvanized);
                b.Box(new(x + 0.025f, 0.06f, z - 0.02f), new(x + 0.035f, 0.13f, z + 0.03f), VilleMat.Galvanized);
            }
        }
    }

    /// <summary>Sac ou bâche froissés : une boule écrasée aux facettes tirées au hasard, une fois pour toutes.</summary>
    public static void Sack(VilleMeshBuilder b, Vector3 center, Vector3 radii, int rings, int sides, int seed, float mat)
    {
        var random = new Random(seed);
        var points = new Vector3[rings + 1, sides];
        for (var i = 0; i <= rings; i++)
        {
            var lift = MathF.PI * i / rings;
            for (var j = 0; j < sides; j++)
            {
                var turn = MathF.Tau * (j + (0.5f * (i % 2))) / sides;
                var pole = i == 0 || i == rings;
                var swell = pole ? 1f : 0.86f + (0.24f * random.NextSingle());
                points[i, j] = center + (new Vector3(MathF.Sin(lift) * MathF.Cos(turn), MathF.Cos(lift), MathF.Sin(lift) * MathF.Sin(turn)) * radii * swell);
            }
        }

        for (var i = 0; i < rings; i++)
        {
            for (var j = 0; j < sides; j++)
            {
                var next = (j + 1) % sides;
                Facet(points[i, j], points[i, next], points[i + 1, next]);
                Facet(points[i, j], points[i + 1, next], points[i + 1, j]);
            }
        }

        void Facet(Vector3 p, Vector3 q, Vector3 r)
        {
            var n = Vector3.Cross(q - p, r - p);
            if (n.LengthSquared() < 1e-12f)
            {
                return;
            }

            n = Vector3.Normalize(n);
            b.Triangle(p, q, r, Vector3.Dot(n, ((p + q + r) / 3f) - center) < 0f ? -n : n, mat);
        }
    }

    /// <summary>
    /// Gaine de cuisine le long d'un mur : coude en bas, tronçons d'un mètre à pointe de diamant et brides. Origine : bas du premier tronçon,
    /// milieu, contre le mur.
    /// </summary>
    public static void Duct(VilleMeshBuilder b, float height, bool near)
    {
        const float hw = 0.19f;
        const float z0 = 0.05f;
        const float z1 = 0.37f;

        // Le coude, qui sort du mur : son dessous est taillé en biais.
        var side = new[] { new Vector2(-0.18f, -0.4f), new Vector2(0.14f, -0.4f), new Vector2(z1, -0.18f), new Vector2(z1, 0f), new Vector2(-0.18f, 0f) };
        for (var k = 0; k + 1 < side.Length - 1; k++)
        {
            var (p, q) = (side[k], side[k + 1]);
            var n = Vector3.Normalize(new Vector3(0f, -(q.X - p.X), q.Y - p.Y));
            b.Quad(new(-hw, p.Y, p.X), new(hw, p.Y, p.X), new(hw, q.Y, q.X), new(-hw, q.Y, q.X), n, VilleMat.Own, default, new(2f * hw, (q - p).Length()));
        }

        foreach (var s in new[] { -1f, 1f })
        {
            var n = Vector3.UnitX * s;
            for (var k = 1; k + 1 < side.Length; k++)
            {
                b.Triangle(new(s * hw, side[0].Y, side[0].X), new(s * hw, side[k].Y, side[k].X), new(s * hw, side[k + 1].Y, side[k + 1].X), n, VilleMat.Own,
                    new(0.3f, 0.3f), new(side[k].X + 0.4f, side[k].Y + 0.5f), new(side[k + 1].X + 0.4f, side[k + 1].Y + 0.5f));
            }
        }

        if (!near)
        {
            b.Box(new(-hw, 0f, z0), new(hw, height, z1), VilleMat.Own, BoxOmit.Back);
            return;
        }

        var pieces = Math.Max(1, (int)MathF.Round(height));
        var step = height / pieces;
        for (var k = 0; k < pieces; k++)
        {
            var y0 = k * step;
            var y1 = y0 + step;
            Creased(new(-hw, y0, z1), new(hw, y0, z1), new(hw, y1, z1), new(-hw, y1, z1), Vector3.UnitZ);
            Creased(new(hw, y0, z1), new(hw, y0, z0), new(hw, y1, z0), new(hw, y1, z1), Vector3.UnitX);
            Creased(new(-hw, y0, z0), new(-hw, y0, z1), new(-hw, y1, z1), new(-hw, y1, z0), -Vector3.UnitX);

            // Bride et ses deux agrafes ; une patte au mur un tronçon sur deux.
            b.Box(new(-hw - 0.018f, y0 - 0.014f, z0), new(hw + 0.018f, y0 + 0.014f, z1 + 0.018f), VilleMat.Own, BoxOmit.Back);
            if (k % 2 == 1)
            {
                b.Box(new(-hw - 0.09f, y0 - 0.045f, 0f), new(hw + 0.09f, y0 - 0.018f, 0.012f), VilleMat.Galvanized);
                b.Box(new(-hw - 0.035f, y0 - 0.045f, 0.012f), new(-hw - 0.018f, y0 - 0.018f, z1 + 0.02f), VilleMat.Galvanized);
                b.Box(new(hw + 0.018f, y0 - 0.045f, 0.012f), new(hw + 0.035f, y0 - 0.018f, z1 + 0.02f), VilleMat.Galvanized);
            }
        }

        // Pointe de diamant : la tôle est poussée de quelques millimètres vers son milieu pour ne pas vibrer.
        void Creased(Vector3 p, Vector3 q, Vector3 r, Vector3 s, Vector3 n)
        {
            var c = ((p + q + r + s) / 4f) + (n * 0.011f);
            Vector3[] ring = [p, q, r, s];
            var u = (q - p).Length();
            var v = (s - p).Length();
            Vector2[] uv = [new(0f, 0f), new(u, 0f), new(u, v), new(0f, v)];
            for (var k = 0; k < 4; k++)
            {
                var a = ring[k];
                var d = ring[(k + 1) % 4];
                var m = Vector3.Normalize(Vector3.Cross(d - a, c - a));
                b.Triangle(a, d, c, Vector3.Dot(m, n) < 0f ? -m : m, VilleMat.Own, uv[k], uv[(k + 1) % 4], new(u / 2f, v / 2f));
            }
        }
    }

    /// <summary>
    /// Coffret de rue ou de compteur : caisse aux arêtes rondes, toit qui déborde, porte en creux, serrure, fourreaux qui en sortent par le bas.
    /// Origine : milieu du bas, contre le mur. Métal peint (Trim).
    /// </summary>
    public static void Cabinet(VilleMeshBuilder b, float w, float h, float d, bool near)
    {
        var hw = w / 2f;
        if (!near)
        {
            b.Box(new(-hw, 0f, 0f), new(hw, h, d), VilleMat.Trim, BoxOmit.Back);
            return;
        }

        b.RoundedBox(new(-hw, 0f, 0f), new(hw, h, d), 0.012f, 2, VilleMat.Trim);
        Slab(b, new(-hw - 0.012f, h - 0.004f, 0f), Vector3.UnitX * (w + 0.024f), new Vector3(0f, -0.02f, d + 0.03f), new Vector3(0f, 0.014f, 0f), VilleMat.Trim);

        // Porte : une fente noire tout autour, deux charnières, la serrure et une étiquette passée.
        const float seam = 0.0035f;
        var (x0, x1, y0, y1) = (-hw + 0.03f, hw - 0.03f, 0.035f, h - 0.045f);
        var z = d + 0.0006f;
        b.Quad(new(x0, y0, z), new(x1, y0, z), new(x1, y0 + seam, z), new(x0, y0 + seam, z), Vector3.UnitZ, VilleMat.Void);
        b.Quad(new(x0, y1 - seam, z), new(x1, y1 - seam, z), new(x1, y1, z), new(x0, y1, z), Vector3.UnitZ, VilleMat.Void);
        b.Quad(new(x0, y0, z), new(x0 + seam, y0, z), new(x0 + seam, y1, z), new(x0, y1, z), Vector3.UnitZ, VilleMat.Void);
        b.Quad(new(x1 - seam, y0, z), new(x1, y0, z), new(x1, y1, z), new(x1 - seam, y1, z), Vector3.UnitZ, VilleMat.Void);
        foreach (var f in new[] { 0.2f, 0.78f })
        {
            b.Tube(new(x0 - 0.004f, (h * f) - 0.03f, d + 0.004f), new(x0 - 0.004f, (h * f) + 0.03f, d + 0.004f), 0.007f, 0.007f, 6, VilleMat.Galvanized, caps: true);
        }

        b.Tube(new(x1 - 0.045f, h * 0.52f, d), new(x1 - 0.045f, h * 0.52f, d + 0.012f), 0.013f, 0.012f, 8, VilleMat.Galvanized, caps: true);
        b.Box(new(x0 + 0.05f, h * 0.7f, d), new(x0 + 0.05f + (w * 0.28f), (h * 0.7f) + 0.05f, d + 0.0015f), VilleMat.Plastic, BoxOmit.Back);
    }

    /// <summary>Hublot de service : socle de fonte, cage de fil, visière, et sa gaine qui monte. Le verre est à part (<see cref="LampGlass"/>).</summary>
    public static void LampBody(VilleMeshBuilder b, bool near)
    {
        if (!near)
        {
            b.Box(new(-0.08f, -0.1f, 0f), new(0.08f, 0.1f, 0.06f), VilleMat.Iron, BoxOmit.Back);
            return;
        }

        b.RoundedBox(new(-0.085f, -0.11f, 0f), new(0.085f, 0.11f, 0.06f), 0.02f, 2, VilleMat.Iron);
        foreach (var x in new[] { -0.034f, 0.034f })
        {
            b.Tube(new(x, -0.102f, 0.05f), new(x, -0.095f, 0.18f), 0.0045f, 0.0045f, 5, VilleMat.Iron);
            b.Tube(new(x, -0.095f, 0.18f), new(x, 0.095f, 0.18f), 0.0045f, 0.0045f, 5, VilleMat.Iron);
            b.Tube(new(x, 0.095f, 0.18f), new(x, 0.102f, 0.05f), 0.0045f, 0.0045f, 5, VilleMat.Iron);
        }

        foreach (var y in new[] { -0.045f, 0.045f })
        {
            b.Tube(new(-0.078f, y, 0.05f), new(-0.07f, y, 0.178f), 0.0045f, 0.0045f, 5, VilleMat.Iron);
            b.Tube(new(-0.07f, y, 0.178f), new(0.07f, y, 0.178f), 0.0045f, 0.0045f, 5, VilleMat.Iron);
            b.Tube(new(0.07f, y, 0.178f), new(0.078f, y, 0.05f), 0.0045f, 0.0045f, 5, VilleMat.Iron);
        }

        Slab(b, new(-0.11f, 0.125f, 0f), Vector3.UnitX * 0.22f, new Vector3(0f, -0.022f, 0.2f), new Vector3(0f, 0.004f, 0f), VilleMat.Iron);
        b.Tube(new(0f, 0.11f, 0.02f), new(0.01f, 1.1f, 0.016f), 0.01f, 0.01f, 6, VilleMat.Galvanized);
    }

    /// <summary>Verre bombé d'un hublot de service, allumé.</summary>
    public static void LampGlass(VilleMeshBuilder b, bool near)
    {
        if (near)
        {
            b.RoundedBox(new(-0.062f, -0.085f, 0.03f), new(0.062f, 0.085f, 0.165f), 0.05f, 3, VilleMat.Own);
        }
        else
        {
            b.Box(new(-0.06f, -0.075f, 0.06f), new(0.06f, 0.075f, 0.16f), VilleMat.Own, BoxOmit.Back);
        }
    }

    /// <summary>
    /// Petite fenêtre de service : cadre de fer (Trim), vitre dormante, vantail du haut qui bascule vers dehors et laisse sortir la buée. Le verre
    /// est dans la matière de l'instance. Origine : milieu de la baie, au plan du verre.
    /// </summary>
    public static void SmallWindow(VilleMeshBuilder b, float w, float h, bool open, bool near)
    {
        var hw = w / 2f;
        var hh = h / 2f;
        const float t = 0.032f;
        const float d = 0.03f;
        var split = hh - (h * 0.36f);
        b.Box(new(-hw, -hh, -0.012f), new(hw, -hh + t, d), VilleMat.Trim, BoxOmit.Back);
        b.Box(new(-hw, hh - t, -0.012f), new(hw, hh, d), VilleMat.Trim, BoxOmit.Back);
        b.Box(new(-hw, -hh, -0.012f), new(-hw + t, hh, d), VilleMat.Trim, BoxOmit.Back);
        b.Box(new(hw - t, -hh, -0.012f), new(hw, hh, d), VilleMat.Trim, BoxOmit.Back);
        b.Box(new(-hw + t, split - 0.016f, -0.012f), new(hw - t, split + 0.016f, d), VilleMat.Trim, BoxOmit.Back);
        b.Quad(new(-hw, -hh, 0f), new(hw, -hh, 0f), new(hw, split, 0f), new(-hw, split, 0f), Vector3.UnitZ, VilleMat.Own, default, new(w, split + hh));
        if (!open || !near)
        {
            b.Quad(new(-hw, split, 0f), new(hw, split, 0f), new(hw, hh, 0f), new(-hw, hh, 0f), Vector3.UnitZ, VilleMat.Own, new(0f, split + hh), new(w, h));
            return;
        }

        // Le vantail pend en avant, tenu en bas ; derrière lui, l'ouverture est claire.
        b.Quad(new(-hw, split, -0.05f), new(hw, split, -0.05f), new(hw, hh, -0.05f), new(-hw, hh, -0.05f), Vector3.UnitZ, VilleMat.Own, new(0f, split + hh), new(w, h));
        var foot = new Vector3(-hw + t + 0.006f, split + 0.018f, 0.012f);
        var rise = new Vector3(0f, hh - split - t - 0.03f, 0.1f);
        var out2 = Vector3.Normalize(Vector3.Cross(Vector3.UnitX, rise));
        var width = Vector3.UnitX * (w - (2f * t) - 0.012f);
        Slab(b, foot, width, rise * 0.13f, out2 * 0.022f, VilleMat.Trim);
        Slab(b, foot + (rise * 0.87f), width, rise * 0.13f, out2 * 0.022f, VilleMat.Trim);
        Slab(b, foot, Vector3.UnitX * 0.026f, rise, out2 * 0.022f, VilleMat.Trim);
        Slab(b, foot + width - (Vector3.UnitX * 0.026f), Vector3.UnitX * 0.026f, rise, out2 * 0.022f, VilleMat.Trim);
        var glass = foot + (out2 * 0.01f);
        b.Quad(glass, glass + width, glass + width + rise, glass + rise, out2, VilleMat.Own, new(0f, split + hh), new(w, h));
    }

    /// <summary>
    /// Appui de ciment d'une petite fenêtre : large de <paramref name="w"/> au nu du mur, il y entre de <paramref name="back"/> et en sort de 5 cm.
    /// Ses bouts sont taillés en long biais, tournés vers le mur d'en face bien plus que vers l'entrée de la ruelle : les lampes, qui
    /// effleurent un bout droit, les éclairent. Origine : milieu du dessus, au nu du mur.
    /// </summary>
    public static void Sill(VilleMeshBuilder b, float w, float h, float back)
    {
        const float reach = 0.05f;
        var wide = w / 2f;
        var nose = wide - (2.5f * reach);
        Vector2[] outline = [new(-wide, -back), new(-wide, 0f), new(-nose, reach), new(nose, reach), new(wide, 0f), new(wide, -back)];
        Folded(b, new(0f, -h, 0f), Vector3.UnitY * h, Vector3.UnitX, Vector3.UnitZ, outline, VilleMat.Stone);
        foreach (var (y, n) in new[] { (0f, Vector3.UnitY), (-h, -Vector3.UnitY) })
        {
            b.Quad(new(-wide, y, 0f), new(wide, y, 0f), new(wide, y, -back), new(-wide, y, -back), n, VilleMat.Stone, default, new(w, back));
            b.Quad(new(-nose, y, reach), new(nose, y, reach), new(wide, y, 0f), new(-wide, y, 0f), n, VilleMat.Stone, default, new(w, reach));
        }
    }

    /// <summary>Hauteur des yeux d'un hublot de porte, et son rayon (m).</summary>
    public const float PortholeHeight = 1.52f;

    public const float PortholeRadius = 0.15f;

    /// <summary>
    /// Porte de service en tôle, au fond de son tableau : huisserie de fer, vantail embouti (Trim), grille d'aération, plaque de pied, tirant,
    /// charnières. <paramref name="porthole"/> : un hublot à hauteur des yeux, sans grille ; <paramref name="transom"/> : hauteur d'imposte au
    /// dessus du vantail. Leurs verres sont d'autres pièces : ils ont leur lumière. Origine : milieu du bas, au nu du mur.
    /// </summary>
    public static void ServiceDoor(VilleMeshBuilder b, float w, float h, float depth, bool porthole, float transom, bool near)
    {
        var hw = w / 2f;
        const float jamb = 0.055f;
        var leaf = -depth;
        b.Box(new(-hw, 0f, leaf - 0.03f), new(-hw + jamb, h, 0.012f), VilleMat.Iron);
        b.Box(new(hw - jamb, 0f, leaf - 0.03f), new(hw, h, 0.012f), VilleMat.Iron);
        b.Box(new(-hw, h - jamb, leaf - 0.03f), new(hw, h, 0.012f), VilleMat.Iron);
        b.Box(new(-hw, 0f, leaf - 0.03f), new(hw, 0.035f, 0.05f), VilleMat.Stone);
        if (transom > 0f)
        {
            h -= transom;
            b.Box(new(-hw + jamb, h - jamb, leaf - 0.03f), new(hw - jamb, h, leaf + 0.05f), VilleMat.Iron);
        }

        var x0 = -hw + jamb + 0.004f;
        var x1 = hw - jamb - 0.004f;
        const float y0 = 0.045f;
        var y1 = h - jamb - 0.004f;
        if (!near)
        {
            b.Quad(new(x0, y0, leaf), new(x1, y0, leaf), new(x1, y1, leaf), new(x0, y1, leaf), Vector3.UnitZ, VilleMat.Trim, default, new(x1 - x0, y1 - y0));
            return;
        }

        // Vantail : deux caissons emboutis dans la même tôle.
        var split = porthole ? 1.05f : 1.0f;
        Panel(x0, x1, y0, split, leaf);
        Panel(x0, x1, split, y1, leaf);

        if (porthole)
        {
            var c = new Vector3(0f, PortholeHeight, leaf + 0.012f);
            for (var k = 0; k < 24; k++)
            {
                var a0 = MathF.Tau * k / 24f;
                var a1 = MathF.Tau * (k + 1) / 24f;
                var p = c + new Vector3(MathF.Cos(a0) * (PortholeRadius + 0.012f), MathF.Sin(a0) * (PortholeRadius + 0.012f), 0.004f);
                var q = c + new Vector3(MathF.Cos(a1) * (PortholeRadius + 0.012f), MathF.Sin(a1) * (PortholeRadius + 0.012f), 0.004f);
                b.Tube(p, q, 0.016f, 0.016f, 6, VilleMat.Galvanized);
            }
        }
        else
        {
            // Aération : la grille et son cadre.
            b.Box(new(-0.24f, 0.28f, leaf), new(0.24f, 0.56f, leaf + 0.016f), VilleMat.Trim, BoxOmit.Back);
            b.Quad(new(-0.22f, 0.3f, leaf + 0.017f), new(0.22f, 0.3f, leaf + 0.017f), new(0.22f, 0.54f, leaf + 0.017f), new(-0.22f, 0.54f, leaf + 0.017f), Vector3.UnitZ, VilleMat.Louvre, default, new(0.44f, 0.24f));
        }

        b.Box(new(x0 + 0.01f, y0 + 0.01f, leaf), new(x1 - 0.01f, 0.21f, leaf + 0.003f), VilleMat.Galvanized, BoxOmit.Back);
        b.Tube(new(x1 - 0.09f, 0.93f, leaf + 0.055f), new(x1 - 0.09f, 1.25f, leaf + 0.055f), 0.011f, 0.011f, 8, VilleMat.Galvanized, caps: true);
        foreach (var y in new[] { 0.96f, 1.22f })
        {
            b.Tube(new(x1 - 0.09f, y, leaf), new(x1 - 0.09f, y, leaf + 0.055f), 0.008f, 0.008f, 6, VilleMat.Galvanized);
        }

        b.Tube(new(x1 - 0.09f, 0.8f, leaf), new(x1 - 0.09f, 0.8f, leaf + 0.014f), 0.018f, 0.016f, 10, VilleMat.Galvanized, caps: true);
        foreach (var f in new[] { 0.12f, 0.5f, 0.88f })
        {
            b.Tube(new(x0 - 0.002f, (h * f) - 0.05f, leaf + 0.012f), new(x0 - 0.002f, (h * f) + 0.05f, leaf + 0.012f), 0.01f, 0.01f, 7, VilleMat.Iron, caps: true);
        }

        // Ferme-porte, bras plié.
        b.Box(new(x0 + 0.05f, y1 - 0.09f, leaf), new(x0 + 0.27f, y1 - 0.03f, leaf + 0.05f), VilleMat.Galvanized, BoxOmit.Back);
        b.Bar(new(x0 + 0.2f, y1 - 0.02f, leaf + 0.03f), new(x0 + 0.42f, h - jamb, leaf + 0.08f), 0.006f, VilleMat.Galvanized);

        void Panel(float ax, float bx, float ay, float by, float z)
        {
            const float rail = 0.075f;
            const float slope = 0.016f;
            const float deep = 0.009f;
            var (cx, dx, cy, dy) = (ax + rail, bx - rail, ay + rail, by - rail);
            b.Quad(new(ax, ay, z), new(bx, ay, z), new(bx, cy, z), new(ax, cy, z), Vector3.UnitZ, VilleMat.Trim, new(0f, ay), new(bx - ax, cy));
            b.Quad(new(ax, dy, z), new(bx, dy, z), new(bx, by, z), new(ax, by, z), Vector3.UnitZ, VilleMat.Trim, new(0f, dy), new(bx - ax, by));
            b.Quad(new(ax, cy, z), new(cx, cy, z), new(cx, dy, z), new(ax, dy, z), Vector3.UnitZ, VilleMat.Trim, new(0f, cy), new(rail, dy));
            b.Quad(new(dx, cy, z), new(bx, cy, z), new(bx, dy, z), new(dx, dy, z), Vector3.UnitZ, VilleMat.Trim, new(dx - ax, cy), new(bx - ax, dy));
            var n = Vector3.Normalize(new Vector3(0f, deep, slope));
            b.Quad(new(cx, cy, z), new(dx, cy, z), new(dx - slope, cy + slope, z - deep), new(cx + slope, cy + slope, z - deep), n, VilleMat.Trim, new(0.3f, cy), new(0.31f, cy + 0.01f));
            b.Quad(new(cx + slope, dy - slope, z - deep), new(dx - slope, dy - slope, z - deep), new(dx, dy, z), new(cx, dy, z), n with { Y = -n.Y }, VilleMat.Trim, new(0.3f, dy), new(0.31f, dy + 0.01f));
            var m = Vector3.Normalize(new Vector3(deep, 0f, slope));
            b.Quad(new(cx, cy, z), new(cx + slope, cy + slope, z - deep), new(cx + slope, dy - slope, z - deep), new(cx, dy, z), m, VilleMat.Trim, new(0.3f, cy), new(0.31f, dy));
            b.Quad(new(dx - slope, cy + slope, z - deep), new(dx, cy, z), new(dx, dy, z), new(dx - slope, dy - slope, z - deep), m with { X = -m.X }, VilleMat.Trim, new(0.3f, cy), new(0.31f, dy));
            b.Quad(new(cx + slope, cy + slope, z - deep), new(dx - slope, cy + slope, z - deep), new(dx - slope, dy - slope, z - deep), new(cx + slope, dy - slope, z - deep), Vector3.UnitZ, VilleMat.Trim, new(rail, cy), new(dx - ax, dy));
        }
    }

    /// <summary>Auvent de tôle ondulée sur deux consoles, un bord relevé. Origine : milieu, contre le mur, au plus haut. La tôle est à l'instance.</summary>
    public static void Canopy(VilleMeshBuilder b, float w, float reach, bool near)
    {
        var hw = w / 2f;
        var down = new Vector3(0f, -0.17f, reach);
        var up = Vector3.Normalize(Vector3.Cross(down, Vector3.UnitX));
        if (!near)
        {
            Slab(b, new(-hw, 0f, 0.01f), Vector3.UnitX * w, down, up * 0.02f, VilleMat.Own);
            return;
        }

        const float period = 0.076f;
        const int facets = 6;
        var profile = new List<Vector2>();
        var count = (int)MathF.Round(w / period * facets);
        for (var k = 0; k <= count; k++)
        {
            var x = -hw + (w * k / count);

            // Le coin droit a pris une échelle : il remonte.
            var bent = 0.05f * MathF.Pow(Math.Clamp((x - (hw * 0.55f)) / (hw * 0.45f), 0f, 1f), 2f);
            profile.Add(new Vector2(x, (0.009f * MathF.Sin(MathF.Tau * x / period)) + bent));
        }

        Folded(b, new(0f, 0f, 0.01f), down, Vector3.UnitX, up, profile, VilleMat.Own);
        Folded(b, new Vector3(0f, 0f, 0.01f) - (up * 0.0012f), down, Vector3.UnitX, -up, [.. profile.Select(p => p with { Y = -p.Y })], VilleMat.Own);
        foreach (var x in new[] { -hw + 0.12f, hw - 0.12f })
        {
            b.Box(new(x - 0.015f, -0.42f, 0f), new(x + 0.015f, -0.02f, 0.03f), VilleMat.Iron);
            b.Bar(new(x, -0.03f, 0.02f), new Vector3(x, -0.03f, 0.02f) + (down * 0.92f), 0.012f, VilleMat.Iron);
            b.Bar(new(x, -0.4f, 0.02f), new Vector3(x, -0.03f, 0.02f) + (down * 0.8f), 0.01f, VilleMat.Iron);
        }

        b.Box(new(-hw + 0.04f, -0.2f, reach * 0.9f), new(hw - 0.04f, -0.175f, (reach * 0.9f) + 0.03f), VilleMat.Iron);
    }

    /// <summary>Barreaux scellés devant une petite fenêtre. Origine : milieu de la baie, au nu du mur.</summary>
    public static void Bars(VilleMeshBuilder b, float w, float h, bool near)
    {
        var hw = (w / 2f) + 0.05f;
        var hh = (h / 2f) + 0.04f;
        var count = Math.Max(2, (int)MathF.Round(w / (near ? 0.115f : 0.23f)));
        for (var k = 0; k <= count; k++)
        {
            var x = -hw + 0.03f + (((2f * hw) - 0.06f) * k / count);

            // Un barreau a été forcé, il n'est plus droit.
            var lean = k == 2 ? 0.035f : 0f;
            b.Tube(new(x, -hh, 0.05f), new(x + lean, 0f, 0.055f), 0.0075f, 0.0075f, near ? 6 : 3, VilleMat.Iron);
            b.Tube(new(x + lean, 0f, 0.055f), new(x, hh, 0.05f), 0.0075f, 0.0075f, near ? 6 : 3, VilleMat.Iron);
        }

        foreach (var y in new[] { -hh + 0.03f, hh - 0.03f })
        {
            b.Box(new(-hw, y - 0.015f, 0.044f), new(hw, y + 0.015f, 0.05f), VilleMat.Iron);
            foreach (var side in new[] { -1f, 1f })
            {
                b.Box(new((side * hw) - 0.012f, y - 0.012f, -0.02f), new((side * hw) + 0.012f, y + 0.012f, 0.05f), VilleMat.Iron, BoxOmit.Back);
            }
        }
    }

    /// <summary>Bouche d'aération : un cadre et des lames fixes. Origine : milieu, au nu du mur. Métal peint (Color).</summary>
    public static void Vent(VilleMeshBuilder b, float w, float h, bool near)
    {
        var hw = w / 2f;
        var hh = h / 2f;
        if (near)
        {
            b.Box(new(-hw, -hh, 0f), new(hw, -hh + 0.022f, 0.026f), VilleMat.Trim);
            b.Box(new(-hw, hh - 0.022f, 0f), new(hw, hh, 0.026f), VilleMat.Trim);
            b.Box(new(-hw, -hh, 0f), new(-hw + 0.022f, hh, 0.026f), VilleMat.Trim);
            b.Box(new(hw - 0.022f, -hh, 0f), new(hw, hh, 0.026f), VilleMat.Trim);
        }

        b.Quad(new(-hw, -hh, 0.012f), new(hw, -hh, 0.012f), new(hw, hh, 0.012f), new(-hw, hh, 0.012f), Vector3.UnitZ, VilleMat.Louvre, default, new(w, h));
    }

    /// <summary>Ventilateur d'extraction dans son caisson : grille, pales arrêtées, volet noir derrière. Origine : milieu, contre le mur.</summary>
    public static void Fan(VilleMeshBuilder b, bool near)
    {
        const float half = 0.3f;
        const float d = 0.2f;
        const float r = 0.235f;
        if (!near)
        {
            b.Box(new(-half, -half, 0f), new(half, half, d), VilleMat.Trim, BoxOmit.Back);
            b.Disc(new(0f, 0f, d + 0.025f), Vector3.UnitZ, r, 12, VilleMat.Void);
            return;
        }

        b.Box(new(-half, -half, 0f), new(half, half, d), VilleMat.Trim, BoxOmit.Back | BoxOmit.Front);
        const int sides = 24;
        for (var k = 0; k < sides; k++)
        {
            var a0 = MathF.Tau * k / sides;
            var a1 = MathF.Tau * (k + 1) / sides;
            var i0 = new Vector3(MathF.Cos(a0) * r, MathF.Sin(a0) * r, d);
            var i1 = new Vector3(MathF.Cos(a1) * r, MathF.Sin(a1) * r, d);
            b.Quad(i0, i1, Out(i1), Out(i0), Vector3.UnitZ, VilleMat.Trim, new(0.3f, 0.3f), new(0.31f, 0.31f));
            var inward = -Vector3.Normalize(new Vector3(i0.X + i1.X, i0.Y + i1.Y, 0f));
            b.Quad(i0, i1, i1 with { Z = 0.03f }, i0 with { Z = 0.03f }, inward, VilleMat.Trim, new(0.3f, 0.3f), new(0.31f, 0.31f));
        }

        b.Disc(new(0f, 0f, 0.03f), Vector3.UnitZ, r, 16, VilleMat.Void);
        for (var k = 0; k < 5; k++)
        {
            var a = (MathF.Tau * k / 5f) + 0.35f;
            var along = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
            var across = new Vector3(-along.Y, along.X, 0f);
            var tilt = (across * 0.11f) + new Vector3(0f, 0f, 0.055f);
            var root = (along * 0.05f) + new Vector3(0f, 0f, 0.07f) - (tilt * 0.5f);
            Slab(b, root, along * 0.17f, tilt, Vector3.Normalize(Vector3.Cross(along, tilt)) * 0.003f, VilleMat.Galvanized);
        }

        b.Tube(new(0f, 0f, 0.05f), new(0f, 0f, 0.13f), 0.05f, 0.045f, 12, VilleMat.Iron, caps: true);
        foreach (var ring in new[] { 0.07f, 0.115f, 0.16f, 0.205f })
        {
            b.Ring(new(0f, 0f, d + 0.006f), Vector3.UnitZ, ring, 0.0028f, 20, VilleMat.Galvanized);
        }

        b.Box(new(-r, -0.004f, d), new(r, 0.004f, d + 0.008f), VilleMat.Galvanized, BoxOmit.Back);
        b.Box(new(-0.004f, -r, d), new(0.004f, r, d + 0.008f), VilleMat.Galvanized, BoxOmit.Back);

        static Vector3 Out(Vector3 p)
        {
            // Du rond de l'ouverture au carré du caisson.
            var m = MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Y));
            return new(p.X * half / m, p.Y * half / m, p.Z);
        }
    }

    /// <summary>
    /// Groupe extérieur de climatisation sur ses équerres : caisse de tôle peinte (Trim) aux arêtes rondes, couvercle qui déborde, bouche ronde et
    /// sa grille, trappe de côté, tuyaux gainés et leur goutte-à-goutte. Origine : milieu du bas, contre le mur ; la caisse en est à
    /// <paramref name="gap"/>. Color : ventilateur et équerres.
    /// </summary>
    public static void AirUnit(VilleMeshBuilder b, float w, float h, float d, float gap, bool near)
    {
        var hw = w / 2f;
        var front = gap + d;
        if (!near)
        {
            b.Box(new(-hw, 0f, gap), new(hw, h, front), VilleMat.Trim, BoxOmit.Back);
            b.Disc(new(-hw * 0.2f, h * 0.5f, front + 0.025f), Vector3.UnitZ, h * 0.4f, 10, VilleMat.Void);
            foreach (var x in new[] { -hw * 0.72f, hw * 0.72f })
            {
                b.Box(new(x - 0.015f, -0.03f, 0f), new(x + 0.015f, 0f, front), VilleMat.Iron, BoxOmit.Back);
            }

            return;
        }

        b.RoundedBox(new(-hw, 0f, gap), new(hw, h, front), 0.016f, 2, VilleMat.Trim);
        Slab(b, new(-hw - 0.006f, h - 0.03f, gap - 0.004f), Vector3.UnitX * (w + 0.012f), new Vector3(0f, 0f, d + 0.012f), new Vector3(0f, 0.034f, 0f), VilleMat.Trim);

        // La bouche : un bourrelet embouti, le noir derrière, cinq pales arrêtées, puis la grille.
        var r = h * 0.4f;
        var c = new Vector3(-hw * 0.2f, h * 0.49f, front);
        const int sides = 26;
        b.Disc(c + new Vector3(0f, 0f, 0.0012f), Vector3.UnitZ, r, sides, VilleMat.Void);
        for (var k = 0; k < 5; k++)
        {
            var a = (MathF.Tau * k / 5f) + 0.2f;
            var along = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
            var across = new Vector3(-along.Y, along.X, 0f);
            var root = c + (along * r * 0.2f) - (across * r * 0.13f) + new Vector3(0f, 0f, 0.0024f);
            b.Quad(root, root + (along * r * 0.74f) - (across * r * 0.12f), root + (along * r * 0.74f) + (across * r * 0.3f), root + (across * r * 0.24f), Vector3.UnitZ, VilleMat.Plastic);
        }

        for (var k = 0; k < sides; k++)
        {
            var a0 = MathF.Tau * k / sides;
            var a1 = MathF.Tau * (k + 1) / sides;
            b.Tube(c + new Vector3(MathF.Cos(a0) * r, MathF.Sin(a0) * r, 0f), c + new Vector3(MathF.Cos(a1) * r, MathF.Sin(a1) * r, 0f), 0.013f, 0.013f, 6, VilleMat.Trim);
        }

        foreach (var f in new[] { 0.26f, 0.44f, 0.62f, 0.8f })
        {
            b.Ring(c + new Vector3(0f, 0f, 0.014f), Vector3.UnitZ, r * f, 0.0026f, 20, VilleMat.Galvanized);
        }

        for (var k = 0; k < 4; k++)
        {
            var a = MathF.PI * k / 4f;
            var along = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f) * r;
            b.Bar(c - along + new Vector3(0f, 0f, 0.012f), c + along + new Vector3(0f, 0f, 0.012f), 0.002f, VilleMat.Galvanized);
        }

        b.Tube(c + new Vector3(0f, 0f, 0.002f), c + new Vector3(0f, 0f, 0.018f), 0.042f, 0.036f, 12, VilleMat.Trim, caps: true);

        // Trappe du compresseur : sa fente, sa poignée creuse, une étiquette passée.
        var seam = hw * 0.52f;
        b.Box(new(seam, 0.02f, front), new(seam + 0.003f, h - 0.035f, front + 0.0012f), VilleMat.Void, BoxOmit.Back);
        b.Box(new(seam + 0.05f, h * 0.52f, front), new(hw - 0.05f, (h * 0.52f) + 0.035f, front + 0.0014f), VilleMat.Void, BoxOmit.Back);
        b.Box(new(seam + 0.04f, h * 0.16f, front), new(hw - 0.05f, h * 0.3f, front + 0.0012f), VilleMat.Galvanized, BoxOmit.Back);

        // Équerres : plats au mur, bras sous la caisse, jambes de force ; plots de caoutchouc.
        foreach (var x in new[] { -hw * 0.72f, hw * 0.72f })
        {
            b.Box(new(x - 0.018f, -0.42f, -0.06f), new(x + 0.018f, 0f, 0.006f), VilleMat.Iron, BoxOmit.Back);
            b.Box(new(x - 0.018f, -0.045f, 0f), new(x + 0.018f, -0.012f, front + 0.02f), VilleMat.Iron, BoxOmit.Back);
            b.Bar(new(x, -0.4f, 0.004f), new(x, -0.04f, front - 0.06f), 0.011f, VilleMat.Iron);
            b.Box(new(x - 0.03f, -0.012f, gap + 0.03f), new(x + 0.03f, 0f, gap + 0.09f), VilleMat.Void);
            b.Box(new(x - 0.03f, -0.012f, front - 0.09f), new(x + 0.03f, 0f, front - 0.03f), VilleMat.Void);
        }

        // Les deux tuyaux gainés tournent vers le mur et y descendent, mal attachés ; l'eau du bac goutte par un petit tuyau.
        Run(b, 0.017f, 7, VilleMat.Plastic, new(hw - 0.004f, 0.2f, gap + 0.1f), new(hw + 0.05f, 0.19f, gap + 0.09f), new(hw + 0.075f, 0.1f, gap * 0.6f), new(hw + 0.07f, -0.3f, 0.03f), new(hw + 0.085f, -0.85f, 0.028f));
        Run(b, 0.011f, 6, VilleMat.Plastic, new(hw - 0.004f, 0.13f, gap + 0.12f), new(hw + 0.035f, 0.12f, gap + 0.11f), new(hw + 0.045f, 0.02f, gap * 0.6f), new(hw + 0.038f, -0.36f, 0.02f), new(hw + 0.055f, -0.85f, 0.02f));
        Run(b, 0.008f, 5, VilleMat.Plastic, new(-hw * 0.3f, 0f, gap + 0.12f), new(-hw * 0.3f, -0.05f, gap + 0.11f), new(-hw * 0.36f, -0.2f, 0.05f), new(-hw * 0.34f, -0.34f, 0.03f));
    }

    /// <summary>Une baie dans un pan de mur : bords (m, depuis le coin bas gauche du pan) et profondeur du tableau.</summary>
    internal readonly record struct Opening(float U0, float U1, float Y0, float Y1, float Depth);

    /// <summary>
    /// Pan de mur percé de ses baies ; matière de l'instance. Origine : coin bas gauche, au nu du mur. Les coordonnées ne disent que la distance aux
    /// vraies arêtes : entre deux morceaux du même pan, rien ne s'écorne. Les tableaux des baies sont à part (<see cref="WallReturns"/>).
    /// </summary>
    public static void WallPanel(VilleMeshBuilder b, float width, float height, IReadOnlyList<Opening> openings)
    {
        var levels = openings.SelectMany(o => new[] { o.Y0, o.Y1 }).Append(0f).Append(height).Where(y => y >= 0f && y <= height).Distinct().Order().ToArray();
        for (var k = 0; k + 1 < levels.Length; k++)
        {
            var (y0, y1) = (levels[k], levels[k + 1]);
            var from = 0f;
            var loose = false;
            foreach (var o in openings.Where(o => o.Y0 <= y0 && o.Y1 >= y1).OrderBy(o => o.U0))
            {
                Front(from, o.U0, y0, y1, loose, true);
                from = o.U1;
                loose = true;
            }

            Front(from, width, y0, y1, loose, false);
        }

        void Front(float a, float c, float y0, float y1, bool leftEdge, bool rightEdge)
        {
            if (c - a < 1e-4f)
            {
                return;
            }

            // Un morceau d'un mètre juste se lirait comme un bord en mètres (KitEdge) : ses deux arêtes voyagent alors un peu plus loin.
            var span = c - a;
            var stretch = MathF.Abs(span - 1f) < 0.01f ? 1.02f : 1f;
            var (u0, u1) = (leftEdge, rightEdge) switch
            {
                (true, true) => (0f, 1f / stretch),
                (true, false) => (0f, span),
                (false, true) => (span, 0f),
                _ => (0.5f, 0.5f),
            };
            b.Quad(new(a, y0, 0f), new(c, y0, 0f), new(c, y1, 0f), new(a, y1, 0f), Vector3.UnitZ, VilleMat.Own, new(u0, 0.5f), new(u1, 0.5f));
        }
    }

    /// <summary>
    /// Les tableaux des baies d'un pan, et ses deux bouts, en saillie de <paramref name="side"/>. Seuls à porter une ombre : un linteau, un décroché.
    /// La face du mur, elle, est derrière tout ce qui l'éclaire : la dessiner dans les vues d'ombre ne donnerait que des hachures.
    /// </summary>
    public static void WallReturns(VilleMeshBuilder b, float width, float height, float side, IReadOnlyList<Opening> openings)
    {
        foreach (var o in openings)
        {
            var d = -o.Depth;
            b.Quad(new(o.U0, o.Y0, 0f), new(o.U0, o.Y0, d), new(o.U0, o.Y1, d), new(o.U0, o.Y1, 0f), Vector3.UnitX, VilleMat.Own, new(0f, 0.5f), new(o.Depth, 0.5f));
            b.Quad(new(o.U1, o.Y0, 0f), new(o.U1, o.Y0, d), new(o.U1, o.Y1, d), new(o.U1, o.Y1, 0f), -Vector3.UnitX, VilleMat.Own, new(0f, 0.5f), new(o.Depth, 0.5f));
            b.Quad(new(o.U0, o.Y1, 0f), new(o.U1, o.Y1, 0f), new(o.U1, o.Y1, d), new(o.U0, o.Y1, d), -Vector3.UnitY, VilleMat.Own, new(0.5f, 0.5f), new(0.5f, 0.5f));
            if (o.Y0 > 0f)
            {
                b.Quad(new(o.U0, o.Y0, 0f), new(o.U1, o.Y0, 0f), new(o.U1, o.Y0, d), new(o.U0, o.Y0, d), Vector3.UnitY, VilleMat.Own, new(0.5f, 0.5f), new(0.5f, 0.5f));
            }
        }

        b.Quad(new(0f, 0f, -side), new(0f, 0f, 0f), new(0f, height, 0f), new(0f, height, -side), -Vector3.UnitX, VilleMat.Own, new(0.5f, 0.5f), new(0.5f, 0.5f));
        b.Quad(new(width, 0f, -side), new(width, 0f, 0f), new(width, height, 0f), new(width, height, -side), Vector3.UnitX, VilleMat.Own, new(0.5f, 0.5f), new(0.5f, 0.5f));
    }

    /// <summary>Palette de bois dressée contre un mur. Origine : milieu du pied, contre le mur ; elle penche.</summary>
    public static void Pallet(VilleMeshBuilder b, bool near)
    {
        const float w = 1.0f;
        const float h = 1.16f;
        var up = Vector3.Normalize(new Vector3(0f, h, -0.24f));
        var away = Vector3.Normalize(Vector3.Cross(Vector3.UnitX, up));
        var foot = new Vector3(-w / 2f, 0f, 0.28f);
        if (!near)
        {
            Slab(b, foot, Vector3.UnitX * w, up * h, away * 0.12f, VilleMat.Wood);
            return;
        }

        // Trois longerons debout, puis les planches de face ; une manque, une autre est fendue et pend.
        foreach (var x in new[] { 0f, 0.45f, 0.9f })
        {
            Slab(b, foot + (Vector3.UnitX * x), Vector3.UnitX * 0.1f, up * h, away * 0.085f, VilleMat.Wood);
        }

        for (var k = 0; k < 8; k++)
        {
            if (k == 5)
            {
                continue;
            }

            var y = 0.01f + (k * 0.148f);
            var tilt = k == 3 ? 0.055f : 0.004f * ((k % 3) - 1);
            var length = k == 3 ? 0.78f : w;
            Slab(b, foot + (up * y) + (away * 0.085f), (Vector3.UnitX * length) + (up * tilt), up * 0.098f, away * 0.018f, VilleMat.Wood);
        }

        foreach (var y in new[] { 0.02f, 0.53f, 1.04f })
        {
            Slab(b, foot + (up * y) - (away * 0.018f), Vector3.UnitX * w, up * 0.095f, away * 0.018f, VilleMat.Wood);
        }
    }

    /// <summary>Fût de bière : deux cercles de roulage, poignées au col. Origine : milieu du sol. Métal de l'instance (Trim).</summary>
    public static void Keg(VilleMeshBuilder b, bool near)
    {
        var sides = near ? 18 : 8;
        (float Y, float R)[] profile = near
            ? [(0f, 0.175f), (0.02f, 0.185f), (0.07f, 0.19f), (0.09f, 0.182f), (0.17f, 0.19f), (0.185f, 0.2f), (0.2f, 0.2f), (0.215f, 0.19f), (0.36f, 0.19f), (0.375f, 0.2f), (0.39f, 0.2f), (0.405f, 0.19f), (0.46f, 0.178f), (0.475f, 0.168f), (0.56f, 0.172f)]
            : [(0f, 0.185f), (0.56f, 0.185f)];
        for (var k = 0; k + 1 < profile.Length; k++)
        {
            b.Tube(new(0f, profile[k].Y, 0f), new(0f, profile[k + 1].Y, 0f), profile[k].R, profile[k + 1].R, sides, VilleMat.Trim);
        }

        var top = near ? 0.485f : 0.56f;
        b.Disc(new(0f, top, 0f), Vector3.UnitY, 0.17f, sides, VilleMat.Trim);
        if (near)
        {
            b.Ring(new(0f, 0.56f, 0f), Vector3.UnitY, 0.166f, 0.007f, sides, VilleMat.Trim);
            b.Tube(new(0f, top, 0f), new(0f, top + 0.03f, 0f), 0.035f, 0.03f, 10, VilleMat.Trim, caps: true);
        }
    }

    /// <summary>
    /// Collier de descente d'eau : deux demi-bagues, leurs vis, la patte au mur. Origine : l'axe du tuyau, à <paramref name="wall"/> du mur ;
    /// <paramref name="radius"/> : celui du tuyau.
    /// </summary>
    public static void Collar(VilleMeshBuilder b, float radius, float wall)
    {
        b.Tube(new(0f, -0.014f, 0f), new(0f, 0.014f, 0f), radius + 0.006f, radius + 0.006f, 10, VilleMat.Own, caps: true);
        foreach (var side in new[] { -1f, 1f })
        {
            b.Box(new((side * (radius + 0.013f)) - 0.009f, -0.012f, -0.009f), new((side * (radius + 0.013f)) + 0.009f, 0.012f, 0.009f), VilleMat.Own);
        }

        b.Box(new(-0.011f, -0.011f, -wall - 0.02f), new(0.011f, 0.011f, -radius), VilleMat.Own, BoxOmit.Back);
    }

    /// <summary>
    /// Pied d'une descente d'eau : le dauphin de fonte, plus gros que le tuyau, sa bague, puis le coude qui jette l'eau devant lui. Origine : l'axe
    /// du tuyau, au sol. Hauteur du dauphin : <paramref name="height"/>.
    /// </summary>
    public static void PipeFoot(VilleMeshBuilder b, float radius, float height, bool near)
    {
        var r = radius + 0.008f;
        var sides = near ? 12 : 5;
        b.Tube(new(0f, 0.16f, 0f), new(0f, height, 0f), r, r, sides, VilleMat.Iron);
        if (!near)
        {
            return;
        }

        b.Tube(new(0f, height - 0.06f, 0f), new(0f, height, 0f), r + 0.012f, r + 0.012f, sides, VilleMat.Iron, caps: true);
        b.Tube(new(0f, 0.2f, 0f), new(0f, 0.225f, 0f), r + 0.008f, r + 0.008f, sides, VilleMat.Iron, caps: true);
        var bend = new[] { new Vector3(0f, 0.17f, 0f), new Vector3(0f, 0.12f, 0.012f), new Vector3(0f, 0.086f, 0.045f), new Vector3(0f, 0.071f, 0.1f), new Vector3(0f, 0.065f, 0.15f) };
        for (var k = 0; k + 1 < bend.Length; k++)
        {
            b.Tube(bend[k], bend[k + 1], r, r, sides, VilleMat.Iron);
        }

        var spout = Vector3.Normalize(bend[^1] - bend[^2]);
        b.Disc(bend[^1] - (spout * 0.004f), spout, r - 0.006f, sides, VilleMat.Void);
    }

    /// <summary>Tuyau ou gaine le long d'une ligne brisée, avec un manchon à chaque coude.</summary>
    public static void Run(VilleMeshBuilder b, float radius, int sides, float mat, params Vector3[] points)
    {
        for (var k = 0; k + 1 < points.Length; k++)
        {
            b.Tube(points[k], points[k + 1], radius, radius, sides, mat);
            if (k > 0)
            {
                var d0 = Vector3.Normalize(points[k] - points[k - 1]) * radius * 1.7f;
                var d1 = Vector3.Normalize(points[k + 1] - points[k]) * radius * 1.7f;
                b.Tube(points[k] - d0, points[k], radius * 1.22f, radius * 1.22f, sides, mat);
                b.Tube(points[k], points[k] + d1, radius * 1.22f, radius * 1.22f, sides, mat);
            }
        }
    }

    /// <summary>Câble pendu entre deux points : une flèche de <paramref name="sag"/> au milieu.</summary>
    public static void Cable(VilleMeshBuilder b, Vector3 from, Vector3 to, float sag, float radius, int pieces, int sides, float mat)
    {
        var previous = from;
        for (var k = 1; k <= pieces; k++)
        {
            var t = k / (float)pieces;
            var next = Vector3.Lerp(from, to, t) - new Vector3(0f, sag * 4f * t * (1f - t), 0f);
            b.Tube(previous, next, radius, radius, sides, mat);
            previous = next;
        }
    }

    /// <summary>
    /// Caisson d'enseigne dont les deux faces regardent x : tôle peinte (Trim), lèvre autour de chaque face. Les faces, en retrait d'un centimètre,
    /// sont une autre pièce (<see cref="SignFaces"/>).
    /// </summary>
    public static void SignCase(VilleMeshBuilder b, Vector3 half, bool near)
    {
        var (t, h, w) = (half.X, half.Y, half.Z);
        b.Box(new(-t, h - 0.02f, -w), new(t, h, w), VilleMat.Trim);
        b.Box(new(-t, -h, -w), new(t, -h + 0.02f, w), VilleMat.Trim);
        b.Box(new(-t, -h, -w), new(t, h, -w + 0.02f), VilleMat.Trim);
        b.Box(new(-t, -h, w - 0.02f), new(t, h, w), VilleMat.Trim);
        if (!near)
        {
            return;
        }

        foreach (var side in new[] { -1f, 1f })
        {
            var x = side * (t - 0.004f);
            var x0 = MathF.Min(x, x - (side * 0.012f));
            var x1 = MathF.Max(x, x - (side * 0.012f));
            b.Box(new(x0, h - 0.034f, -w), new(x1, h - 0.018f, w), VilleMat.Trim);
            b.Box(new(x0, -h + 0.018f, -w), new(x1, -h + 0.034f, w), VilleMat.Trim);
            b.Box(new(x0, -h, -w + 0.018f), new(x1, h, -w + 0.034f), VilleMat.Trim);
            b.Box(new(x0, -h, w - 0.034f), new(x1, h, w - 0.018f), VilleMat.Trim);
        }
    }

    /// <summary>Ce que le caisson d'une enseigne recouvre de chaque bord de ses faces (m).</summary>
    public const float SignLip = 0.018f;

    /// <summary>Les deux faces lumineuses d'un caisson, tournées vers ±x : un texte se lit à l'endroit des deux côtés (coordonnées de 0 à 1).</summary>
    public static void SignFaces(VilleMeshBuilder b, Vector3 half)
    {
        var t = half.X - 0.012f;
        var (h, w) = (half.Y - SignLip, half.Z - SignLip);
        b.Quad(new(t, -h, w), new(t, -h, -w), new(t, h, -w), new(t, h, w), Vector3.UnitX, VilleMat.Own, default, Vector2.One);
        b.Quad(new(-t, -h, -w), new(-t, -h, w), new(-t, h, w), new(-t, h, -w), -Vector3.UnitX, VilleMat.Own, default, Vector2.One);
    }
}
