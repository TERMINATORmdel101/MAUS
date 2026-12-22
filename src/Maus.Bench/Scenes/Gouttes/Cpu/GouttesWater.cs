using System.Numerics;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Gouttes;

/// <summary>
/// La surface de l'eau, simulée par le processeur : équation des ondes amortie avec un terme de capillarité (∂²h/∂t² = c²∇²h − β∇⁴h − γ ∂h/∂t),
/// sur une grille de 1 024 × 1 024 (512 × 512 en mode léger) qui couvre 36 cm. Le terme en ∇⁴ rend les ondes courtes plus rapides, comme
/// celles que tend la surface de l'eau : un impact laisse un train d'anneaux, pas un seul. Chaque impact y entre quand son cratère se
/// referme ; la goutte du jet, quand elle retombe. Pas de Verlet, sous-pas réglés sur la condition de stabilité, bord absorbant.
/// Calcul ligne par ligne sur plusieurs fils : le résultat ne dépend pas du nombre de fils.
/// </summary>
internal sealed class GouttesWater
{
    /// <summary>Vitesse des ondes (cm/s physiques) : celle d'ondes capillaires de quelques millimètres.</summary>
    public const float WaveSpeed = 20f;

    /// <summary>Amortissement (par seconde physique).</summary>
    public const float Damping = 5f;

    /// <summary>Profondeur dans le passé des impacts encore à faire entrer (pas de la scène).</summary>
    public const int LookBack = 520;

    /// <summary>Durée physique rejouée après un saut : les anneaux plus anciens sont déjà presque éteints.</summary>
    public const double WarmSeconds = 0.4;

    private const int Sponge = 24;
    private const float Courant = 0.38f;

    private readonly float[] _height;
    private readonly float[] _previous;
    private readonly float[] _laplacian;
    private readonly float[] _sponge;
    private readonly float[] _rowMin;
    private readonly float[] _rowMax;
    private readonly RainImpact[] _scratch = new RainImpact[8];
    private readonly Action<int> _laplacianRow;
    private readonly Action<int> _stepRow;
    private readonly Action<int> _packRow;
    private uint[]? _packTarget;
    private float _dt;
    private long _tick = long.MinValue;

    public GouttesWater(bool light)
    {
        Size = light ? 512 : 1024;
        Spacing = GouttesWorld.GridSize / Size;
        var cells = Size * Size;
        _height = new float[cells];
        _previous = new float[cells];
        _laplacian = new float[cells];
        _sponge = new float[Size];
        _rowMin = new float[Size];
        _rowMax = new float[Size];
        for (var i = 0; i < Size; i++)
        {
            var edge = Math.Min(i, Size - 1 - i);
            var s = Math.Max(0f, (Sponge - edge) / (float)Sponge);
            _sponge[i] = s * s;
        }

        _laplacianRow = LaplacianRow;
        _stepRow = StepRow;
        _packRow = PackRow;
    }

    /// <summary>Texels par côté.</summary>
    public int Size { get; }

    /// <summary>Pas de la grille (cm).</summary>
    public float Spacing { get; }

    public long Tick => _tick;

    /// <summary>Repart de zéro et rejoue les <see cref="WarmSeconds"/> physiques avant <paramref name="target"/> : même état quel que soit le passé.</summary>
    public long Reset(long target, VilleCpuPool pool)
    {
        Array.Clear(_height);
        Array.Clear(_previous);
        var goal = GouttesRain.PhysicalTimeOf(target);
        var start = target;
        while (goal - GouttesRain.PhysicalTimeOf(start) < WarmSeconds && target - start < 4000)
        {
            start--;
        }

        _tick = start;
        long units = 0;
        while (_tick < target)
        {
            units += Advance(_tick + 1, pool);
        }

        return units;
    }

    /// <summary>Avance jusqu'au pas <paramref name="tick"/> (le suivant de l'état actuel) ; rend le nombre de cases calculées.</summary>
    public long Advance(long tick, VilleCpuPool pool)
    {
        var p0 = GouttesRain.PhysicalTimeOf(tick - 1);
        var p1 = GouttesRain.PhysicalTimeOf(tick);
        Inject(tick, p0, p1);
        var span = (float)(p1 - p0);
        var steps = Math.Max(1, (int)MathF.Ceiling(WaveSpeed * span / (Courant * Spacing)));
        _dt = span / steps;
        for (var s = 0; s < steps; s++)
        {
            pool.Run(Size, _laplacianRow);
            pool.Run(Size, _stepRow);
        }

        _tick = tick;
        return 2L * steps * Size * Size;
    }

    /// <summary>Hauteurs en demi-flottants, deux par mot ; rend les hauteurs extrêmes.</summary>
    public long Publish(uint[] packed, VilleCpuPool pool, out float min, out float max)
    {
        _packTarget = packed;
        pool.Run(Size, _packRow);
        min = 0f;
        max = 0f;
        for (var j = 0; j < Size; j++)
        {
            min = Math.Min(min, _rowMin[j]);
            max = Math.Max(max, _rowMax[j]);
        }

        return Size * (long)Size;
    }

    /// <summary>Hauteur d'une case (essais).</summary>
    public float HeightAt(int i, int j) => _height[(j * Size) + i];

    public ulong Checksum()
    {
        ulong sum = 1469598103934665603UL;
        for (var k = 0; k < _height.Length; k += 97)
        {
            sum = unchecked((sum ^ (uint)BitConverter.SingleToInt32Bits(_height[k])) * 1099511628211UL);
        }

        return sum;
    }

    /// <summary>Énergie relative de la surface (somme des carrés des hauteurs), pour le bilan.</summary>
    public double Energy()
    {
        double sum = 0;
        foreach (var h in _height)
        {
            sum += h * h;
        }

        return sum;
    }

    private void Inject(long tick, double from, double to)
    {
        for (var k = tick - LookBack; k <= tick; k++)
        {
            var count = GouttesRain.ImpactsOf(k, _scratch);
            for (var i = 0; i < count; i++)
            {
                var impact = _scratch[i];
                if (impact.OnPanel)
                {
                    continue;
                }

                var a = impact.Radius;
                var big = GouttesImpact.Big(a);
                var wave = impact.Time + GouttesImpact.WaveStart;
                if (wave > from && wave <= to)
                {
                    Stamp(impact.Point.X, impact.Point.Z, 0.22f * a * (0.5f + big), (1.8f * a) + 0.08f);
                }

                var landing = GouttesImpact.JetLanding(a);
                if (landing > 0f && impact.Time + landing > from && impact.Time + landing <= to)
                {
                    Stamp(impact.Point.X, impact.Point.Z, 0.07f * a * (0.5f + big), (0.5f * a) + 0.06f);
                }
            }
        }
    }

    /// <summary>Creux au centre, bourrelet autour, vitesse nulle : l'onde part d'elle-même.</summary>
    private void Stamp(float x, float z, float amplitude, float radius)
    {
        var ci = (x - GouttesWorld.GridOrigin.X) / Spacing;
        var cj = (z - GouttesWorld.GridOrigin.Y) / Spacing;
        var reach = (int)MathF.Ceiling(2.2f * radius / Spacing);
        var i0 = Math.Max((int)ci - reach, 1);
        var i1 = Math.Min((int)ci + reach, Size - 2);
        var j0 = Math.Max((int)cj - reach, 1);
        var j1 = Math.Min((int)cj + reach, Size - 2);
        var inv = 1f / (radius * radius);
        for (var j = j0; j <= j1; j++)
        {
            for (var i = i0; i <= i1; i++)
            {
                var dx = (i - ci) * Spacing;
                var dz = (j - cj) * Spacing;
                var q = ((dx * dx) + (dz * dz)) * inv;
                var dh = amplitude * ((2f * q) - 1f) * MathF.Exp(-2f * q);
                var k = (j * Size) + i;
                _height[k] += dh;
                _previous[k] += dh;
            }
        }
    }

    private void LaplacianRow(int j)
    {
        var n = Size;
        var h = _height.AsSpan();
        var lap = _laplacian.AsSpan(j * n, n);
        var row = h.Slice(j * n, n);
        var up = h.Slice(Math.Max(j - 1, 0) * n, n);
        var down = h.Slice(Math.Min(j + 1, n - 1) * n, n);
        var inv = 1f / (Spacing * Spacing);
        var width = Vector<float>.Count;
        var vInv = new Vector<float>(inv);
        var four = new Vector<float>(4f);
        var i = 1;
        for (; i + width <= n - 1; i += width)
        {
            var centre = new Vector<float>(row[i..]);
            var sum = new Vector<float>(row[(i - 1)..]) + new Vector<float>(row[(i + 1)..]) + new Vector<float>(up[i..]) + new Vector<float>(down[i..]);
            ((sum - (four * centre)) * vInv).CopyTo(lap[i..]);
        }

        for (; i < n - 1; i++)
        {
            lap[i] = (row[i - 1] + row[i + 1] + up[i] + down[i] - (4f * row[i])) * inv;
        }

        lap[0] = (row[1] + row[0] + up[0] + down[0] - (4f * row[0])) * inv;
        lap[n - 1] = (row[n - 2] + row[n - 1] + up[n - 1] + down[n - 1] - (4f * row[n - 1])) * inv;
    }

    private void StepRow(int j)
    {
        var n = Size;
        var dt = _dt;
        var c2 = WaveSpeed * WaveSpeed;
        var beta = 0.25f * c2 * Spacing * Spacing;
        var inv = 1f / (Spacing * Spacing);
        var lap = _laplacian.AsSpan();
        var l = lap.Slice(j * n, n);
        var lu = lap.Slice(Math.Max(j - 1, 0) * n, n);
        var ld = lap.Slice(Math.Min(j + 1, n - 1) * n, n);
        var h = _height.AsSpan(j * n, n);
        var hp = _previous.AsSpan(j * n, n);
        var sponge = _sponge.AsSpan();
        var spongeRow = _sponge[j];
        var width = Vector<float>.Count;
        var vInv = new Vector<float>(inv);
        var four = new Vector<float>(4f);
        var vRow = new Vector<float>(spongeRow);
        var vDamping = new Vector<float>(Damping);
        var vEdge = new Vector<float>(90f);
        var vDt = new Vector<float>(dt);
        var vDt2 = new Vector<float>(dt * dt);
        var vC2 = new Vector<float>(c2);
        var vBeta = new Vector<float>(beta);
        var i = 1;
        for (; i + width <= n - 1; i += width)
        {
            var centre = new Vector<float>(l[i..]);
            var bilap = (new Vector<float>(l[(i - 1)..]) + new Vector<float>(l[(i + 1)..]) + new Vector<float>(lu[i..]) + new Vector<float>(ld[i..]) - (four * centre)) * vInv;
            var gamma = vDamping + (vEdge * Vector.Max(vRow, new Vector<float>(sponge[i..])));
            var current = new Vector<float>(h[i..]);
            var next = current + ((current - new Vector<float>(hp[i..])) * (Vector<float>.One - (gamma * vDt))) + (vDt2 * ((vC2 * centre) - (vBeta * bilap)));
            current.CopyTo(hp[i..]);
            next.CopyTo(h[i..]);
        }

        // Bords de la ligne et reste du découpage, case par case.
        for (var k = i; k <= n; k++)
        {
            var c = k == n ? 0 : k;
            var left = l[Math.Max(c - 1, 0)];
            var right = l[Math.Min(c + 1, n - 1)];
            var bilap = (left + right + lu[c] + ld[c] - (4f * l[c])) * inv;
            var gamma = Damping + (90f * Math.Max(spongeRow, sponge[c]));
            var current = h[c];
            var next = current + ((current - hp[c]) * (1f - (gamma * dt))) + (dt * dt * ((c2 * l[c]) - (beta * bilap)));
            hp[c] = current;
            h[c] = next;
        }
    }

    private void PackRow(int j)
    {
        var n = Size;
        var row = _height.AsSpan(j * n, n);
        var target = _packTarget!.AsSpan((j * n) >> 1, n >> 1);
        var min = 0f;
        var max = 0f;
        for (var i = 0; i < n; i += 2)
        {
            var a = row[i];
            var b = row[i + 1];
            min = Math.Min(min, Math.Min(a, b));
            max = Math.Max(max, Math.Max(a, b));
            target[i >> 1] = BitConverter.HalfToUInt16Bits((Half)a) | ((uint)BitConverter.HalfToUInt16Bits((Half)b) << 16);
        }

        _rowMin[j] = min;
        _rowMax[j] = max;
    }
}
