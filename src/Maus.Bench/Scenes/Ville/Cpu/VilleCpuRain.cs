using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Partie fixe, les gouttes sur l'eau : à chaque pas de 1/120 s, <see cref="ImpactsPerStep"/> impacts tirés d'après le numéro du pas
/// dans la fenêtre devant la caméra ; chacun creuse la surface (cratère et bourrelet), puis l'équation des ondes, sur la carte torique
/// de <see cref="VilleWaterSpec.RippleSize"/> cases de 2 cm, en fait des anneaux. Les anneaux ne courent que sur l'eau : sur le
/// bitume seulement mouillé, l'amortissement les éteint en quelques pas. Les couronnes à dessiner sont un échantillon des mêmes impacts.
/// </summary>
internal sealed class VilleCpuRipples
{
    /// <summary>Impacts par pas : 61 440 par seconde sur les 419 m² de la fenêtre, environ 150 par mètre carré et par seconde.</summary>
    public const int ImpactsPerStep = 512;

    /// <summary>La fenêtre des ondulations est centrée à cette distance devant la caméra.</summary>
    public const float WindowAhead = 8f;

    private const int Size = VilleWaterSpec.RippleSize;
    private const int Mask = Size - 1;
    private const int Half = Size / 2;

    /// <summary>Vitesse des anneaux : 35 cm/s, celle des rides de pluie sur une flaque.</summary>
    private const float WaveSpeed = 0.35f;
    private const float Courant = WaveSpeed * VilleCpuThread.FixedStep / VilleWaterSpec.RippleCell;
    private const float WaveNumber = Courant * Courant;

    /// <summary>Amortissement par pas sur une flaque (un anneau vit environ une demi-seconde) et sur une nappe mince.</summary>
    private const float PuddleDamping = 0.986f;
    private const float FilmDamping = 0.7f;

    /// <summary>Le relevé de l'eau sous la fenêtre se refait tous les quatre pas.</summary>
    private const int DampingEvery = 4;

    /// <summary>Une seconde de pluie calculée d'avance sur une flaque sans fin : l'état établi où chaque saut se ramène.</summary>
    private const int EstablishedSteps = 120;

    /// <summary>Couronnes : dans ce cône devant la caméra, et à cette distance au plus.</summary>
    private const float CrownCone = 0.82f;
    private const float CrownNear = 0.6f;
    private const float CrownFar = 19f;

    /// <summary>
    /// Impacts parmi lesquels se choisissent les couronnes, les premiers de chaque pas : une part fixe de la pluie, donc une densité au sol
    /// à peu près la même partout. Dans la rue, le plafond de <see cref="VilleCpuFrame.SplashesPerStep"/> est presque toujours atteint ;
    /// dans la ruelle, plus étroite, moins de couronnes tombent, au lieu de s'y entasser.
    /// </summary>
    private const int CrownCandidates = 96;

    private const int StampRadius = 2;
    private const int StampSide = (2 * StampRadius) + 1;

    private readonly VilleCpuStreetWater _water;
    private readonly float[] _stamp = new float[StampSide * StampSide];
    private readonly Vector3[] _crowns = new Vector3[VilleCpuFrame.MaxImpacts];
    private readonly int[] _crownCounts = new int[VilleCpuFrame.SplashSteps];
    private readonly Action<int> _waveLine;
    private readonly Action<int> _dampLine;
    private readonly Action<int> _slopeLine;
    private float[] _height = new float[VilleWaterSpec.RippleCells];
    private float[] _previous = new float[VilleWaterSpec.RippleCells];
    private readonly float[] _damping = new float[VilleWaterSpec.RippleCells];
    private readonly float[] _restHeight = new float[VilleWaterSpec.RippleCells];
    private readonly float[] _restPrevious = new float[VilleWaterSpec.RippleCells];
    private VilleField2[]? _output;
    private int _centerX;
    private int _centerZ;

    public VilleCpuRipples(VilleCpuStreetWater water)
    {
        _water = water;
        _waveLine = WaveLine;
        _dampLine = DampLine;
        _slopeLine = SlopeLine;

        // Cratère au centre, bourrelet autour, somme nulle : l'eau poussée remonte à côté, le niveau moyen ne bouge pas.
        var total = 0f;
        for (var dz = -StampRadius; dz <= StampRadius; dz++)
        {
            for (var dx = -StampRadius; dx <= StampRadius; dx++)
            {
                var r2 = ((dx * dx) + (dz * dz)) / 1.6f;
                var value = -(1f - (0.5f * r2)) * MathF.Exp(-0.5f * r2);
                _stamp[((dz + StampRadius) * StampSide) + dx + StampRadius] = value;
                total += value;
            }
        }

        for (var i = 0; i < _stamp.Length; i++)
        {
            _stamp[i] -= total / _stamp.Length;
        }
    }

    public Vector2 Center => new Vector2(_centerX, _centerZ) * VilleWaterSpec.RippleCell;

    /// <summary>L'état établi : la carte est torique et la pluie y tombe partout pareil, il vaut donc pour toute fenêtre.</summary>
    public void Prepare(VilleCpuPool pool)
    {
        Array.Fill(_damping, PuddleDamping);
        var view = new VilleCpuView(Vector3.Zero, Vector3.UnitZ);
        (_centerX, _centerZ) = CenterOf(view);
        for (var step = 0L; step < EstablishedSteps; step++)
        {
            StampAll(step);
            pool.Run(Size, _waveLine);
            (_height, _previous) = (_previous, _height);
        }

        Array.Copy(_height, _restHeight, _height.Length);
        Array.Copy(_previous, _restPrevious, _previous.Length);
    }

    /// <summary>Saut : l'état établi, éteint là où il n'y a pas d'eau, et les couronnes des derniers pas.</summary>
    public void Reset(long tick, VilleCpuView view, VilleCpuPool pool)
    {
        Array.Copy(_restHeight, _height, _height.Length);
        Array.Copy(_restPrevious, _previous, _previous.Length);
        (_centerX, _centerZ) = CenterOf(view);
        pool.Run(Size, _dampLine);
        for (var i = 0; i < _height.Length; i++)
        {
            if (_damping[i] < 0.9f)
            {
                _height[i] = 0f;
                _previous[i] = 0f;
            }
        }

        for (var age = VilleCpuFrame.SplashSteps - 1; age >= 0; age--)
        {
            ChooseCrowns(tick - age, view);
        }
    }

    /// <summary>Un pas fixe.</summary>
    public long Advance(long tick, VilleCpuView view, VilleCpuPool pool)
    {
        MoveWindow(view);
        var units = (long)VilleWaterSpec.RippleCells + ((long)ImpactsPerStep * StampSide * StampSide);
        if (tick % DampingEvery == 0)
        {
            pool.Run(Size, _dampLine);
            units += VilleWaterSpec.RippleCells;
        }

        StampAll(tick);
        ChooseCrowns(tick, view);
        pool.Run(Size, _waveLine);
        (_height, _previous) = (_previous, _height);
        return units;
    }

    /// <summary>Pentes de la surface et couronnes des <see cref="VilleCpuFrame.SplashSteps"/> derniers pas.</summary>
    public long Publish(long tick, VilleCpuFrame output, VilleCpuPool pool)
    {
        _output = output.Ripples;
        pool.Run(Size, _slopeLine);
        _output = null;
        var count = 0;
        for (var age = 0; age < VilleCpuFrame.SplashSteps; age++)
        {
            var slot = Ring(tick - age);
            var first = slot * VilleCpuFrame.SplashesPerStep;
            var shown = age / (float)VilleCpuFrame.SplashSteps;
            for (var k = 0; k < _crownCounts[slot]; k++)
            {
                output.Impacts[count++] = new VilleImpact(new Vector4(_crowns[first + k], shown));
            }
        }

        output.ImpactCount = count;
        output.RippleCenter = Center;
        return VilleWaterSpec.RippleCells;
    }

    /// <summary>Énergie des ondes (somme des carrés des hauteurs) : tests.</summary>
    public double Energy()
    {
        var sum = 0.0;
        foreach (var value in _height)
        {
            sum += value * value;
        }

        return sum;
    }

    /// <summary>Un impact : sa place, sa force et sa taille ne dépendent que du numéro du pas et de la fenêtre de ce pas-là.</summary>
    private static (float X, float Z, float Strength) ImpactAt(long step, int index, int centerX, int centerZ)
    {
        var a = VilleCpuNoise.Hash((uint)step ^ ((uint)index * 2654435761u) ^ (uint)(step >> 32));
        var b = VilleCpuNoise.Hash(a);
        var c = VilleCpuNoise.Hash(b);
        const float half = VilleWaterSpec.RippleWorldSize / 2f;
        var x = (centerX * VilleWaterSpec.RippleCell) + (((((a >> 8) * (1f / 16777216f)) * 2f) - 1f) * half);
        var z = (centerZ * VilleWaterSpec.RippleCell) + (((((b >> 8) * (1f / 16777216f)) * 2f) - 1f) * half);

        // Beaucoup de petites gouttes, quelques grosses : la force suit à peu près le cube du tirage.
        var size = (c >> 8) * (1f / 16777216f);
        return (x, z, 0.0008f + (0.0045f * size * size * size));
    }

    private static int Ring(long tick)
    {
        var index = tick % VilleCpuFrame.SplashSteps;
        return (int)(index < 0 ? index + VilleCpuFrame.SplashSteps : index);
    }

    private static (int X, int Z) CenterOf(VilleCpuView view)
    {
        var center = view.Ahead(WindowAhead);
        return ((int)MathF.Floor(center.X / VilleWaterSpec.RippleCell), (int)MathF.Floor(center.Z / VilleWaterSpec.RippleCell));
    }

    /// <summary>Hauteur du sol où tombe une goutte, ou NaN dans un immeuble (rien à dessiner là).</summary>
    private static float GroundY(float x, float z)
    {
        var across = MathF.Abs(x);
        var inAlley = x > VilleLayout.FacadeX && z > VilleAlley.ZMin && z < VilleAlley.ZMax && x < VilleAlley.XEnd;
        if (across > VilleLayout.FacadeX && !inAlley && !VilleCpuGround.InCrossStreet(z))
        {
            return float.NaN;
        }

        return VilleCpuGround.IsRoad(x, z) || inAlley ? 0f : VilleLayout.SidewalkHeight;
    }

    private void StampAll(long tick)
    {
        var height = _height;
        var stamp = _stamp;
        for (var i = 0; i < ImpactsPerStep; i++)
        {
            var (x, z, strength) = ImpactAt(tick, i, _centerX, _centerZ);
            var cellX = (int)MathF.Floor(x / VilleWaterSpec.RippleCell);
            var cellZ = (int)MathF.Floor(z / VilleWaterSpec.RippleCell);
            for (var dz = -StampRadius; dz <= StampRadius; dz++)
            {
                var row = ((cellZ + dz) & Mask) * Size;
                var line = (dz + StampRadius) * StampSide;
                for (var dx = -StampRadius; dx <= StampRadius; dx++)
                {
                    height[row + ((cellX + dx) & Mask)] += strength * stamp[line + dx + StampRadius];
                }
            }
        }
    }

    /// <summary>Les couronnes de ce pas : parmi ses premiers impacts, ceux qui tombent sur un sol, devant la caméra.</summary>
    private void ChooseCrowns(long tick, VilleCpuView view)
    {
        var slot = Ring(tick);
        var first = slot * VilleCpuFrame.SplashesPerStep;
        var forward = new Vector2(view.Forward.X, view.Forward.Z);
        forward = forward.LengthSquared() > 1e-6f ? Vector2.Normalize(forward) : Vector2.UnitY;
        var count = 0;
        for (var i = 0; i < CrownCandidates && count < VilleCpuFrame.SplashesPerStep; i++)
        {
            var (x, z, _) = ImpactAt(tick, i, _centerX, _centerZ);
            var offset = new Vector2(x - view.Position.X, z - view.Position.Z);
            var distance = offset.Length();
            if (distance < CrownNear || distance > CrownFar || Vector2.Dot(offset, forward) < CrownCone * distance)
            {
                continue;
            }

            var y = GroundY(x, z);
            if (float.IsNaN(y))
            {
                continue;
            }

            _crowns[first + count++] = new Vector3(x, y + 0.01f, z);
        }

        _crownCounts[slot] = count;
    }

    /// <summary>La fenêtre suit la caméra par cases entières ; les cases qui entrent repartent à plat.</summary>
    private void MoveWindow(VilleCpuView view)
    {
        var (newX, newZ) = CenterOf(view);
        if (Math.Abs(newX - _centerX) >= Size || Math.Abs(newZ - _centerZ) >= Size)
        {
            Array.Clear(_height);
            Array.Clear(_previous);
            (_centerX, _centerZ) = (newX, newZ);
            return;
        }

        for (var z = _centerZ; z != newZ; z += Math.Sign(newZ - z))
        {
            var entering = (newZ > z ? z + Half : z - 1 - Half) & Mask;
            Array.Clear(_height, entering * Size, Size);
            Array.Clear(_previous, entering * Size, Size);
        }

        for (var x = _centerX; x != newX; x += Math.Sign(newX - x))
        {
            var entering = (newX > x ? x + Half : x - 1 - Half) & Mask;
            for (var row = 0; row < Size; row++)
            {
                _height[(row * Size) + entering] = 0f;
                _previous[(row * Size) + entering] = 0f;
            }
        }

        (_centerX, _centerZ) = (newX, newZ);
    }

    /// <summary>Case du monde qui occupe cette case de la carte torique, autour du centre.</summary>
    private static int WorldOf(int torus, int center) => center - Half + ((torus - (center - Half)) & Mask);

    /// <summary>Amortissement de chaque case d'après l'eau du sol à cet endroit : flaque, nappe mince ou rien (hors de la grille).</summary>
    private void DampLine(int row)
    {
        var grid = _water.Grid;
        var worldZ = (WorldOf(row, _centerZ) + 0.5f) * VilleWaterSpec.RippleCell;
        var waterRow = (int)MathF.Floor((worldZ - VilleWaterSpec.WaterMinZ) / VilleWaterSpec.WaterCell);
        var target = row * Size;
        if ((uint)waterRow >= VilleWaterSpec.WaterLength)
        {
            Array.Fill(_damping, FilmDamping, target, Size);
            return;
        }

        for (var x = 0; x < Size; x++)
        {
            var worldX = (WorldOf(x, _centerX) + 0.5f) * VilleWaterSpec.RippleCell;
            var column = (int)MathF.Floor((worldX - VilleWaterSpec.WaterMinX) / VilleWaterSpec.WaterCell);
            if ((uint)column >= VilleWaterSpec.WaterWidth)
            {
                _damping[target + x] = FilmDamping;
                continue;
            }

            var free = _water.FreeDepth(grid.IndexOf(column, waterRow));
            var t = Math.Clamp((free - 0.0002f) / 0.0004f, 0f, 1f);
            _damping[target + x] = FilmDamping + ((PuddleDamping - FilmDamping) * t * t * (3f - (2f * t)));
        }
    }

    /// <summary>Un pas de l'équation des ondes, carte torique ; <c>_previous</c> reçoit l'état suivant.</summary>
    private void WaveLine(int row)
    {
        var height = _height;
        var previous = _previous;
        var damping = _damping;
        var up = ((row + Mask) & Mask) * Size;
        var down = ((row + 1) & Mask) * Size;
        var start = row * Size;
        var lanes = Vector<float>.Count;
        var k = new Vector<float>(WaveNumber);
        var four = new Vector<float>(4f);

        // Cases du milieu par vecteurs ; la première et les dernières, qui se referment sur l'autre bord, une à une.
        var x = 1;
        for (; x + lanes <= Size - 1; x += lanes)
        {
            var i = start + x;
            var h = new Vector<float>(height, i);
            var laplacian = new Vector<float>(height, i - 1) + new Vector<float>(height, i + 1) + new Vector<float>(height, up + x) + new Vector<float>(height, down + x) - (four * h);
            (h + ((h - new Vector<float>(previous, i)) * new Vector<float>(damping, i)) + (k * laplacian)).CopyTo(previous, i);
        }

        for (; x < Size; x++)
        {
            Cell(x);
        }

        Cell(0);

        void Cell(int column)
        {
            var i = start + column;
            var h = height[i];
            var laplacian = height[start + ((column + Mask) & Mask)] + height[start + ((column + 1) & Mask)] + height[up + column] + height[down + column] - (4f * h);
            previous[i] = h + ((h - previous[i]) * damping[i]) + (WaveNumber * laplacian);
        }
    }

    private void SlopeLine(int row)
    {
        var ripples = _output!;
        var height = _height;
        var up = ((row + Mask) & Mask) * Size;
        var down = ((row + 1) & Mask) * Size;
        var start = row * Size;
        const float scale = 1f / (2f * VilleWaterSpec.RippleCell * VilleWaterSpec.SlopeUnit);
        for (var x = 0; x < Size; x++)
        {
            var dx = (height[start + ((x + 1) & Mask)] - height[start + ((x + Mask) & Mask)]) * scale;
            var dz = (height[down + x] - height[up + x]) * scale;
            ripples[start + x] = new VilleField2((short)Math.Clamp(dx, -short.MaxValue, short.MaxValue), (short)Math.Clamp(dz, -short.MaxValue, short.MaxValue));
        }
    }
}

/// <summary>
/// Charge de mesure : des gouttes, une à une, lancées contre la ville. Chacune tombe à sa vitesse limite (de la bruine aux grosses
/// gouttes d'orage), suit le vent de <see cref="VilleCpuWind"/>, heurte le champ de hauteur de <see cref="VilleCpuCity"/>. Une goutte
/// tombée sur un toit part dans la descente de sa parcelle ; sur le sol, elle est comptée dans sa case. Puis elle renaît en haut.
/// Comptes entiers et ajouts atomiques : le total ne dépend pas de l'ordre des fils. Rien de l'image n'en dépend.
/// </summary>
internal sealed class VilleCpuDrops
{
    /// <summary>Gouttes par ligne de travail.</summary>
    public const int ChunkSize = 4096;

    public const float Top = 40f;
    public const float Step = 0.05f;

    private const float XMin = -16f;
    private const float XSize = 32f;
    private const float ZSize = VilleLayout.StreetEnd - VilleLayout.StreetStart;

    /// <summary>Temps de réponse d'une goutte au vent (secondes).</summary>
    private const float WindResponse = 0.5f;

    private readonly VilleCpuCity _city;
    private readonly VilleCpuWind _wind;
    private readonly VilleCpuWaterGrid _ground;
    private readonly float[] _x;
    private readonly float[] _y;
    private readonly float[] _z;
    private readonly float[] _vx;
    private readonly float[] _vz;
    private readonly float[] _fall;
    private readonly int[] _lotHits;
    private readonly ulong[] _lineSums;
    private readonly Action<int> _stepLine;
    private int _firstChunk;
    private long _pass;

    public VilleCpuDrops(int count, VilleCpuCity city, VilleCpuWind wind, VilleCpuWaterGrid ground)
    {
        _city = city;
        _wind = wind;
        _ground = ground;
        Count = count;
        Chunks = count / ChunkSize;
        _x = new float[count];
        _y = new float[count];
        _z = new float[count];
        _vx = new float[count];
        _vz = new float[count];
        _fall = new float[count];
        _lotHits = new int[city.Lots.Length];
        _lineSums = new ulong[Chunks];
        _stepLine = StepLine;
        for (var i = 0; i < count; i++)
        {
            var seed = (uint)i * 2654435761u;
            _fall[i] = 2f + (7f * MathF.Pow(VilleCpuNoise.Unit(seed ^ 0x51u), 0.7f));
            _x[i] = XMin + (XSize * VilleCpuNoise.Unit(seed ^ 0x52u));
            _z[i] = VilleLayout.StreetStart + (ZSize * VilleCpuNoise.Unit(seed ^ 0x53u));
            _y[i] = Top * VilleCpuNoise.Unit(seed ^ 0x54u);
        }

        // Une goutte représente l'eau d'une pluie de 30 mm/h sur toute la zone, divisée par les gouttes qui tombent chaque seconde.
        var meanFall = 0.0;
        foreach (var fall in _fall)
        {
            meanFall += fall;
        }

        meanFall /= count;
        var landedPerSecond = count / (Top / meanFall);
        HitVolume = (float)(VilleCpuStreetWater.Rain * XSize * ZSize / landedPerSecond);
    }

    public int Count { get; }

    public int Chunks { get; }

    /// <summary>Volume d'eau d'une goutte (m³).</summary>
    public float HitVolume { get; }

    /// <summary>Gouttes reçues par chaque toit depuis le dernier écoulement.</summary>
    public int[] LotHits => _lotHits;

    public ulong[] LineSums => _lineSums;

    /// <summary>Un pas des paquets [<paramref name="first"/>, <paramref name="first"/> + <paramref name="count"/>).</summary>
    public long Advance(VilleCpuPool pool, int first, int count, long pass)
    {
        _firstChunk = first;
        _pass = pass;
        pool.Run(count, _stepLine);
        return (long)count * ChunkSize;
    }

    private void StepLine(int line)
    {
        var chunk = _firstChunk + line;
        var start = chunk * ChunkSize;
        var end = start + ChunkSize;
        var city = _city;
        var heights = city.Height;
        var lots = city.Lot;
        var ground = _ground;
        var dt = Step;
        var response = Step / WindResponse;
        var sum = 0UL;
        for (var i = start; i < end; i++)
        {
            var x = _x[i];
            var y = _y[i];
            var z = _z[i];
            var wind = _wind.Near(x, y, z);
            var vx = _vx[i] + ((wind.X - _vx[i]) * response);
            var vz = _vz[i] + ((wind.Z - _vz[i]) * response);
            x += vx * dt;
            y += (wind.Y - _fall[i]) * dt;
            z += vz * dt;

            // Sortie de la zone : la goutte revient de l'autre côté, sans changer le débit.
            x -= XSize * MathF.Floor((x - XMin) / XSize);
            z -= ZSize * MathF.Floor((z - VilleLayout.StreetStart) / ZSize);
            var cell = city.IndexOf(x, z);
            if (y < heights[cell])
            {
                var lot = lots[cell];
                if (lot >= 0)
                {
                    Interlocked.Increment(ref _lotHits[lot]);
                }
                else
                {
                    var water = ground.CellOf(x, z);
                    if (water >= 0)
                    {
                        Interlocked.Increment(ref ground.Hits[water]);
                    }
                }

                var seed = ((uint)i * 2654435761u) ^ ((uint)_pass * 40503u) ^ 0x6Du;
                x = XMin + (XSize * VilleCpuNoise.Unit(seed ^ 0x61u));
                z = VilleLayout.StreetStart + (ZSize * VilleCpuNoise.Unit(seed ^ 0x62u));
                y = Top - (_fall[i] * dt * VilleCpuNoise.Unit(seed ^ 0x63u));
                vx = wind.X;
                vz = wind.Z;
            }

            _x[i] = x;
            _y[i] = y;
            _z[i] = z;
            _vx[i] = vx;
            _vz[i] = vz;
            sum = VilleCpuNoise.Mix(sum, x + y + z);
        }

        _lineSums[line] = sum;
    }
}

/// <summary>
/// Charge de mesure : feuilles et papiers, emportés par l'eau qui coule ou poussés par le vent au ras du sol, jusqu'à ce qu'une
/// grille les avale ; ils renaissent alors ailleurs. Aucun n'est dessiné.
/// </summary>
internal sealed class VilleCpuLeaves
{
    public const int ChunkSize = 1024;

    private readonly VilleCpuWind _wind;
    private readonly VilleCpuWaterGrid _water;
    private readonly float[] _x;
    private readonly float[] _z;
    private readonly float[] _vx;
    private readonly float[] _vz;
    private readonly float[] _drag;
    private readonly ulong[] _lineSums;
    private readonly Action<int> _stepLine;
    private float _dt;
    private long _pass;

    public VilleCpuLeaves(int count, VilleCpuWind wind, VilleCpuWaterGrid water)
    {
        _wind = wind;
        _water = water;
        Count = count;
        _x = new float[count];
        _z = new float[count];
        _vx = new float[count];
        _vz = new float[count];
        _drag = new float[count];
        _lineSums = new ulong[count / ChunkSize];
        _stepLine = StepLine;
        for (var i = 0; i < count; i++)
        {
            Respawn(i, 0);
            _drag[i] = 0.2f + (0.6f * VilleCpuNoise.Unit((uint)i ^ 0xA1u));
        }
    }

    public int Count { get; }

    public ulong[] LineSums => _lineSums;

    public long Advance(VilleCpuPool pool, float dt, long pass)
    {
        _dt = dt;
        _pass = pass;
        pool.Run(_lineSums.Length, _stepLine);
        return Count;
    }

    private void Respawn(int i, long pass)
    {
        var seed = ((uint)i * 2246822519u) ^ ((uint)pass * 3266489917u);
        _x[i] = -7.8f + (15.6f * VilleCpuNoise.Unit(seed ^ 0x71u));
        _z[i] = VilleLayout.StreetStart + 1f + ((VilleLayout.StreetEnd - VilleLayout.StreetStart - 2f) * VilleCpuNoise.Unit(seed ^ 0x72u));
        _vx[i] = 0f;
        _vz[i] = 0f;
    }

    private void StepLine(int line)
    {
        var water = _water;
        var dt = _dt;
        var sum = 0UL;
        for (var i = line * ChunkSize; i < (line + 1) * ChunkSize; i++)
        {
            var x = _x[i];
            var z = _z[i];
            var cell = water.CellOf(x, z);
            if (cell < 0)
            {
                Respawn(i, _pass);
                continue;
            }

            // Sur l'eau, la feuille suit le courant ; au sec, le vent du bas la pousse et le sol la freine.
            var depth = water.Depth[cell];
            float targetX;
            float targetZ;
            float rate;
            if (depth > 0.001f)
            {
                targetX = 0.5f * (water.FlowX[cell] + water.FlowX[cell + 1]) / depth;
                targetZ = 0.5f * (water.FlowZ[cell] + water.FlowZ[cell + water.Stride]) / depth;
                rate = 2f;
            }
            else
            {
                var wind = _wind.Near(x, 0.5f, z);
                var gust = MathF.Max(MathF.Sqrt((wind.X * wind.X) + (wind.Z * wind.Z)) - 1.2f, 0f);
                targetX = wind.X * _drag[i] * MathF.Min(gust, 1f);
                targetZ = wind.Z * _drag[i] * MathF.Min(gust, 1f);
                rate = 1f;
            }

            var vx = _vx[i] + ((targetX - _vx[i]) * MathF.Min(rate * dt, 1f));
            var vz = _vz[i] + ((targetZ - _vz[i]) * MathF.Min(rate * dt, 1f));
            x = Math.Clamp(x + (vx * dt), -7.95f, 7.95f);
            z += vz * dt;
            _x[i] = x;
            _z[i] = z;
            _vx[i] = vx;
            _vz[i] = vz;
            if (VilleCpuGround.IsGrate(x, z))
            {
                Respawn(i, _pass);
            }

            sum = VilleCpuNoise.Mix(sum, x + z);
        }

        _lineSums[line] = sum;
    }
}
