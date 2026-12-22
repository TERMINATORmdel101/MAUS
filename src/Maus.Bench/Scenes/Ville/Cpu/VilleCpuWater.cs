using System.Numerics;
using System.Runtime.CompilerServices;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Le sol tel que l'eau le voit : plus détaillé que la géométrie dessinée, qui reste plate. Ne dépend que de la position, jamais du
/// plan des parcelles ni des enseignes (qui changent en mode léger) : la partie fixe reste la même partout.
/// </summary>
internal static class VilleCpuGround
{
    /// <summary>Grilles d'évacuation dans les caniveaux, des deux côtés : la première, puis une tous les <see cref="GrateSpacing"/> mètres.</summary>
    public const float GrateStart = 6f;

    public const float GrateSpacing = 24f;

    /// <summary>Distance des grilles à l'axe de la rue.</summary>
    public const float GrateX = VilleLayout.RoadHalfWidth - 0.25f;

    /// <summary>Profondeur de la texture du revêtement : l'eau qui y reste coule entre les grains et ne se voit pas comme une nappe.</summary>
    public const float AsphaltTexture = 0.0006f;

    public const float PavingTexture = 0.0004f;

    /// <summary>Pente le long de la rue : l'eau des caniveaux descend vers les z petits, entre deux grilles.</summary>
    private const float Grade = 0.003f;

    /// <summary>Bombé de la chaussée, de l'axe au caniveau : 1,3 %.</summary>
    private const float Crown = 0.06f;

    /// <summary>Vrai dans les bandes des rues transversales.</summary>
    public static bool InCrossStreet(float z)
    {
        foreach (var center in VilleLayout.CrossStreets)
        {
            if (MathF.Abs(z - center) < VilleLayout.CrossStreetWidth / 2f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Vrai sur la chaussée (rues transversales comprises), faux sur le trottoir.</summary>
    public static bool IsRoad(float x, float z) => MathF.Abs(x) < VilleLayout.RoadHalfWidth || InCrossStreet(z);

    /// <summary>Hauteur du sol (mètres).</summary>
    public static float At(float x, float z)
    {
        var across = MathF.Abs(x);
        var height = Grade * (z + 60f);

        // Affaissements larges du revêtement, puis bosses moyennes et grain : de quoi faire de vraies flaques et non des taches rondes.
        var settle = (0.03f * (VilleCpuNoise.Value(x / 4.2f, z / 7.5f, 11u) - 0.5f)) + (0.012f * (VilleCpuNoise.Value(x / 1.3f, z / 1.7f, 12u) - 0.5f));
        var grain = 0.004f * (VilleCpuNoise.Value(x / 0.31f, z / 0.33f, 13u) - 0.5f);
        if (IsRoad(x, z))
        {
            // Chaussée : bombée, deux ornières par voie aux passages des roues, caniveau qui descend vers la grille la plus proche.
            var edge = MathF.Min(across, VilleLayout.RoadHalfWidth);
            height += Crown * (1f - (edge / VilleLayout.RoadHalfWidth));
            var wear = 0.6f + (0.4f * VilleCpuNoise.Value(x / 9f, z / 21f, 14u));
            height -= 0.008f * wear * (Bump(across, 1.35f, 0.34f) + Bump(across, 3.15f, 0.34f));
            var toGrate = MathF.Abs(Wrap(z - GrateStart, GrateSpacing) - (GrateSpacing / 2f)) / (GrateSpacing / 2f);
            var gutter = Math.Clamp(1f - ((VilleLayout.RoadHalfWidth - across) / 0.45f), 0f, 1f);
            height -= gutter * (0.006f + (0.022f * toGrate));

            // Rapiéçages : plaques rectangulaires un peu plus hautes ou plus basses que le reste.
            height += Patch(x, z);
            if (InCrossStreet(z))
            {
                // Rue transversale : son propre bombé, en travers de z, qui naît au bord de la rue principale.
                var center = MathF.Abs(z - NearestCross(z));
                var blend = Math.Clamp((across - VilleLayout.RoadHalfWidth) / 2.5f, 0f, 1f);
                height += Crown * (1f - (center / (VilleLayout.CrossStreetWidth / 2f))) * blend * blend * (3f - (2f * blend));
            }

            return height + settle + grain;
        }

        // Trottoir : penche vers la bordure, dalles d'un mètre un peu affaissées ou soulevées, chacune à sa façon.
        height += VilleLayout.SidewalkHeight + (0.02f * (across - VilleLayout.RoadHalfWidth));
        var slabX = MathF.Floor(x);
        var slabZ = MathF.Floor(z);
        var seed = ((uint)(int)slabX * 73856093u) ^ ((uint)(int)slabZ * 19349663u);
        var tiltX = (VilleCpuNoise.Unit(seed ^ 0x31u) - 0.5f) * 0.008f;
        var tiltZ = (VilleCpuNoise.Unit(seed ^ 0x32u) - 0.5f) * 0.008f;
        var sink = (VilleCpuNoise.Unit(seed ^ 0x33u) - 0.6f) * 0.006f;
        height += sink + (tiltX * (x - slabX - 0.5f)) + (tiltZ * (z - slabZ - 0.5f));
        return height + (0.35f * settle) + (0.5f * grain);
    }

    /// <summary>Texture du revêtement à cet endroit.</summary>
    public static float TextureAt(float x, float z) => IsRoad(x, z) ? AsphaltTexture : PavingTexture;

    /// <summary>Vrai sur une grille d'évacuation (40 cm de côté).</summary>
    public static bool IsGrate(float x, float z)
    {
        if (MathF.Abs(MathF.Abs(x) - GrateX) > 0.2f || InCrossStreet(z))
        {
            return false;
        }

        var along = Wrap(z - GrateStart + (GrateSpacing / 2f), GrateSpacing) - (GrateSpacing / 2f);
        return MathF.Abs(along) <= 0.2f;
    }

    private static float NearestCross(float z)
    {
        var best = VilleLayout.CrossStreets[0];
        foreach (var center in VilleLayout.CrossStreets)
        {
            if (MathF.Abs(z - center) < MathF.Abs(z - best))
            {
                best = center;
            }
        }

        return best;
    }

    private static float Wrap(float value, float period) => value - (period * MathF.Floor(value / period));

    private static float Bump(float value, float center, float width)
    {
        var t = (value - center) / width;
        return MathF.Exp(-t * t);
    }

    /// <summary>Un rapiéçage par case de 6 × 9 m au plus, une sur trois : quelques millimètres de marche à son bord.</summary>
    private static float Patch(float x, float z)
    {
        var cellX = MathF.Floor(x / 6f);
        var cellZ = MathF.Floor(z / 9f);
        var seed = ((uint)(int)cellX * 2654435761u) ^ ((uint)(int)cellZ * 40503u) ^ 0x9E37u;
        if (VilleCpuNoise.Unit(seed) > 0.33f)
        {
            return 0f;
        }

        var u = (x / 6f) - cellX;
        var v = (z / 9f) - cellZ;
        var u0 = 0.1f + (0.3f * VilleCpuNoise.Unit(seed ^ 1u));
        var v0 = 0.1f + (0.3f * VilleCpuNoise.Unit(seed ^ 2u));
        var u1 = u0 + 0.25f + (0.3f * VilleCpuNoise.Unit(seed ^ 3u));
        var v1 = v0 + 0.2f + (0.4f * VilleCpuNoise.Unit(seed ^ 4u));
        return u > u0 && u < u1 && v > v0 && v < v1 ? (VilleCpuNoise.Unit(seed ^ 5u) - 0.55f) * 0.012f : 0f;
    }
}

/// <summary>
/// Équations en eau peu profonde sur une grille, en approximation d'inertie locale : les débits, placés sur les faces des cases,
/// répondent à la pente de la surface et au frottement (laminaire pour une nappe mince, turbulent au-delà) ; la profondeur suit
/// ensuite par conservation. Chaque passe ne lit que ce que l'autre écrit : le résultat ne dépend pas du nombre de fils.
/// Bords : façades fermées, bouts de la rue et rues transversales ouverts (l'eau s'en va).
/// </summary>
internal sealed class VilleCpuWaterGrid
{
    /// <summary>Colonnes de garde de chaque côté : le vecteur peut lire à côté sans cas particulier, quelle que soit sa largeur.</summary>
    public const int Pad = 16;

    private const float WallHeight = 100f;
    private const float Gravity = 9.81f;
    private const float Turbulent = 0.006f;

    /// <summary>Trois fois la viscosité de l'eau : frein d'une nappe très mince (écoulement laminaire).</summary>
    private const float Viscous = 3e-6f;

    private readonly Action<int> _fluxLine;
    private readonly Action<int> _depthLine;
    private readonly int _rowsPerLine;
    private readonly int _lines;
    private VilleCpuPool _pool = null!;
    private float _dt;
    private float _rain;
    private float _growth;
    private float _hitDepth;

    /// <param name="width">Colonnes ; un multiple de 16, pour qu'aucun vecteur ne déborde sur les gardes en écrivant la profondeur.</param>
    /// <param name="rows">Rangées.</param>
    /// <param name="cell">Côté d'une case.</param>
    /// <param name="xMin">Bord de la grille en x.</param>
    /// <param name="zMin">Bord de la grille en z.</param>
    /// <param name="rowsPerLine">Rangées par ligne de travail.</param>
    /// <param name="withHits">Gouttes comptées une à une (charge de mesure) au lieu d'une pluie uniforme.</param>
    /// <param name="withGrowth">Flaques qui montent avec le temps (partie fixe).</param>
    public VilleCpuWaterGrid(int width, int rows, float cell, float xMin, float zMin, int rowsPerLine, bool withHits, bool withGrowth)
    {
        if (width % 16 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "la largeur doit être un multiple de 16");
        }

        Width = width;
        Rows = rows + 2;
        Stride = width + (2 * Pad);
        Cell = cell;
        XMin = xMin;
        ZMin = zMin;
        var size = Stride * Rows;
        Depth = new float[size];
        FlowX = new float[size];
        FlowZ = new float[size];
        Ground = new float[size];
        Hits = withHits ? new int[size] : [];
        Growth = withGrowth ? new float[size] : [];
        Array.Fill(Ground, WallHeight);
        _rowsPerLine = rowsPerLine;
        _lines = (Rows + rowsPerLine - 1) / rowsPerLine;
        _fluxLine = FluxLine;
        _depthLine = DepthLine;
    }

    public int Width { get; }

    /// <summary>Rangées, gardes comprises : la rangée 0 et la dernière sont les bouts ouverts de la rue.</summary>
    public int Rows { get; }

    public int Stride { get; }

    public float Cell { get; }

    public float XMin { get; }

    public float ZMin { get; }

    public float[] Depth { get; }

    /// <summary>Débit par unité de largeur (m²/s) à travers la face ouest de chaque case.</summary>
    public float[] FlowX { get; }

    /// <summary>Débit à travers la face du côté des z petits.</summary>
    public float[] FlowZ { get; }

    public float[] Ground { get; }

    /// <summary>Gouttes reçues depuis le dernier pas, par case : des entiers, donc une somme indépendante de l'ordre des fils.</summary>
    public int[] Hits { get; }

    /// <summary>Partie de la profondeur qui monte avec le temps (le creux d'une flaque sous son niveau de débordement).</summary>
    public float[] Growth { get; }

    /// <summary>Cases mises à jour par pas, gardes exclues.</summary>
    public long CellsPerStep => (long)Width * (Rows - 2);

    public int IndexOf(int column, int row) => ((row + 1) * Stride) + Pad + column;

    public float X(int column) => XMin + ((column + 0.5f) * Cell);

    public float Z(int row) => ZMin + ((row + 0.5f) * Cell);

    /// <summary>Case d'un point, -1 hors de la grille.</summary>
    public int CellOf(float x, float z)
    {
        var column = (int)MathF.Floor((x - XMin) / Cell);
        var row = (int)MathF.Floor((z - ZMin) / Cell);
        return (uint)column < (uint)Width && (uint)row < (uint)(Rows - 2) ? IndexOf(column, row) : -1;
    }

    /// <summary>Remplit le sol d'après <see cref="VilleCpuGround"/>, et ouvre les bouts de la rue et les rues transversales.</summary>
    public void FillGround(VilleCpuPool pool)
    {
        pool.Run(Rows - 2, row =>
        {
            var z = Z(row);
            for (var column = 0; column < Width; column++)
            {
                Ground[IndexOf(column, row)] = VilleCpuGround.At(X(column), z);
            }

            // Une rue transversale emporte l'eau qui arrive à ses bords ; ailleurs, la façade est un mur.
            if (VilleCpuGround.InCrossStreet(z))
            {
                Ground[IndexOf(-1, row)] = Ground[IndexOf(0, row)];
                Ground[IndexOf(Width, row)] = Ground[IndexOf(Width - 1, row)];
            }
        });

        for (var column = 0; column < Width; column++)
        {
            Ground[IndexOf(column, -1)] = Ground[IndexOf(column, 0)];
            Ground[IndexOf(column, Rows - 2)] = Ground[IndexOf(column, Rows - 3)];
        }
    }

    /// <summary>Vrai sur un bord ouvert de la grille : l'eau qui l'atteint s'en va.</summary>
    public bool IsOutlet(int column, int row) => row == 0 || row == Rows - 3 || ((column == 0 || column == Width - 1) && VilleCpuGround.InCrossStreet(Z(row)));

    /// <summary>Un pas de temps.</summary>
    /// <param name="pool">Fils de calcul.</param>
    /// <param name="dt">Durée.</param>
    /// <param name="rain">Pluie uniforme (m/s), quand les gouttes ne sont pas comptées une à une.</param>
    /// <param name="growth">Montée des flaques (fraction de <see cref="Growth"/> par seconde).</param>
    /// <param name="hitDepth">Hauteur d'eau apportée à une case par une goutte comptée.</param>
    public void Step(VilleCpuPool pool, float dt, float rain, float growth, float hitDepth)
    {
        _pool = pool;
        _dt = dt;
        _rain = rain;
        _growth = growth;
        _hitDepth = hitDepth;
        pool.Run(_lines, _fluxLine);
        pool.Run(_lines, _depthLine);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Face(Vector<float> flow, Vector<float> levelA, Vector<float> groundA, Vector<float> levelB, Vector<float> groundB, Vector<float> gravityDt, Vector<float> inverseCell, Vector<float> turbulent, Vector<float> viscous, Vector<float> limit)
    {
        var wet = Vector.Max(Vector.Max(levelA, levelB) - Vector.Max(groundA, groundB), Vector<float>.Zero);
        var slope = (levelB - levelA) * inverseCell;
        var friction = Vector<float>.One + (((turbulent * Vector.Abs(flow)) + viscous) / Vector.Max(wet * wet, new Vector<float>(1e-9f)));
        var next = (flow - (gravityDt * wet * slope)) / friction;
        var most = wet * limit;
        return Vector.Max(Vector.Min(next, most), -most);
    }

    private void FluxLine(int line)
    {
        var first = Math.Max(1, line * _rowsPerLine);
        var end = Math.Min((line + 1) * _rowsPerLine, Rows);
        var dt = _dt;
        var gravityDt = new Vector<float>(Gravity * dt);
        var inverseCell = new Vector<float>(1f / Cell);
        var turbulent = new Vector<float>(Turbulent * dt);
        var viscous = new Vector<float>(Viscous * dt);
        var limit = new Vector<float>(0.24f * Cell / dt);
        var depth = Depth;
        var ground = Ground;
        var flowX = FlowX;
        var flowZ = FlowZ;
        var stride = Stride;
        var step = Vector<float>.Count;
        for (var row = first; row < end; row++)
        {
            var start = (row * stride) + Pad;
            var stop = start + Width + 1;
            for (var i = start; i < stop; i += step)
            {
                var groundHere = new Vector<float>(ground, i);
                var groundWest = new Vector<float>(ground, i - 1);
                var groundNorth = new Vector<float>(ground, i - stride);
                var levelHere = new Vector<float>(depth, i) + groundHere;
                var levelWest = new Vector<float>(depth, i - 1) + groundWest;
                var levelNorth = new Vector<float>(depth, i - stride) + groundNorth;
                Face(new Vector<float>(flowX, i), levelWest, groundWest, levelHere, groundHere, gravityDt, inverseCell, turbulent, viscous, limit).CopyTo(flowX, i);
                Face(new Vector<float>(flowZ, i), levelNorth, groundNorth, levelHere, groundHere, gravityDt, inverseCell, turbulent, viscous, limit).CopyTo(flowZ, i);
            }
        }
    }

    private void DepthLine(int line)
    {
        var first = Math.Max(1, line * _rowsPerLine);
        var end = Math.Min((line + 1) * _rowsPerLine, Rows - 1);
        var scale = new Vector<float>(_dt / Cell);
        var rainDepth = new Vector<float>(_rain * _dt);
        var growth = new Vector<float>(_growth * _dt);
        var hitDepth = new Vector<float>(_hitDepth);
        var depth = Depth;
        var flowX = FlowX;
        var flowZ = FlowZ;
        var hits = Hits;
        var pools = Growth;
        var withHits = hits.Length > 0;
        var withGrowth = pools.Length > 0 && _growth > 0f;
        var stride = Stride;
        var step = Vector<float>.Count;
        for (var row = first; row < end; row++)
        {
            var start = (row * stride) + Pad;
            var stop = start + Width;
            for (var i = start; i < stop; i += step)
            {
                var net = (new Vector<float>(flowX, i) - new Vector<float>(flowX, i + 1) + new Vector<float>(flowZ, i) - new Vector<float>(flowZ, i + stride)) * scale;
                var next = new Vector<float>(depth, i) + net;
                next += withHits ? Vector.ConvertToSingle(new Vector<int>(hits, i)) * hitDepth : rainDepth;
                if (withGrowth)
                {
                    next += new Vector<float>(pools, i) * growth;
                }

                Vector.Max(next, Vector<float>.Zero).CopyTo(depth, i);
            }

            if (withHits)
            {
                Array.Clear(hits, start, Width);
            }
        }
    }
}

/// <summary>
/// Partie fixe, l'eau de la rue : la grille même que le rendu reçoit (<see cref="VilleWaterSpec"/>, 128 × 2048 cases de 12,5 cm),
/// avec son sol détaillé, ses grilles d'évacuation et la pluie. L'état établi sous la pluie est calculé une fois au départ : après un
/// saut, l'eau est aussitôt à sa place, et une machine lente montre la même rue qu'une machine rapide. Les flaques montent pendant
/// le trajet, sans jamais dépasser leur niveau de débordement : le sol les borne.
/// </summary>
internal sealed class VilleCpuStreetWater
{
    /// <summary>Pluie retenue (m/s) : environ 30 mm par heure, une grosse averse.</summary>
    public const float Rain = 8.3e-6f;

    /// <summary>Remplissage des flaques au début du trajet ; elles sont pleines à sa fin.</summary>
    public const float FillAtStart = 0.75f;

    public const float FillDuration = 96f;

    private const int RowsPerLine = 32;
    private const float PondMinDepth = 0.0008f;
    private const float PondMaxDepth = 0.05f;

    /// <summary>Mise en place, d'abord sur une grille quatre fois plus grossière : près de sept minutes de pluie, de quoi établir la nappe.</summary>
    private const int CoarseRatio = 4;

    private const float CoarseStep = 0.25f;
    private const int CoarseSteps = 1600;

    /// <summary>Puis sur la vraie grille : trente secondes à grands pas, une demi-seconde au pas fixe.</summary>
    private const float SpinStep = 0.05f;

    private const int SpinSteps = 600;
    private const int SettleSteps = 60;

    /// <summary>Nappe reprise de la grille grossière au plus : au-delà, ce sont ses creux à elle, pas ceux du vrai sol.</summary>
    private const float CoarseFilmMax = 0.008f;

    /// <summary>Part de l'eau qu'une grille avale à chaque pas de 1/120 s.</summary>
    private const float GrateKeep = 0.6f;

    private readonly VilleCpuWaterGrid _grid;
    private readonly float[] _texture;
    private readonly Action<int> _resetLine;
    private readonly Action<int> _publishLine;
    private int[] _grates = [];
    private float[] _fullDepth = [];
    private float[] _fullX = [];
    private float[] _fullZ = [];
    private float _resetFill;
    private VilleField2[]? _output;

    public VilleCpuStreetWater()
    {
        _grid = new VilleCpuWaterGrid(VilleWaterSpec.WaterWidth, VilleWaterSpec.WaterLength, VilleWaterSpec.WaterCell, VilleWaterSpec.WaterMinX, VilleWaterSpec.WaterMinZ, RowsPerLine, withHits: false, withGrowth: true);
        _texture = new float[_grid.Depth.Length];
        _resetLine = ResetLine;
        _publishLine = PublishLine;
    }

    public VilleCpuWaterGrid Grid => _grid;

    public long CellsPerStep => _grid.CellsPerStep;

    /// <summary>Remplissage des flaques à cet instant : ne dépend que du temps.</summary>
    public static float FillAt(double time) => FillAtStart + ((1f - FillAtStart) * Math.Clamp((float)time / FillDuration, 0f, 1f));

    /// <summary>Hauteur d'eau libre d'une case, au-dessus de la texture du revêtement.</summary>
    public float FreeDepth(int index) => MathF.Max(_grid.Depth[index] - _texture[index], 0f);

    /// <summary>Prépare le sol, les flaques à leur niveau de débordement et la nappe qui coule vers les grilles.</summary>
    public void Prepare(VilleCpuPool pool)
    {
        var grid = _grid;
        grid.FillGround(pool);
        for (var row = 0; row < VilleWaterSpec.WaterLength; row++)
        {
            for (var column = 0; column < grid.Width; column++)
            {
                _texture[grid.IndexOf(column, row)] = VilleCpuGround.TextureAt(grid.X(column), grid.Z(row));
            }
        }

        _grates = FindGrates(grid);
        var film = CoarseFilm(pool);
        var level = FillDepressions(grid, _grates);
        for (var row = 0; row < VilleWaterSpec.WaterLength; row++)
        {
            for (var column = 0; column < grid.Width; column++)
            {
                var i = grid.IndexOf(column, row);
                var pond = level[i] - grid.Ground[i];
                pond = pond > PondMinDepth ? MathF.Min(pond, PondMaxDepth) : 0f;
                grid.Depth[i] = MathF.Max(pond, film(grid.X(column), grid.Z(row)));
                grid.Growth[i] = pond;
            }
        }

        for (var n = 0; n < SpinSteps; n++)
        {
            StepAt(pool, SpinStep, 0f);
        }

        for (var n = 0; n < SettleSteps; n++)
        {
            StepAt(pool, VilleCpuThread.FixedStep, 0f);
        }

        _fullDepth = (float[])grid.Depth.Clone();
        _fullX = (float[])grid.FlowX.Clone();
        _fullZ = (float[])grid.FlowZ.Clone();
    }

    public void Reset(double time, VilleCpuPool pool)
    {
        _resetFill = FillAt(time);
        pool.Run((_grid.Rows + RowsPerLine - 1) / RowsPerLine, _resetLine);
    }

    /// <summary>Un pas fixe de 1/120 s.</summary>
    public long Advance(double time, VilleCpuPool pool)
    {
        var growth = time < FillDuration ? (1f - FillAtStart) / FillDuration : 0f;
        StepAt(pool, VilleCpuThread.FixedStep, growth);
        return _grid.CellsPerStep;
    }

    /// <summary>Recopie la grille dans le résultat : A = hauteur d'eau libre, B = vitesse d'écoulement.</summary>
    public long Publish(VilleCpuPool pool, VilleCpuFrame output)
    {
        _output = output.Water;
        pool.Run(VilleWaterSpec.WaterLength / RowsPerLine, _publishLine);
        _output = null;
        return VilleWaterSpec.WaterCells;
    }

    /// <summary>Volume d'eau sur la grille (m³) : tests de longue durée.</summary>
    public double Volume()
    {
        var sum = 0.0;
        for (var row = 0; row < VilleWaterSpec.WaterLength; row++)
        {
            for (var column = 0; column < _grid.Width; column++)
            {
                sum += _grid.Depth[_grid.IndexOf(column, row)];
            }
        }

        return sum * _grid.Cell * _grid.Cell;
    }

    /// <summary>La nappe établie sur une grille grossière, lue ensuite en tout point (bilinéaire) : le vrai sol part d'elle.</summary>
    private static Func<float, float, float> CoarseFilm(VilleCpuPool pool)
    {
        const float cell = VilleWaterSpec.WaterCell * CoarseRatio;
        var coarse = new VilleCpuWaterGrid(VilleWaterSpec.WaterWidth / CoarseRatio, VilleWaterSpec.WaterLength / CoarseRatio, cell, VilleWaterSpec.WaterMinX, VilleWaterSpec.WaterMinZ, 16, withHits: false, withGrowth: false);
        coarse.FillGround(pool);

        // Une case grossière qui contient une grille d'évacuation en est une.
        var grates = new List<int>();
        for (var row = 0; row < coarse.Rows - 2; row++)
        {
            for (var column = 0; column < coarse.Width; column++)
            {
                var found = false;
                for (var k = 0; k < CoarseRatio * CoarseRatio && !found; k++)
                {
                    found = VilleCpuGround.IsGrate(coarse.XMin + ((column + (((k % CoarseRatio) + 0.5f) / CoarseRatio)) * cell), coarse.ZMin + ((row + (((k / CoarseRatio) + 0.5f) / CoarseRatio)) * cell));
                }

                if (found)
                {
                    grates.Add(coarse.IndexOf(column, row));
                }
            }
        }

        var keep = MathF.Pow(GrateKeep, CoarseStep / VilleCpuThread.FixedStep);
        for (var n = 0; n < CoarseSteps; n++)
        {
            coarse.Step(pool, CoarseStep, Rain, 0f, 0f);
            foreach (var grate in grates)
            {
                coarse.Depth[grate] *= keep;
            }
        }

        return (x, z) =>
        {
            var u = Math.Clamp(((x - coarse.XMin) / cell) - 0.5f, 0f, coarse.Width - 1.001f);
            var v = Math.Clamp(((z - coarse.ZMin) / cell) - 0.5f, 0f, coarse.Rows - 3.001f);
            var column = (int)u;
            var row = (int)v;
            var i = coarse.IndexOf(column, row);
            var near = coarse.Depth[i] + ((coarse.Depth[i + 1] - coarse.Depth[i]) * (u - column));
            var far = coarse.Depth[i + coarse.Stride] + ((coarse.Depth[i + coarse.Stride + 1] - coarse.Depth[i + coarse.Stride]) * (u - column));
            return MathF.Min(near + ((far - near) * (v - row)), CoarseFilmMax);
        };
    }

    private static int[] FindGrates(VilleCpuWaterGrid grid)
    {
        var cells = new List<int>();
        for (var row = 0; row < grid.Rows - 2; row++)
        {
            for (var column = 0; column < grid.Width; column++)
            {
                if (VilleCpuGround.IsGrate(grid.X(column), grid.Z(row)))
                {
                    cells.Add(grid.IndexOf(column, row));
                }
            }
        }

        return [.. cells];
    }

    /// <summary>Niveau où l'eau s'arrête de monter dans chaque creux : remplissage par le bord le plus bas, avec une file de priorité.</summary>
    private static float[] FillDepressions(VilleCpuWaterGrid grid, int[] grates)
    {
        var level = new float[grid.Depth.Length];
        Array.Fill(level, float.PositiveInfinity);
        var queue = new PriorityQueue<int, float>();
        void Seed(int cell)
        {
            if (float.IsPositiveInfinity(level[cell]))
            {
                level[cell] = grid.Ground[cell];
                queue.Enqueue(cell, level[cell]);
            }
        }

        foreach (var grate in grates)
        {
            Seed(grate);
        }

        for (var row = 0; row < grid.Rows - 2; row++)
        {
            for (var column = 0; column < grid.Width; column++)
            {
                if (grid.IsOutlet(column, row))
                {
                    Seed(grid.IndexOf(column, row));
                }
            }
        }

        Span<int> around = [-1, 1, -grid.Stride, grid.Stride];
        while (queue.TryDequeue(out var cell, out var height))
        {
            foreach (var offset in around)
            {
                var next = cell + offset;
                if (grid.Ground[next] >= 50f || !float.IsPositiveInfinity(level[next]))
                {
                    continue;
                }

                // Les gardes ouvertes ne sont pas des cases : elles ne retiennent rien.
                var row = (next / grid.Stride) - 1;
                if (row < 0 || row >= grid.Rows - 2)
                {
                    continue;
                }

                level[next] = MathF.Max(grid.Ground[next], height);
                queue.Enqueue(next, level[next]);
            }
        }

        return level;
    }

    private void StepAt(VilleCpuPool pool, float dt, float growth)
    {
        _grid.Step(pool, dt, Rain, growth, 0f);

        // Une grille avale une part de l'eau qui l'atteint, au prorata du temps : le même débit quel que soit le pas.
        var keep = MathF.Pow(GrateKeep, dt / VilleCpuThread.FixedStep);
        var depth = _grid.Depth;
        foreach (var grate in _grates)
        {
            depth[grate] *= keep;
        }
    }

    private void ResetLine(int line)
    {
        var grid = _grid;
        var start = line * RowsPerLine * grid.Stride;
        var end = Math.Min(start + (RowsPerLine * grid.Stride), grid.Depth.Length);
        var empty = 1f - _resetFill;
        for (var i = start; i < end; i++)
        {
            grid.Depth[i] = MathF.Max(0f, _fullDepth[i] - (grid.Growth[i] * empty));
            grid.FlowX[i] = _fullX[i];
            grid.FlowZ[i] = _fullZ[i];
        }
    }

    private void PublishLine(int line)
    {
        var grid = _grid;
        var output = _output!;
        var depth = grid.Depth;
        var flowX = grid.FlowX;
        var flowZ = grid.FlowZ;
        var texture = _texture;
        var stride = grid.Stride;
        const float depthScale = 1f / VilleWaterSpec.WaterUnit;
        const float flowScale = 1f / VilleWaterSpec.FlowUnit;
        for (var row = line * RowsPerLine; row < (line + 1) * RowsPerLine; row++)
        {
            var target = row * VilleWaterSpec.WaterWidth;
            var i = grid.IndexOf(0, row);
            for (var column = 0; column < VilleWaterSpec.WaterWidth; column++, i++)
            {
                var h = depth[i];
                var free = MathF.Max(h - texture[i], 0f);

                // Débit au centre de la case, moyenne de ses deux faces dans chaque sens ; vitesse = débit / hauteur.
                var qx = 0.5f * (flowX[i] + flowX[i + 1]);
                var qz = 0.5f * (flowZ[i] + flowZ[i + stride]);
                var speed = MathF.Sqrt((qx * qx) + (qz * qz)) / MathF.Max(h, 0.0005f);
                output[target + column] = new VilleField2((short)MathF.Min(free * depthScale, short.MaxValue), (short)MathF.Min(speed * flowScale, short.MaxValue));
            }
        }
    }
}
