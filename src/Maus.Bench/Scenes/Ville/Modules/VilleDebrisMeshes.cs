using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Surface en triangles à points partagés, qu'on plie, froisse ou écrase avant de l'écrire dans un maillage. Un sommet du Kit ne porte que la
/// normale de sa facette : une surface lisse range la sienne dans les coordonnées (<see cref="Pack"/>), et DebrisSmooth la relit.
/// </summary>
internal sealed class DebrisSurface
{
    private readonly List<Vector3> _points = [];
    private readonly List<Vector2> _uv = [];
    private readonly List<(int A, int B, int C, float Mat)> _faces = [];

    public int Point(Vector3 p, Vector2 uv = default)
    {
        _points.Add(p);
        _uv.Add(uv);
        return _points.Count - 1;
    }

    /// <summary>Triangle, dans le sens direct vu de dehors.</summary>
    public void Face(int a, int b, int c, float mat) => _faces.Add((a, b, c, mat));

    /// <summary>Quadrilatère dans l'ordre du tour, coupé par sa plus courte diagonale : un pli ne fait pas de dents de scie.</summary>
    public void Quad(int a, int b, int c, int d, float mat)
    {
        if (Vector3.DistanceSquared(_points[a], _points[c]) <= Vector3.DistanceSquared(_points[b], _points[d]))
        {
            Face(a, b, c, mat);
            Face(a, c, d, mat);
        }
        else
        {
            Face(a, b, d, mat);
            Face(b, c, d, mat);
        }
    }

    /// <summary>
    /// Nappe de nu × nv mailles : u et v de 0 à 1, face visible du côté v × u. <paramref name="closed"/> : u fait le tour et se referme sur
    /// lui-même. Rend les numéros des points.
    /// </summary>
    public int[,] Grid(int nu, int nv, float mat, Func<float, float, (Vector3 P, Vector2 Uv)> at, bool closed = false)
    {
        var ids = new int[nu + 1, nv + 1];
        for (var i = 0; i <= nu; i++)
        {
            for (var j = 0; j <= nv; j++)
            {
                if (closed && i == nu)
                {
                    ids[i, j] = ids[0, j];
                    continue;
                }

                var (p, uv) = at(i / (float)nu, j / (float)nv);
                ids[i, j] = Point(p, uv);
            }
        }

        for (var i = 0; i < nu; i++)
        {
            for (var j = 0; j < nv; j++)
            {
                Quad(ids[i, j], ids[i, j + 1], ids[i + 1, j + 1], ids[i + 1, j], mat);
            }
        }

        return ids;
    }

    /// <summary>
    /// Feuille épaisse (carton, planche) : <paramref name="at"/> donne le dessous d'après la place sur la feuille, en mètres ; le dessus est à
    /// <paramref name="thickness"/>, du côté v × u. Coordonnées du motif : les mêmes, l'envers décalé de 10 ; tranche des bouts en
    /// <paramref name="ends"/>, tranche des côtés (u = 0 et u = largeur) en <paramref name="sides"/>.
    /// </summary>
    public void Sheet(Vector2 size, int nu, int nv, float thickness, float mat, float ends, float sides, Func<float, float, Vector3> at, Vector2 origin = default)
    {
        const float step = 0.002f;
        Vector3 Top(float u, float v)
        {
            var across = at(u + step, v) - at(u - step, v);
            var along = at(u, v + step) - at(u, v - step);
            return at(u, v) + (Vector3.Normalize(Vector3.Cross(along, across)) * thickness);
        }

        Grid(nu, nv, mat, (s, t) => (Top(s * size.X, t * size.Y), origin + new Vector2(s * size.X, t * size.Y)));
        Grid(nu, nv, mat, (s, t) => (at((1f - s) * size.X, t * size.Y), origin + new Vector2(10f + ((1f - s) * size.X), t * size.Y)));
        foreach (var far in new[] { false, true })
        {
            var v = far ? size.Y : 0f;
            Grid(nu, 1, ends, (s, t) =>
            {
                var u = (far ? 1f - s : s) * size.X;
                return (Vector3.Lerp(at(u, v), Top(u, v), t), new Vector2(u, t));
            });
            var w = far ? size.X : 0f;
            Grid(nv, 1, sides, (s, t) =>
            {
                var y = (far ? s : 1f - s) * size.Y;
                return (Vector3.Lerp(at(w, y), Top(w, y), t), new Vector2(y, t));
            });
        }
    }

    public void Move(Func<Vector3, Vector3> bend)
    {
        for (var i = 0; i < _points.Count; i++)
        {
            _points[i] = bend(_points[i]);
        }
    }

    /// <summary>Ajoute une copie d'une autre surface, déplacée.</summary>
    public void Append(DebrisSurface other, Vector3 offset)
    {
        var first = _points.Count;
        _points.AddRange(other._points.Select(p => p + offset));
        _uv.AddRange(other._uv);
        _faces.AddRange(other._faces.Select(f => (f.A + first, f.B + first, f.C + first, f.Mat)));
    }

    /// <summary>Hauteur du point le plus bas.</summary>
    public float Low => _points.Min(p => p.Y);

    /// <summary>Pose la pièce : son point le plus bas à y = 0. <paramref name="low"/> : à cette hauteur-là, celle de la forme de près.</summary>
    public void Settle(float? low = null)
    {
        var down = low ?? Low;
        Move(p => p with { Y = p.Y - down });
    }

    /// <summary>Facettes nettes, avec les coordonnées du motif : papier, carton, tôle pliée, gravats. <paramref name="back"/> : l'envers aussi.</summary>
    public void Facets(VilleMeshBuilder b, bool back = false)
    {
        foreach (var (i, j, k, mat) in _faces)
        {
            if (Normal(i, j, k) is not { } n)
            {
                continue;
            }

            b.Triangle(_points[i], _points[j], _points[k], n, mat, _uv[i], _uv[j], _uv[k]);
            if (back)
            {
                b.Triangle(_points[i], _points[j], _points[k], -n, mat, _uv[i], _uv[j], _uv[k]);
            }
        }
    }

    /// <summary>Normales lissées, sauf à travers un pli de plus de <paramref name="crease"/> degrés ; les coordonnées portent la normale.</summary>
    public void Smooth(VilleMeshBuilder b, float crease, bool back = false)
    {
        var limit = MathF.Cos(crease * MathF.PI / 180f);
        var normals = _faces.Select(f => Normal(f.A, f.B, f.C)).ToArray();
        var areas = _faces.Select(f => Vector3.Cross(_points[f.B] - _points[f.A], _points[f.C] - _points[f.A]).Length()).ToArray();
        var around = new List<int>[_points.Count];
        for (var i = 0; i < around.Length; i++)
        {
            around[i] = [];
        }

        for (var f = 0; f < _faces.Count; f++)
        {
            if (normals[f] is not null)
            {
                around[_faces[f].A].Add(f);
                around[_faces[f].B].Add(f);
                around[_faces[f].C].Add(f);
            }
        }

        for (var f = 0; f < _faces.Count; f++)
        {
            if (normals[f] is not { } n)
            {
                continue;
            }

            var (i, j, k, mat) = _faces[f];
            Vector3 Corner(int point)
            {
                var sum = Vector3.Zero;
                foreach (var g in around[point])
                {
                    if (normals[g] is { } other && Vector3.Dot(other, n) > limit)
                    {
                        sum += other * areas[g];
                    }
                }

                return Vector3.Normalize(sum);
            }

            var (ni, nj, nk) = (Corner(i), Corner(j), Corner(k));
            b.Triangle(_points[i], _points[j], _points[k], n, mat, Pack(ni, n), Pack(nj, n), Pack(nk, n));
            if (back)
            {
                b.Triangle(_points[i], _points[j], _points[k], -n, mat, Pack(-ni, -n), Pack(-nj, -n), Pack(-nk, -n));
            }
        }
    }

    /// <summary>
    /// Une normale dans deux coordonnées : la face du cube que regarde la facette (la même pour ses trois coins, donc l'interpolation reste
    /// juste), puis la normale projetée sur cette face. u = 16 × face + 8 + a, v = b. Relue par DebrisSmooth (ville_debris.hlsli).
    /// </summary>
    internal static Vector2 Pack(Vector3 normal, Vector3 facet)
    {
        var size = Vector3.Abs(facet);
        var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        var side = (axis == 0 ? facet.X : axis == 1 ? facet.Y : facet.Z) >= 0f ? 0 : 1;
        var (main, a, b) = axis switch
        {
            0 => (normal.X, normal.Y, normal.Z),
            1 => (normal.Y, normal.Z, normal.X),
            _ => (normal.Z, normal.X, normal.Y),
        };

        // Une normale qui passerait derrière sa face reste au bord.
        var depth = MathF.Max(side == 0 ? main : -main, 0.17f);
        return new Vector2((16f * ((2 * axis) + side)) + 8f + Math.Clamp(a / depth, -6f, 6f), Math.Clamp(b / depth, -6f, 6f));
    }

    private Vector3? Normal(int a, int b, int c)
    {
        var n = Vector3.Cross(_points[b] - _points[a], _points[c] - _points[a]);
        var length = n.Length();
        return length > 1e-10f ? n / length : null;
    }
}

/// <summary>
/// Formes des déchets et des débris, en mètres, posées sur y = 0, sans placement ni marque. Trois finesses (0 de près, 1 à mi-distance,
/// 2 au loin), tirées des mêmes nombres : une pièce ne change pas de forme quand la caméra s'approche.
/// </summary>
internal static class VilleDebrisMeshes
{
    private const float Tau = MathF.Tau;

    /// <summary>Hauteur d'une paroi entre deux rainures dans les coordonnées d'un carton : DebrisCard y casse le papier (v = 0 et v = 0,35).</summary>
    private const float BoxDepth = 0.35f;

    /// <summary>Le haut d'un sac couché, dans son repère : l'instance le ramène à la verticale. Le col part presque à l'horizontale.</summary>
    public static readonly Vector3 LyingUp = Vector3.Normalize(new Vector3(0.94f, 0.34f, 0f));

    /// <summary>
    /// Sac-poubelle plein et noué : son contenu pousse le film, le dessous s'étale, le haut se resserre en plis jusqu'au nœud, d'où retombent
    /// deux oreilles froissées. L'axe du nœud est l'axe y : les plis du shader en partent. <paramref name="lying"/> : couché, le haut vers
    /// <see cref="LyingUp"/>. <paramref name="mat"/> : film noir, ou sac de caisse noué, deux fois plus petit une fois posé.
    /// </summary>
    public static void TrashBag(VilleMeshBuilder b, int detail, int seed, bool lying = false, float mat = VilleDebrisMat.Film)
    {
        var random = new Random(seed);
        var around = Pick(detail, 40, 18, 9);
        var rows = Pick(detail, 12, 6, 3);
        var tent = Pick(detail, 5, 3, 1);
        const float middle = 0.165f;
        const float neckRadius = 0.023f;

        // Ce que le sac contient : un gros corps et six bosses, plutôt en bas.
        var items = new (Vector3 At, float Radius)[7];
        items[0] = (Vector3.Zero, 0.18f);
        for (var k = 1; k < items.Length; k++)
        {
            var a = (Tau * k / 6f) + (0.9f * random.NextSingle());
            var reach = 0.09f + (0.09f * random.NextSingle());
            items[k] = (new Vector3(MathF.Cos(a) * reach, (random.NextSingle() - 0.7f) * 0.18f, MathF.Sin(a) * reach), 0.09f + (0.07f * random.NextSingle()));
        }

        var lean = random.NextSingle() * Tau;
        var shift = new Vector3(MathF.Cos(lean), 0f, MathF.Sin(lean)) * (0.03f + (0.06f * random.NextSingle()));
        var tall = 0.9f + (0.2f * random.NextSingle());
        var p1 = random.NextSingle() * Tau;
        var p2 = random.NextSingle() * Tau;
        var droop = random.NextSingle() * Tau;
        var noise = (uint)random.Next();

        // Ce qui porte le sac : le sol, à une hauteur qui l'écrase de quelques centimètres.
        var up = lying ? LyingUp : Vector3.UnitY;
        var under = lying ? 0.15f : middle * tall;

        // Fronces du nœud : des plis serrés, irréguliers, 1 sur la bosse et 0 au creux.
        float Gather(float a) => (0.6f * MathF.Abs(MathF.Sin((a * 4.5f) + p1 + (0.8f * MathF.Sin((a * 2f) + p2))))) + (0.4f * MathF.Abs(MathF.Sin((a * 7.5f) + p2)));

        Vector3 Body(float a, float elevation)
        {
            var d = new Vector3(MathF.Cos(a) * MathF.Cos(elevation), MathF.Sin(elevation), MathF.Sin(a) * MathF.Cos(elevation));
            var sum = 0f;
            foreach (var (at, radius) in items)
            {
                var along = Vector3.Dot(d, at);
                var inside = (radius * radius) - at.LengthSquared() + (along * along);
                if (inside > 0f)
                {
                    sum += MathF.Pow(MathF.Max(0f, along + MathF.Sqrt(inside)), 9f);
                }
            }

            var reach = MathF.Pow(sum, 1f / 9f);
            var pull = Smooth(-0.35f, 1.05f, elevation);
            reach *= 1f - (0.19f * pull * pull * (1f - Gather(a)));
            reach += 0.03f * (Noise(d * 4.5f, noise) - 0.5f) * (1f + pull);
            var p = (d * reach) + new Vector3(0f, middle, 0f);
            p.Y *= tall;

            // Le dessous s'étale au lieu de percer le sol.
            var center = new Vector3(0f, middle * tall, 0f);
            var high = Vector3.Dot(p - center, up) + under;
            if (high < 0.05f)
            {
                var press = 0.05f - high;
                var flat = p - center - (up * (high - under));
                p = center + (flat * (1f + (1.1f * press))) + (up * ((0.05f * MathF.Exp(-press / 0.045f)) - under));
            }

            return lying ? p : p + (shift * (1f - Smooth(0f, 0.45f, p.Y)));
        }

        // Le col ploie d'un côté ; celui d'un sac couché retombe vers le sol.
        var bow = lying ? up * -0.1f : new Vector3(MathF.Cos(droop), 0f, MathF.Sin(droop)) * (0.012f + (0.045f * random.NextSingle()));
        var flop = 0.3f + (0.7f * random.NextSingle());

        const float low = -0.95f;
        const float high = 1.02f;
        var neck = (middle + 0.222f) * tall;
        var surface = new DebrisSurface();
        var total = rows + tent;

        // Neuf côtés ne passent pas tous par le dessous d'un sac couché : la première arête y descend.
        var first = lying && detail == 2 ? MathF.PI : 0f;
        var skin = surface.Grid(around, total, mat, (s, t) =>
        {
            var a = (s * Tau) + first;
            var row = t * total;
            if (row <= 0.001f)
            {
                // Le fond se referme sous le sac : à plat au sol, ou au bout s'il est couché.
                var bottom = Body(a, low);
                return (lying ? bottom : bottom with { Y = 0f }, default);
            }

            if (row <= rows + 0.001f)
            {
                return (Body(a, low + ((high - low) * row / rows)), default);
            }

            // Du corps au nœud : le film se tend comme une tente, plissé de plus en plus.
            var k = (row - rows) / tent;
            var from = Body(a, high);
            var radius = float.Lerp(new Vector2(from.X, from.Z).Length(), neckRadius, MathF.Pow(k, 0.9f)) * (1f - (0.36f * MathF.Sqrt(k) * (1f - Gather(a))));
            var angle = MathF.Atan2(from.Z, from.X);
            return (new Vector3(MathF.Cos(angle) * radius, float.Lerp(from.Y, neck, MathF.Pow(k, 1.3f)), MathF.Sin(angle) * radius) + (bow * k * k), default);
        }, closed: true);
        if (lying)
        {
            // Son fond, fermé par un éventail un peu creux.
            var center = surface.Point(Body(0f, -1.45f) with { X = 0f, Z = 0f });
            for (var i = 0; i < around; i++)
            {
                surface.Face(center, skin[i, 0], skin[(i + 1) % around, 0], mat);
            }
        }

        if (detail == 2)
        {
            surface.Smooth(b, 80f);
            return;
        }

        // Le nœud, puis les oreilles : une collerette froissée, vue des deux côtés.
        float[] knotRadius = [neckRadius, 0.033f, 0.034f, 0.017f];
        float[] knotHeight = [0f, 0.011f, 0.024f, 0.036f];
        surface.Grid(Pick(detail, 14, 7, 0), 3, mat, (s, t) =>
        {
            var k = (int)MathF.Round(t * 3f);
            var a = s * Tau;
            var radius = knotRadius[k] * (0.85f + (0.3f * MathF.Abs(MathF.Sin((a * 2.5f) + p1 + k))));
            return (new Vector3(MathF.Cos(a) * radius, neck + knotHeight[k], MathF.Sin(a) * radius) + bow, default);
        }, closed: true);
        surface.Smooth(b, 80f);

        var ears = new DebrisSurface();
        ears.Grid(Pick(detail, 26, 12, 0), Pick(detail, 4, 2, 0), mat, (s, t) =>
        {
            var a = s * Tau;
            var wave = MathF.Sin((a * 5f) + p2 + (1.3f * MathF.Sin(a + p1)));
            var two = 0.55f + (0.45f * MathF.Cos((2f * a) + p1));
            var radius = 0.016f + (0.085f * t * two * (1f + (0.35f * wave)));
            var rise = 0.034f + (0.06f * MathF.Sin(t * 1.9f) * (0.6f + (0.4f * two))) + (0.02f * t * wave) - (0.075f * flop * t * t);
            var side = lying ? up * (-0.07f * t * t) : new Vector3(MathF.Cos(droop), 0f, MathF.Sin(droop)) * ((0.02f + (0.05f * flop)) * t * t);
            var p = new Vector3(MathF.Cos(a) * radius, neck + rise, MathF.Sin(a) * radius) + side + bow;

            // Une oreille qui touche le sol s'y couche : elle ne soulève pas le sac.
            var high = Vector3.Dot(p - new Vector3(0f, middle * tall, 0f), up) + under;
            return (p + (up * MathF.Max(0f, 0.004f + (0.006f * MathF.Abs(wave)) - high)), default);
        }, closed: true);
        ears.Smooth(b, 60f, back: true);
    }

    /// <summary>
    /// Carton déplié et aplati : deux épaisseurs, deux pans de part et d'autre d'un pli, quatre rabats fendus au pli, dont certains rebiquent ;
    /// gondolé par l'eau, un coin relevé, un autre écrasé. Coordonnées : u = 0 au pli, v de 0 à <see cref="BoxDepth"/> entre les rabats ; le
    /// shader y trace les rainures.
    /// </summary>
    public static void FlatBox(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var wide = 0.32f + (0.12f * random.NextSingle());
        var narrow = 0.22f + (0.08f * random.NextSingle());
        var surface = new DebrisSurface();
        for (var layer = 0; layer < 2; layer++)
        {
            Panels(surface, detail, random, wide, narrow, layer);
        }

        surface.Settle();
        surface.Facets(b);
    }

    // Une épaisseur du carton aplati : le corps, puis ses rabats aux deux bouts.
    private static void Panels(DebrisSurface surface, int detail, Random random, float wide, float narrow, int layer)
    {
        const float deep = BoxDepth;
        var length = wide + narrow;
        var fold = layer == 0 ? narrow : wide;
        var seed = (uint)random.Next();
        var rise = 0.004f + (layer * (0.009f + (0.012f * random.NextSingle())));
        var slip = new Vector3(random.NextSingle() - 0.5f, 0f, random.NextSingle() - 0.5f) * 0.02f * layer;
        var corner = new Vector2(random.Next(2) * length, random.Next(2) * deep);
        var curl = layer * (0.035f + (0.065f * random.NextSingle()));
        var beaten = new Vector2(length, deep) - corner;
        float Height(float u, float v)
        {
            var wave = 0.016f * (Noise(new Vector3(u * 5f, v * 5f, layer), seed) - 0.3f);
            var crease = 0.006f * MathF.Max(0f, 1f - (MathF.Abs(u - fold) / 0.02f));
            var lift = Smooth(0.26f, 0f, Vector2.Distance(new Vector2(u, v), corner));

            // Le coin d'en face a pris un coup : ses fibres cassées font des bosses courtes.
            var broken = Smooth(0.17f, 0.02f, Vector2.Distance(new Vector2(u, v), beaten)) * MathF.Abs(Noise(new Vector3(u * 34f, v * 34f, 6f + layer), seed) - 0.5f);
            return rise + MathF.Max(wave, 0f) + crease + (curl * lift * lift) + (0.045f * layer * broken);
        }

        Vector3 At(float u, float v) => new Vector3(u - (length / 2f), Height(u, v), v - (deep / 2f)) + slip;

        // Deux pans jointifs : le pli tombe entre deux mailles, il reste droit.
        foreach (var (from, to) in new[] { (0f, fold), (fold, length) })
        {
            surface.Sheet(new Vector2(to - from, deep), Pick(detail, 7, 3, 1), Pick(detail, 8, 3, 1), 0.0045f, VilleDebrisMat.Card, VilleDebrisMat.CardEdge, VilleDebrisMat.CardEdge, (u, v) => At(from + u, v), new Vector2(from - fold, 0f));
        }

        foreach (var far in new[] { false, true })
        {
            foreach (var second in new[] { false, true })
            {
                // Rabat : attaché au bord du pan, séparé de son voisin par la fente du pli ; à plat, relevé, ou arraché.
                var u0 = second ? fold + 0.004f : 0.003f;
                var u1 = second ? length - 0.003f : fold - 0.004f;
                var reach = (narrow / 2f) * (0.92f + (0.08f * random.NextSingle()));
                var raise = random.NextSingle();
                var angle = layer == 0 || raise < 0.45f ? 0.04f * raise : 0.2f + (1.1f * (raise - 0.45f));
                var skew = (random.NextSingle() - 0.5f) * 0.08f;
                if (raise > 0.93f)
                {
                    continue;
                }

                var origin = new Vector2(u0 - fold, far ? deep : -reach);
                surface.Sheet(new Vector2(u1 - u0, reach), Pick(detail, 4, 2, 1), Pick(detail, 4, 2, 1), 0.0045f, VilleDebrisMat.Card, VilleDebrisMat.CardEdge, VilleDebrisMat.Card, (u, v) =>
                {
                    var out0 = far ? v : reach - v;
                    var hinge = At(u0 + u, far ? deep : 0f);

                    // Le carton mouillé retombe vers le bout du rabat.
                    var bend = angle * (1f - (0.55f * out0 / reach));
                    var side = far ? 1f : -1f;
                    var wave = 0.005f * Noise(new Vector3((u0 + u) * 9f, v * 9f, 3f + layer), seed);
                    return new Vector3(hinge.X + (skew * out0), MathF.Max(0f, hinge.Y + (MathF.Sin(bend) * out0) + wave - (0.004f * out0 / reach)), hinge.Z + (side * MathF.Cos(bend) * out0));
                }, origin);
            }
        }
    }

    /// <summary>
    /// Cartons aplatis dressés contre un mur : mur en z = 0, rue vers les z positifs, x le long du mur. Deux ou trois feuilles décalées, qui
    /// ploient sous leur poids ; celle de devant a gardé un rabat trempé, qui pend.
    /// </summary>
    public static void LeaningBoxes(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var surface = new DebrisSurface();
        var count = 2 + random.Next(2);
        for (var k = 0; k < count; k++)
        {
            var width = 0.6f + (0.36f * random.NextSingle()) - (0.1f * k);
            var height = 0.6f + (0.26f * random.NextSingle()) - (0.1f * k);
            var foot = 0.12f + (0.055f * k) + (0.05f * random.NextSingle());
            var top = 0.012f + (0.012f * k);
            var tilt = (random.NextSingle() - 0.5f) * 0.12f;
            var middle = (random.NextSingle() - 0.5f) * 0.3f;
            var sag = 0.02f + (0.03f * random.NextSingle());
            var noise = (uint)random.Next();
            var stand = MathF.Sqrt((height * height) - ((foot - top) * (foot - top)));
            Vector3 At(float u, float v)
            {
                var t = v / height;
                var wave = 0.014f * (Noise(new Vector3(u * 4f, v * 4f, k), noise) - 0.5f);
                var z = float.Lerp(foot, top, t) - (sag * MathF.Sin(MathF.PI * t)) + wave;
                var x = middle + (width / 2f) - u;
                return new Vector3(x + (tilt * t * stand), (stand * t) + (MathF.Abs(tilt) * 0.4f * (0.5f + (MathF.Sign(tilt) * ((u / width) - 0.5f))) * width * (1f - t)), MathF.Max(z, 0.004f));
            }

            surface.Sheet(new Vector2(width, height), Pick(detail, 7, 3, 1), Pick(detail, 9, 4, 1), 0.0055f, VilleDebrisMat.Card, VilleDebrisMat.CardEdge, VilleDebrisMat.CardEdge, At, new Vector2(k * 0.37f, 0f));
            if (k != count - 1)
            {
                continue;
            }

            // Rabat du haut, trempé : il retombe devant, sans traverser la feuille.
            var flap = 0.15f + (0.07f * random.NextSingle());
            surface.Sheet(new Vector2(width - 0.01f, flap), Pick(detail, 7, 2, 1), Pick(detail, 6, 3, 1), 0.0055f, VilleDebrisMat.Card, VilleDebrisMat.CardEdge, VilleDebrisMat.CardEdge, (u, v) =>
            {
                var p = At(u + 0.005f, height);
                var stiff = 0.03f + (0.02f * Noise(new Vector3(u * 5f, 2f, k), noise));
                for (var step = 0; step < 10; step++)
                {
                    var angle = 0.25f + (2.75f * Smooth(0f, stiff * 2f, v * (step + 0.5f) / 10f));
                    p += new Vector3(0f, MathF.Cos(angle), MathF.Sin(angle)) * (v / 10f);
                }

                var below = Math.Clamp(p.Y / stand, 0f, 1f);
                return p with { Z = MathF.Max(p.Z, float.Lerp(foot, top, below) - (sag * MathF.Sin(MathF.PI * below)) + 0.018f) };
            }, new Vector2(k * 0.37f, height));
        }

        surface.Facets(b);
    }

    /// <summary>Carton ouvert et éventré : quatre parois molles, une tombée vers l'extérieur, un coin déchiré, des rabats qui pendent.</summary>
    public static void OpenBox(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var w = 0.34f + (0.12f * random.NextSingle());
        var d = 0.26f + (0.08f * random.NextSingle());
        var h = 0.2f + (0.09f * random.NextSingle());
        var fallen = random.Next(4);
        var surface = new DebrisSurface();
        var noise = (uint)random.Next();
        surface.Sheet(new Vector2(w, d), Pick(detail, 4, 2, 1), Pick(detail, 4, 2, 1), 0.004f, VilleDebrisMat.Card, VilleDebrisMat.CardEdge, VilleDebrisMat.CardEdge, (u, v) => new Vector3(u - (w / 2f), 0.001f, v - (d / 2f)), new Vector2(10f, 0.02f));
        Vector3[] normals = [Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitZ, -Vector3.UnitX];
        for (var side = 0; side < 4; side++)
        {
            var n = normals[side];
            var e = Vector3.Cross(n, Vector3.UnitY);
            var span = side % 2 == 0 ? w : d;
            var out0 = side % 2 == 0 ? d / 2f : w / 2f;

            // Inclinaison de la paroi : presque droite, ou couchée au sol pour celle qui est éventrée.
            var open = side == fallen ? 1.32f + (0.18f * random.NextSingle()) : (random.NextSingle() * 0.24f) - 0.04f;
            var bulge = 0.012f + (0.018f * random.NextSingle());
            var crush = 0.02f + (0.04f * random.NextSingle());
            var id = side;
            Vector3 At(float u, float v)
            {
                var s = u / span;
                var t = v / h;
                var lean = open * (side == fallen ? MathF.Min(1f, 0.55f + t) : t);
                var push = bulge * MathF.Sin(MathF.PI * s) * MathF.Sin(MathF.PI * MathF.Min(1f, t * 0.8f));
                var soft = Noise(new Vector3(u * 7f, v * 7f, id), noise) - 0.5f;
                var up = (MathF.Cos(lean) * v) - (id == fallen ? 0f : crush * t * t * Noise(new Vector3(s * 3f, id, 5f), noise));
                var away = (MathF.Sin(lean) * v) + push + (0.01f * soft);
                return (n * (out0 + away)) + (e * (u - (span / 2f))) + (Vector3.UnitY * MathF.Max(up, 0.001f + (0.004f * (soft + 0.5f))));
            }

            surface.Sheet(new Vector2(span, h), Pick(detail, 7, 3, 1), Pick(detail, 6, 3, 1), 0.0045f, VilleDebrisMat.Card, VilleDebrisMat.CardEdge, VilleDebrisMat.CardEdge, At, new Vector2(side * 0.6f, BoxDepth - h));

            // Rabat du dessus, retombé vers l'extérieur ; celui de la paroi couchée traîne au sol.
            var flap = d * (0.42f + (0.08f * random.NextSingle()));
            var hang = side == fallen ? 1.5f : 1.7f + (0.9f * random.NextSingle());
            var gone = random.NextSingle() < 0.2f;
            if (gone && side != fallen)
            {
                continue;
            }

            surface.Sheet(new Vector2(span - 0.012f, flap), Pick(detail, 6, 2, 1), Pick(detail, 4, 2, 1), 0.0045f, VilleDebrisMat.Card, VilleDebrisMat.CardEdge, VilleDebrisMat.CardEdge, (u, v) =>
            {
                var hinge = At(u + 0.006f, h);
                var angle = id == fallen ? hang : hang + (0.5f * v / flap);
                var p = hinge + (n * (MathF.Sin(angle) * v)) + (Vector3.UnitY * (MathF.Cos(angle) * v));
                p.Y = MathF.Max(p.Y, 0.001f + (0.004f * Noise(new Vector3(u * 8f, v * 8f, id + 9f), noise)));
                return p;
            }, new Vector2(side * 0.6f, BoxDepth));
        }

        surface.Settle();
        surface.Facets(b);
    }

    /// <summary>
    /// Feuille de papier trempée, collée au sol : un froissement franc qui la soulève en travers, quelques plis, des bords ondulés, un coin
    /// relevé, parfois un autre déchiré. <paramref name="folded"/> : une partie est rabattue sur l'autre (un journal). Coordonnées : place sur la
    /// feuille, en mètres.
    /// </summary>
    public static void PaperSheet(VilleMeshBuilder b, int detail, int seed, Vector2 size, bool folded)
    {
        var random = new Random(seed);
        var noise = (uint)random.Next();
        var creases = new (Vector2 At, Vector2 Across, float Height)[6];
        for (var k = 0; k < creases.Length; k++)
        {
            var a = random.NextSingle() * MathF.PI;
            creases[k] = (new Vector2(random.NextSingle(), random.NextSingle()) * size, new Vector2(MathF.Cos(a), MathF.Sin(a)), (0.25f + (0.75f * random.NextSingle())) * 0.007f);
        }

        var foldAt = size.X * (0.5f + (0.16f * random.NextSingle()));
        var foldTurn = (random.NextSingle() - 0.5f) * 0.3f;
        var torn = random.NextSingle() < 0.55f;
        var bite = (0.14f + (0.18f * random.NextSingle())) * size.Y;

        // Le coin relevé, et en face celui qui est déchiré ; d'un journal plié, c'est la page du dessus qui se relève.
        var loose = new Vector2(folded ? 1 : random.Next(2), random.Next(2)) * size;
        var corner = size - loose;

        // Le froissement : une crête irrégulière en travers de la feuille, haute de deux à trois centimètres, qui tire à elle ses deux moitiés.
        var way = (random.NextSingle() - 0.5f) * 1.6f;
        var across = new Vector2(MathF.Cos(way), MathF.Sin(way));
        var middle = size * new Vector2(0.28f + (0.3f * random.NextSingle()), 0.5f);
        var ridge = 0.018f + (0.013f * random.NextSingle());
        var surface = new DebrisSurface();

        // Mailles presque carrées, et rien de plus étroit qu'elles : un pli en biais ferait des dents de scie.
        var (nu, nv) = size.X >= size.Y ? (Pick(detail, 22, 7, 2), Pick(detail, 15, 5, 1)) : (Pick(detail, 15, 5, 1), Pick(detail, 22, 7, 2));
        var cell = MathF.Max(size.X, size.Y) / 22f;
        var wide = 1.9f * cell;
        var reach = (2.4f + (1.4f * random.NextSingle())) * cell;
        Vector3 Lying(Vector2 q)
        {
            var y = 0.0012f + (0.004f * MathF.Max(0f, Noise(new Vector3(q * 13f, 2f), noise) - 0.45f));
            foreach (var (at, side, height) in creases)
            {
                y += height * Smooth(wide, 0f, MathF.Abs(Vector2.Dot(q - at, side)));
            }

            var off = Vector2.Dot(q - middle, across) + (0.1f * size.X * (Noise(new Vector3(q * 9f, 12f), noise) - 0.5f));
            var crest = 0.35f + (0.65f * Noise(new Vector3(((q.Y * across.X) - (q.X * across.Y)) * 8f, 1f, 15f), noise));
            y += ridge * crest * Smooth(reach, 0f, MathF.Abs(off));
            q -= across * (0.12f * MathF.Sign(off) * MathF.Min(MathF.Abs(off), reach));
            return new Vector3(q.X, y, q.Y);
        }

        surface.Grid(nu, nv, VilleDebrisMat.Paper, (s, t) =>
        {
            var q = new Vector2(s, t) * size;
            var uv = q;

            // Bord irrégulier, coin arraché en biais.
            var ragged = 0.012f * (Noise(new Vector3(q * 21f, 1f), noise) - 0.5f);
            q += new Vector2(s is < 0.01f or > 0.99f ? ragged : 0f, t is < 0.01f or > 0.99f ? ragged : 0f);
            var near = MathF.Abs(q.X - corner.X) + MathF.Abs(q.Y - corner.Y);
            if (torn && near < bite)
            {
                var jag = bite * (0.92f + (0.16f * Noise(new Vector3(q * 30f, 4f), noise)));
                q = corner + ((q - corner) * (jag / MathF.Max(near, 0.004f)));
                uv = q;
            }

            var up = MathF.Max(0f, bite - (0.8f * (MathF.Abs(q.X - loose.X) + MathF.Abs(q.Y - loose.Y))));
            var lift = 0.42f * up * (up / bite);
            if (folded && q.X > foldAt)
            {
                // Rabattu : l'autre moitié revient par-dessus, un peu de travers, et suit ce qu'elle recouvre.
                var over = q.X - foldAt;
                lift += 0.003f + (0.006f * Noise(new Vector3(q * 6f, 7f), noise));
                q = new Vector2(foldAt - (over * MathF.Cos(foldTurn)), q.Y + (over * MathF.Sin(foldTurn)));
            }

            var p = Lying(q);
            return (new Vector3(p.X - (size.X / 2f), p.Y + lift, p.Z - (size.Y / 2f)), uv);
        });
        surface.Settle();
        surface.Facets(b, back: true);
    }

    /// <summary>Boule de papier froissé : creux et bosses, un peu aplatie sous son poids d'eau. Coordonnées : la normale lissée.</summary>
    public static void PaperBall(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var noise = (uint)random.Next();
        var surface = new DebrisSurface();

        (Vector3 P, Vector2 Uv) At(Vector3 d, float swell)
        {
            var folds = MathF.Abs(Noise(d * 3.1f, noise) - 0.5f) + (0.6f * MathF.Abs(Noise(d * 6.7f, noise + 1u) - 0.5f));
            var p = d * swell * (0.031f + (0.019f * folds) + (0.013f * Noise(d * 1.7f, noise + 2u)));
            p.Y *= 0.78f;
            return (p, default);
        }

        // Vingt triangles tiennent dans la boule qu'ils remplacent : un peu plus grands, ils touchent encore le sol. Et tous descendent comme la
        // boule de près : une fois roulée sur le côté, celle du lointain ne s'enfonce pas.
        var swell = Pick(detail, 100, 103, 112) / 100f;
        Sphere(surface, Pick(detail, 2, 1, 0), VilleDebrisMat.Paper, d => At(d, swell));
        var near = new DebrisSurface();
        Sphere(near, 2, VilleDebrisMat.Paper, d => At(d, 1f));
        surface.Settle(near.Low);
        surface.Smooth(b, 34f);
    }

    /// <summary>
    /// Journal froissé en paquet et retombé sous la pluie, trente centimètres de long et une dizaine de haut : de grands plis en tous sens, une page
    /// qui s'en échappe et traîne au sol. Coordonnées : la normale lissée pour le paquet, la place sur la feuille, en mètres, pour la page.
    /// </summary>
    public static void Wad(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var noise = (uint)random.Next();
        var length = 1.15f + (0.35f * random.NextSingle());
        var flat = 0.55f + (0.15f * random.NextSingle());
        var surface = new DebrisSurface();
        Sphere(surface, Pick(detail, 3, 2, 1), VilleDebrisMat.Paper, d =>
        {
            // Des plis longs, vifs, qui se croisent ; leur creux va presque au cœur. Plus serrés que les mailles, ils ne feraient que des écailles.
            var large = 1f - (2f * MathF.Abs(Noise(d * 1.9f, noise) - 0.5f));
            var small = 1f - (2f * MathF.Abs(Noise(d * 3.6f, noise + 1u) - 0.5f));
            var p = d * (0.052f + (0.054f * large * large) + (0.03f * small) + (0.03f * Noise(d * 1.3f, noise + 2u)));
            p = new Vector3(p.X * length, p.Y * flat, p.Z);

            // Le dessous s'étale.
            var under = MathF.Max(0f, -0.034f - p.Y);
            p = new Vector3(p.X * (1f + (4f * under)), p.Y + (under * 0.85f), p.Z * (1f + (4f * under)));
            return (p, default);
        });
        surface.Settle();

        // La page échappée : elle sort de sous le paquet et ondule jusqu'à son bord.
        var turn = random.NextSingle() * Tau;
        var (cos, sin) = (MathF.Cos(turn), MathF.Sin(turn));
        var page = new Vector2(0.19f + (0.05f * random.NextSingle()), 0.17f + (0.06f * random.NextSingle()));
        var tail = new DebrisSurface();
        tail.Grid(Pick(detail, 8, 4, 1), Pick(detail, 6, 3, 1), VilleDebrisMat.Paper, (s, t) =>
        {
            var q = new Vector2(s * page.X, (t - 0.5f) * page.Y * (0.75f + (0.35f * s)));
            var ragged = 0.014f * (Noise(new Vector3(q * 25f, 3f), noise) - 0.5f);
            var y = 0.0015f + (0.03f * Smooth(0.5f, 0f, s)) + (0.024f * s * MathF.Abs(Noise(new Vector3(q * 13f, 5f), noise) - 0.5f)) + (0.02f * s * s * s);
            var x = 0.045f + q.X + ragged;
            var z = q.Y + ragged;
            return (new Vector3((x * cos) - (z * sin), y, (x * sin) + (z * cos)), new Vector2(0.6f, 0.3f) + q);
        });
        surface.Smooth(b, 38f);
        tail.Facets(b, back: true);
    }

    /// <summary>
    /// Canette debout sur y (l'instance la couche), motif sur le corps (u = tour, v = mètres depuis le bas), alu nu aux deux bouts : couvercle et
    /// fond en creux.
    /// </summary>
    public static void Can(VilleMeshBuilder b, int detail, bool slim)
    {
        var sides = Pick(detail, 22, 9, 5);
        var radius = slim ? 0.0265f : 0.033f;
        var height = slim ? 0.102f : 0.115f;
        var axis = Vector3.UnitY;
        b.Tube(axis * 0.002f, axis * 0.011f, radius * 0.76f, radius, sides, VilleDebrisMat.Metal);
        b.Tube(axis * 0.011f, axis * (height - 0.011f), radius, radius, sides, VilleDebrisMat.Print);
        b.Tube(axis * (height - 0.011f), axis * height, radius, radius * 0.82f, sides, VilleDebrisMat.Metal);
        if (detail > 0)
        {
            b.Disc(axis * 0.004f, -axis, radius * 0.77f, sides, VilleDebrisMat.Metal);
            b.Disc(axis * height, axis, radius * 0.82f, sides, VilleDebrisMat.Metal);
            return;
        }

        // Le fond : un anneau étroit, puis une coupole rentrée.
        float[] far = [0f, 0.3f, 0.52f, 0.66f, 0.72f, 0.77f];
        float[] rise = [0.0135f, 0.0115f, 0.0075f, 0.003f, 0.0012f, 0.002f];
        var dome = new DebrisSurface();
        dome.Grid(sides, far.Length - 1, VilleDebrisMat.Metal, (s, t) =>
        {
            var k = (int)MathF.Round(t * (far.Length - 1));
            return (new Vector3(MathF.Cos(s * Tau) * radius * far[k], rise[k], MathF.Sin(s * Tau) * radius * far[k]), default);
        });
        dome.Facets(b);

        // Couvercle en creux, ourlet, ouverture et languette.
        b.Tube(axis * height, axis * (height + 0.0028f), radius * 0.82f, radius * 0.84f, sides, VilleDebrisMat.Metal);
        b.Ring(axis * (height + 0.0028f), axis, radius * 0.81f, radius * 0.035f, sides, VilleDebrisMat.Metal);
        b.Disc(axis * (height - 0.0012f), axis, radius * 0.8f, sides, VilleDebrisMat.Metal);
        b.Disc(new Vector3(0.012f, height - 0.0007f, 0f), axis, 0.0085f, 10, VilleMat.Void);
        b.Box(new Vector3(-0.013f, height - 0.0008f, -0.006f), new Vector3(0.004f, height + 0.0006f, 0.006f), VilleDebrisMat.Metal, BoxOmit.Bottom);
    }

    /// <summary>
    /// Canette écrasée, debout sur y. <paramref name="way"/> 0 : pincée au milieu et pliée ; 1 : aplatie du pied, en accordéon ; 2 : aplatie
    /// en long. Motif comme <see cref="Can"/>, tôle à facettes.
    /// </summary>
    public static void CrushedCan(VilleMeshBuilder b, int detail, int seed, int way)
    {
        var random = new Random(seed);
        var noise = (uint)random.Next();
        var sides = Pick(detail, 26, 10, 6);
        var rows = Pick(detail, 12, 5, 2);
        const float radius = 0.033f;
        const float height = 0.115f;
        var pinch = 0.045f + (0.03f * random.NextSingle());
        var bend = 0.35f + (0.5f * random.NextSingle());
        var surface = new DebrisSurface();

        Vector3 Crush(float a, float v, float r)
        {
            var p = new Vector3(MathF.Cos(a) * r, v, MathF.Sin(a) * r);
            var dent = 0.0035f * (Noise(new Vector3(MathF.Cos(a) * 2.2f, v * 60f, MathF.Sin(a) * 2.2f), noise) - 0.5f);
            switch (way)
            {
                case 0:
                {
                    var near = MathF.Exp(-MathF.Pow((v - pinch) / 0.026f, 2f));
                    p.Z = (p.Z * (1f - (0.72f * near))) + (dent * 2f);
                    p.X *= 1f + (0.24f * near);
                    var past = MathF.Max(0f, v - pinch);
                    var turn = bend * Smooth(-0.012f, 0.012f, v - pinch);
                    p.Y = MathF.Min(v, pinch) + (past * MathF.Cos(turn)) - (p.Z * MathF.Sin(turn) * 0.5f);
                    p.Z = (p.Z * MathF.Cos(turn * 0.5f)) + (past * MathF.Sin(turn));
                    return p;
                }

                case 1:
                {
                    // Tassée d'un coup de talon : deux plis de travers, plus fermés d'un côté, et le dessus qui penche.
                    var t = v / height;
                    var fold = MathF.Abs((((t * 2.3f) + (0.3f * MathF.Sin(a + (bend * 7f)))) % 1f) - 0.5f) * 2f;
                    var wide = 0.98f + (0.3f * fold * (0.55f + (0.45f * MathF.Sin(a + bend)))) + (9f * dent);
                    var slip = 0.009f * MathF.Sin((t * 5f) + (bend * 9f));
                    return new Vector3((p.X * wide) + slip, (0.024f * t) + (0.017f * t * (1f + MathF.Cos(a + (bend * 5f)))) + (1.4f * dent * t), (p.Z * wide * 0.92f) - (slip * 0.7f));
                }

                default:
                {
                    var flat = 0.2f + (0.1f * MathF.Abs(MathF.Cos(a)));
                    return new Vector3((p.X * 1.36f) + dent, v, (p.Z * flat) + (dent * 1.6f) + (0.006f * MathF.Sin(v * 48f)));
                }
            }
        }

        // Corps imprimé entre deux bouts d'alu ; les fonds suivent la même déformation.
        float[] stops = [0.002f, 0.011f, height - 0.011f, height];
        float[] radii = [radius * 0.78f, radius, radius, radius * 0.82f];
        for (var part = 0; part < 3; part++)
        {
            var from = part;
            surface.Grid(sides, part == 1 ? rows : 1, part == 1 ? VilleDebrisMat.Print : VilleDebrisMat.Metal, (s, t) =>
            {
                var v = float.Lerp(stops[from], stops[from + 1], t);
                return (Crush(s * Tau, v, float.Lerp(radii[from], radii[from + 1], t)), new Vector2(s, v - 0.011f));
            });
        }

        foreach (var end in new[] { 0, 3 })
        {
            var center = surface.Point(Crush(0f, stops[end], 0f));
            var ring = Enumerable.Range(0, sides).Select(i => surface.Point(Crush(Tau * i / sides, stops[end], radii[end]))).ToArray();
            for (var i = 0; i < sides; i++)
            {
                var next = ring[(i + 1) % sides];
                surface.Face(center, end == 0 ? ring[i] : next, end == 0 ? next : ring[i], VilleDebrisMat.Metal);
            }
        }

        surface.Facets(b);
    }

    /// <summary>Gobelet de carton debout, bord roulé ; <paramref name="lid"/> : couvercle de plastique à rebord, percé.</summary>
    public static void Cup(VilleMeshBuilder b, int detail, bool lid)
    {
        var sides = Pick(detail, 22, 9, 5);
        const float height = 0.108f;
        var up = Vector3.UnitY;
        b.Tube(up * 0.001f, up * height, 0.0285f, 0.0425f, sides, VilleDebrisMat.Print);
        b.Disc(up * 0.003f, -up, 0.0286f, sides, VilleDebrisMat.Print);
        if (lid)
        {
            Lid(b, detail, height, false);
            return;
        }

        // Sans couvercle : bord roulé, intérieur visible.
        b.Tube(up * (height - 0.002f), up * (height + 0.002f), 0.044f, 0.044f, sides, VilleDebrisMat.Plastic);
        b.Ring(up * (height + 0.002f), up, 0.0425f, 0.0015f, sides, VilleDebrisMat.Plastic);
        b.Ring(up * (height - 0.002f), -up, 0.0425f, 0.0015f, sides, VilleDebrisMat.Plastic);
        var inside = new DebrisSurface();
        inside.Grid(sides, 1, VilleDebrisMat.Paper, (s, t) =>
        {
            var a = -s * Tau;
            var r = float.Lerp(0.0275f, 0.041f, t);
            return (new Vector3(MathF.Cos(a) * r, 0.004f + ((height - 0.004f) * t), MathF.Sin(a) * r), new Vector2(0.6f + (s * 0.1f), t * 0.1f));
        });
        inside.Facets(b);
        b.Disc(up * 0.005f, up, 0.0275f, sides, VilleDebrisMat.Paper);
    }

    /// <summary>Couvercle tombé à côté de son gobelet, posé sur son bord.</summary>
    public static void FallenLid(VilleMeshBuilder b, int detail) => Lid(b, detail, 0.004f, true);

    // Couvercle de gobelet : dessous de la jupe, jupe, gorge, bourrelet, fond en creux percé d'un trou pour boire. base0 : hauteur du bord du
    // gobelet qu'il coiffe, dont il partage les pans (VilleMeshBuilder.Tube part de l'axe z).
    private static void Lid(VilleMeshBuilder b, int detail, float base0, bool back)
    {
        float[] radius = detail == 0 ? [0.0425f, 0.0455f, 0.0458f, 0.044f, 0.0405f, 0.0385f, 0.0365f, 0.0355f, 0f] : [0.0425f, 0.0455f, 0.0455f, 0.0385f, 0f];
        float[] rise = detail == 0 ? [-0.004f, -0.004f, 0.003f, 0.006f, 0.0145f, 0.0155f, 0.0145f, 0.0095f, 0.0095f] : [-0.004f, -0.004f, 0.006f, 0.0155f, 0.0125f];
        var surface = new DebrisSurface();
        surface.Grid(Pick(detail, 22, 9, 5), radius.Length - 1, VilleDebrisMat.Plastic, (s, t) =>
        {
            var k = (int)MathF.Round(t * (radius.Length - 1));
            var a = (s + 0.25f) * Tau;
            return (new Vector3(MathF.Cos(a) * radius[k], base0 + rise[k], MathF.Sin(a) * radius[k]), default);
        }, closed: true);
        surface.Smooth(b, 34f, back);
        if (detail == 0)
        {
            b.Disc(new Vector3(0.026f, base0 + 0.0099f, 0f), Vector3.UnitY, 0.0045f, 8, VilleMat.Void);
        }
    }

    /// <summary>Gobelet écrasé, couché : le corps aplati en deux feuilles collées, le bord ouvert en amande.</summary>
    public static void CrushedCup(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var noise = (uint)random.Next();
        var surface = new DebrisSurface();
        var wide = 1.3f + (0.15f * random.NextSingle());
        surface.Grid(Pick(detail, 20, 8, 5), Pick(detail, 7, 3, 1), VilleDebrisMat.Print, (s, t) =>
        {
            var a = s * Tau;
            var r = float.Lerp(0.0285f, 0.0425f, t);
            var flat = float.Lerp(0.55f, 0.2f, MathF.Sin(t * 2.2f));
            var dent = 0.006f * (Noise(new Vector3(MathF.Cos(a) * 2f, t * 4f, MathF.Sin(a) * 2f), noise) - 0.5f);
            return (new Vector3((t * 0.108f) - 0.05f, ((MathF.Sin(a) * r) + dent) * flat, MathF.Cos(a) * r * wide), new Vector2(s, t * 0.108f));
        });
        surface.Settle();
        surface.Facets(b, back: true);
    }

    /// <summary>Bouteille de plastique debout : pied nervuré, étiquette, épaule, bouchon. Écrasée si <paramref name="seed"/> n'est pas nul.</summary>
    public static void PlasticBottle(VilleMeshBuilder b, int detail, int seed)
    {
        var sides = Pick(detail, 18, 8, 5);
        float[] y = [0.002f, 0.012f, 0.026f, 0.034f, 0.05f, 0.056f, 0.066f, 0.132f, 0.142f, 0.166f, 0.182f, 0.19f];
        float[] r = [0.024f, 0.031f, 0.0325f, 0.03f, 0.0325f, 0.03f, 0.0322f, 0.0322f, 0.0325f, 0.026f, 0.0135f, 0.0128f];
        var up = Vector3.UnitY;
        if (seed == 0)
        {
            for (var k = 0; k + 1 < y.Length; k++)
            {
                b.Tube(up * y[k], up * y[k + 1], r[k], r[k + 1], sides, k == 6 ? VilleDebrisMat.Print : VilleDebrisMat.Clear);
            }

            b.Disc(up * 0.003f, -up, 0.024f, sides, VilleDebrisMat.Clear);
            b.Tube(up * 0.19f, up * 0.205f, 0.0148f, 0.0145f, Math.Max(6, sides / 2), VilleDebrisMat.Plastic, caps: true);
            return;
        }

        // Vidée et tordue : aplatie en long, vrillée, le goulot resté rond.
        var random = new Random(seed);
        var noise = (uint)random.Next();
        var twist = (random.NextSingle() - 0.5f) * 1.6f;
        var surface = new DebrisSurface();
        Vector3 Crush(float a, float v, float radius)
        {
            var soft = Smooth(0.182f, 0.14f, v) * Smooth(0f, 0.02f, v);
            var dent = 0.011f * soft * (Noise(new Vector3(MathF.Cos(a) * 1.8f, v * 34f, MathF.Sin(a) * 1.8f), noise) - 0.5f);
            var p = new Vector2(MathF.Cos(a) * ((radius * (1f + (0.3f * soft))) + dent), MathF.Sin(a) * ((radius * (1f - (0.66f * soft))) + dent));
            var turn = twist * v / 0.19f;
            return new Vector3((p.X * MathF.Cos(turn)) - (p.Y * MathF.Sin(turn)), v * 0.94f, (p.X * MathF.Sin(turn)) + (p.Y * MathF.Cos(turn)) + (0.012f * MathF.Sin(v * 15f)));
        }

        for (var k = 0; k + 1 < y.Length; k++)
        {
            var from = k;
            surface.Grid(sides, k == 6 && detail < 2 ? 4 - (2 * detail) : 1, k == 6 ? VilleDebrisMat.Print : VilleDebrisMat.Clear, (s, t) =>
            {
                var v = float.Lerp(y[from], y[from + 1], t);
                return (Crush(s * Tau, v, float.Lerp(r[from], r[from + 1], t)), new Vector2(s, v - 0.066f));
            });
        }

        // Le fond : couchée, elle le montre.
        var heart = surface.Point(Crush(0f, y[0] + 0.004f, 0f));
        var ring = Enumerable.Range(0, sides).Select(k => surface.Point(Crush(k * Tau / sides, y[0], r[0]))).ToArray();
        for (var k = 0; k < sides; k++)
        {
            surface.Face(heart, ring[k], ring[(k + 1) % sides], VilleDebrisMat.Clear);
        }

        surface.Facets(b);
        var neck = Crush(0f, 0.19f, 0f);
        b.Tube(neck, neck + (up * 0.015f), 0.0148f, 0.0145f, Math.Max(6, sides / 2), VilleDebrisMat.Plastic, caps: true);
    }

    /// <summary>
    /// Bouteille de verre debout, sans capsule : fond épais, épaule, goulot à bague, étiquette. <paramref name="broken"/> : le bas seul, bord cassé
    /// en dents.
    /// </summary>
    public static void GlassBottle(VilleMeshBuilder b, int detail, bool broken)
    {
        var sides = Pick(detail, 20, 8, 5);
        float[] y = [0.001f, 0.006f, 0.05f, 0.105f, 0.14f, 0.165f, 0.18f, 0.222f, 0.224f, 0.236f];
        float[] r = [0.027f, 0.031f, 0.031f, 0.031f, 0.031f, 0.021f, 0.0148f, 0.0128f, 0.0145f, 0.0138f];
        var up = Vector3.UnitY;
        b.Disc(up * 0.002f, -up, 0.027f, sides, VilleDebrisMat.Glass);
        for (var k = 0; k + 1 < y.Length && !(broken && k > 1); k++)
        {
            b.Tube(up * y[k], up * y[k + 1], r[k], r[k + 1], sides, k == 2 ? VilleDebrisMat.Print : VilleDebrisMat.Glass);
        }

        if (!broken)
        {
            b.Disc(up * 0.236f, up, 0.0138f, sides, VilleMat.Void);
            return;
        }

        // Dents du bord, dedans et dehors.
        var random = new Random(71);
        var teeth = new DebrisSurface();
        var heights = Enumerable.Range(0, sides).Select(k => 0.054f + (0.05f * random.NextSingle() * random.NextSingle()) + (0.02f * MathF.Sin(Tau * k / sides))).ToArray();
        teeth.Grid(sides, 1, VilleDebrisMat.Glass, (s, t) =>
        {
            var a = s * Tau;
            var top = heights[(int)MathF.Round(s * sides) % sides];
            return (new Vector3(MathF.Cos(a) * 0.031f, t < 0.5f ? 0.05f : top, MathF.Sin(a) * 0.031f), new Vector2(s, t));
        });

        // La paroi vue de dedans, jusqu'au fond.
        teeth.Grid(sides, 1, VilleDebrisMat.Glass, (s, t) =>
        {
            var a = -s * Tau;
            return (new Vector3(MathF.Cos(a) * 0.0295f, t < 0.5f ? 0.007f : 0.05f, MathF.Sin(a) * 0.0295f), new Vector2(s, t));
        });
        teeth.Facets(b, back: true);
        b.Disc(up * 0.007f, up, 0.0295f, sides, VilleDebrisMat.Glass);
    }

    /// <summary>
    /// Sac de caisse en plastique mince, vide et froissé : deux ou trois poches d'air, de longs plis vifs, les bords collés au sol mouillé, deux
    /// anses côte à côte qui traînent du même côté.
    /// </summary>
    public static void CarrierBag(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var noise = (uint)random.Next();
        var size = new Vector2(0.3f + (0.1f * random.NextSingle()), 0.2f + (0.08f * random.NextSingle()));
        var pockets = new (Vector2 At, float Height, float Width)[3];
        for (var k = 0; k < pockets.Length; k++)
        {
            pockets[k] = (new Vector2(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * size * 0.7f, 0.016f + (0.036f * random.NextSingle()), 0.045f + (0.05f * random.NextSingle()));
        }

        var turn = (random.NextSingle() - 0.5f) * 1.4f;
        var (cos, sin) = (MathF.Cos(turn), MathF.Sin(turn));

        // Un pli : crête vive entre deux pentes douces, le long d'une direction qui tourne un peu.
        float Crease(Vector2 p, float along, float across, float layer)
        {
            var bend = 0.02f * (Noise(new Vector3(p * 11f, layer + 20f), noise) - 0.5f);
            var q = new Vector2((p.X * cos) + (p.Y * sin) + bend, (p.Y * cos) - (p.X * sin) + bend);
            var ridge = 1f - (2f * MathF.Abs(Noise(new Vector3(q.X * along, q.Y * across, layer), noise) - 0.5f));
            return ridge * ridge * ridge;
        }

        float Outline(float a) => 0.74f + (0.5f * Noise(new Vector3(MathF.Cos(a) * 1.3f, MathF.Sin(a) * 1.3f, 6f), noise));

        var surface = new DebrisSurface();
        surface.Grid(Pick(detail, 26, 12, 5), Pick(detail, 17, 9, 4), VilleDebrisMat.Bag, (s, t) =>
        {
            // Du carré à l'ovale : un contour mou, sans coin.
            var q = new Vector2((2f * s) - 1f, (2f * t) - 1f);
            var round = new Vector2(q.X * MathF.Sqrt(1f - (0.4f * q.Y * q.Y)), q.Y * MathF.Sqrt(1f - (0.4f * q.X * q.X)));
            var edge = MathF.Min(1f, MathF.Max(MathF.Abs(q.X), MathF.Abs(q.Y)));
            var p = round * size * 0.5f * float.Lerp(1f, Outline(MathF.Atan2(round.Y, round.X)), edge);
            var y = 0f;
            foreach (var (at, height, width) in pockets)
            {
                y = MathF.Max(y, height * MathF.Exp(-(p - at).LengthSquared() / (width * width)));
            }

            var hem = 1f - Smooth(0.7f, 1f, edge);
            y = (y + (0.026f * Crease(p, 7f, 24f, 2f)) + (0.014f * Crease(p, 19f, 34f, 5f)) + (0.006f * Noise(new Vector3(p * 60f, 8f), noise))) * hem;
            var drift = new Vector2(Noise(new Vector3(p * 24f, 11f), noise) - 0.5f, Noise(new Vector3(p * 24f, 12f), noise) - 0.5f) * (0.022f * hem);
            return (new Vector3(p.X + drift.X, 0.0015f + y, p.Y + drift.Y), default);
        });
        for (var k = 0; k < 2; k++)
        {
            // Une anse : un ruban qui part du haut du sac et y revient, tombé d'un côté ou de l'autre.
            var from = new Vector2(size.X * 0.36f, size.Y * (k == 0 ? -0.34f : 0.06f));
            var to = new Vector2(size.X * 0.38f, size.Y * (k == 0 ? -0.05f : 0.33f));
            var fall = new Vector2(0.6f + (0.5f * random.NextSingle()), (random.NextSingle() - 0.5f) * 1.5f);
            var reach = Vector2.Normalize(fall) * (0.07f + (0.07f * random.NextSingle()));
            Vector2 Line(float s) => Vector2.Lerp(from, to, s) + (reach * MathF.Sin(s * MathF.PI)) + (new Vector2(-reach.Y, reach.X) * (0.35f * MathF.Sin(s * Tau)));
            surface.Grid(Pick(detail, 12, 5, 2), 2, VilleDebrisMat.Bag, (s, t) =>
            {
                var c = Line(s);
                var ahead = Line(s + 0.02f) - Line(s - 0.02f);
                var side = Vector2.Normalize(new Vector2(-ahead.Y, ahead.X));
                var width = 0.009f + (0.012f * Noise(new Vector3(s * 5f, k, 3f), noise));
                var q = c + (side * ((t - 0.5f) * 2f * width));
                var y = 0.002f + (0.012f * Noise(new Vector3(s * 6f, t * 2f, 14f + k), noise)) + (t is > 0.4f and < 0.6f ? 0.005f : 0f);
                return (new Vector3(q.X, y, q.Y), default);
            });
        }

        surface.Smooth(b, 42f, back: detail == 0);
    }

    /// <summary>
    /// Feuilles mortes collées par la pluie, éparses ou en paquet : trois sortes (ovale, éventail, à lobes), chacune avec sa place, sa taille, sa
    /// cambrure. Coordonnées : u = 4 × numéro + 2 + travers de la feuille (-1 à 1), v = 2 × sorte + 0,5 + longueur (0 à 1).
    /// </summary>
    public static void Leaves(VilleMeshBuilder b, int detail, int seed, int count, Vector2 spread, float heap)
    {
        var random = new Random(seed);
        var surface = new DebrisSurface();
        for (var k = 0; k < count; k++)
        {
            // Serrées au milieu, éparses au bord : somme de deux tirages.
            var at = new Vector2(random.NextSingle() + random.NextSingle() - 1f, random.NextSingle() + random.NextSingle() - 1f) * spread;
            var turn = random.NextSingle() * Tau;
            var kind = random.NextSingle() is var pick && pick < 0.56f ? 0 : pick < 0.82f ? 1 : 2;
            var length = (kind == 1 ? 0.045f : 0.058f) * (0.7f + (0.65f * random.NextSingle()));
            var bow = (random.NextSingle() - 0.3f) * 0.5f;
            var cup = 0.12f + (0.5f * random.NextSingle() * random.NextSingle());
            var tilt = (random.NextSingle() - 0.5f) * 0.3f * (0.3f + heap);
            var roll = (random.NextSingle() - 0.5f) * 0.4f * (0.3f + heap);
            var middle = MathF.Exp(-(at / spread).LengthSquared() * 2.2f);
            var lift = 0.001f + (0.0016f * (k % 5)) + (heap * middle * 0.035f * random.NextSingle());
            var id = k;

            // Un ovale est pointu aux deux bouts : au loin, une seule maille en longueur n'aurait aucune surface.
            var pieces = Pick(detail, kind == 0 ? 5 : 3, 2, kind == 0 ? 2 : 1);
            var (cos, sin) = (MathF.Cos(turn), MathF.Sin(turn));
            surface.Grid(Pick(detail, kind == 0 ? 2 : 4, 2, 1), pieces, VilleDebrisMat.Leaf, (s, t) =>
            {
                var x = (2f * s) - 1f;

                // À la pointe, le sinus arrondi passe juste sous zéro : sa puissance ne serait plus un nombre, et la pointe manquerait.
                var (across, along) = kind switch
                {
                    0 => (x * 0.29f * MathF.Pow(MathF.Max(0f, MathF.Sin(MathF.PI * MathF.Pow(t, 0.8f))), 0.8f), t),
                    1 => (MathF.Sin(x * 0.95f) * t * (1.04f - (0.1f * MathF.Exp(-x * x * 40f))), MathF.Cos(x * 0.95f) * t * (1.04f - (0.12f * MathF.Exp(-x * x * 40f)))),
                    _ => (x * (0.1f + (0.42f * MathF.Sin(MathF.PI * t) * (0.72f + (0.28f * MathF.Cos(x * 9f))))), t * (1f - (0.16f * x * x))),
                };
                var p = new Vector3(across * length, 0f, (along - 0.5f) * length);

                // Cambrée en long et en travers, comme une feuille qui a séché avant la pluie.
                p.Y = (cup * MathF.Abs(across) * length) + (bow * length * (((along - 0.5f) * (along - 0.5f)) - 0.1f)) + (tilt * p.Z) + (roll * p.X);
                var y = MathF.Max(p.Y, 0f) + lift;
                return (new Vector3(at.X + (p.X * cos) - (p.Z * sin), y, at.Y + (p.X * sin) + (p.Z * cos)), new Vector2((4f * id) + 2f + x, (2f * kind) + 0.5f + (0.999f * t)));
            });
        }

        surface.Facets(b, back: detail == 0);
    }

    /// <summary>Mégots éparpillés : filtre, papier, bout noirci ; écrasés, un peu tordus. v : mètres depuis le filtre.</summary>
    public static void Butts(VilleMeshBuilder b, int detail, int seed, int count, float spread)
    {
        var random = new Random(seed);
        for (var k = 0; k < count; k++)
        {
            var a = random.NextSingle() * Tau;
            var r = spread * MathF.Sqrt(random.NextSingle()) * random.NextSingle();
            var at = new Vector3(MathF.Cos(a) * r, 0.0034f, MathF.Sin(a) * r);
            var turn = random.NextSingle() * Tau;
            var length = 0.026f + (0.02f * random.NextSingle() * random.NextSingle());
            var bend = (random.NextSingle() - 0.5f) * 0.9f;
            var d = new Vector3(MathF.Cos(turn), 0f, MathF.Sin(turn));
            var e = new Vector3(MathF.Cos(turn + bend), 0.06f, MathF.Sin(turn + bend));
            var middle = at + (d * 0.021f);
            var sides = Pick(detail, 6, 3, 3);
            b.Tube(at, middle, 0.0038f, 0.0037f, sides, VilleDebrisMat.Butt, caps: detail == 0);
            var rest = new DebrisSurface();
            var axis = Vector3.Normalize(e);
            var u = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, axis));
            var v = Vector3.Cross(axis, u);
            rest.Grid(sides, 1, VilleDebrisMat.Butt, (s, t) =>
            {
                var angle = -s * Tau;
                var ring = ((u * MathF.Cos(angle)) + (v * MathF.Sin(angle))) * (t < 0.5f ? 0.0037f : 0.0024f);
                return (middle + (axis * (t * (length - 0.021f))) + ring, new Vector2(s, 0.021f + (t * (length - 0.021f))));
            });
            rest.Facets(b, back: detail == 0);
        }
    }

    /// <summary>
    /// Menus déchets d'un sol sale : bouts de papier déchirés, tickets, capsules, touillettes. Coordonnées du papier : une place au hasard sur une
    /// grande feuille, pour que chaque bout porte autre chose ; toujours sous 1,5, au-delà le shader y lit une normale.
    /// </summary>
    public static void Scraps(VilleMeshBuilder b, int detail, int seed, int count, float spread)
    {
        var random = new Random(seed);
        var papers = new DebrisSurface();
        for (var k = 0; k < count; k++)
        {
            var a = random.NextSingle() * Tau;
            var r = spread * MathF.Sqrt(random.NextSingle());
            var at = new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r);
            var turn = random.NextSingle() * Tau;
            var kind = random.NextSingle();
            var size = 0.012f + (0.03f * random.NextSingle() * random.NextSingle());
            var place = new Vector2(random.NextSingle(), random.NextSingle()) * 1.2f;
            var x = new Vector3(MathF.Cos(turn), 0f, MathF.Sin(turn));
            var z = Vector3.Cross(x, Vector3.UnitY);
            float[] jitter = [random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle()];
            if (kind < 0.8f)
            {
                // Un bout de papier, ou un ticket long et étroit ; un bord se soulève.
                var stretch = kind > 0.68f ? 2.4f : 1f;
                var ids = new int[5];
                for (var c = 0; c < 5; c++)
                {
                    var angle = Tau * (c + (0.5f * jitter[c])) / 5f;
                    var p = new Vector2(MathF.Cos(angle) * stretch, MathF.Sin(angle)) * size * (0.7f + (0.5f * jitter[(c + 2) % 5]));
                    ids[c] = papers.Point(at + (x * p.X) + (z * p.Y) + new Vector3(0f, 0.0015f + (0.007f * jitter[c] * jitter[c]), 0f), place + p);
                }

                // De loin, un seul triangle : le plus grand.
                if (detail == 2)
                {
                    papers.Face(ids[0], ids[3], ids[2], VilleDebrisMat.Paper);
                    continue;
                }

                for (var c = 1; c < 4; c++)
                {
                    papers.Face(ids[0], ids[c + 1], ids[c], VilleDebrisMat.Paper);
                }
            }
            else if (kind < 0.92f)
            {
                // Capsule ou bouchon à plat.
                b.Tube(at + new Vector3(0f, 0.0008f, 0f), at + new Vector3(0f, 0.006f, 0f), 0.0155f, 0.0135f, Pick(detail, 12, 6, 4), VilleDebrisMat.Print, caps: true);
            }
            else
            {
                // Touillette ou paille.
                b.Tube(at + new Vector3(0f, 0.003f, 0f), at + new Vector3(0f, 0.003f, 0f) + (x * (0.11f + (0.06f * jitter[0]))), 0.0026f, 0.0026f, Pick(detail, 6, 4, 3), VilleDebrisMat.Plastic, caps: detail == 0);
            }
        }

        papers.Facets(b, back: detail == 0);
    }

    /// <summary>Éclats de verre : de petits polygones épais de 2,5 mm, à plat ou un peu relevés, serrés vers le milieu.</summary>
    public static void Shards(VilleMeshBuilder b, int detail, int seed, int count, float spread)
    {
        var random = new Random(seed);
        for (var k = 0; k < count; k++)
        {
            var a = random.NextSingle() * Tau;
            var r = spread * random.NextSingle() * MathF.Sqrt(random.NextSingle());
            var at = new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r);
            var size = 0.004f + (0.022f * random.NextSingle() * random.NextSingle() * random.NextSingle());
            var corners = 3 + random.Next(3);
            var tilt = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(random.NextSingle() - 0.5f, 0f, random.NextSingle() - 0.5f) + new Vector3(0.001f, 0f, 0f)), 0.45f * random.NextSingle());
            var ring = new Vector3[corners];
            for (var c = 0; c < corners; c++)
            {
                var angle = Tau * (c + (0.7f * random.NextSingle())) / corners;
                ring[c] = Vector3.Transform(new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle)) * (size * (0.6f + (0.8f * random.NextSingle()))), tilt);
            }

            var low = ring.Min(p => p.Y);
            var up = Vector3.Transform(Vector3.UnitY, tilt);
            for (var c = 0; c < corners; c++)
            {
                ring[c] = at + ring[c] - new Vector3(0f, low, 0f);
            }

            for (var c = 1; c + 1 < corners; c++)
            {
                b.Triangle(ring[0] + (up * 0.0025f), ring[c] + (up * 0.0025f), ring[c + 1] + (up * 0.0025f), up, VilleDebrisMat.Glass, new(3f, 0f), new(3f, 0f), new(3f, 0f));
            }

            for (var c = 0; c < corners && detail == 0; c++)
            {
                var next = ring[(c + 1) % corners];
                var out0 = Vector3.Cross(up, next - ring[c]);
                if (out0.LengthSquared() > 1e-12f)
                {
                    out0 = Vector3.Normalize(out0);
                    out0 = Vector3.Dot(out0, ring[c] - at) < 0f ? -out0 : out0;
                    b.Quad(ring[c], next, next + (up * 0.0025f), ring[c] + (up * 0.0025f), out0, VilleDebrisMat.Glass, new(3f, 0f), new(3f, 0f));
                }
            }
        }
    }

    /// <summary>
    /// Un morceau cassé (bitume, brique, plâtre) : caillou à arêtes vives, le dessus resté plat, posé sur sa face la plus large.
    /// <paramref name="small"/> : quelques centimètres une fois posé, quatre fois moins de triangles suffisent.
    /// </summary>
    public static void Chunk(VilleMeshBuilder b, int detail, int seed, float size, float mat, bool small = false)
    {
        var random = new Random(seed);
        var surface = new DebrisSurface();
        Broken(surface, random, Vector3.Zero, size, small ? Pick(detail, 1, 0, 0) : Pick(detail, 2, 1, 0), mat);
        surface.Settle();
        surface.Facets(b);
    }

    /// <summary>
    /// Gravier et miettes : beaucoup de petits morceaux, les plus gros vers le milieu ; <paramref name="spread"/> : demi-étendue en x et z. Au pied
    /// d'un mur (<paramref name="wall"/>), ils s'éclaircissent en s'éloignant de z = 0.
    /// </summary>
    public static void Rubble(VilleMeshBuilder b, int detail, int seed, int count, Vector2 spread, float largest, float mat, bool wall = false)
    {
        var random = new Random(seed);
        var surface = new DebrisSurface();
        for (var k = 0; k < count; k++)
        {
            var x = random.NextSingle() + random.NextSingle() - 1f;
            var z = wall ? random.NextSingle() * random.NextSingle() : random.NextSingle() + random.NextSingle() - 1f;
            var pick = random.NextSingle();
            var size = largest * (0.16f + (0.84f * pick * pick * pick * pick));
            var stone = new Random(random.Next());

            // Au loin, les plus petits ne font plus un pixel.
            if (detail == 2 && size < 0.4f * largest)
            {
                continue;
            }

            var one = new DebrisSurface();
            if (detail == 0 || (detail == 1 && size > 0.018f))
            {
                Broken(one, stone, Vector3.Zero, size, detail == 0 && size > 0.012f ? 1 : 0, mat);
            }
            else
            {
                Speck(one, stone, size, mat);
            }

            one.Settle();
            surface.Append(one, new Vector3(x * spread.X, 0f, (z * spread.Y) + (wall ? size : 0f)));
        }

        surface.Facets(b);
    }

    // Un grain vu de loin : une pointe sur trois côtés, sans dessous.
    private static void Speck(DebrisSurface surface, Random random, float size, float mat)
    {
        var turn = random.NextSingle() * Tau;
        var foot = new int[3];
        for (var k = 0; k < 3; k++)
        {
            var angle = turn + (Tau * (k + (0.4f * random.NextSingle())) / 3f);
            var p = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle)) * size * (0.45f + (0.15f * random.NextSingle()));
            foot[k] = surface.Point(p, new Vector2(p.X, p.Z));
        }

        var top = new Vector3(random.NextSingle() - 0.5f, 0f, random.NextSingle() - 0.5f) * size * 0.4f;
        var tip = surface.Point(top + new Vector3(0f, size * (0.35f + (0.25f * random.NextSingle())), 0f), new Vector2(top.X, top.Z));
        for (var k = 0; k < 3; k++)
        {
            surface.Face(tip, foot[(k + 1) % 3], foot[k], mat);
        }
    }

    // Un caillou anguleux autour d'un point : sphère cabossée, coupée par trois plans.
    private static void Broken(DebrisSurface surface, Random random, Vector3 center, float size, int divisions, float mat)
    {
        var noise = (uint)random.Next();
        var stretch = new Vector3(0.8f + (0.5f * random.NextSingle()), 0.5f + (0.35f * random.NextSingle()), 0.7f + (0.5f * random.NextSingle()));
        var cuts = new (Vector3 Normal, float Reach)[3];
        for (var k = 0; k < cuts.Length; k++)
        {
            var n = new Vector3(random.NextSingle() - 0.5f, k == 0 ? 0.9f : random.NextSingle() - 0.3f, random.NextSingle() - 0.5f);
            cuts[k] = (Vector3.Normalize(n), 0.3f + (0.3f * random.NextSingle()));
        }

        Sphere(surface, divisions, mat, d =>
        {
            var p = d * (0.72f + (0.62f * (Noise(d * 1.9f, noise) - 0.3f)));
            foreach (var (n, reach) in cuts)
            {
                var over = Vector3.Dot(p, n) - reach;
                if (over > 0f)
                {
                    p -= n * over;
                }
            }

            p = center + (p * stretch * size * 0.5f);
            return (p, new Vector2(p.X, p.Z));
        });
    }

    /// <summary>
    /// Planche : longueur en x, épaisseur en y, largeur en z, un peu voilée ; <paramref name="snapped"/> : un bout cassé en éclats. u le long du fil,
    /// v en travers ; les bouts ont u à partir de 100.
    /// </summary>
    public static void Plank(VilleMeshBuilder b, int detail, int seed, Vector3 size, bool snapped)
    {
        var surface = new DebrisSurface();
        Board(surface, new Random(seed), detail, new Vector3(-size.X / 2f, 0f, -size.Z / 2f), size, snapped);
        surface.Settle();
        surface.Facets(b);
    }

    /// <summary>
    /// Palette de manutention dressée contre un mur (mur en z = 0, rue vers les z positifs), le dessus vers la rue : cinq planches, trois
    /// traverses, neuf dés, trois patins ; une planche cassée, une de travers.
    /// </summary>
    public static void Pallet(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var surface = new DebrisSurface();
        const float length = 1.1f;
        const float width = 0.8f;
        const float board = 0.02f;
        const float block = 0.08f;
        for (var k = 0; k < 3; k++)
        {
            var z = -(width / 2f) + (k * ((width - 0.1f) / 2f));
            Board(surface, random, detail, new Vector3(-length / 2f, 0f, z), new Vector3(length, board, 0.1f), false);
            for (var j = 0; j < 3; j++)
            {
                var x = -(length / 2f) + (j * ((length - 0.1f) / 2f));
                Board(surface, random, detail, new Vector3(x, board, z + 0.002f), new Vector3(0.1f, block, 0.096f), false);
            }
        }

        // Traverses : en travers des dés, sous les planches du dessus.
        var cross = new DebrisSurface();
        for (var j = 0; j < 3; j++)
        {
            var x = -(length / 2f) + (j * ((length - 0.1f) / 2f));
            Board(cross, random, detail, new Vector3(-width / 2f, 0f, x), new Vector3(width, board, 0.1f), false);
        }

        cross.Move(p => new Vector3(p.Z, p.Y + board + block, -p.X));
        surface.Append(cross, Vector3.Zero);
        for (var k = 0; k < 5; k++)
        {
            var z = -(width / 2f) + (k * ((width - 0.12f) / 4f));
            var broken = k == 3;
            var size = new Vector3(broken ? length * 0.62f : length, board, 0.12f);
            Board(surface, random, detail, new Vector3(-length / 2f, (2f * board) + block, z + (k == 1 ? 0.012f : 0f)), size, broken);
        }

        // Debout sur son grand côté, un peu penchée : le pied s'écarte du mur, le haut s'y appuie.
        const float lean = 0.2f;
        var (sin, cos) = MathF.SinCos((MathF.PI / 2f) - lean);
        surface.Move(p => new Vector3(p.X, -(p.Z * sin) + (p.Y * cos), (p.Z * cos) + (p.Y * sin)));
        var back = float.MaxValue;
        surface.Move(p =>
        {
            back = MathF.Min(back, p.Z);
            return p;
        });
        surface.Move(p => p with { Z = p.Z - back + 0.004f });
        surface.Settle();
        surface.Facets(b);
    }

    // Une planche depuis son coin (x, y et z les plus petits) : voile léger, arêtes franches, tranches et bouts.
    private static void Board(DebrisSurface surface, Random random, int detail, Vector3 corner, Vector3 size, bool snapped)
    {
        var pieces = size.X > 0.3f ? Pick(detail, 6, 2, 1) : 1;
        var bow = (random.NextSingle() - 0.5f) * 0.008f * size.X;
        var twist = (random.NextSingle() - 0.5f) * 0.03f * size.X;
        var seed = random.NextSingle() * 40f;
        float[] teeth = [random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle()];
        Vector3 At(float s, float y, float t)
        {
            // Bout cassé : des dents dans le sens du fil.
            var reach = snapped && s > 0.99f ? size.X - (0.09f * teeth[(int)MathF.Round(t * 4f)]) : size.X * s;
            var lift = (bow * MathF.Sin(MathF.PI * s)) + (twist * (s - 0.5f) * (t - 0.5f));
            return corner + new Vector3(reach, (size.Y * y) + lift, size.Z * t);
        }

        var across = snapped ? 4 : 1;
        surface.Grid(pieces, across, VilleDebrisMat.Wood, (s, t) => (At(s, 1f, t), new Vector2((s * size.X) + seed, (t * size.Z) + seed)));
        surface.Grid(pieces, across, VilleDebrisMat.Wood, (s, t) => (At(1f - s, 0f, t), new Vector2(((1f - s) * size.X) + seed, (t * size.Z) + seed + 0.5f)));
        surface.Grid(pieces, 1, VilleDebrisMat.Wood, (s, t) => (At(1f - s, t, 1f), new Vector2(((1f - s) * size.X) + seed, (t * size.Y) + seed + 0.3f)));
        surface.Grid(pieces, 1, VilleDebrisMat.Wood, (s, t) => (At(s, t, 0f), new Vector2((s * size.X) + seed, (t * size.Y) + seed + 0.7f)));
        surface.Grid(across, 1, VilleDebrisMat.Wood, (s, t) => (At(1f, t, s), new Vector2(100f + (s * size.Z), t * size.Y)));
        surface.Grid(across, 1, VilleDebrisMat.Wood, (s, t) => (At(0f, t, 1f - s), new Vector2(100f + ((1f - s) * size.Z), t * size.Y)));
    }

    /// <summary>
    /// Parapluie cassé, couché sur le flanc : toile noire tendue entre huit baleines, deux baleines pliées, un panneau décousu qui pend, manche et
    /// poignée au sol. La coupole regarde vers x négatif, le manche va vers x positif.
    /// </summary>
    public static void Umbrella(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var noise = (uint)random.Next();
        const int ribs = 8;
        const float reach = 0.52f;
        const float dome = 0.17f;
        const float tilt = 1.02f;
        var hub = new Vector3(-0.2f, 0.37f, 0f);
        var axis = new Vector3(-MathF.Sin(tilt), MathF.Cos(tilt), 0f);
        var side = Vector3.UnitZ;
        var third = Vector3.Cross(axis, side);
        var broken = new[] { 2, 5 };

        // Un point de la toile : angle en baleines, distance au centre (0 à 1). Le sol l'arrête et l'étale.
        Vector3 At(float rib, float t, float inside)
        {
            var a = Tau * rib / ribs;
            var r = reach * MathF.Sin(t * 1.25f) / MathF.Sin(1.25f);
            var back = dome * t * t * 1.15f;
            var between = MathF.Abs(rib - MathF.Round(rib)) * 2f;
            back += 0.035f * between * between * t;
            r *= 1f - (0.05f * between * t);
            var p = new Vector3(r * MathF.Cos(a), -back - inside, r * MathF.Sin(a));
            foreach (var one in broken)
            {
                // Baleine cassée : au-delà du genou, elle repart vers l'intérieur et la toile s'affaisse avec elle.
                var apart = MathF.Abs(rib - one);
                apart = MathF.Min(apart, ribs - apart);
                var pull = MathF.Max(0f, 1f - apart) * Smooth(0.45f, 1f, t);
                p.Y -= 0.2f * pull;
                p.X *= 1f - (0.42f * pull);
                p.Z *= 1f - (0.42f * pull);
            }

            p.Y += 0.02f * t * (Noise(new Vector3(MathF.Cos(a) * 2f, t * 4f, MathF.Sin(a) * 2f), noise) - 0.5f);
            var world = hub + (axis * p.Y) + (side * p.X) + (third * p.Z);
            if (world.Y < 0.004f + inside)
            {
                world.X += (0.004f - world.Y) * 0.35f;
                world.Y = 0.004f + (0.004f * between);
            }

            return world;
        }

        var cloth = new DebrisSurface();
        var steps = Pick(detail, 4, 2, 1);
        var gone = 6;
        for (var k = 0; k < ribs; k++)
        {
            if (k == gone)
            {
                continue;
            }

            var from = k;
            cloth.Grid(steps, Pick(detail, 7, 3, 1), VilleDebrisMat.Cloth, (s, t) => (At(from + s, 0.03f + (0.97f * t), 0f), default));
        }

        // Le panneau décousu : tenu par le centre et une baleine, il pend.
        cloth.Grid(steps, Pick(detail, 6, 3, 1), VilleDebrisMat.Cloth, (s, t) =>
        {
            var held = At(gone + (s * 0.35f), 0.03f + (0.9f * t), 0.004f);
            var fall = 0.24f * s * t * (0.7f + (0.6f * Noise(new Vector3(s * 3f, t * 3f, 9f), noise)));
            return (held with { Y = MathF.Max(0.003f, held.Y - fall), Z = held.Z + (0.05f * s * t) }, default);
        });
        cloth.Smooth(b, 55f, back: true);
        if (detail == 2)
        {
            return;
        }

        // Baleines sous la toile, fourchettes, manche, poignée courbe.
        var sides = Pick(detail, 5, 3, 0);
        var pieces = Pick(detail, 7, 3, 0);
        var runner = hub - (axis * 0.2f);
        for (var k = 0; k < ribs; k++)
        {
            var previous = At(k, 0.02f, 0.005f);
            for (var i = 1; i <= pieces; i++)
            {
                var next = At(k, i / (float)pieces, 0.005f);
                b.Tube(previous, next, 0.0022f, 0.002f, sides, VilleDebrisMat.Metal);
                previous = next;
            }

            if (detail == 0)
            {
                b.Tube(runner, At(k, 0.5f, 0.007f), 0.002f, 0.002f, 4, VilleDebrisMat.Metal);
            }
        }

        var foot = hub - (axis * 0.62f);
        foot.Y = MathF.Max(foot.Y, 0.02f);
        b.Tube(hub + (axis * 0.05f), foot, 0.0055f, 0.0055f, Pick(detail, 8, 4, 0), VilleDebrisMat.Metal, caps: true);
        b.Tube(hub + (axis * 0.052f), hub + (axis * 0.012f), 0.004f, 0.012f, Pick(detail, 8, 4, 0), VilleDebrisMat.Plastic);
        b.Tube(runner + (axis * 0.02f), runner - (axis * 0.025f), 0.011f, 0.011f, Pick(detail, 8, 4, 0), VilleDebrisMat.Plastic, caps: true);
        var along = Vector3.Normalize(foot - hub);
        var hook = Vector3.Normalize(Vector3.Cross(along, Vector3.UnitY));
        var last = foot;
        for (var i = 1; i <= Pick(detail, 9, 4, 0); i++)
        {
            var angle = MathF.PI * 1.15f * i / Pick(detail, 9, 4, 1);
            var next = foot + (along * (0.045f + (0.034f * MathF.Sin(angle)))) + (hook * (0.034f * (1f - MathF.Cos(angle))));
            next.Y = MathF.Max(next.Y, 0.011f);
            b.Tube(last, next, 0.0095f, 0.0095f, Pick(detail, 8, 4, 0), VilleDebrisMat.Plastic, caps: true);
            last = next;
        }
    }

    /// <summary>Barquette de nourriture : bord plat, parois inclinées, fond nervuré, un coin cassé ; sans couvercle.</summary>
    public static void Tray(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var noise = (uint)random.Next();
        var half = new Vector2(0.095f, 0.065f);
        var surface = new DebrisSurface();
        float[] inset = [0f, 0.1f, 0.12f, 0.24f, 0.98f];
        float[] height = [0.03f, 0.031f, 0.029f, 0.004f, 0.004f];
        surface.Grid(Pick(detail, 28, 12, 4), 4, VilleDebrisMat.Plastic, (s, t) =>
        {
            var k = (int)MathF.Round(t * 4f);
            var a = s * Tau;

            // Rectangle aux coins ronds : super-ellipse.
            var c = MathF.Cos(a);
            var n = MathF.Sin(a);
            var round = MathF.Pow(MathF.Pow(MathF.Abs(c), 5f) + MathF.Pow(MathF.Abs(n), 5f), -0.2f);
            var p = new Vector2(c, n) * round * half * (1f - inset[k]);
            var crack = 0.022f * Smooth(0.6f, 1f, Noise(new Vector3(c * 1.4f, n * 1.4f, 2f), noise)) * (k < 3 ? 1f : 0f);
            return (new Vector3(p.X, height[k] - crack, p.Y), default);
        }, closed: true);
        surface.Settle();
        surface.Smooth(b, 40f, back: true);
        if (detail == 0)
        {
            // Une paire de baguettes jetées en travers.
            b.Tube(new Vector3(-0.12f, 0.034f, -0.03f), new Vector3(0.09f, 0.036f, 0.035f), 0.0032f, 0.0022f, 5, VilleDebrisMat.Wood, caps: true);
            b.Tube(new Vector3(-0.11f, 0.033f, -0.055f), new Vector3(0.1f, 0.004f, 0.1f), 0.0032f, 0.0022f, 5, VilleDebrisMat.Wood, caps: true);
        }
    }

    /// <summary>Paquet de cigarettes écrasé, à plat, couvercle entrouvert.</summary>
    public static void Pack(VilleMeshBuilder b, int detail, int seed)
    {
        var random = new Random(seed);
        var noise = (uint)random.Next();
        var surface = new DebrisSurface();
        var size = new Vector3(0.056f, 0.014f, 0.086f);
        for (var part = 0; part < 2; part++)
        {
            // Le corps, puis le couvercle : il bâille un peu.
            var z0 = part == 0 ? 0f : size.Z * 0.72f;
            var z1 = part == 0 ? size.Z * 0.71f : size.Z;
            var open = part * 0.35f;
            Vector3 At(float s, float y, float t)
            {
                var p = new Vector3((s - 0.5f) * size.X, size.Y * y, float.Lerp(z0, z1, t));
                var dent = Noise(new Vector3(s * 3f, part, t * 3f), noise);
                p.Y *= 0.55f + (0.75f * dent);
                p.X += 0.004f * (dent - 0.5f) * y;
                var along = p.Z - z0;
                return new Vector3(p.X, p.Y + (MathF.Sin(open) * along), z0 + (MathF.Cos(open) * along) - (size.Z / 2f));
            }

            var n = Pick(detail, 4, 2, 1);
            surface.Grid(n, n, VilleDebrisMat.Print, (s, t) => (At(s, 1f, t), new Vector2(s * 0.27f, float.Lerp(z0, z1, t))));
            surface.Grid(n, 1, VilleDebrisMat.Print, (s, t) => (At(1f - s, t, 1f), new Vector2(0.3f + (s * 0.2f), t * 0.02f)));
            surface.Grid(n, 1, VilleDebrisMat.Print, (s, t) => (At(s, t, 0f), new Vector2(0.55f + (s * 0.2f), t * 0.02f)));
            surface.Grid(n, 1, VilleDebrisMat.Print, (s, t) => (At(1f, t, s), new Vector2(0.77f, float.Lerp(z0, z1, s))));
            surface.Grid(n, 1, VilleDebrisMat.Print, (s, t) => (At(0f, t, 1f - s), new Vector2(0.88f, float.Lerp(z0, z1, 1f - s))));
        }

        surface.Settle();
        surface.Facets(b);
    }

    // Sphère en triangles égaux : un icosaèdre dont chaque face est coupée en quatre, divisions fois. at : place et motif d'après la direction.
    private static void Sphere(DebrisSurface surface, int divisions, float mat, Func<Vector3, (Vector3 P, Vector2 Uv)> at)
    {
        var g = (1f + MathF.Sqrt(5f)) / 2f;
        Vector3[] corners =
        [
            new(-1, g, 0), new(1, g, 0), new(-1, -g, 0), new(1, -g, 0), new(0, -1, g), new(0, 1, g),
            new(0, -1, -g), new(0, 1, -g), new(g, 0, -1), new(g, 0, 1), new(-g, 0, -1), new(-g, 0, 1),
        ];
        int[] faces =
        [
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        ];
        var known = new Dictionary<Vector3, int>();
        int Id(Vector3 d)
        {
            // Un point commun à deux faces n'est créé qu'une fois : les faces restent jointes.
            var key = new Vector3(MathF.Round(d.X, 4), MathF.Round(d.Y, 4), MathF.Round(d.Z, 4)) + Vector3.Zero;
            if (!known.TryGetValue(key, out var id))
            {
                var (p, uv) = at(d);
                id = surface.Point(p, uv);
                known[key] = id;
            }

            return id;
        }

        void Split(Vector3 a, Vector3 b, Vector3 c, int left)
        {
            if (left == 0)
            {
                surface.Face(Id(a), Id(b), Id(c), mat);
                return;
            }

            var ab = Vector3.Normalize(a + b);
            var bc = Vector3.Normalize(b + c);
            var ca = Vector3.Normalize(c + a);
            Split(a, ab, ca, left - 1);
            Split(ab, b, bc, left - 1);
            Split(ca, bc, c, left - 1);
            Split(ab, bc, ca, left - 1);
        }

        for (var k = 0; k < faces.Length; k += 3)
        {
            Split(Vector3.Normalize(corners[faces[k]]), Vector3.Normalize(corners[faces[k + 1]]), Vector3.Normalize(corners[faces[k + 2]]), divisions);
        }
    }

    private static int Pick(int detail, int near, int mid, int far) => detail == 0 ? near : detail == 1 ? mid : far;

    // Montée douce de 0 à 1 entre a et b (a peut être le plus grand).
    private static float Smooth(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    // Bruit de valeur en trois dimensions, de 0 à 1 : deux couches du bruit plan, mêlées selon z.
    private static float Noise(Vector3 p, uint seed)
    {
        var layer = MathF.Floor(p.Z);
        var t = p.Z - layer;
        t = t * t * (3f - (2f * t));
        var a = VilleCpuNoise.Value(p.X, p.Y, seed ^ VilleCpuNoise.Hash((uint)(int)layer));
        var b = VilleCpuNoise.Value(p.X, p.Y, seed ^ VilleCpuNoise.Hash((uint)(int)layer + 1u));
        return a + ((b - a) * t);
    }
}
