using System.Numerics;

namespace Maus.Bench.Scenes.Montagne.Cpu;

/// <summary>
/// L'air des vallées, sur le processeur : une mer de nuages en couche (épaisseur au-dessus du sol, grille de 512 × 512 sur la carte, 67 m
/// par case), qui s'écoule vers le bas comme un liquide lourd, suit le vent de vallée, puis se dissout quand le soleil chauffe les pentes ;
/// et la neige soufflée sur les crêtes exposées au vent. Pas fixes de 1/30 s : à nombre de pas égal, résultat identique, quel que soit le
/// nombre de fils (chaque case ne lit que l'état précédent).
/// </summary>
internal sealed class MontagneAir
{
    public const int Grid = 512;
    public const float Step = 1f / 30f;
    public const float CellMeters = MontagneRelief.Size * MontagneRelief.Cell / Grid;

    private readonly float[] _ground = new float[Grid * Grid];
    private readonly float[] _ridge = new float[Grid * Grid];
    private readonly Vector2[] _uphill = new Vector2[Grid * Grid];
    private readonly ParallelOptions _parallel;
    private float[] _fog = new float[Grid * Grid];
    private float[] _next = new float[Grid * Grid];
    private float[] _drift = new float[Grid * Grid];
    private float[] _driftNext = new float[Grid * Grid];
    private float[] _driftTop = new float[Grid * Grid];
    private float[] _driftTopNext = new float[Grid * Grid];

    public MontagneAir(MontagneRelief relief, int workers)
    {
        _parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, workers) };
        var ratio = MontagneRelief.Size / Grid;
        Parallel.For(0, Grid, _parallel, y =>
        {
            for (var x = 0; x < Grid; x++)
            {
                var sum = 0f;
                for (var j = 0; j < ratio; j++)
                {
                    for (var i = 0; i < ratio; i++)
                    {
                        sum += relief.Heights[(((y * ratio) + j) * MontagneRelief.Size) + (x * ratio) + i];
                    }
                }

                _ground[(y * Grid) + x] = sum / (ratio * ratio);
            }
        });

        // Crêtes : ce qui dépasse la moyenne des alentours (rayon de 4 cases) ; pente vers le haut, pour la brise montante du matin.
        Parallel.For(0, Grid, _parallel, y =>
        {
            for (var x = 0; x < Grid; x++)
            {
                var mean = 0f;
                for (var j = -4; j <= 4; j += 2)
                {
                    for (var i = -4; i <= 4; i += 2)
                    {
                        mean += Ground(x + i, y + j);
                    }
                }

                mean /= 25f;
                var i0 = (y * Grid) + x;
                _ridge[i0] = Math.Clamp((_ground[i0] - mean) / 220f, 0f, 1f);
                var gx = (Ground(x + 1, y) - Ground(x - 1, y)) / (2f * CellMeters);
                var gz = (Ground(x, y - 1) - Ground(x, y + 1)) / (2f * CellMeters);
                _uphill[i0] = new Vector2(gx, gz);
            }
        });
        Reset();
    }

    /// <summary>Pas effectués depuis le début (t = pas × <see cref="Step"/>).</summary>
    public long Steps { get; private set; }

    /// <summary>Somme de contrôle de l'état (tests de reproductibilité).</summary>
    public double Checksum
    {
        get
        {
            var sum = 0.0;
            for (var i = 0; i < _fog.Length; i += 7)
            {
                sum += _fog[i] + (_drift[i] * 0.001);
            }

            return sum;
        }
    }

    /// <summary>Haut de la mer de nuages au matin, en mètres, avant que le soleil ne la touche.</summary>
    public static float InitialTop(float x, float y) => 4020f + (110f * Noise(x * 0.021f, y * 0.021f, 3.1f)) + (40f * Noise(x * 0.09f, y * 0.09f, 7.7f));

    public void Reset()
    {
        for (var y = 0; y < Grid; y++)
        {
            for (var x = 0; x < Grid; x++)
            {
                var i = (y * Grid) + x;
                _fog[i] = MathF.Max(0f, InitialTop(x, y) - _ground[i]);
                _drift[i] = 0f;
                _driftTop[i] = _ground[i];
            }
        }

        Steps = 0;
    }

    /// <summary>Un pas de <paramref name="dt"/> secondes de la scène (1/30 s, ou plus en rattrapage pendant une mesure).</summary>
    public void Advance(float dt)
    {
        var time = (float)((Steps * (double)Step) + dt);
        var heat = MontagneSky.Heating(time);
        var wind = MontagneSky.Wind(time);
        var sun = MontagneSky.SunDirection(time);
        var fog = _fog;
        var next = _next;
        var drift = _drift;
        var driftNext = _driftNext;
        var driftTop = _driftTop;
        var driftTopNext = _driftTopNext;

        Parallel.For(0, Grid, _parallel, y =>
        {
            for (var x = 0; x < Grid; x++)
            {
                var i = (y * Grid) + x;
                var g = _ground[i];

                // Vent de vallée : le vent général, plus la brise qui remonte les pentes quand le soleil chauffe. Advection semi-lagrangienne.
                var up = _uphill[i];
                var flow = wind + (up * (heat * 9f));
                var sx = x - (flow.X * dt * 6f / CellMeters);
                var sy = y + (flow.Y * dt * 6f / CellMeters);
                var f = Sample(fog, sx, sy);

                // Écoulement vers le bas : la couche cherche son niveau, de la surface la plus haute vers la plus basse (voisins, état précédent).
                var surface = g + f;
                var exchange = 0f;
                exchange += Exchange(fog, x - 1, y, surface, f);
                exchange += Exchange(fog, x + 1, y, surface, f);
                exchange += Exchange(fog, x, y - 1, surface, f);
                exchange += Exchange(fog, x, y + 1, surface, f);
                f += exchange * MathF.Min(1f, dt * 4f);

                // Le soleil chauffe : la couche fond par le haut, plus vite sur les pentes tournées vers lui et au bord, en lambeaux.
                var facing = Math.Clamp((-(up.X * sun.X) - (up.Y * sun.Z)) * 2.5f, 0f, 1f);
                var tatter = 0.55f + (0.9f * Noise((x * 0.05f) + (time * 0.02f), (y * 0.05f) - (time * 0.013f), 1.7f));
                var thin = f < 60f ? 1.8f : 1f;
                var melt = heat * (9f + (16f * facing)) * tatter * thin;

                // Avant le soleil, l'air froid continue de s'amasser au fond des vallées.
                var cool = (1f - heat) * 0.3f * (1f - _ridge[i]) * (g < 3900f ? 1f : 0f);
                next[i] = Math.Clamp(f + ((cool - melt) * dt), 0f, 1400f);

                // Neige soufflée : arrachée aux crêtes exposées et enneigées (au-dessus de 5 400 m) par rafales, puis emportée sous le vent
                // en panache qui s'efface ; son altitude voyage avec elle.
                var wx = x - (wind.X * dt * 6f / CellMeters);
                var wy = y + (wind.Y * dt * 6f / CellMeters);
                var carried = Sample(drift, wx, wy) * (1f - MathF.Min(1f, dt * 0.05f));
                var carriedTop = Sample(driftTop, wx, wy);
                var exposed = _ridge[i] * Math.Clamp((g - 5400f) / 600f, 0f, 1f);
                var gust = Noise((x * 0.08f) - (time * wind.X * 0.012f), (y * 0.08f) + (time * wind.Y * 0.012f), 5.3f);
                var lifted = exposed * Math.Clamp((gust - 0.35f) * 2.2f, 0f, 1f) * (wind.Length() / 12f);
                var total = MathF.Max(carried, lifted);
                driftNext[i] = carried + ((total - carried) * MathF.Min(1f, dt * 3f));
                driftTopNext[i] = lifted > carried ? g + 40f : MathF.Max(carriedTop, g + 20f);
            }
        });

        _next = fog;
        _fog = next;
        (_drift, _driftNext) = (driftNext, drift);
        (_driftTop, _driftTopNext) = (driftTopNext, driftTop);
        Steps += Math.Max(1L, (long)MathF.Round(dt / Step));
    }

    /// <summary>
    /// Recopie le résultat pour la carte, par case : haut de la mer de nuages (mètres ; 200 m sous le sol sans nuage), neige soufflée
    /// (0 à 1), altitude du panache, épaisseur de la couche.
    /// </summary>
    public void Publish(Vector4[] into)
    {
        var fog = _fog;
        var drift = _drift;
        var driftTop = _driftTop;
        Parallel.For(0, Grid, _parallel, y =>
        {
            for (var x = 0; x < Grid; x++)
            {
                var i = (y * Grid) + x;
                into[i] = new Vector4(fog[i] > 0.5f ? _ground[i] + fog[i] : _ground[i] - 200f, drift[i], driftTop[i], fog[i]);
            }
        });
    }

    /// <summary>
    /// Échange avec un voisin : un huitième de la différence de surface, jamais plus que ce que contient la case qui donne. Le voisin
    /// calcule la même quantité de son côté : rien ne se crée ni ne se perd.
    /// </summary>
    private float Exchange(float[] fog, int x, int y, float surface, float own)
    {
        var j = (Math.Clamp(y, 0, Grid - 1) * Grid) + Math.Clamp(x, 0, Grid - 1);
        var other = _ground[j] + fog[j];
        return other > surface
            ? MathF.Min(fog[j], other - surface) * 0.125f
            : -MathF.Min(own, surface - other) * 0.125f;
    }

    private float Ground(int x, int y) => _ground[(Math.Clamp(y, 0, Grid - 1) * Grid) + Math.Clamp(x, 0, Grid - 1)];

    private static float Sample(float[] field, float x, float y)
    {
        x = Math.Clamp(x, 0f, Grid - 1.001f);
        y = Math.Clamp(y, 0f, Grid - 1.001f);
        var x0 = (int)x;
        var y0 = (int)y;
        var fx = x - x0;
        var fy = y - y0;
        var i = (y0 * Grid) + x0;
        var top = field[i] + ((field[i + 1] - field[i]) * fx);
        var bottom = field[i + Grid] + ((field[i + Grid + 1] - field[i + Grid]) * fx);
        return top + ((bottom - top) * fy);
    }

    /// <summary>Bruit de valeur 2D lissé (0 à 1), déterministe.</summary>
    internal static float Noise(float x, float y, float seed)
    {
        var ix = MathF.Floor(x);
        var iy = MathF.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        fx = fx * fx * (3f - (2f * fx));
        fy = fy * fy * (3f - (2f * fy));
        var a = Hash(ix, iy, seed);
        var b = Hash(ix + 1f, iy, seed);
        var c = Hash(ix, iy + 1f, seed);
        var d = Hash(ix + 1f, iy + 1f, seed);
        return a + ((b - a) * fx) + ((c - a) * fy) + ((a - b - c + d) * fx * fy);
    }

    private static float Hash(float x, float y, float seed)
    {
        var h = (uint)(int)x * 1597334677u ^ (uint)(int)y * 3812015801u ^ (uint)(seed * 1000f) * 2798796415u;
        h = (h ^ (h >> 16)) * 2246822519u;
        h ^= h >> 13;
        return (h & 0xFFFFFF) / 16777215f;
    }
}
