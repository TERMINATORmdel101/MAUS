namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Le travail du processeur, en deux parts (PLAN.md, « Le processeur »).
/// Partie fixe, identique sur tous les PC, à pas fixes de 1/120 s : l'eau de la rue en eau peu profonde (<see cref="VilleCpuStreetWater"/>,
/// 128 × 2048 cases) et les gouttes sur l'eau (<see cref="VilleCpuRipples"/>, 512 impacts par pas, ondes sur 1024 × 1024 cases). C'est
/// elle seule qui nourrit le sol, par Water, Ripples et Impacts.
/// Charge de mesure, sans sortie : le vent dans le canyon de la rue (<see cref="VilleCpuWind"/>, fluide incompressible sur 2,4 millions
/// de cases), deux millions de gouttes lancées contre la ville (<see cref="VilleCpuDrops"/>), l'eau qu'elles font couler des toits et
/// des trottoirs vers les grilles, et les feuilles qu'elle emporte (<see cref="VilleCpuLeaves"/>). Découpée en tranches courtes ; un cycle
/// de <see cref="SlicesPerCycle"/> tranches fait avancer ce monde de 0,1 s. Son total de contrôle ne dépend que du nombre de tranches.
/// Ordre de grandeur, en Release (indicatif, machine partagée) : partie fixe de 0,9 à 1,7 ms par pas sur 10 fils, 1,2 ms sur 4, 1,9 ms
/// sur 2, 3,4 ms sur 1 ; une tranche de charge de mesure vise 1 à 3 ms sur 10 fils. Chiffres et méthode dans les notes du module.
/// </summary>
internal sealed class VilleCpuWorkload : IVilleCpuWorkload
{
    /// <summary>Gouttes de la charge de mesure.</summary>
    public const int DropCount = 512 * VilleCpuDrops.ChunkSize;

    public const int LeafCount = 16 * VilleCpuLeaves.ChunkSize;

    /// <summary>Tranches d'un cycle : transport du vent, divergence, pression, projection, gouttes, sol.</summary>
    public const int SlicesPerCycle = AdvectSlices + WindParts + (Iterations * WindParts) + WindParts + DropSlices + 1;

    private const int AdvectSlices = 24;

    /// <summary>Divergence, chaque itération de pression et projection se font en deux moitiés de rue, une par tranche.</summary>
    private const int WindParts = 2;
    private const int Iterations = 12;
    private const int DropSlices = 32;
    private const int GroundSubsteps = 2;

    /// <summary>Eau des trottoirs et de la chaussée dans la charge de mesure : toute la rue, cases de 25 cm.</summary>
    private const float GroundCell = 0.25f;

    private const float GrateKeep = 0.5f;

    private readonly VilleCpuStreetWater _water = new();
    private VilleCpuRipples? _ripples;
    private VilleCpuPool _pool = null!;
    private VilleCpuCity? _city;
    private VilleCpuWind? _wind;
    private VilleCpuDrops? _drops;
    private VilleCpuWaterGrid? _ground;
    private VilleCpuLeaves? _leaves;
    private int[] _downspouts = [];
    private int[] _groundGrates = [];
    private long _slice;
    private long _cycle;

    public ulong SurplusChecksum { get; private set; }

    /// <summary>Partie fixe, l'eau : tests et mesures.</summary>
    public VilleCpuStreetWater Water => _water;

    /// <summary>Partie fixe, les ondes : tests et mesures.</summary>
    public VilleCpuRipples Ripples => _ripples!;

    /// <summary>Charge de mesure, le vent ; absent en mode léger.</summary>
    public VilleCpuWind? Wind => _wind;

    /// <summary>Étape du cycle de la prochaine tranche : mesures par étape.</summary>
    public int NextStage => (int)(_slice % SlicesPerCycle);

    public void Prepare(VilleLayout layout, VilleCpuPool pool, bool light)
    {
        _pool = pool;
        _water.Prepare(pool);
        _ripples = new VilleCpuRipples(_water);
        _ripples.Prepare(pool);

        // La partie fixe ne change pas en mode léger : le sol reste le même. Seule la charge de mesure disparaît.
        if (light)
        {
            return;
        }

        _city = new VilleCpuCity(layout);
        _wind = new VilleCpuWind(_city);
        var rows = (int)((VilleLayout.StreetEnd - VilleLayout.StreetStart) / GroundCell);
        _ground = new VilleCpuWaterGrid((int)(2f * VilleLayout.FacadeX / GroundCell), rows, GroundCell, -VilleLayout.FacadeX, VilleLayout.StreetStart, 40, withHits: true, withGrowth: false);
        _ground.FillGround(pool);
        _drops = new VilleCpuDrops(DropCount, _city, _wind, _ground);
        _leaves = new VilleCpuLeaves(LeafCount, _wind, _ground);
        _downspouts = new int[_city.Lots.Length];
        for (var n = 0; n < _downspouts.Length; n++)
        {
            // Descente d'eau au pied de la façade, au milieu de la parcelle.
            var lot = _city.Lots[n];
            _downspouts[n] = _ground.CellOf(lot.Side * (VilleLayout.FacadeX - (0.5f * GroundCell)), (lot.ZMin + lot.ZMax) * 0.5f);
        }

        var grates = new List<int>();
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < _ground.Width; column++)
            {
                if (VilleCpuGround.IsGrate(_ground.X(column), _ground.Z(row)))
                {
                    grates.Add(_ground.IndexOf(column, row));
                }
            }
        }

        _groundGrates = [.. grates];
    }

    public void Reset(long tick, VilleCpuView view)
    {
        _water.Reset(tick / (double)VilleCpuThread.TicksPerSecond, _pool);
        _ripples!.Reset(tick, view, _pool);
    }

    public long Advance(long tick, VilleCpuView view)
    {
        var units = _water.Advance(tick / (double)VilleCpuThread.TicksPerSecond, _pool);
        return units + _ripples!.Advance(tick, view, _pool);
    }

    public long Publish(long tick, VilleCpuFrame output) => _water.Publish(_pool, output) + _ripples!.Publish(tick, output, _pool);

    public long Surplus()
    {
        if (_wind is null)
        {
            return 0;
        }

        var stage = (int)(_slice % SlicesPerCycle);
        var checksum = SurplusChecksum;
        const int part = VilleCpuWind.Nz / WindParts;
        long units;
        if (stage < AdvectSlices)
        {
            // Transport du vent, une tranche de rue à la fois.
            if (stage == 0)
            {
                _wind.SetDrive(_cycle);
            }

            const int lines = VilleCpuWind.Nz / AdvectSlices;
            units = _wind.Advect(_pool, stage * lines, lines);
            checksum = Fold(checksum, _wind.LineSums, stage * lines, lines);
        }
        else if (stage < AdvectSlices + WindParts)
        {
            var half = stage - AdvectSlices;
            if (half == 0)
            {
                _wind.EndAdvect();
            }

            units = _wind.Divergence(_pool, half * part, part);
        }
        else if (stage < AdvectSlices + WindParts + (Iterations * WindParts))
        {
            var half = (stage - AdvectSlices - WindParts) % WindParts;
            units = _wind.Pressure(_pool, half * part, part);
            checksum = Fold(checksum, _wind.LineSums, half * part, part);
            if (half == WindParts - 1)
            {
                _wind.EndPressure();
            }
        }
        else if (stage < AdvectSlices + (WindParts * (Iterations + 2)))
        {
            var half = stage - AdvectSlices - (WindParts * (Iterations + 1));
            units = _wind.Project(_pool, half * part, part);
            checksum = Fold(checksum, _wind.LineSums, half * part, part);
        }
        else if (stage < SlicesPerCycle - 1)
        {
            var chunks = _drops!.Chunks / DropSlices;
            var group = stage - AdvectSlices - (WindParts * (Iterations + 2));
            units = _drops.Advance(_pool, group * chunks, chunks, _cycle);
            checksum = Fold(checksum, _drops.LineSums, 0, chunks);
        }
        else
        {
            units = Ground();
            checksum = Fold(checksum, _leaves!.LineSums, 0, _leaves.LineSums.Length);
            _cycle++;
        }

        SurplusChecksum = checksum;
        _slice++;
        return units;
    }

    private static ulong Fold(ulong checksum, ulong[] sums, int first, int count)
    {
        for (var i = first; i < first + count; i++)
        {
            checksum = (checksum ^ sums[i]) * 1099511628211UL;
        }

        return checksum;
    }

    /// <summary>L'eau de la charge de mesure : descentes des toits, ruissellement, grilles, feuilles emportées.</summary>
    private long Ground()
    {
        var ground = _ground!;
        var drops = _drops!;
        var cellArea = GroundCell * GroundCell;
        var lotHits = drops.LotHits;
        for (var n = 0; n < lotHits.Length; n++)
        {
            if (_downspouts[n] >= 0)
            {
                ground.Depth[_downspouts[n]] += lotHits[n] * drops.HitVolume / cellArea;
            }

            lotHits[n] = 0;
        }

        var dt = VilleCpuWind.Step / GroundSubsteps;
        for (var n = 0; n < GroundSubsteps; n++)
        {
            ground.Step(_pool, dt, 0f, 0f, n == 0 ? drops.HitVolume / cellArea : 0f);
            foreach (var grate in _groundGrates)
            {
                ground.Depth[grate] *= GrateKeep;
            }
        }

        return (ground.CellsPerStep * GroundSubsteps) + _leaves!.Advance(_pool, VilleCpuWind.Step, _cycle);
    }
}
