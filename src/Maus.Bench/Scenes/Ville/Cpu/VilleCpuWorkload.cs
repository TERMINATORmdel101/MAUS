namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Le travail du processeur, identique sur tous les PC, à pas fixes de 1/120 s : l'eau de la rue en eau peu profonde
/// (<see cref="VilleCpuStreetWater"/>, 128 × 2048 cases) et les gouttes sur l'eau (<see cref="VilleCpuRipples"/>, 512 impacts par pas,
/// ondes sur 1024 × 1024 cases). Tout ce calcul nourrit le sol, par Water, Ripples et Impacts : le processeur a ses propres tests notés.
/// Ordre de grandeur, en Release (indicatif : cela dépend du processeur et de ce qui tourne à côté) : de 0,9 à 1,7 ms par pas sur 10 fils, 1,2 ms sur 4, 1,9 ms sur 2,
/// 3,4 ms sur 1.
/// </summary>
internal sealed class VilleCpuWorkload : IVilleCpuWorkload
{
    private readonly VilleCpuStreetWater _water = new();
    private VilleCpuRipples? _ripples;
    private VilleCpuPool _pool = null!;

    /// <summary>L'eau : tests et mesures.</summary>
    public VilleCpuStreetWater Water => _water;

    /// <summary>Les ondes : tests et mesures.</summary>
    public VilleCpuRipples Ripples => _ripples!;

    public void Prepare(VilleCpuPool pool)
    {
        _pool = pool;
        _water.Prepare(pool);
        _ripples = new VilleCpuRipples(_water);
        _ripples.Prepare(pool);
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
}
