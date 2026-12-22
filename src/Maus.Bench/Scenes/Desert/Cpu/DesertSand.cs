using System.Numerics;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Le travail du processeur, tout entier utile à l'image : le vent près du sol et des millions de grains de sable qu'il emporte.
/// Vent : champ de rafales sur une grille de 2 m (advection, relaxation vers une turbulence figée emportée par le vent moyen, projection
/// sans divergence par itérations de Jacobi), accéléré sur les dos au vent et abrité derrière les crêtes (calculé une fois d'après le sol).
/// Rafales qui passent (enveloppe emportée par le vent) et tourbillons de poussière qui naissent, dérivent et s'éteignent.
/// Grains : saltation (envol au-delà d'un seuil de vitesse de frottement, par traînées qui serpentent, bonds balistiques freinés par
/// l'air, rebonds ou dépôt à l'impact) et suspension des plus fins (vitesse verticale turbulente de Langevin), dont ceux que le
/// décollement arrache aux crêtes (panaches). Deux populations : les grains de la fenêtre des voiles
/// (96 × 128 m, qui suit la caméra), dont la densité nourrit les voiles au sol, et une boîte serrée autour de la caméra, dont les grains en
/// l'air devant l'objectif sont dessinés un à un. Chaque grain ne dépend que de son numéro et du pas : même résultat à tout nombre de fils.
/// </summary>
internal sealed class DesertSand
{
    public const int TicksPerSecond = 30;
    public const float Step = 1f / TicksPerSecond;

    // Région fixe du sol et du vent, autour de tout le trajet : 128 m en x autour du couloir, z de -24 à 264.
    private const float RegionZ0 = -24f;
    private const float RegionCell = 0.5f;
    private const int RegionWidth = 256;
    private const int RegionLength = 576;
    private const float WindCell = 2f;
    private const int WindWidth = 64;
    private const int WindLength = 144;
    private const int Jacobi = 10;

    // Vent prêt à lire par les grains, à chaque pas : grille de 1 m, rafales et exposition comprises.
    private const float FieldCell = 1f;
    private const int FieldWidth = 128;
    private const int FieldLength = 288;
    private const int TableSize = 256;
    private const int Chunk = 8192;

    // Tourbillons de poussière : six à la fois, nés tour à tour sur un cycle de 14 s, près du trajet de la caméra.
    private const int Whirls = 6;
    private const float WhirlCycle = 14f;

    // Vent et sable (sable fin d'erg, 0,2 à 0,3 mm) : constante de von Kármán, rugosité, seuil de mise en mouvement.
    private const float Kappa = 0.4f;
    private const float Roughness = 0.002f;
    private const float SaltationRoughness = 0.0001f;
    private const float Threshold = 0.24f;
    private const float EntrainRate = 0.07f;
    private const float Drag = 2.4f;
    private const float FineFall = 0.25f;
    private const float Gravity = 9.81f;

    // Retombée des panaches dans la boîte de la caméra (par seconde et par grain posé, au plus fort de la tempête) : le sable arraché aux
    // crêtes en amont redescend partout, même à l'abri, où le vent du lieu ne soulève rien.
    private const float FalloutRate = 0.04f;

    private static readonly float FrictionPerWind = Kappa / MathF.Log(10f / Roughness);

    // Bord de la région en x : centré sur le couloir de la caméra.
    private static readonly float RegionX0 = DesertCamera.PathOffset - 64f;

    private readonly float[] _ground = new float[RegionWidth * RegionLength];
    private readonly float[] _exposure = new float[RegionWidth * RegionLength];
    private readonly float[] _windU = new float[WindWidth * WindLength];
    private readonly float[] _windV = new float[WindWidth * WindLength];
    private readonly float[] _tempU = new float[WindWidth * WindLength];
    private readonly float[] _tempV = new float[WindWidth * WindLength];
    private readonly float[] _pressure = new float[WindWidth * WindLength];
    private readonly float[] _pressureNext = new float[WindWidth * WindLength];
    private readonly float[] _divergence = new float[WindWidth * WindLength];
    private readonly float[] _fieldX = new float[FieldWidth * FieldLength];
    private readonly float[] _fieldZ = new float[FieldWidth * FieldLength];
    private readonly float[] _fieldLift = new float[FieldWidth * FieldLength];
    private readonly Vector4[] _whirls = new Vector4[Whirls];
    private readonly float[] _table = new float[TableSize * TableSize];
    private readonly int[] _veilCount = new int[DesertCpuFrame.VeilCells];
    private readonly int[] _veilFine = new int[DesertCpuFrame.VeilCells];
    private float[] _x = [];
    private float[] _y = [];
    private float[] _z = [];
    private float[] _vx = [];
    private float[] _vy = [];
    private float[] _vz = [];
    private float[] _w = [];
    private byte[] _state = [];
    private int[] _chunkGrains = [];
    private VilleCpuPool? _pool;
    private int _windowCount;
    private int _count;
    private bool _light;

    // État du pas en cours, lu par les corps des calculs à plusieurs fils (délégués gardés : rien à allouer par pas).
    private long _tick;
    private float _wind;
    private float _drift;
    private float _fallout;
    private Vector2 _veilOrigin;
    private Vector2 _boxOrigin;
    private VilleCpuView _view;
    private DesertCpuFrame? _output;
    private Action<int>? _windAdvect;
    private Action<int>? _windDivergence;
    private Action<int>? _windJacobi;
    private Action<int>? _windProject;
    private Action<int>? _windField;
    private Action<int>? _particles;
    private Action<int>? _seed;
    private Action<int>? _clearVeil;
    private Action<int>? _deposit;
    private Action<int>? _packVeil;
    private Action<int>? _countGrains;
    private Action<int>? _writeGrains;

    /// <summary>Grains de la fenêtre des voiles.</summary>
    public int WindowGrains => _windowCount;

    /// <summary>Tous les grains simulés.</summary>
    public int Grains => _count;

    /// <summary>
    /// Une fois, sur le fil du processeur : sol, abri du vent, grains. Mode léger : dix fois moins de grains. La boîte de la caméra, plus
    /// peuplée que la fenêtre, donne des grains nombreux devant l'objectif.
    /// </summary>
    public void Prepare(VilleCpuPool pool, bool light)
    {
        _pool = pool;
        _light = light;
        _windowCount = light ? 150_000 : 1_500_000;
        var box = light ? 60_000 : 600_000;
        _count = _windowCount + box;
        _x = new float[_count];
        _y = new float[_count];
        _z = new float[_count];
        _vx = new float[_count];
        _vy = new float[_count];
        _vz = new float[_count];
        _w = new float[_count];
        _state = new byte[_count];
        _chunkGrains = new int[ChunkCount(box) + 1];

        _windAdvect = AdvectWindRow;
        _windDivergence = DivergenceRow;
        _windJacobi = JacobiRow;
        _windProject = ProjectRow;
        _windField = FieldRow;
        for (var i = 0; i < _table.Length; i++)
        {
            _table[i] = (Unit(DesertTerrain.Hash((uint)i * 2654435761u ^ 0x5BD1E995u)) * 2f) - 1f;
        }
        _particles = ParticleChunk;
        _seed = SeedChunk;
        _clearVeil = ClearVeilRow;
        _deposit = DepositChunk;
        _packVeil = PackVeilRow;
        _countGrains = CountGrainChunk;
        _writeGrains = WriteGrainChunk;

        pool.Run(RegionLength, GroundRow);
        pool.Run(RegionLength, ExposureRow);
    }

    /// <summary>Saut dans le temps : grains tirés d'après l'état établi à ce vent, puis deux tiers de seconde de calcul pour qu'ils se placent.</summary>
    public long Reset(long tick, VilleCpuView view)
    {
        Array.Clear(_windU);
        Array.Clear(_windV);
        Array.Clear(_pressure);
        Array.Clear(_pressureNext);
        var warmup = _light ? 10 : 20;
        var start = tick - warmup;
        Begin(start, view);
        _pool!.Run(FieldLength, _windField!);
        _pool.Run(ChunkCount(_count), _seed!);

        var units = (long)_count;
        for (var k = start + 1; k <= tick; k++)
        {
            units += Advance(k, view);
        }

        return units;
    }

    /// <summary>Un pas : le vent, puis tous les grains. Rend les unités de travail (grains et cases de vent calculés).</summary>
    public long Advance(long tick, VilleCpuView view)
    {
        var pool = _pool!;
        Begin(tick, view);
        pool.Run(WindLength, _windAdvect!);
        pool.Run(WindLength, _windDivergence!);
        for (var k = 0; k < Jacobi; k++)
        {
            pool.Run(WindLength, _windJacobi!);
            (_pressure.AsSpan()).CopyTo(_pressureNext);
        }

        pool.Run(WindLength, _windProject!);
        pool.Run(FieldLength, _windField!);
        pool.Run(ChunkCount(_count), _particles!);
        return _count + ((long)WindWidth * WindLength * (Jacobi + 3)) + ((long)FieldWidth * FieldLength);
    }

    /// <summary>Réécrit tout l'exemplaire : densité des voiles, grains devant l'objectif.</summary>
    public long Publish(long tick, VilleCpuView view, DesertCpuFrame output)
    {
        var pool = _pool!;
        Begin(tick, view);
        _output = output;
        pool.Run(DesertCpuFrame.VeilLength, _clearVeil!);
        pool.Run(ChunkCount(_windowCount), _deposit!);
        pool.Run(DesertCpuFrame.VeilLength, _packVeil!);

        // Grains devant l'objectif : comptés par tranche, puis écrits à leur place, dans l'ordre des numéros (même liste à tout nombre de fils).
        var chunks = ChunkCount(_count - _windowCount);
        pool.Run(chunks, _countGrains!);
        var total = 0;
        for (var c = 0; c < chunks; c++)
        {
            var n = _chunkGrains[c];
            _chunkGrains[c] = total;
            total += n;
        }

        _chunkGrains[chunks] = total;
        pool.Run(chunks, _writeGrains!);
        output.GrainCount = Math.Min(total, DesertCpuFrame.MaxGrains);
        output.VeilOrigin = _veilOrigin;
        output.VeilReference = _light ? 3f : 30f;
        output.HasFields = true;
        _output = null;
        return _count;
    }

    /// <summary>Hauteur du sol (m), lue dans la grille de la région.</summary>
    public float Ground(float x, float z) => Bilinear(_ground, x, z);

    private static int ChunkCount(int count) => (count + Chunk - 1) / Chunk;

    private void Begin(long tick, VilleCpuView view)
    {
        _tick = tick;
        _view = view;
        var time = tick / (double)TicksPerSecond;
        _wind = DesertStorm.WindAt(time);
        _drift = DesertStorm.DriftAt(time);
        var storm = DesertStorm.StrengthAt(time);
        _fallout = FalloutRate * storm * storm;
        PlaceWhirls(time);

        // Fenêtre des voiles et boîte de la caméra, alignées sur les cases, tenues dans la région.
        var p = view.Position;
        var vx = Math.Clamp(Snap(p.X - 48f), RegionX0, RegionX0 + (RegionWidth * RegionCell) - 96f);
        var vz = Math.Clamp(Snap(p.Z - DesertCpuFrame.VeilBehind), RegionZ0, RegionZ0 + (RegionLength * RegionCell) - 128f);
        _veilOrigin = new Vector2(vx, vz);
        var ahead = view.Ahead(7f);
        _boxOrigin = new Vector2(
            Math.Clamp(Snap(ahead.X - 8f), RegionX0, RegionX0 + (RegionWidth * RegionCell) - 16f),
            Math.Clamp(Snap(ahead.Z - 10f), RegionZ0, RegionZ0 + (RegionLength * RegionCell) - 20f));
    }

    private static float Snap(float v) => MathF.Floor(v / RegionCell) * RegionCell;

    /// <summary>
    /// Tourbillons du pas : chacun naît de 6 à 60 m devant la caméra du moment de sa naissance, jusqu'à 25 m de côté, puis dérive avec
    /// le vent ; sa force monte et retombe sur son cycle. Rangés en (x, z, rayon du cœur, vitesse au bord du cœur, signe compris).
    /// </summary>
    private void PlaceWhirls(double time)
    {
        var storm = 0.35f + DesertStorm.StrengthAt(time);
        for (var k = 0; k < Whirls; k++)
        {
            var phase = (time / WhirlCycle) + (k / (double)Whirls);
            var cycle = Math.Floor(phase);
            var age = (float)(phase - cycle);
            var birth = Math.Max((cycle - (k / (double)Whirls)) * WhirlCycle, 0.0);
            var h = DesertTerrain.Hash(((uint)(long)cycle * 0x9E3779B1u) ^ ((uint)k * 0x85EBCA77u) ^ 0x27D4EB2Fu);
            var pose = DesertCamera.At(birth);
            var forward = Vector2.Normalize(new Vector2(pose.Target.X - pose.Position.X, pose.Target.Z - pose.Position.Z) + new Vector2(1e-4f, 0f));
            var side = new Vector2(forward.Y, -forward.X);
            var start = new Vector2(pose.Position.X, pose.Position.Z) + (forward * (6f + (54f * Unit(h)))) + (side * ((Unit(DesertTerrain.Hash(h)) - 0.5f) * 50f));
            var center = start + (DesertStorm.Wind * (_drift - DesertStorm.DriftAt(birth)) * 0.55f);
            var life = MathF.Sin(MathF.PI * age);
            var spin = (h & 1u) == 0u ? 1f : -1f;
            var core = 1.2f + (2.6f * Unit(DesertTerrain.Hash(h ^ 0xA511E9B3u)));
            var speed = (5f + (6f * Unit(DesertTerrain.Hash(h ^ 0x63D83595u)))) * storm;
            _whirls[k] = new Vector4(center.X, center.Y, core, spin * life * life * speed);
        }
    }

    // Domaine d'un grain : la fenêtre des voiles, ou la boîte de la caméra.
    private (Vector2 Origin, Vector2 Size, float Ceiling, float Suspend) Domain(int i) => i < _windowCount
        ? (_veilOrigin, new Vector2(96f, 128f), 12f, 0.06f)
        : (_boxOrigin, new Vector2(16f, 20f), 6f, 0.55f);

    private static uint Mix(int i, long tick, uint k) => DesertTerrain.Hash(((uint)i * 0x9E3779B1u) ^ DesertTerrain.Hash(((uint)tick * 0x85EBCA77u) ^ (k * 0xC2B2AE3Du)));

    private static float Unit(uint h) => (h >> 8) * (1f / 16777216f);

    // Tirage presque gaussien : somme de trois tirages égaux, variance 1.
    private static float Normal(int i, long tick, uint k) => (Unit(Mix(i, tick, k)) + Unit(Mix(i, tick, k + 101u)) + Unit(Mix(i, tick, k + 202u)) - 1.5f) * 2f;

    private void SeedChunk(int chunk)
    {
        var end = Math.Min((chunk + 1) * Chunk, _count);
        for (var i = chunk * Chunk; i < end; i++)
        {
            Seed(i);
        }
    }

    /// <summary>Un grain à l'état établi : place tirée d'après son numéro seul ; en l'air selon le vent du lieu, à une hauteur tirée du profil.</summary>
    private void Seed(int i)
    {
        var (origin, size, ceiling, suspend) = Domain(i);
        var x = origin.X + (Unit(Mix(i, 0, 11u)) * size.X);
        var z = origin.Y + (Unit(Mix(i, 0, 12u)) * size.Y);
        var ground = Ground(x, z);
        var (wx, wz) = WindAt(x, z);
        var speed = MathF.Sqrt((wx * wx) + (wz * wz)) + 1e-3f;
        var friction = speed * FrictionPerWind;
        var excess = (friction * friction / (Threshold * Threshold)) - 1f;
        var airborne = excess <= 0f ? 0f : EntrainRate * excess * 5f / (1f + (EntrainRate * excess * 5f));
        _x[i] = x;
        _z[i] = z;
        _vx[i] = 0f;
        _vz[i] = 0f;
        _vy[i] = 0f;
        _w[i] = 0f;
        // Grains de la retombée en l'air à l'état établi : leur part est le taux de retombée fois leur temps de chute moyen.
        if (i >= _windowCount && Unit(Mix(i, _tick, 24u)) < _fallout * ceiling * 0.6f / FineFall)
        {
            _state[i] = 2;
            _y[i] = ground + (ceiling * Unit(Mix(i, _tick, 25u)));
            return;
        }

        if (Unit(Mix(i, _tick, 13u)) >= airborne)
        {
            _state[i] = 0;
            _y[i] = ground;
            return;
        }

        var fine = Unit(Mix(i, 0, 14u)) < suspend;
        var mean = fine ? 0.4f + (1.4f * friction) : 0.03f + (0.1f * friction);
        var above = MathF.Min(-mean * MathF.Log(MathF.Max(Unit(Mix(i, _tick, 15u)), 1e-4f)), ceiling * 0.9f);
        var wind = friction / Kappa * MathF.Log(MathF.Max(above, Roughness) / Roughness);
        _state[i] = fine ? (byte)2 : (byte)1;
        _y[i] = ground + above;
        _vx[i] = wx / speed * wind * 0.8f;
        _vz[i] = wz / speed * wind * 0.8f;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Sol et abri.
    // ---------------------------------------------------------------------------------------------------------------

    private void GroundRow(int row)
    {
        var z = RegionZ0 + ((row + 0.5f) * RegionCell);
        for (var col = 0; col < RegionWidth; col++)
        {
            _ground[(row * RegionWidth) + col] = DesertTerrain.Height(RegionX0 + ((col + 0.5f) * RegionCell), z);
        }
    }

    /// <summary>
    /// Exposition au vent : accélérée sur une pente qui monte dans le sens du vent (jusqu'à +60 %), à peine freinée sur une pente qui
    /// descend (-15 % au plus), abritée (-30 %) derrière une crête dont la ligne
    /// passe au-dessus du point sous plus de 20 degrés, cherchée jusqu'à 60 m en amont (zone de décollement sous la face d'avalanche ;
    /// sous une pente plus douce l'écoulement reste collé). Même au plus abrité, les remous gardent un peu de sable en mouvement.
    /// </summary>
    private void ExposureRow(int row)
    {
        var down = DesertStorm.Wind;
        var z = RegionZ0 + ((row + 0.5f) * RegionCell);
        for (var col = 0; col < RegionWidth; col++)
        {
            var x = RegionX0 + ((col + 0.5f) * RegionCell);
            var here = _ground[(row * RegionWidth) + col];
            var ahead = HeightAnywhere(x + (down.X * 1f), z + (down.Y * 1f));
            var behind = HeightAnywhere(x - (down.X * 1f), z - (down.Y * 1f));
            var slope = (ahead - behind) / 2f;
            var steepest = 0f;
            for (var d = 1.5f; d <= 60f; d *= 1.12f)
            {
                var rise = HeightAnywhere(x - (down.X * d), z - (down.Y * d)) - here;
                steepest = MathF.Max(steepest, rise / d);
            }

            var shelter = 1f - (0.3f * DesertTerrain.SmoothStep(0.36f, 0.58f, steepest));
            _exposure[(row * RegionWidth) + col] = Math.Clamp(1f + (1.6f * slope), 0.85f, 1.6f) * shelter;
        }
    }

    private float HeightAnywhere(float x, float z)
    {
        var u = (x - RegionX0) / RegionCell;
        var v = (z - RegionZ0) / RegionCell;
        return u < 0.5f || v < 0.5f || u > RegionWidth - 1.5f || v > RegionLength - 1.5f ? DesertTerrain.Height(x, z) : Bilinear(_ground, x, z);
    }

    private static float Bilinear(float[] grid, float x, float z)
    {
        var u = Math.Clamp(((x - RegionX0) / RegionCell) - 0.5f, 0f, RegionWidth - 1.001f);
        var v = Math.Clamp(((z - RegionZ0) / RegionCell) - 0.5f, 0f, RegionLength - 1.001f);
        var iu = (int)u;
        var iv = (int)v;
        var fu = u - iu;
        var fv = v - iv;
        var i = (iv * RegionWidth) + iu;
        var a = grid[i] + ((grid[i + 1] - grid[i]) * fu);
        var b = grid[i + RegionWidth] + ((grid[i + RegionWidth + 1] - grid[i + RegionWidth]) * fu);
        return a + ((b - a) * fv);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Vent.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Vent de référence à 10 m (m/s), rafales et exposition comprises : une lecture de la grille du pas.</summary>
    private (float X, float Z) WindAt(float x, float z)
    {
        var u = Math.Clamp(((x - RegionX0) / FieldCell) - 0.5f, 0f, FieldWidth - 1.001f);
        var v = Math.Clamp(((z - RegionZ0) / FieldCell) - 0.5f, 0f, FieldLength - 1.001f);
        var iu = (int)u;
        var iv = (int)v;
        var fu = u - iu;
        var fv = v - iv;
        var i = (iv * FieldWidth) + iu;
        var ax = _fieldX[i] + ((_fieldX[i + 1] - _fieldX[i]) * fu);
        var bx = _fieldX[i + FieldWidth] + ((_fieldX[i + FieldWidth + 1] - _fieldX[i + FieldWidth]) * fu);
        var az = _fieldZ[i] + ((_fieldZ[i + 1] - _fieldZ[i]) * fu);
        var bz = _fieldZ[i + FieldWidth] + ((_fieldZ[i + FieldWidth + 1] - _fieldZ[i + FieldWidth]) * fu);
        return (ax + ((bx - ax) * fv), az + ((bz - az) * fv));
    }

    /// <summary>
    /// Le vent du pas sur la grille de 1 m : vent moyen et rafales, multipliés par l'exposition ; puis les tourbillons (vitesse tournante
    /// qui culmine au bord du cœur, un peu d'air qui converge, ascendance au cœur lue par les grains fins).
    /// </summary>
    private void FieldRow(int row)
    {
        var z = RegionZ0 + ((row + 0.5f) * FieldCell);
        for (var col = 0; col < FieldWidth; col++)
        {
            var x = RegionX0 + ((col + 0.5f) * FieldCell);
            var (wx, wz) = GustAt(x, z);
            var lift = 0f;
            for (var k = 0; k < Whirls; k++)
            {
                var w = _whirls[k];
                var dx = x - w.X;
                var dz = z - w.Y;
                var r2 = ((dx * dx) + (dz * dz)) / (w.Z * w.Z);
                if (r2 > 64f || w.W == 0f)
                {
                    continue;
                }

                // Vitesse tournante 2 S r / (1 + r²), r en rayons du cœur : divisée par la distance, elle multiplie (dx, dz).
                var turn = 2f * w.W / (w.Z * (1f + r2));
                var inflow = -0.25f * MathF.Abs(turn);
                wx += (-dz * turn) + (dx * inflow);
                wz += (dx * turn) + (dz * inflow);
                lift += 0.45f * MathF.Abs(w.W) * MathF.Exp(-r2);
            }

            _fieldX[(row * FieldWidth) + col] = wx;
            _fieldZ[(row * FieldWidth) + col] = wz;
            _fieldLift[(row * FieldWidth) + col] = lift;
        }
    }

    /// <summary>Ascendance des tourbillons (m/s), lue sur la grille de 1 m.</summary>
    private float LiftAt(float x, float z)
    {
        var u = Math.Clamp(((x - RegionX0) / FieldCell) - 0.5f, 0f, FieldWidth - 1.001f);
        var v = Math.Clamp(((z - RegionZ0) / FieldCell) - 0.5f, 0f, FieldLength - 1.001f);
        var iu = (int)u;
        var iv = (int)v;
        var fu = u - iu;
        var i = (iv * FieldWidth) + iu;
        var a = _fieldLift[i] + ((_fieldLift[i + 1] - _fieldLift[i]) * fu);
        var b = _fieldLift[i + FieldWidth] + ((_fieldLift[i + FieldWidth + 1] - _fieldLift[i + FieldWidth]) * fu);
        return a + ((b - a) * (v - iv));
    }

    private (float X, float Z) GustAt(float x, float z)
    {
        var u = Math.Clamp(((x - RegionX0) / WindCell) - 0.5f, 0f, WindWidth - 1.001f);
        var v = Math.Clamp(((z - RegionZ0) / WindCell) - 0.5f, 0f, WindLength - 1.001f);
        var iu = (int)u;
        var iv = (int)v;
        var fu = u - iu;
        var fv = v - iv;
        var i = (iv * WindWidth) + iu;
        var gu = Lerp2(_windU, i, fu, fv);
        var gv = Lerp2(_windV, i, fu, fv);
        var exposure = Bilinear(_exposure, x, z);
        var down = DesertStorm.Wind;

        // Rafales qui passent : une enveloppe de 50 à 70 m emportée par le vent, qui fait monter et retomber sa force (de -40 à +40 %).
        var along = (x * down.X) + (z * down.Y) - _drift;
        var across = (x * down.Y) - (z * down.X);
        var wind = _wind * (1f + (0.4f * Table((along / 52f) + 133f, (across / 70f) + 71f)));
        return (((wind * down.X) + gu) * exposure, ((wind * down.Y) + gv) * exposure);
    }

    /// <summary>Bruit de valeur lu dans une table de 256 × 256 (interpolation adoucie) : bien moins cher qu'un bruit de gradient, par grain.</summary>
    private float Table(float u, float v)
    {
        var fu = MathF.Floor(u);
        var fv = MathF.Floor(v);
        var tu = u - fu;
        var tv = v - fv;
        tu = tu * tu * (3f - (2f * tu));
        tv = tv * tv * (3f - (2f * tv));
        var iu = (int)fu & (TableSize - 1);
        var iv = (int)fv & (TableSize - 1);
        var iu1 = (iu + 1) & (TableSize - 1);
        var iv1 = (iv + 1) & (TableSize - 1);
        var a = _table[(iv * TableSize) + iu];
        var b = _table[(iv * TableSize) + iu1];
        var c = _table[(iv1 * TableSize) + iu];
        var d = _table[(iv1 * TableSize) + iu1];
        var top = a + ((b - a) * tu);
        var bottom = c + ((d - c) * tu);
        return top + ((bottom - top) * tv);
    }

    private static float Lerp2(float[] g, int i, float fu, float fv)
    {
        var a = g[i] + ((g[i + 1] - g[i]) * fu);
        var b = g[i + WindWidth] + ((g[i + WindWidth + 1] - g[i + WindWidth]) * fu);
        return a + ((b - a) * fv);
    }

    /// <summary>
    /// Advection du champ de rafales par le vent (méthode semi-lagrangienne), puis relaxation vers une turbulence figée (rotationnel de
    /// deux couches de bruit, 30 et 11 m) emportée par le vent moyen : des rafales qui passent, qui tournent et qui changent.
    /// </summary>
    private void AdvectWindRow(int row)
    {
        var down = DesertStorm.Wind;
        var amplitude = 0.38f * _wind;
        var z = RegionZ0 + ((row + 0.5f) * WindCell);
        for (var col = 0; col < WindWidth; col++)
        {
            var i = (row * WindWidth) + col;
            var x = RegionX0 + ((col + 0.5f) * WindCell);
            var bx = x - (((_wind * down.X) + _windU[i]) * Step);
            var bz = z - (((_wind * down.Y) + _windV[i]) * Step);
            var u = Math.Clamp(((bx - RegionX0) / WindCell) - 0.5f, 0f, WindWidth - 1.001f);
            var v = Math.Clamp(((bz - RegionZ0) / WindCell) - 0.5f, 0f, WindLength - 1.001f);
            var iu = (int)u;
            var iv = (int)v;
            var j = (iv * WindWidth) + iu;
            var au = Lerp2(_windU, j, u - iu, v - iv);
            var av = Lerp2(_windV, j, u - iu, v - iv);

            var p = new Vector2(x, z) - (down * _drift * 0.9f);
            var q = new Vector2(x, z) - (down * _drift * 0.7f);
            const float e = 1f;
            var dpdx = ((Table((p.X + e) / 30f, p.Y / 30f) - Table((p.X - e) / 30f, p.Y / 30f)) * 30f)
                + ((Table(((q.X + e) / 11f) + 97f, (q.Y / 11f) + 41f) - Table(((q.X - e) / 11f) + 97f, (q.Y / 11f) + 41f)) * 11f * 0.45f);
            var dpdz = ((Table(p.X / 30f, (p.Y + e) / 30f) - Table(p.X / 30f, (p.Y - e) / 30f)) * 30f)
                + ((Table((q.X / 11f) + 97f, ((q.Y + e) / 11f) + 41f) - Table((q.X / 11f) + 97f, ((q.Y - e) / 11f) + 41f)) * 11f * 0.45f);
            var tu = dpdz / (2f * e) * amplitude / 30f;
            var tv = -dpdx / (2f * e) * amplitude / 30f;
            var relax = Step / 1.2f;
            _tempU[i] = au + ((tu - au) * relax);
            _tempV[i] = av + ((tv - av) * relax);
        }
    }

    private void DivergenceRow(int row)
    {
        for (var col = 0; col < WindWidth; col++)
        {
            var i = (row * WindWidth) + col;
            var right = _tempU[(row * WindWidth) + Math.Min(col + 1, WindWidth - 1)];
            var left = _tempU[(row * WindWidth) + Math.Max(col - 1, 0)];
            var up = _tempV[(Math.Min(row + 1, WindLength - 1) * WindWidth) + col];
            var below = _tempV[(Math.Max(row - 1, 0) * WindWidth) + col];
            _divergence[i] = (right - left + up - below) / (2f * WindCell);
        }
    }

    private void JacobiRow(int row)
    {
        for (var col = 0; col < WindWidth; col++)
        {
            var sum = _pressureNext[(row * WindWidth) + Math.Min(col + 1, WindWidth - 1)] + _pressureNext[(row * WindWidth) + Math.Max(col - 1, 0)]
                + _pressureNext[(Math.Min(row + 1, WindLength - 1) * WindWidth) + col] + _pressureNext[(Math.Max(row - 1, 0) * WindWidth) + col];
            _pressure[(row * WindWidth) + col] = (sum - (_divergence[(row * WindWidth) + col] * WindCell * WindCell)) * 0.25f;
        }
    }

    private void ProjectRow(int row)
    {
        for (var col = 0; col < WindWidth; col++)
        {
            var i = (row * WindWidth) + col;
            var right = _pressure[(row * WindWidth) + Math.Min(col + 1, WindWidth - 1)];
            var left = _pressure[(row * WindWidth) + Math.Max(col - 1, 0)];
            var up = _pressure[(Math.Min(row + 1, WindLength - 1) * WindWidth) + col];
            var below = _pressure[(Math.Max(row - 1, 0) * WindWidth) + col];
            _windU[i] = _tempU[i] - ((right - left) / (2f * WindCell));
            _windV[i] = _tempV[i] - ((up - below) / (2f * WindCell));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Grains.
    // ---------------------------------------------------------------------------------------------------------------

    private void ParticleChunk(int chunk)
    {
        var end = Math.Min((chunk + 1) * Chunk, _count);
        for (var i = chunk * Chunk; i < end; i++)
        {
            Move(i);
        }
    }

    private void Move(int i)
    {
        var tick = _tick;
        var x = _x[i];
        var y = _y[i];
        var z = _z[i];
        var state = _state[i];
        var ground = Ground(x, z);
        var (wx, wz) = WindAt(x, z);
        var speed = MathF.Sqrt((wx * wx) + (wz * wz)) + 1e-3f;
        var dirX = wx / speed;
        var dirZ = wz / speed;
        var friction = speed * FrictionPerWind;
        var (origin, size, ceiling, suspend) = Domain(i);

        if (state == 0 && i >= _windowCount && Unit(Mix(i, tick, 21u)) < _fallout * Step)
        {
            // Retombée : un grain fin qui arrive d'en haut, de 1,5 à 6 m ; ensuite il suit l'air du lieu comme les autres grains fins.
            state = 2;
            y = ground + (ceiling * (0.25f + (0.75f * Unit(Mix(i, tick, 22u)))));
            _w[i] = -FineFall * Unit(Mix(i, tick, 23u));
        }
        else if (state == 0)
        {
            // Traînées de la couche limite, emportées à la vitesse des grains : le sable part par longues bandes de 0,5 à 1,5 m qui
            // serpentent, pas partout à la fois.
            var along = (x * DesertStorm.Wind.X) + (z * DesertStorm.Wind.Y) - (_drift * 0.5f);
            var across = (x * DesertStorm.Wind.Y) - (z * DesertStorm.Wind.X);
            if (friction * 1.45f <= Threshold)
            {
                return;
            }

            var meander = Table((along / 24f) + 50f, across / 10f) * 2.5f;
            var streak = Table(along / 14f, (across + meander) / 0.8f);
            var gust = friction * (1f + (0.45f * streak));
            var excess = (gust * gust / (Threshold * Threshold)) - 1f;
            if (excess <= 0f || Unit(Mix(i, tick, 1u)) >= EntrainRate * excess * Step)
            {
                return;
            }

            state = Unit(Mix(i, tick, 2u)) < suspend ? (byte)2 : (byte)1;
            var lift = gust * (1.2f + (2f * Unit(Mix(i, tick, 3u))));
            _vx[i] = dirX * gust * 1.5f;
            _vz[i] = dirZ * gust * 1.5f;
            _vy[i] = lift;
            _w[i] = lift;
            y = ground + 0.003f;
        }

        var vx = _vx[i];
        var vy = _vy[i];
        var vz = _vz[i];
        var above = MathF.Max(y - ground, 0f);
        if (state == 1)
        {
            // Bond : l'air au profil logarithmique entraîne le grain, la pesanteur le ramène.
            var air = above > SaltationRoughness ? friction / Kappa * MathF.Log(above / SaltationRoughness) : 0f;
            var rx = (air * dirX) - vx;
            var ry = -vy;
            var rz = (air * dirZ) - vz;
            var rel = MathF.Sqrt((rx * rx) + (ry * ry) + (rz * rz));
            vx += Drag * rel * rx * Step;
            vy += ((Drag * rel * ry) - Gravity) * Step;
            vz += Drag * rel * rz * Step;

            // Passé une crête, le sol s'enfuit sous le grain : dans le décollement (zone abritée), la turbulence en garde une part en
            // l'air (panache).
            if (above > 0.4f && Unit(Mix(i, tick, 9u)) < 0.05f && Bilinear(_exposure, x, z) < 0.75f)
            {
                state = 2;
                _w[i] = MathF.Max(vy, 0f) + (0.5f * friction);
            }
        }
        else
        {
            // Grain fin : il suit l'air, dont la vitesse verticale turbulente suit une loi de Langevin, et tombe lentement.
            var sigma = 1.25f * friction;
            var tau = Math.Clamp(0.4f * (above + 0.1f) / MathF.Max(sigma, 0.05f), 0.08f, 2f);
            var w = _w[i];
            w += (-w * Step / tau) + (sigma * MathF.Sqrt(2f * Step / tau) * Normal(i, tick, 4u));
            _w[i] = w;
            var air = friction / Kappa * MathF.Log(MathF.Max(above, Roughness) / Roughness);
            var swirl = 1f + (0.15f * Normal(i, tick, 7u));
            vx = air * dirX * swirl;
            vz = air * dirZ * swirl;
            vy = w - FineFall + LiftAt(x, z);
        }

        x += vx * Step;
        y += vy * Step;
        z += vz * Step;

        // Le domaine boucle sur lui-même : ce qui sort en aval revient en amont, à la même hauteur au-dessus du sol.
        var lx = x - origin.X;
        var lz = z - origin.Y;
        var height = y - Ground(x, z);
        var wrapped = false;
        if (lx < 0f || lx >= size.X)
        {
            x -= MathF.Floor(lx / size.X) * size.X;
            wrapped = true;
        }

        if (lz < 0f || lz >= size.Y)
        {
            z -= MathF.Floor(lz / size.Y) * size.Y;
            wrapped = true;
        }

        var landing = Ground(x, z);
        if (wrapped)
        {
            y = landing + height;
        }

        if (y < landing)
        {
            if (state == 1)
            {
                // Impact : rebond si le grain va assez vite, sinon il s'arrête (et attend la prochaine rafale).
                var impact = MathF.Sqrt((vx * vx) + (vy * vy) + (vz * vz));
                if (impact > 0.9f && Unit(Mix(i, tick, 5u)) < 0.9f)
                {
                    vy = impact * (0.3f + (0.35f * Unit(Mix(i, tick, 6u))));
                    vx *= 0.6f;
                    vz *= 0.6f;
                    y = landing + 0.002f;
                }
                else
                {
                    state = 0;
                    y = landing;
                    vx = vy = vz = 0f;
                }
            }
            else
            {
                _w[i] = MathF.Abs(_w[i]);
                y = landing + 0.01f;
                if (Unit(Mix(i, tick, 8u)) < 0.03f)
                {
                    state = 0;
                    y = landing;
                }
            }
        }
        else if (y - landing > ceiling)
        {
            _w[i] = -MathF.Abs(_w[i]);
            y = landing + ceiling;
        }

        _x[i] = x;
        _y[i] = y;
        _z[i] = z;
        _vx[i] = vx;
        _vy[i] = vy;
        _vz[i] = vz;
        _state[i] = state;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Publication.
    // ---------------------------------------------------------------------------------------------------------------

    private void ClearVeilRow(int row)
    {
        Array.Clear(_veilCount, row * DesertCpuFrame.VeilWidth, DesertCpuFrame.VeilWidth);
        Array.Clear(_veilFine, row * DesertCpuFrame.VeilWidth, DesertCpuFrame.VeilWidth);
    }

    // Sommes entières : l'ordre des fils ne change rien au total.
    private void DepositChunk(int chunk)
    {
        var end = Math.Min((chunk + 1) * Chunk, _windowCount);
        var origin = _veilOrigin;
        for (var i = chunk * Chunk; i < end; i++)
        {
            if (_state[i] == 0)
            {
                continue;
            }

            var cx = (int)((_x[i] - origin.X) / DesertCpuFrame.VeilCell);
            var cz = (int)((_z[i] - origin.Y) / DesertCpuFrame.VeilCell);
            if ((uint)cx >= DesertCpuFrame.VeilWidth || (uint)cz >= DesertCpuFrame.VeilLength)
            {
                continue;
            }

            var cell = (cz * DesertCpuFrame.VeilWidth) + cx;
            if (_state[i] == 1)
            {
                Interlocked.Increment(ref _veilCount[cell]);
            }
            else
            {
                Interlocked.Increment(ref _veilFine[cell]);
            }
        }
    }

    private void PackVeilRow(int row)
    {
        var veil = _output!.Veil;
        for (var col = 0; col < DesertCpuFrame.VeilWidth; col++)
        {
            var i = (row * DesertCpuFrame.VeilWidth) + col;
            veil[i] = (uint)Math.Min(_veilCount[i], 0xFFFF) | ((uint)Math.Min(_veilFine[i], 0xFFFF) << 16);
        }
    }

    // Grain devant l'objectif : en l'air, de 12 cm à 14 m, dans un cône un peu plus large que le champ.
    private bool InView(int i)
    {
        if (_state[i] == 0)
        {
            return false;
        }

        var d = new Vector3(_x[i], _y[i], _z[i]) - _view.Position;
        var distance = d.Length();
        if (distance < 0.12f || distance > 14f)
        {
            return false;
        }

        var forward = Vector3.Normalize(_view.Forward);
        return Vector3.Dot(d, forward) > 0.72f * distance;
    }

    private void CountGrainChunk(int chunk)
    {
        var start = _windowCount + (chunk * Chunk);
        var end = Math.Min(start + Chunk, _count);
        var n = 0;
        for (var i = start; i < end; i++)
        {
            if (InView(i))
            {
                n++;
            }
        }

        _chunkGrains[chunk] = n;
    }

    private void WriteGrainChunk(int chunk)
    {
        var grains = _output!.Grains;
        var slot = _chunkGrains[chunk];
        var start = _windowCount + (chunk * Chunk);
        var end = Math.Min(start + Chunk, _count);
        for (var i = start; i < end && slot < grains.Length; i++)
        {
            if (!InView(i))
            {
                continue;
            }

            var h = Mix(i, 0, 31u);
            // Un grain en suspension sur trois est du sable moyen (remous forts, retombée des panaches) : il se voit devant l'objectif.
            var fine = _state[i] == 2 && Unit(DesertTerrain.Hash(h ^ 0x5BD1E995u)) > 0.33f;
            var radius = fine ? 0.00005f + (0.0001f * Unit(h)) : 0.00012f + (0.00016f * Unit(h));
            grains[slot++] = new DesertGrain(new Vector3(_x[i], _y[i], _z[i]), radius, new Vector3(_vx[i], _vy[i], _vz[i]), Unit(DesertTerrain.Hash(h)));
        }
    }
}
