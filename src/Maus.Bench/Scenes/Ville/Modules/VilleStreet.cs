using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Sol : chaussée, trottoirs, flaques, marquages. La chaussée est une grande dalle ; les trottoirs s'arrêtent aux carrefours et tournent
/// dans les rues transversales. Les bordures de granit sont au mobilier (dessinées aussi dans l'image du sol). Mouillé d'après les champs d'eau.
/// </summary>
internal sealed class VilleStreet : IVilleModule, IVilleOpaque
{
    private VilleBoxBatch? _boxes;
    private VilleMaterialBank? _bank;

    /// <summary>
    /// Bouches de la rue qui fument (<see cref="VilleAtmosphere.PlumeSources"/>), autour desquelles la chaleur sèche le sol : x, z et rayon sec
    /// (m), plus grand sous une vapeur plus dense. Quatre au plus, une par constante du module (StreetWarmth).
    /// </summary>
    internal static Vector4[] WarmSpots { get; } =
        [.. VilleAtmosphere.PlumeSources(alley: false).Take(4).Select(p => new Vector4(p.Mouth.X, p.Mouth.Z, (p.Radius * 2f) + (0.012f * p.Density), 0f))];

    public string Name => "rue";

    public void Load(VilleLoad load)
    {
        _bank = VilleMaterialBank.Acquire(load);
        _boxes = new VilleBoxBatch(load, "Ville : rue", "ville_street.hlsl", Boxes());
    }

    /// <summary>La dalle, puis les trottoirs : le long de la rue entre les carrefours, et le long des rues transversales.</summary>
    internal static VilleBox[] Boxes()
    {
        var middle = (VilleLayout.StreetStart + VilleLayout.StreetEnd) / 2f;
        var walk = VilleLayout.SidewalkWidth / 2f;
        var walkX = VilleLayout.RoadHalfWidth + walk;
        var height = VilleLayout.SidewalkHeight / 2f;
        var stone = new Vector4(0.11f, 0.11f, 0.12f, 0.35f);
        var boxes = new List<VilleBox>
        {
            new(new Vector4(0f, -0.5f, middle, 0f), new Vector4(400f, 0.5f, 800f, 0f), new Vector4(0.035f, 0.035f, 0.04f, 0.25f), default),
        };

        var start = VilleLayout.StreetStart;
        var stretches = new List<(float A, float B)>();
        foreach (var c in VilleLayout.CrossStreets)
        {
            stretches.Add((start, c - VilleLayout.RoadHalfWidth));
            start = c + VilleLayout.RoadHalfWidth;
        }

        stretches.Add((start, VilleLayout.StreetEnd));
        foreach (var side in new[] { -1f, 1f })
        {
            foreach (var (a, b) in stretches)
            {
                boxes.Add(new(new Vector4(side * walkX, height, (a + b) / 2f, 1f), new Vector4(walk, height, (b - a) / 2f, 0f), stone, default));
            }

            // Trottoirs des rues transversales, de la bordure de la rue jusqu'au bout des immeubles qui les bordent.
            foreach (var c in VilleLayout.CrossStreets)
            {
                foreach (var face in new[] { -1f, 1f })
                {
                    const float reach = 115f;
                    var from = VilleLayout.FacadeX;
                    boxes.Add(new(new Vector4(side * (from + reach) / 2f, height, c + (face * (VilleLayout.RoadHalfWidth + walk)), 1f), new Vector4((reach - from) / 2f, height, walk, 0f), stone, default));
                }
            }
        }

        return [.. boxes];
    }

    public void DrawOpaque(VilleFrame frame)
    {
        _bank!.Bind(frame.Commands);
        _boxes!.DrawOpaque(frame, WarmSpots);
    }

    public void Dispose()
    {
        _boxes?.Dispose();
        _bank?.Dispose();
    }
}
