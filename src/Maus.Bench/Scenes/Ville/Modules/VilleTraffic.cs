using System.Numerics;
using System.Runtime.InteropServices;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Un feu de voiture lointain (struct CarLamp de ville_lumieres_feux.hlsl, même ordre), ou le faisceau des phares d'une voiture.</summary>
/// <param name="PositionSize">Feu : position (xyz), demi-taille (w). Faisceau : départ entre les deux phares (xyz), portée (w).</param>
/// <param name="Color">Feu : luminance au centre (rgb) ; w : 0 phare, 1 feu arrière. Faisceau : intensité dans l'axe (rgb).</param>
/// <param name="Direction">Sens où le feu ou le faisceau éclaire (xyz).</param>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VilleCarLamp(Vector4 PositionSize, Vector4 Color, Vector4 Direction)
{
    public const int Stride = 48;
}

/// <summary>
/// Trajet d'une voiture dans le plan du sol (x, z) : une ligne droite, puis un quart de tour éventuel, puis une autre ligne droite sans fin.
/// <paramref name="Turn"/> : 1 à gauche, -1 à droite, 0 tout droit. À gauche d'un sens (hx, hz) : (hz, -hx), car x positif est à gauche
/// de qui regarde vers les z croissants.
/// </summary>
internal readonly record struct VilleCarRoute(Vector2 Entry, Vector2 Heading, float Lead, float Radius, float Turn)
{
    /// <summary>Longueur du quart de tour.</summary>
    public float Arc => Turn == 0f ? 0f : Radius * MathF.PI / 2f;

    /// <summary>Sens après le tour.</summary>
    public Vector2 Exit => Turn == 0f ? Heading : Left(Heading) * Turn;

    /// <summary>Point de sortie du tour, d'où part la dernière ligne droite.</summary>
    public Vector2 TurnEnd => Entry + (Heading * (Lead + (Turn == 0f ? 0f : Radius))) + (Turn == 0f ? Vector2.Zero : Exit * Radius);

    /// <summary>Place et sens après <paramref name="s"/> mètres.</summary>
    public (Vector2 Position, Vector2 Heading) At(float s)
    {
        if (s <= Lead || Turn == 0f)
        {
            return (Entry + (Heading * s), Heading);
        }

        var side = Exit;
        if (s < Lead + Arc)
        {
            var angle = (s - Lead) / Radius;
            var center = Entry + (Heading * Lead) + (side * Radius);
            var (sin, cos) = MathF.SinCos(angle);
            return (center + (Radius * ((sin * Heading) - (cos * side))), (Heading * cos) + (side * sin));
        }

        return (TurnEnd + (side * (s - Lead - Arc)), side);
    }

    /// <summary>Distance parcourue quand l'avant arrive à <paramref name="target"/> sur la dernière ligne droite.</summary>
    public float DistanceTo(Vector2 target) => Lead + Arc + Vector2.Dot(target - TurnEnd, Exit);

    public static Vector2 Left(Vector2 heading) => new(heading.Y, -heading.X);
}

/// <summary>
/// Circulation lointaine : feux seulement, flous, jamais de carrosserie, jamais sur le trajet de la caméra. On roule à gauche,
/// comme au Japon. Les feux de la rue sont rouges aux deux carrefours (VilleLayout.Fixtures) : les rues transversales passent, dans les
/// deux sens ; une partie de leurs voitures tourne dans la rue et va attendre au feu suivant, en freinant derrière la file. Au premier
/// carrefour, la file regarde la caméra, phares allumés ; au second, elle lui tourne le dos, feux de stop allumés. Tout ne dépend que du
/// temps. Chaque voiture a aussi un faisceau de phares (ville_lumieres_phares.hlsl) qui balaie le sol mouillé et les façades en tournant.
/// </summary>
internal static class VilleTraffic
{
    public const int MaxLamps = 192;
    public const int MaxBeams = 48;

    /// <summary>Plus petit z d'un feu : le trajet de la caméra s'arrête à l'entrée de la ruelle, vers z = 123.</summary>
    public const float NearestZ = 158f;

    /// <summary>Portée d'un faisceau de phares.</summary>
    public const float BeamRange = 32f;

    private const float LaneOffset = 2f;
    private const float HeadHeight = 0.68f;
    private const float TailHeight = 0.86f;
    private const float CarLength = 4.3f;
    private const float QueueSpacing = 6.6f;
    private const float StreamPeriod = 7.5f;
    private const float CrossReach = 75f;
    private const float TurnRadius = 5.5f;
    private const float Braking = 2.6f;

    /// <summary>Premier départ compté pour les files : elles grossissent depuis ce temps, avant le début du plan.</summary>
    private const float QueueOrigin = -25f;

    private static readonly Vector3 Headlight = new(1f, 0.9f, 0.74f);
    private static readonly Vector3 LedHeadlight = new(0.86f, 0.93f, 1f);
    private static readonly Vector3 Taillight = new(1f, 0.05f, 0.025f);

    /// <summary>Remplit les feux et les faisceaux de l'instant ; rend le nombre de feux. Aucune allocation.</summary>
    public static int Fill(float time, Span<VilleCarLamp> lamps, Span<VilleCarLamp> beams, out int beamCount)
    {
        var count = 0;
        beamCount = 0;
        for (var c = 0; c < VilleLayout.CrossStreets.Length; c++)
        {
            foreach (var direction in (ReadOnlySpan<float>)[1f, -1f])
            {
                Stream(time, c, direction, lamps, ref count, beams, ref beamCount);
            }
        }

        // Files du début, déjà là avant le plan : au premier carrefour, face à la caméra ; au second, de dos ; au-delà du second, face.
        var first = VilleLayout.CrossStreets[0];
        var second = VilleLayout.CrossStreets[1];
        var half = VilleLayout.CrossStreetWidth / 2f;
        for (var k = 0; k < 3; k++)
        {
            var front = new Vector3(-LaneOffset, 0f, first + half + 1.5f + (k * QueueSpacing));
            AddCar(lamps, ref count, beams, ref beamCount, front, -Vector3.UnitZ, 9000 + k, 1f, braking: true);
        }

        for (var k = 0; k < 2; k++)
        {
            var front = new Vector3(LaneOffset, 0f, second - half - 1.5f - (k * QueueSpacing));
            AddCar(lamps, ref count, beams, ref beamCount, front, Vector3.UnitZ, 9100 + k, 1f, braking: true);
        }

        for (var k = 0; k < 3; k++)
        {
            var front = new Vector3(-LaneOffset, 0f, second + half + 1.5f + (k * QueueSpacing));
            AddCar(lamps, ref count, beams, ref beamCount, front, -Vector3.UnitZ, 9200 + k, 1f, braking: true);
        }

        return count;
    }

    /// <summary>
    /// Une rue transversale dans un sens. Au premier carrefour, les voitures qui vont vers les x décroissants peuvent tourner à gauche et
    /// s'éloigner dans la rue ; au second, celles qui vont vers les x croissants tournent à gauche et viennent vers la caméra.
    /// </summary>
    private static void Stream(float time, int crossing, float direction, Span<VilleCarLamp> lamps, ref int count, Span<VilleCarLamp> beams, ref int beamCount)
    {
        var crossZ = VilleLayout.CrossStreets[crossing];
        var half = VilleLayout.CrossStreetWidth / 2f;
        var heading = new Vector2(direction, 0f);
        var laneZ = crossZ - (direction * LaneOffset);
        var entry = new Vector2(-direction * CrossReach, laneZ);
        var through = new VilleCarRoute(entry, heading, 2f * CrossReach, 0f, 0f);

        // Tour à gauche vers la file du carrefour suivant (ou précédent) : x du début du tour pour finir dans la bonne voie.
        var turns = (crossing == 0 && direction < 0f) || (crossing == 1 && direction > 0f);
        var exitX = crossing == 0 ? LaneOffset : -LaneOffset;
        var turnStart = exitX - (direction * TurnRadius);
        var turn = new VilleCarRoute(entry, heading, MathF.Abs(turnStart - entry.X), TurnRadius, 1f);

        // Ligne d'arrêt de la file d'arrivée, et voitures déjà dans la file au début (voir Fill).
        var queueLine = crossing == 0
            ? new Vector2(exitX, VilleLayout.CrossStreets[1] - half - 1.5f)
            : new Vector2(exitX, VilleLayout.CrossStreets[0] + half + 1.5f);
        var waiting = crossing == 0 ? 2 : 3;

        var stream = (crossing * 2) + (direction > 0f ? 0 : 1);
        var origin = (int)MathF.Floor(QueueOrigin / StreamPeriod);
        var last = (int)MathF.Floor(time / StreamPeriod) + 1;
        for (var k = origin; k <= last; k++)
        {
            var seed = (stream * 1000) + k;
            var start = (k * StreamPeriod) + (4.5f * Unit(seed));
            if (time < start || Unit(seed + 5) < 0.15f)
            {
                continue;
            }

            var turning = turns && Unit(seed + 21) < 0.3f;
            var speed = turning ? 7f + (1.5f * Unit(seed + 77)) : 8f + (4f * Unit(seed + 77));
            var route = turning ? turn : through;
            var stopAt = float.MaxValue;
            if (turning)
            {
                // Sa place dans la file : derrière celles qui attendaient au début et celles du même flot qui ont tourné avant elle.
                var slot = waiting + Earlier(stream, origin, k);
                stopAt = MathF.Max(route.DistanceTo(queueLine) - (slot * QueueSpacing), route.Lead + route.Arc + 10f);
            }

            var (s, braking) = Travel(time - start, speed, stopAt);
            if (!turning && s > 2f * CrossReach)
            {
                continue;
            }

            var (position, along) = route.At(s);
            var fade = turning && s > route.Lead ? 1f : Math.Clamp((CrossReach - MathF.Abs(position.X)) / 8f, 0f, 1f);
            var front = new Vector3(position.X, 0f, position.Y);
            AddCar(lamps, ref count, beams, ref beamCount, front, new Vector3(along.X, 0f, along.Y), seed, fade, braking);
        }
    }

    /// <summary>Voitures du même flot parties avant la k-ième et qui ont tourné : chacune prend une place de plus dans la file.</summary>
    private static int Earlier(int stream, int origin, int k)
    {
        var earlier = 0;
        for (var j = origin; j < k; j++)
        {
            var seed = (stream * 1000) + j;
            if (Unit(seed + 5) >= 0.15f && Unit(seed + 21) < 0.3f)
            {
                earlier++;
            }
        }

        return earlier;
    }

    /// <summary>Distance parcourue à vitesse constante, puis freinage régulier jusqu'à <paramref name="stopAt"/>.</summary>
    internal static (float Distance, bool Braking) Travel(float elapsed, float speed, float stopAt)
    {
        var free = speed * elapsed;
        var brake = speed * speed / (2f * Braking);
        if (free <= stopAt - brake)
        {
            return (free, false);
        }

        var since = elapsed - ((stopAt - brake) / speed);
        var stopTime = speed / Braking;
        return since >= stopTime ? (stopAt, true) : (stopAt - brake + (speed * since) - (0.5f * Braking * since * since), true);
    }

    private static void AddCar(Span<VilleCarLamp> lamps, ref int count, Span<VilleCarLamp> beams, ref int beamCount, Vector3 front, Vector3 forward, int seed, float fade, bool braking)
    {
        if (fade <= 0f || count + 4 > lamps.Length)
        {
            return;
        }

        var lateral = Vector3.Cross(Vector3.UnitY, forward);
        var led = Unit(seed + 11) < 0.35f;
        var width = 0.72f + (0.08f * Unit(seed + 12));

        // Phares : de temps en temps un des deux plus faible, comme une ampoule fatiguée.
        var tired = Unit(seed + 13) < 0.2f ? 0.55f : 1f;
        var color = (led ? LedHeadlight * 90f : Headlight * 72f) * fade;
        lamps[count++] = new VilleCarLamp(new Vector4(front + (lateral * width) + new Vector3(0f, HeadHeight, 0f), 0.09f), new Vector4(color, 0f), new Vector4(forward, 0f));
        lamps[count++] = new VilleCarLamp(new Vector4(front - (lateral * width) + new Vector3(0f, HeadHeight, 0f), 0.09f), new Vector4(color * tired, 0f), new Vector4(forward, 0f));

        // Faisceau des deux phares, un peu baissé : il éclaire la chaussée devant la voiture et ce qu'il rencontre.
        if (beamCount < beams.Length)
        {
            var power = (led ? LedHeadlight * 340f : Headlight * 300f) * fade * (0.5f + (0.5f * tired));
            beams[beamCount++] = new VilleCarLamp(new Vector4(front + (forward * 0.2f) + new Vector3(0f, HeadHeight, 0f), BeamRange), new Vector4(power, 0f), new Vector4(Vector3.Normalize(forward - new Vector3(0f, 0.02f, 0f)), 0f));
        }

        // Feux arrière, bien plus forts quand la voiture freine ou attend au feu.
        var back = front - (forward * CarLength);
        var tail = Taillight * ((braking ? 20f : 7f) + (3f * Unit(seed + 14))) * fade;
        lamps[count++] = new VilleCarLamp(new Vector4(back + (lateral * width) + new Vector3(0f, TailHeight, 0f), 0.07f), new Vector4(tail, 1f), new Vector4(-forward, 0f));
        lamps[count++] = new VilleCarLamp(new Vector4(back - (lateral * width) + new Vector3(0f, TailHeight, 0f), 0.07f), new Vector4(tail, 1f), new Vector4(-forward, 0f));
    }

    private static float Unit(int seed)
    {
        var x = (uint)seed ^ 0x9E3779B9u;
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return ((w >> 22) ^ w) / 4294967296f;
    }
}
