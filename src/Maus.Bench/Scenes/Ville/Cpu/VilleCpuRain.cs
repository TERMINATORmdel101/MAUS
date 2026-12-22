using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Les gouttes sur l'eau : à chaque pas de 1/120 s, <see cref="ImpactsPerStep"/> impacts tirés d'après le numéro du pas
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
