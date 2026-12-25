namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Bruit bleu : un carré de <see cref="Size"/> pixels qui se répète sans couture, où deux voisins ont toujours des valeurs éloignées
/// (méthode « void-and-cluster », R. Ulichney, 1993). Il décale les lectures d'une marche de rayons d'un pixel à l'autre : ce qui en reste à
/// l'image est un grain fin et égal, jamais des rayures ni des taches. Le même à chaque lancement.
/// </summary>
internal static class VilleBlueNoise
{
    public const int Size = 64;

    private const int Count = Size * Size;

    // Une valeur posée en repousse d'autres autour d'elle : cloche de 1,9 pixel, presque nulle au-delà de 9. En nombres entiers : les sommes
    // sont exactes, donc le carré est le même sur tous les processeurs.
    private const float Spread = 1.9f;
    private const float One = 1 << 20;
    private const int Reach = 9;

    /// <summary>Le carré, ligne après ligne ; chaque valeur de 0 à 255 y est autant de fois.</summary>
    public static byte[] Create()
    {
        var kernel = new int[(Reach * 2) + 1, (Reach * 2) + 1];
        for (var y = -Reach; y <= Reach; y++)
        {
            for (var x = -Reach; x <= Reach; x++)
            {
                kernel[y + Reach, x + Reach] = (int)MathF.Round(One * MathF.Exp(-((x * x) + (y * y)) / (2f * Spread * Spread)));
            }
        }

        // Un point sur dix, au hasard, puis chacun est déplacé du plus serré vers le plus vide jusqu'à ce que rien ne bouge.
        var energy = new int[Count];
        var set = new bool[Count];
        var random = new Random(20261224);
        var first = 0;
        while (first < Count / 10)
        {
            var at = random.Next(Count);
            if (!set[at])
            {
                Put(set, energy, kernel, at, true);
                first++;
            }
        }

        for (var pass = 0; pass < Count; pass++)
        {
            var crowded = Extreme(set, energy, true);
            Put(set, energy, kernel, crowded, false);
            var empty = Extreme(set, energy, false);
            Put(set, energy, kernel, empty, true);
            if (empty == crowded)
            {
                break;
            }
        }

        // Rangs : ces premiers points retirés un à un, du plus serré au plus isolé, puis la suite posée, toujours dans le plus grand vide.
        var rank = new int[Count];
        var (startSet, startEnergy) = ((bool[])set.Clone(), (int[])energy.Clone());
        for (var k = first - 1; k >= 0; k--)
        {
            var at = Extreme(startSet, startEnergy, true);
            Put(startSet, startEnergy, kernel, at, false);
            rank[at] = k;
        }

        for (var k = first; k < Count; k++)
        {
            var at = Extreme(set, energy, false);
            Put(set, energy, kernel, at, true);
            rank[at] = k;
        }

        return Array.ConvertAll(rank, r => (byte)(r * 256 / Count));
    }

    // Le point posé le plus entouré (among vrai), ou la place vide la plus éloignée des points posés.
    private static int Extreme(bool[] set, int[] energy, bool among)
    {
        var best = -1;
        for (var i = 0; i < Count; i++)
        {
            if (set[i] == among && (best < 0 || (among ? energy[i] > energy[best] : energy[i] < energy[best])))
            {
                best = i;
            }
        }

        return best;
    }

    private static void Put(bool[] set, int[] energy, int[,] kernel, int at, bool on)
    {
        set[at] = on;
        var sign = on ? 1 : -1;
        var (x0, y0) = (at % Size, at / Size);
        for (var y = -Reach; y <= Reach; y++)
        {
            var row = ((y0 + y) & (Size - 1)) * Size;
            for (var x = -Reach; x <= Reach; x++)
            {
                energy[row + ((x0 + x) & (Size - 1))] += sign * kernel[y + Reach, x + Reach];
            }
        }
    }
}
