using System.Numerics;

namespace Maus.Bench.Scenes.Gouttes;

/// <summary>
/// Les gouttes posées sur la vitre, simulées par le processeur en temps physique : la pluie en dépose (avec quelques éclats autour),
/// la buée les fait grossir lentement, deux gouttes qui se touchent fusionnent (volume gardé, centre de masse), une goutte trop lourde
/// pour l'accroche du verre glisse. Elle suit les défauts du verre (champ d'accroche fixe, d'où des chemins qui serpentent et que
/// les suivantes reprennent), avale ce qu'elle rencontre, laisse derrière elle un chapelet de petites gouttes et un sillon étroit où
/// la brume de gouttelettes est balayée. La forme de chaque goutte (contour accroché, poids vers le bas, queue quand elle glisse) est
/// tirée par la carte d'après son enregistrement. Un seul fil, ordre fixe : même résultat à chaque lancement. Rejouée depuis le début
/// après un saut.
/// </summary>
internal sealed class GouttesGlass
{
    /// <summary>Gouttes au plus.</summary>
    public const int MaxDrops = 4000;

    /// <summary>Enregistrements publiés au plus (un par goutte), deux float4 chacun.</summary>
    public const int MaxRecords = MaxDrops;

    /// <summary>Cases de la vitre pour la carte, et places par case.</summary>
    public const float CellSize = 0.25f;
    public const int Slots = 12;

    /// <summary>
    /// Portée d'une goutte sur la carte, en rayons de contact : contour, poids, et le cerne sans brume qui l'entoure ; une goutte qui
    /// glisse traîne une queue. Les mêmes valeurs que DropReach dans gouttes_glass.hlsli.
    /// </summary>
    public const float ReachResting = 2.0f;
    public const float ReachSliding = 3.7f;

    /// <summary>Texels de la buée essuyée (cm).</summary>
    public const float WipeTexel = 0.025f;

    /// <summary>Premier pas de la vitre : elle a déjà pris la pluie avant le début.</summary>
    public const long FirstTick = -600;

    private const float MergeCell = 0.6f;

    private readonly List<GlassDrop> _drops = new(MaxDrops + 64);
    private readonly RainImpact[] _scratch = new RainImpact[8];
    private readonly int[] _cellHead;
    private readonly int[] _next = new int[MaxDrops + 64];
    private readonly int _mergeU;
    private readonly int _mergeV;
    private long _tick = long.MinValue;

    public GouttesGlass()
    {
        CellsU = (int)MathF.Ceiling(GouttesWorld.PanelWidth / CellSize);
        CellsV = (int)MathF.Ceiling(GouttesWorld.PanelHeight / CellSize);
        WipeU = (int)MathF.Ceiling(GouttesWorld.PanelWidth / WipeTexel);
        WipeV = (int)MathF.Ceiling(GouttesWorld.PanelHeight / WipeTexel);
        Wipe = new float[WipeU * WipeV];
        Film = new float[WipeU * WipeV];
        _mergeU = (int)MathF.Ceiling(GouttesWorld.PanelWidth / MergeCell) + 2;
        _mergeV = (int)MathF.Ceiling(GouttesWorld.PanelHeight / MergeCell) + 4;
        _cellHead = new int[_mergeU * _mergeV];
    }

    public int CellsU { get; }

    public int CellsV { get; }

    public int WipeU { get; }

    public int WipeV { get; }

    /// <summary>Buée essuyée, de 0 (buée entière) à 1 (verre propre).</summary>
    public float[] Wipe { get; }

    /// <summary>Film d'eau mince laissé au milieu de la traînée, de 0 à 1 (épaisseur pleine).</summary>
    public float[] Film { get; }

    public int Count => _drops.Count;

    public long Tick => _tick;

    public int Sliding { get; private set; }

    public long Merges { get; private set; }

    /// <summary>Rejoue la vitre depuis <see cref="FirstTick"/> jusqu'à <paramref name="target"/>.</summary>
    public long Reset(long target)
    {
        _drops.Clear();
        Array.Clear(Wipe);
        Array.Clear(Film);
        Merges = 0;
        Seed();
        _tick = Math.Min(FirstTick, target);
        long units = 0;
        while (_tick < target)
        {
            units += Advance(_tick + 1);
        }

        return units;
    }

    /// <summary>Avance d'un pas, jusqu'à <paramref name="tick"/>.</summary>
    public long Advance(long tick)
    {
        var dt = (float)(GouttesRain.PhysicalTimeOf(tick) - GouttesRain.PhysicalTimeOf(tick - 1));
        Rain(tick - 1);
        Move(dt);
        Merge();
        Decay(dt);
        _tick = tick;
        return _drops.Count;
    }

    /// <summary>
    /// Gouttes pour la carte, deux float4 chacune : (u, v, rayon de contact, angle de contact), (glisse, direction, tirage, vitesse).
    /// Cases : numéro + 1 des gouttes qui touchent la case (cerne compris), les plus grosses d'abord gardées quand elle est pleine.
    /// Masque : un mot par texel, brume balayée en bas, film du sillon en haut (demi-flottants).
    /// </summary>
    public int Publish(Vector4[] records, uint[] cells, uint[] wipe)
    {
        var count = 0;
        Array.Clear(cells);
        foreach (var drop in _drops)
        {
            if (count + 1 > records.Length / 2)
            {
                break;
            }

            Write(records, cells, count++, drop.U, drop.V, drop.ContactRadius, drop.Angle, drop.Sliding ? 1f : 0f, drop.Direction, drop.Seed, drop.Sliding ? drop.Speed : 0f);
        }

        for (var k = 0; k < Wipe.Length; k++)
        {
            wipe[k] = BitConverter.HalfToUInt16Bits((Half)Wipe[k]) | ((uint)BitConverter.HalfToUInt16Bits((Half)Film[k]) << 16);
        }

        return count;
    }

    public ulong Checksum()
    {
        ulong sum = 1469598103934665603UL;
        foreach (var drop in _drops)
        {
            sum = unchecked((sum ^ (uint)BitConverter.SingleToInt32Bits(drop.U + drop.V + drop.Volume)) * 1099511628211UL);
        }

        return sum;
    }

    /// <summary>Volume total d'eau sur la vitre (cm³), pour les essais.</summary>
    public double TotalVolume()
    {
        double sum = 0;
        foreach (var drop in _drops)
        {
            sum += drop.Volume;
        }

        return sum;
    }

    /// <summary>Copie des gouttes (essais).</summary>
    public GlassDrop[] Snapshot() => [.. _drops];

    /// <summary>Ajoute une goutte (essais et pluie).</summary>
    public void Add(GlassDrop drop)
    {
        if (_drops.Count < MaxDrops)
        {
            _drops.Add(drop);
        }
    }

    /// <summary>Champ d'accroche fixe du verre, dans [0, 1] : défauts, poussières, traces sèches.</summary>
    public static float Pinning(float u, float v)
    {
        return (0.6f * ValueNoise(u * 1.1f, v * 1.1f)) + (0.4f * ValueNoise((u * 3.7f) + 17f, (v * 3.7f) + 5f));
    }

    private static void Write(Vector4[] records, uint[] cells, int index, float u, float v, float r, float angle, float sliding, float direction, float seed, float speed)
    {
        records[2 * index] = new Vector4(u, v, r, angle);
        records[(2 * index) + 1] = new Vector4(sliding, direction, seed, speed);
        var reach = (r * (sliding > 0.5f ? ReachSliding : ReachResting)) + 0.01f;
        var cellsU = (int)MathF.Ceiling(GouttesWorld.PanelWidth / CellSize);
        var cellsV = (int)MathF.Ceiling(GouttesWorld.PanelHeight / CellSize);
        var i0 = Math.Max((int)MathF.Floor((u - reach) / CellSize), 0);
        var i1 = Math.Min((int)MathF.Floor((u + reach) / CellSize), cellsU - 1);
        var j0 = Math.Max((int)MathF.Floor((v - reach) / CellSize), 0);
        var j1 = Math.Min((int)MathF.Floor((v + reach) / CellSize), cellsV - 1);
        for (var j = j0; j <= j1; j++)
        {
            for (var i = i0; i <= i1; i++)
            {
                var start = ((j * cellsU) + i) * Slots;
                var placed = false;
                for (var k = 0; k < Slots; k++)
                {
                    if (cells[start + k] == 0)
                    {
                        cells[start + k] = (uint)index + 1;
                        placed = true;
                        break;
                    }
                }

                if (!placed)
                {
                    // Case pleine : la plus petite cède sa place si celle-ci est plus grosse.
                    var smallest = 0;
                    for (var k = 1; k < Slots; k++)
                    {
                        if (records[2 * (cells[start + k] - 1)].Z < records[2 * (cells[start + smallest] - 1)].Z)
                        {
                            smallest = k;
                        }
                    }

                    if (records[2 * (cells[start + smallest] - 1)].Z < r)
                    {
                        cells[start + smallest] = (uint)index + 1;
                    }
                }
            }
        }
    }

    private void Seed()
    {
        // La vitre au début : gouttes de toutes tailles, loi à longue traîne (beaucoup de petites, des moyennes, quelques grosses).
        // Les gouttelettes plus fines que 0,2 mm sont la brume, tirée par la carte.
        for (var i = 0; i < 2200; i++)
        {
            var u = GouttesRain.Unit(-1, i, 60) * GouttesWorld.PanelWidth;
            var v = GouttesRain.Unit(-1, i, 61) * GouttesWorld.PanelHeight;
            var size = GouttesRain.Unit(-1, i, 62);
            var r = 0.018f * MathF.Pow(10f, 1.05f * size * size);
            var drop = GlassDrop.Create(u, v, r, GouttesRain.Unit(-1, i, 63));
            drop.ContactRadiusLimit(0.9f * CriticalRadius(drop));
            Add(drop);
        }

        for (var t = 0; t < 30; t++)
        {
            var u = GouttesRain.Unit(-2, t, 64) * GouttesWorld.PanelWidth;
            var v = GouttesWorld.PanelHeight * (0.4f + (0.6f * GouttesRain.Unit(-2, t, 65)));
            // Anciens sillons étroits, que la brume a commencé à reprendre ; un chapelet de petites gouttes au milieu.
            var strength = 0.45f + (0.35f * GouttesRain.Unit(-2, t, 66));
            var width = 0.025f + (0.035f * GouttesRain.Unit(-2, t, 67));
            var travel = 0f;
            var gap = 0.12f;
            while (v > 0f)
            {
                var direction = PathDirection(u, v);
                u += MathF.Cos(direction) * 0.025f;
                v += MathF.Sin(direction) * 0.025f;
                travel += 0.025f;
                StampWipe(u, v, width, strength);
                if (travel > gap)
                {
                    travel = 0f;
                    var key = (int)(v * 100) + (t * 1000);
                    var seed = GouttesRain.Unit(-3, key, 68);
                    gap = 0.08f + (0.3f * GouttesRain.Unit(-3, key, 69));
                    Add(GlassDrop.Create(u + ((seed - 0.5f) * 0.6f * width), v, 0.012f + (0.022f * seed * seed), seed));
                }
            }
        }
    }

    private void Rain(long tick)
    {
        var count = GouttesRain.ImpactsOf(tick, _scratch);
        for (var i = 0; i < count; i++)
        {
            var impact = _scratch[i];
            if (!impact.OnPanel || impact.U < 0f || impact.U > GouttesWorld.PanelWidth)
            {
                continue;
            }

            var a = impact.Radius;
            var volume = 0.8f * (4f / 3f) * MathF.PI * a * a * a;
            Add(GlassDrop.FromVolume(impact.U, impact.V, volume, impact.Seed));
            if (a > 0.1f)
            {
                // Éclats autour du point touché.
                for (var k = 0; k < 3; k++)
                {
                    var angle = GouttesRain.Unit(tick, (i * 8) + k, 70) * MathF.Tau;
                    var distance = 0.25f + (0.35f * GouttesRain.Unit(tick, (i * 8) + k, 71));
                    Add(GlassDrop.FromVolume(impact.U + (MathF.Cos(angle) * distance), impact.V + (MathF.Sin(angle) * distance), 0.012f * volume, impact.Seed + k));
                }
            }
        }
    }

    private static float CriticalRadius(GlassDrop drop) => 0.1f + (0.07f * Pinning(drop.U, drop.V)) + (0.03f * drop.Seed);

    /// <summary>
    /// Sens de la pente (vers le bas) dévié par les défauts du verre : une dérive lente, étirée dans le sens de la pente, et de petits
    /// crans. Les chemins descendent presque droit en serpentant à peine, et les gouttes suivantes les reprennent.
    /// </summary>
    private static float PathDirection(float u, float v)
    {
        const float e = 0.2f;
        var drift = (ValueNoise(((u + e) * 0.7f) + 31f, v * 0.3f) - ValueNoise(((u - e) * 0.7f) + 31f, v * 0.3f)) / (2f * e);
        var notch = (Pinning(u + 0.05f, v) - Pinning(u - 0.05f, v)) / 0.1f;
        return (-MathF.PI / 2f) - Math.Clamp((0.35f * drift) + (0.05f * notch), -0.3f, 0.3f);
    }

    private void Move(float dt)
    {
        var sliding = 0;
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_drops);
        var residues = 0;
        Span<GlassDrop> left = stackalloc GlassDrop[64];
        for (var i = 0; i < span.Length; i++)
        {
            ref var drop = ref span[i];
            var r = drop.ContactRadius;
            var critical = CriticalRadius(drop);
            if (!drop.Sliding && r > critical)
            {
                drop.Sliding = true;
            }
            else if (drop.Sliding && r < 0.82f * critical)
            {
                drop.Sliding = false;
            }

            if (!drop.Sliding)
            {
                drop.Speed = 0f;
                // Condensation : croissance réglée par la diffusion de la vapeur, proportionnelle au rayon (une goutte de 2 mm prend
                // 2e-5 cm³ par seconde) ; les petites gouttes laissées dans un sillon restent petites.
                drop.Volume += 2e-4f * r * dt * (1f + drop.Seed);
                continue;
            }

            sliding++;
            var target = MathF.Min((6f * MathF.Pow(MathF.Max((r / critical) - 0.8f, 0f), 0.7f)) + 1.2f, 10f);
            drop.Speed += (target - drop.Speed) * MathF.Min(1f, dt * 6f);
            drop.Direction = PathDirection(drop.U, drop.V);
            var (s, c) = MathF.SinCos(drop.Direction);
            var step = drop.Speed * dt;
            drop.U += c * step;
            drop.V += s * step;
            drop.Travel += step;
            // Sillon étroit : la goutte balaie la brume sur un peu plus de la moitié de sa largeur et y laisse un film très mince.
            StampWipe(drop.U, drop.V, 0.34f * r, 1f);
            StampFilm(drop.U - (c * r), drop.V - (s * r), MathF.Max(0.12f * r, 0.02f));
            if (drop.Travel > drop.NextBead && residues < left.Length)
            {
                // Petite goutte laissée au milieu du sillon, assez loin derrière pour ne pas y refondre aussitôt.
                drop.Travel = 0f;
                var key = (long)(drop.U * 1000f);
                var index = (int)(drop.V * 1000f);
                drop.NextBead = 0.09f + (0.3f * GouttesRain.Unit(key, index, 73));
                var size = GouttesRain.Unit(key, index, 74);
                var share = MathF.Min(0.015f * drop.Volume, 5e-6f) * (0.15f + (0.85f * size * size));
                var bead = GlassDrop.FromVolume(0f, 0f, share, GouttesRain.Unit(key, index, 75));
                var back = (1.08f * (r + bead.ContactRadius)) + 0.01f;
                var side = (GouttesRain.Unit(key, index, 72) - 0.5f) * 0.5f * r;
                drop.Volume -= share;
                bead.U = drop.U - (c * back) - (s * side);
                bead.V = drop.V - (s * back) + (c * side);
                left[residues++] = bead;
            }
        }

        for (var k = 0; k < residues; k++)
        {
            Add(left[k]);
        }

        Sliding = sliding;
    }

    private void Merge()
    {
        Array.Fill(_cellHead, -1);
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_drops);
        for (var i = 0; i < span.Length; i++)
        {
            var cell = MergeCellOf(span[i].U, span[i].V);
            _next[i] = _cellHead[cell];
            _cellHead[cell] = i;
        }

        for (var i = 0; i < span.Length; i++)
        {
            ref var a = ref span[i];
            if (a.Volume <= 0f)
            {
                continue;
            }

            var ci = Math.Clamp((int)MathF.Floor(a.U / MergeCell) + 1, 0, _mergeU - 1);
            var cj = Math.Clamp((int)MathF.Floor(a.V / MergeCell) + 2, 0, _mergeV - 1);
            for (var dj = -1; dj <= 1; dj++)
            {
                for (var di = -1; di <= 1; di++)
                {
                    var u = ci + di;
                    var v = cj + dj;
                    if (u < 0 || v < 0 || u >= _mergeU || v >= _mergeV)
                    {
                        continue;
                    }

                    for (var j = _cellHead[(v * _mergeU) + u]; j >= 0; j = _next[j])
                    {
                        if (j <= i)
                        {
                            continue;
                        }

                        ref var b = ref span[j];
                        if (b.Volume <= 0f || a.Volume <= 0f)
                        {
                            continue;
                        }

                        var du = b.U - a.U;
                        var dv = b.V - a.V;
                        var reach = 1.02f * (a.ContactRadius + b.ContactRadius);
                        if ((du * du) + (dv * dv) < reach * reach)
                        {
                            ref var keep = ref a.Volume >= b.Volume ? ref a : ref b;
                            ref var gone = ref a.Volume >= b.Volume ? ref b : ref a;
                            var total = keep.Volume + gone.Volume;
                            keep.U = ((keep.U * keep.Volume) + (gone.U * gone.Volume)) / total;
                            keep.V = ((keep.V * keep.Volume) + (gone.V * gone.Volume)) / total;
                            keep.Volume = total;
                            keep.Sliding |= gone.Sliding;
                            keep.Speed = MathF.Max(keep.Speed, gone.Speed);
                            gone.Volume = 0f;
                            Merges++;
                        }
                    }
                }
            }
        }

        // Retire les gouttes fondues, tombées dans l'eau ou sorties de la vitre ; l'ordre reste le même.
        _drops.RemoveAll(d => d.Volume <= 0f || d.V < -0.05f || d.U < -0.5f || d.U > GouttesWorld.PanelWidth + 0.5f || d.V > GouttesWorld.PanelHeight + 1f);
    }

    private int MergeCellOf(float u, float v)
    {
        var i = Math.Clamp((int)MathF.Floor(u / MergeCell) + 1, 0, _mergeU - 1);
        var j = Math.Clamp((int)MathF.Floor(v / MergeCell) + 2, 0, _mergeV - 1);
        return (j * _mergeU) + i;
    }

    private void StampWipe(float u, float v, float radius, float strength)
    {
        var ci = u / WipeTexel;
        var cj = v / WipeTexel;
        var reach = radius / WipeTexel;
        var i0 = Math.Max((int)(ci - reach), 0);
        var i1 = Math.Min((int)(ci + reach) + 1, WipeU - 1);
        var j0 = Math.Max((int)(cj - reach), 0);
        var j1 = Math.Min((int)(cj + reach) + 1, WipeV - 1);
        for (var j = j0; j <= j1; j++)
        {
            for (var i = i0; i <= i1; i++)
            {
                var du = (i + 0.5f - ci) / reach;
                var dv = (j + 0.5f - cj) / reach;
                var q = (du * du) + (dv * dv);
                if (q < 1f)
                {
                    var k = (j * WipeU) + i;
                    Wipe[k] = MathF.Max(Wipe[k], strength * (1f - (q * q)));
                }
            }
        }
    }

    /// <summary>Film mince au milieu de la traînée : bombé (1 au centre), continu d'un pas à l'autre.</summary>
    private void StampFilm(float u, float v, float radius)
    {
        var ci = u / WipeTexel;
        var cj = v / WipeTexel;
        var reach = radius / WipeTexel;
        var i0 = Math.Max((int)(ci - reach), 0);
        var i1 = Math.Min((int)(ci + reach) + 1, WipeU - 1);
        var j0 = Math.Max((int)(cj - reach), 0);
        var j1 = Math.Min((int)(cj + reach) + 1, WipeV - 1);
        for (var j = j0; j <= j1; j++)
        {
            for (var i = i0; i <= i1; i++)
            {
                var du = (i + 0.5f - ci) / reach;
                var dv = (j + 0.5f - cj) / reach;
                var q = (du * du) + (dv * dv);
                if (q < 1f)
                {
                    var k = (j * WipeU) + i;
                    Film[k] = MathF.Max(Film[k], 1f - q);
                }
            }
        }
    }

    private void Decay(float dt)
    {
        // La buée revient lentement là où le verre a été essuyé ; le film de la traînée sèche plus vite.
        var keep = MathF.Exp(-0.12f * dt);
        var dry = MathF.Exp(-0.25f * dt);
        var wipe = Wipe.AsSpan();
        var film = Film.AsSpan();
        for (var k = 0; k < wipe.Length; k++)
        {
            wipe[k] *= keep;
            film[k] *= dry;
        }
    }

    private static float ValueNoise(float x, float y)
    {
        var ix = (int)MathF.Floor(x);
        var iy = (int)MathF.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        var sx = fx * fx * (3f - (2f * fx));
        var sy = fy * fy * (3f - (2f * fy));
        var a = GouttesRain.Unit(ix, iy, 90);
        var b = GouttesRain.Unit(ix + 1, iy, 90);
        var c = GouttesRain.Unit(ix, iy + 1, 90);
        var d = GouttesRain.Unit(ix + 1, iy + 1, 90);
        return a + ((b - a) * sx) + ((c - a) * sy) + ((a - b - c + d) * sx * sy);
    }
}

/// <summary>Une goutte de la vitre : place (u, v en cm), volume (cm³), angle de contact (rad), tirage, glissade.</summary>
internal struct GlassDrop
{
    public float U;
    public float V;
    public float Volume;
    public float Angle;
    public float Seed;
    public float Speed;
    public float Direction;
    public float Travel;
    public float NextBead;
    public bool Sliding;

    /// <summary>Rayon de contact d'une calotte de sphère de ce volume à cet angle : V = π R³ (2 − 3 cos θ + cos³ θ) / (3 sin³ θ).</summary>
    public readonly float ContactRadius
    {
        get
        {
            var (s, c) = MathF.SinCos(Angle);
            var shape = MathF.PI * (2f - (3f * c) + (c * c * c)) / (3f * s * s * s);
            return MathF.Cbrt(Volume / shape);
        }
    }

    public static GlassDrop FromVolume(float u, float v, float volume, float seed) => new()
    {
        U = u,
        V = v,
        Volume = volume,
        // Angle de contact de l'eau de pluie sur un verre de fenêtre un peu gras : 36 à 56 degrés. Assez bombées pour faire lentille
        // (image renversée du fond), pas assez pour piéger la lumière.
        Angle = 0.62f + (0.36f * (seed - MathF.Floor(seed))),
        Seed = seed - MathF.Floor(seed),
        Direction = -MathF.PI / 2f,
        NextBead = 0.15f,
    };

    public static GlassDrop Create(float u, float v, float contactRadius, float seed)
    {
        var drop = FromVolume(u, v, 0f, seed);
        drop.ContactRadiusLimit(contactRadius, force: true);
        return drop;
    }

    /// <summary>Ramène le rayon de contact à <paramref name="radius"/> (au plus, ou exactement si <paramref name="force"/>).</summary>
    public void ContactRadiusLimit(float radius, bool force = false)
    {
        if (force || ContactRadius > radius)
        {
            var (s, c) = MathF.SinCos(Angle);
            Volume = MathF.PI * (2f - (3f * c) + (c * c * c)) / (3f * s * s * s) * radius * radius * radius;
        }
    }
}
