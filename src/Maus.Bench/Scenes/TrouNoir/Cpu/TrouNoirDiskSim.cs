using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.TrouNoir;

/// <summary>
/// Le gaz du disque, simulé par le processeur : des centaines de milliers de particules en orbite dans le potentiel de Paczyński et
/// Wiita, poussées par une turbulence qui tourne avec le gaz, freinées vers l'orbite képlérienne (viscosité : le gaz chauffe et
/// tombe lentement vers le trou), recyclées en amas chauds qui s'étirent en arcs. À chaque publication, elles sont comptées dans la
/// grille polaire <see cref="TrouNoirGrid"/> : densité, chauffage, hauteur et épaisseur, que le shader du disque lit.
/// Pas fixes de 1/60 s : plus de 500 pas par orbite au bord intérieur. Mêmes pas donnent même résultat, quel que soit le nombre de fils : chaque particule ne dépend que d'elle-même
/// et du champ de turbulence, et les sommes de la grille se font en entiers.
/// </summary>
internal sealed class TrouNoirDiskSim
{
    public const int TicksPerSecond = 60;
    public const float Step = 1f / TicksPerSecond;

    /// <summary>Pas simulés avant l'instant demandé, après un saut : les premiers amas ont le temps de s'étirer.</summary>
    public const int WarmupTicks = 120;

    private const int TurbRings = 48;
    private const int TurbSectors = 128;
    private const int TurbModes = 12;
    private const int DepositSlots = 8;
    private const int StepChunk = 8192;
    private const float FixedScale = 1024f;

    // Recyclage : durée de vie moyenne d'une particule, et tranche de temps où les amas partent d'un même point.
    private const float Lifetime = 20f;
    private const int ClusterTicks = 30;
    private const int Clusters = 24;

    private readonly int _count;
    private readonly TrouNoirGrid _grid;
    private readonly float[] _x;
    private readonly float[] _z;
    private readonly float[] _y;
    private readonly float[] _vx;
    private readonly float[] _vz;
    private readonly float[] _vy;
    private readonly float[] _heat;
    private readonly float[] _height;
    private readonly int[] _cell;
    private readonly float[] _turbRadial = new float[TurbRings * TurbSectors];
    private readonly float[] _turbTangent = new float[TurbRings * TurbSectors];
    private readonly Mode[] _modes = new Mode[TurbModes];
    private readonly int[] _slots;
    private readonly float[] _density;
    private readonly float[] _heatMean;
    private readonly float[] _heightMean;
    private readonly float[] _spread;
    private readonly float[] _ringMean;
    private readonly Action<int> _stepBody;
    private readonly Action<int> _turbBody;
    private readonly Action<int> _depositBody;
    private readonly Action<int> _reduceBody;
    private readonly Action<int> _packBody;
    private readonly uint _recycleThreshold;
    private VilleCpuPool? _pool;
    private long _tick;
    private float _time;
    private uint[]? _packTarget;

    public TrouNoirDiskSim(bool light)
    {
        _count = light ? 65_536 : 786_432;
        _grid = TrouNoirGrid.For(light);
        _x = new float[_count];
        _z = new float[_count];
        _y = new float[_count];
        _vx = new float[_count];
        _vz = new float[_count];
        _vy = new float[_count];
        _heat = new float[_count];
        _height = new float[_count];
        _cell = new int[_count];
        _slots = new int[DepositSlots * _grid.Cells * 4];
        _density = new float[_grid.Cells];
        _heatMean = new float[_grid.Cells];
        _heightMean = new float[_grid.Cells];
        _spread = new float[_grid.Cells];
        _ringMean = new float[_grid.Rings];
        _recycleThreshold = (uint)(uint.MaxValue / (Lifetime * TicksPerSecond));
        _stepBody = StepChunkAt;
        _turbBody = TurbulenceRing;
        _depositBody = Deposit;
        _reduceBody = Reduce;
        _packBody = Pack;
        for (var k = 0; k < TurbModes; k++)
        {
            var h = Hash((uint)k * 0x9E3779B9u ^ 0x7F4A7C15u);
            _modes[k] = new Mode(
                1 + (int)(h % 7u),
                -5f + (10f * Unit(Hash(h))),
                2.5f + (4f * Unit(Hash(h ^ 0x51u))),
                10f * Unit(Hash(h ^ 0xA3u)),
                0.5f + Unit(Hash(h ^ 0x3Cu)));
        }
    }

    public int Count => _count;

    public TrouNoirGrid Grid => _grid;

    /// <summary>Une fois, sur le fil du processeur : le calcul à plusieurs fils passe par <paramref name="pool"/>.</summary>
    public void Prepare(VilleCpuPool pool) => _pool = pool;

    /// <summary>Saut dans le temps : état de départ calculé depuis les seuls numéros des particules, puis <see cref="WarmupTicks"/> pas jusqu'à <paramref name="tick"/>.</summary>
    /// <returns>Unités de travail faites (particules avancées d'un pas).</returns>
    public long Reset(long tick)
    {
        var start = tick - WarmupTicks;
        var startTime = start * Step;
        for (var i = 0; i < _count; i++)
        {
            var h = Hash((uint)i * 2654435761u ^ 0x2545F491u);
            var r = SampleRadius(Unit(h));
            var phi = (Unit(Hash(h)) * 2f * MathF.PI) + (TrouNoirDisk.Omega(r) * startTime);
            var y = Gauss(Hash(h ^ 0xB5u), Hash(h ^ 0x6Du)) * TrouNoirDisk.HalfThickness(r) * 0.7f;
            Place(i, r, phi, y, 0.3f * Unit(Hash(h ^ 0x1Fu)));
        }

        _tick = start;
        var units = 0L;
        while (_tick < tick)
        {
            units += Advance(_tick + 1);
        }

        return units;
    }

    /// <summary>Un pas de 1/60 s, le numéro <paramref name="tick"/>. N'alloue rien.</summary>
    /// <returns>Unités de travail faites.</returns>
    public long Advance(long tick)
    {
        _tick = tick;
        _time = tick * Step;
        _pool!.Run(TurbRings, _turbBody);
        _pool.Run((_count + StepChunk - 1) / StepChunk, _stepBody);
        return _count;
    }

    /// <summary>Compte les particules dans la grille et la réécrit entière dans <paramref name="cells"/> (deux mots par case).</summary>
    /// <returns>Unités de travail faites.</returns>
    public long Publish(uint[] cells)
    {
        _pool!.Run(DepositSlots, _depositBody);
        _pool.Run(_grid.Rings, _reduceBody);
        _packTarget = cells;
        _pool.Run(_grid.Rings, _packBody);
        _packTarget = null;
        return _count + (2L * _grid.Cells);
    }

    /// <summary>Somme de contrôle de l'état : prouve que deux calculs du même pas donnent la même chose.</summary>
    public ulong Checksum()
    {
        var hash = 14695981039346656037UL;
        for (var i = 0; i < _count; i += 97)
        {
            hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(_x[i])) * 1099511628211UL;
            hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(_heat[i])) * 1099511628211UL;
        }

        return hash;
    }

    /// <summary>Chauffage moyen d'un échantillon de particules (bilan).</summary>
    public float MeanHeat()
    {
        var sum = 0.0;
        for (var i = 0; i < _count; i += 61)
        {
            sum += _heat[i];
        }

        return (float)(sum / ((_count + 60) / 61));
    }

    // Nombre de particules par tranche de rayon ∝ Σ(r) r, avec Σ ∝ r^-0,6 : inverse de la fonction de répartition.
    private static float SampleRadius(float u)
    {
        const float a = 2.6f;
        const float b = 17f;
        const float p = 1.4f;
        var low = MathF.Pow(a, p);
        return MathF.Pow(low + (u * (MathF.Pow(b, p) - low)), 1f / p);
    }

    private void Place(int i, float r, float phi, float y, float heat)
    {
        var (s, c) = MathF.SinCos(phi);
        var v = MathF.Sqrt(TrouNoirDisk.Gm * r) / (r - 1f);
        _x[i] = r * c;
        _z[i] = r * s;
        _y[i] = y;
        _vx[i] = -v * s;
        _vz[i] = v * c;
        _vy[i] = 0f;
        _heat[i] = heat;
    }

    // Champ de turbulence de ce pas : modes en spirale qui naissent, tournent avec le gaz et s'éteignent, chacun à son rythme.
    private void TurbulenceRing(int ring)
    {
        var r = MathF.Exp(TrouNoirGrid.LogMin + ((ring + 0.5f) / TurbRings * TrouNoirGrid.LogSpan));
        var logR = MathF.Log(r);
        var omega = TrouNoirDisk.Omega(r);
        var gravity = TrouNoirDisk.Gm / ((r - 1f) * (r - 1f));
        Span<float> envelope = stackalloc float[TurbModes];
        Span<float> shift = stackalloc float[TurbModes];
        for (var k = 0; k < TurbModes; k++)
        {
            var mode = _modes[k];
            var clock = _time + mode.Offset;
            var epoch = MathF.Floor(clock / mode.Life);
            var age = clock - (epoch * mode.Life);
            var bell = MathF.Sin(MathF.PI * age / mode.Life);
            envelope[k] = bell * bell * mode.Amplitude * gravity * 0.035f;
            shift[k] = (Unit(Hash((uint)k ^ ((uint)(int)epoch * 2246822519u))) * 2f * MathF.PI) + (mode.Radial * logR) - (mode.M * omega * age);
        }

        var row = ring * TurbSectors;
        for (var j = 0; j < TurbSectors; j++)
        {
            var phi = (j + 0.5f) / TurbSectors * 2f * MathF.PI;
            var radial = 0f;
            var tangent = 0f;
            for (var k = 0; k < TurbModes; k++)
            {
                var (s, c) = MathF.SinCos((_modes[k].M * phi) + shift[k]);
                radial += envelope[k] * c;
                tangent += envelope[k] * s * 0.5f;
            }

            _turbRadial[row + j] = radial;
            _turbTangent[row + j] = tangent;
        }
    }

    private void StepChunkAt(int chunk)
    {
        var end = Math.Min(_count, (chunk + 1) * StepChunk);
        var grid = _grid;
        var ringScale = grid.Rings / TrouNoirGrid.LogSpan;
        var turbScale = TurbRings / TrouNoirGrid.LogSpan;
        var sectorScale = grid.Sectors / (2f * MathF.PI);
        var turbSectorScale = TurbSectors / (2f * MathF.PI);
        var gm = TrouNoirDisk.Gm;
        for (var i = chunk * StepChunk; i < end; i++)
        {
            var x = _x[i];
            var z = _z[i];
            var y = _y[i];
            var vx = _vx[i];
            var vz = _vz[i];
            var vy = _vy[i];
            var r = MathF.Sqrt((x * x) + (z * z));
            var inv = 1f / r;
            var rx = x * inv;
            var rz = z * inv;
            var logR = MathF.Log(r) - TrouNoirGrid.LogMin;
            var phi = Atan2(z, x);
            if (phi < 0f)
            {
                phi += 2f * MathF.PI;
            }

            // Gravité et rappel vers le plan du disque.
            var rm = r - 1f;
            var gravity = gm / (rm * rm);
            var omega2 = gravity * inv;
            var omega = MathF.Sqrt(omega2);
            var ax = -gravity * rx;
            var az = -gravity * rz;
            var ay = (-omega2 * y) - (0.6f * omega * vy);

            // Turbulence : lecture bilinéaire du champ de ce pas.
            var tr = Math.Clamp((logR * turbScale) - 0.5f, 0f, TurbRings - 1.001f);
            var ts = (phi * turbSectorScale) - 0.5f;
            var r0 = (int)tr;
            var fr = tr - r0;
            var s0 = (int)MathF.Floor(ts);
            var fs = ts - s0;
            s0 = (s0 + TurbSectors) % TurbSectors;
            var s1 = (s0 + 1) % TurbSectors;
            var a0 = r0 * TurbSectors;
            var a1 = Math.Min(r0 + 1, TurbRings - 1) * TurbSectors;
            var radial = Bilinear(_turbRadial, a0 + s0, a0 + s1, a1 + s0, a1 + s1, fs, fr);
            var tangent = Bilinear(_turbTangent, a0 + s0, a0 + s1, a1 + s0, a1 + s1, fs, fr);

            // Viscosité : la vitesse revient vers l'orbite képlérienne, avec une lente chute vers le trou ; l'écart chauffe le gaz.
            var vk = omega * r;
            var vr = (vx * rx) + (vz * rz);
            var vt = (vz * rx) - (vx * rz);
            var dvr = vr + (0.012f * vk);
            var dvt = vt - vk;
            var nu = 0.3f * omega;
            radial -= nu * dvr;
            tangent -= nu * dvt;
            ax += (radial * rx) - (tangent * rz);
            az += (radial * rz) + (tangent * rx);

            var stir = ((dvr * dvr) + (dvt * dvt)) / (vk * vk);
            var heat = _heat[i];
            heat += (0.5f * omega * ((700f * stir) - heat)) * Step;

            // Pas symplectique : vitesse puis position.
            vx += ax * Step;
            vz += az * Step;
            vy += ay * Step;
            x += vx * Step;
            z += vz * Step;
            y += vy * Step;

            _x[i] = x;
            _z[i] = z;
            _y[i] = y;
            _vx[i] = vx;
            _vz[i] = vz;
            _vy[i] = vy;
            _heat[i] = heat;

            var thickness = TrouNoirDisk.HalfThickness(r);
            _height[i] = y / thickness;
            var ring = (int)(logR * ringScale);
            var sector = (int)(phi * sectorScale);
            _cell[i] = ring < 0 || ring >= grid.Rings ? -1 : (ring * grid.Sectors) + Math.Min(sector, grid.Sectors - 1);

            // Tombé sous le bord intérieur, parti trop loin ou trop haut, ou en fin de vie : recyclé.
            var h = Hash((uint)i ^ ((uint)_tick * 0x27D4EB2Fu));
            if (r < 2.2f || r > 20f || MathF.Abs(y) > 5f * thickness || h < _recycleThreshold)
            {
                Respawn(i, h);
            }
        }
    }

    // Moitié des recyclés en amas chauds, partis d'un même point pendant une demi-seconde : la rotation différentielle les étire en arcs.
    private void Respawn(int i, uint h)
    {
        var id = Hash((uint)i * 0x85EBCA6Bu);
        if ((id & 1u) == 0u)
        {
            var r = SampleRadius(Unit(Hash(h ^ 0x9Bu)));
            var phi = Unit(Hash(h ^ 0x4Du)) * 2f * MathF.PI;
            Place(i, r, phi, Gauss(Hash(h ^ 0x13u), Hash(h ^ 0xE1u)) * TrouNoirDisk.HalfThickness(r) * 0.7f, 0.2f);
            _cell[i] = -1;
            return;
        }

        var epoch = (uint)(_tick / ClusterTicks);
        var cluster = Hash(((id >> 1) % Clusters) ^ (epoch * 0x165667B1u));
        var center = SampleRadius(Unit(cluster));
        var spread = 0.12f + (0.035f * center);
        var rr = center + (Gauss(Hash(h ^ 0x21u), Hash(h ^ 0x77u)) * spread);
        var angle = (Unit(Hash(cluster ^ 0x5Au)) * 2f * MathF.PI) + (Gauss(Hash(h ^ 0x3Bu), Hash(h ^ 0xC7u)) * spread / center);
        var heat = 2f + (2.5f * Unit(Hash(cluster ^ 0xF0u)));
        Place(i, MathF.Max(rr, 2.6f), angle, Gauss(Hash(h ^ 0x55u), Hash(h ^ 0x99u)) * TrouNoirDisk.HalfThickness(rr) * 0.5f, heat);
        _cell[i] = -1;
    }

    private void Deposit(int slot)
    {
        var per = (_count + DepositSlots - 1) / DepositSlots;
        var end = Math.Min(_count, (slot + 1) * per);
        var baseIndex = slot * _grid.Cells * 4;
        var slots = _slots;
        for (var i = slot * per; i < end; i++)
        {
            var cell = _cell[i];
            if (cell < 0)
            {
                continue;
            }

            var y = Math.Clamp(_height[i], -4f, 4f);
            var k = baseIndex + (cell * 4);
            slots[k]++;
            slots[k + 1] += (int)(MathF.Min(_heat[i], 16f) * FixedScale);
            slots[k + 2] += (int)(y * FixedScale);
            slots[k + 3] += (int)(y * y * FixedScale);
        }
    }

    // Somme des exemplaires, remis à zéro au passage ; moyennes par case et compte moyen de l'anneau.
    private void Reduce(int ring)
    {
        var cells = _grid.Cells;
        var row = ring * _grid.Sectors;
        var total = 0f;
        for (var j = 0; j < _grid.Sectors; j++)
        {
            var cell = row + j;
            long n = 0, heat = 0, y = 0, y2 = 0;
            for (var s = 0; s < DepositSlots; s++)
            {
                var k = ((s * cells) + cell) * 4;
                n += _slots[k];
                heat += _slots[k + 1];
                y += _slots[k + 2];
                y2 += _slots[k + 3];
                _slots[k] = 0;
                _slots[k + 1] = 0;
                _slots[k + 2] = 0;
                _slots[k + 3] = 0;
            }

            _density[cell] = n;
            total += n;
            if (n > 0)
            {
                var mean = y / FixedScale / n;
                _heatMean[cell] = heat / FixedScale / n;
                _heightMean[cell] = mean;
                _spread[cell] = MathF.Sqrt(MathF.Max((y2 / FixedScale / n) - (mean * mean), 0f));
            }
            else
            {
                _heatMean[cell] = 0f;
                _heightMean[cell] = 0f;
                _spread[cell] = 0f;
            }
        }

        _ringMean[ring] = total / _grid.Sectors;
    }

    // Flou de 3 × 3 cases (le bruit de comptage reste en grain fin), densité rapportée à la moyenne de l'anneau, en demi-flottants.
    private void Pack(int ring)
    {
        var sectors = _grid.Sectors;
        var target = _packTarget!;
        var up = Math.Max(ring - 1, 0);
        var down = Math.Min(ring + 1, _grid.Rings - 1);
        var mean = (_ringMean[up] + (2f * _ringMean[ring]) + _ringMean[down]) * 0.25f;
        var scale = mean > 0.05f ? 1f / mean : 0f;
        for (var j = 0; j < sectors; j++)
        {
            var left = (j + sectors - 1) % sectors;
            var right = (j + 1) % sectors;
            var n = 0f;
            var heat = 0f;
            var height = 0f;
            var spread = 0f;
            var weight = 0f;
            for (var dr = -1; dr <= 1; dr++)
            {
                var row = Math.Clamp(ring + dr, 0, _grid.Rings - 1) * sectors;
                var wr = dr == 0 ? 2f : 1f;
                Accumulate(row + left, wr, ref n, ref heat, ref height, ref spread, ref weight);
                Accumulate(row + j, wr * 2f, ref n, ref heat, ref height, ref spread, ref weight);
                Accumulate(row + right, wr, ref n, ref heat, ref height, ref spread, ref weight);
            }

            var density = n / 16f * scale;
            var w = MathF.Max(weight, 1e-3f);
            var cell = (ring * sectors) + j;
            target[cell * 2] = Pack(MathF.Min(density, 8f), weight > 0f ? MathF.Min(heat / w, 16f) : 0f);
            target[(cell * 2) + 1] = Pack(weight > 0f ? height / w : 0f, weight > 0f ? spread / w : 1f);
        }
    }

    private void Accumulate(int cell, float w, ref float n, ref float heat, ref float height, ref float spread, ref float weight)
    {
        var count = _density[cell];
        n += count * w;
        if (count > 0f)
        {
            var wc = w * count;
            heat += _heatMean[cell] * wc;
            height += _heightMean[cell] * wc;
            spread += _spread[cell] * wc;
            weight += wc;
        }
    }

    private static uint Pack(float low, float high) =>
        BitConverter.HalfToUInt16Bits((Half)low) | ((uint)BitConverter.HalfToUInt16Bits((Half)high) << 16);

    private static float Bilinear(float[] field, int a, int b, int c, int d, float fx, float fy)
    {
        var top = field[a] + ((field[b] - field[a]) * fx);
        var bottom = field[c] + ((field[d] - field[c]) * fx);
        return top + ((bottom - top) * fy);
    }

    // Arc tangente rapide (erreur sous 0,01 degré) : appelée pour chaque particule à chaque pas.
    private static float Atan2(float y, float x)
    {
        var ax = MathF.Abs(x);
        var ay = MathF.Abs(y);
        var a = MathF.Min(ax, ay) / MathF.Max(MathF.Max(ax, ay), 1e-20f);
        var s = a * a;
        var r = ((((((-0.0464964749f * s) + 0.15931422f) * s) - 0.327622764f) * s) * a) + a;
        if (ay > ax)
        {
            r = (MathF.PI / 2f) - r;
        }

        if (x < 0f)
        {
            r = MathF.PI - r;
        }

        return y < 0f ? -r : r;
    }

    private static float Gauss(uint a, uint b)
    {
        var u = MathF.Max(Unit(a), 1e-7f);
        return MathF.Sqrt(-2f * MathF.Log(u)) * MathF.Cos(2f * MathF.PI * Unit(b));
    }

    private static float Unit(uint h) => (h >> 8) * (1f / 16777216f);

    private static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }

    private readonly record struct Mode(int M, float Radial, float Life, float Offset, float Amplitude);
}
