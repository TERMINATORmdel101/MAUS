using System.Numerics;

namespace Maus.Bench.Scenes.Terre;

/// <summary>Ce que le fil du processeur demande à la simulation du temps qu'il fait ; un faux la remplace dans les essais.</summary>
internal interface ITerreWeather
{
    int Width { get; }

    int Height { get; }

    int Cells { get; }

    int StormCount { get; }

    int VortexCount { get; }

    long FlowVersion { get; }

    void Prepare(Ville.VilleCpuPool pool);

    long Reset(long tick);

    long Advance(long tick);

    long Publish(long tick, uint[]? cells, Vector4[] flashes, out int flashCount);

    ulong Checksum();

    float MaxDisplacementKm();
}

/// <summary>
/// Le temps qu'il fait, simulé par le processeur, en accéléré comme le film : vents de fond (alizés, vents d'ouest des latitudes
/// moyennes, cellule de Hadley) et tourbillons (dépressions et anticyclones de Lamb et Oseen) qui naissent, dérivent et
/// s'éteignent. Le champ de vent pousse les nuages : une carte de déplacement sur toute la Terre (1024 × 512 en pleine qualité),
/// avancée en semi-lagrangien (chaque case va chercher en amont ce qui arrive chez elle), dit à la carte où lire l'image des
/// nuages de la NASA. Les orages (enclumes qui s'ajoutent aux nuages, éclairs en plusieurs coups qui se propagent d'une cellule
/// à l'autre) dérivent avec le vent ; leurs éclairs sont une fonction du temps seul, tirée au hasard de façon reproductible.
/// Rien n'attend le rendu : voir <see cref="TerreCpuThread"/>.
/// </summary>
internal sealed class TerreWeather : ITerreWeather
{
    /// <summary>Pas des éclairs et des publications : 1/60 s. Le vent n'avance qu'un pas sur six (0,1 s).</summary>
    public const int TicksPerSecond = 60;
    public const float Step = 1f / TicksPerSecond;
    public const int FlowTicks = 6;

    /// <summary>Mots de 32 bits par case de la carte envoyée à la carte graphique (voir <see cref="Publish"/>).</summary>
    public const int CellWords = 3;

    /// <summary>Accélération du temps pour le vent : 1 m/s devient 0,4 km par seconde de film.</summary>
    public const float TimeLapse = 400f;

    /// <summary>Éclairs envoyés à la carte au plus (deux float4 chacun).</summary>
    public const int MaxFlashes = 32;

    /// <summary>Rattrapage d'un saut de temps : pas de 0,5 s.</summary>
    private const int CoarseTicks = 30;

    /// <summary>
    /// Orages déplacés après le tirage, et de combien de degrés vers l'ouest : ils se rangeaient sur une même ligne au sud de la
    /// Sardaigne et leurs nuages se confondaient. Au large du Portugal, à la même latitude donc avec la même dérive, la caméra ne
    /// les voit à aucun moment du film.
    /// </summary>
    internal static readonly int[] MovedStorms = [10, 28];
    private const float MovedWest = 20f;

    private const float Km = 1f / 1000f;
    private const float DegreeKm = 111.195f;
    private const float FlashSlot = 0.25f;

    private readonly Vortex[] _vortices;
    private readonly Storm[] _storms;
    private readonly float[] _dx;
    private readonly float[] _dy;
    private readonly float[] _nextDx;
    private readonly float[] _nextDy;
    private readonly float[] _velU;
    private readonly float[] _velV;
    private readonly float[] _anvil;
    private readonly float[] _top;
    private readonly Action<int> _velocityBody;
    private readonly Action<int> _advectBody;
    private readonly Action<int> _packBody;
    private uint[]? _packTarget;
    private float _stepTime;
    private float _stepDt;
    private Ville.VilleCpuPool? _pool;

    public TerreWeather(bool light)
    {
        Width = light ? 256 : 1024;
        Height = Width / 2;
        var cells = Width * Height;
        _dx = new float[cells];
        _dy = new float[cells];
        _nextDx = new float[cells];
        _nextDy = new float[cells];
        _velU = new float[cells];
        _velV = new float[cells];
        _anvil = new float[cells];
        _top = new float[cells];
        _vortices = CreateVortices();
        _storms = CreateStorms();
        _velocityBody = VelocityRow;
        _advectBody = AdvectRow;
        _packBody = PackRow;
    }

    public int Width { get; }

    public int Height { get; }

    public int Cells => Width * Height;

    public int StormCount => _storms.Length;

    public int VortexCount => _vortices.Length;

    public void Prepare(Ville.VilleCpuPool pool) => _pool = pool;

    /// <summary>Repart de zéro et rattrape le temps voulu par grands pas. Rend le travail fait (cases × tourbillons).</summary>
    public long Reset(long tick)
    {
        Array.Clear(_dx);
        Array.Clear(_dy);
        long units = 0;
        long at = 0;
        var end = tick - (tick % FlowTicks);
        while (at + CoarseTicks <= end)
        {
            units += Integrate(at, CoarseTicks);
            at += CoarseTicks;
        }

        while (at < end)
        {
            units += Integrate(at, FlowTicks);
            at += FlowTicks;
        }

        FlowVersion++;
        return units;
    }

    /// <summary>Du pas tick − 1 au pas tick : le vent n'avance qu'aux multiples de <see cref="FlowTicks"/>.</summary>
    public long Advance(long tick)
    {
        if (tick % FlowTicks != 0)
        {
            return 0;
        }

        FlowVersion++;
        return Integrate(tick - FlowTicks, FlowTicks);
    }

    /// <summary>Numéro de la carte de déplacement : il change à chaque avancée du vent.</summary>
    public long FlowVersion { get; private set; }

    /// <summary>Instant de la carte du vent que montre l'état du pas <paramref name="tick"/> (s).</summary>
    public static double FlowTime(long tick) => (tick - (tick % FlowTicks)) / (double)TicksPerSecond;

    /// <summary>
    /// Écrit la carte de la carte graphique, trois mots par case : déplacement u, puis v, en 32 bits (en demi-flottants, l'arrondi
    /// dépassait le chemin parcouru entre deux cartes, qui sert à les prolonger) ; enclume et sommet en demi-flottants.
    /// </summary>
    public long Publish(long tick, uint[]? cells, Vector4[] flashes, out int flashCount)
    {
        var time = tick * Step;
        long units = 0;
        if (cells is not null)
        {
            Array.Clear(_anvil);
            Array.Clear(_top);
            foreach (var storm in _storms)
            {
                Splat(storm, (float)FlowTime(tick));
            }

            _packTarget = cells;
            _pool!.Run(Height, _packBody);
            units += Cells;
        }

        flashCount = Flashes(time, flashes);
        return units + _storms.Length;
    }

    /// <summary>Total de contrôle du déplacement : le même quel que soit le nombre de fils.</summary>
    public ulong Checksum()
    {
        var hash = 1469598103934665603UL;
        for (var i = 0; i < _dx.Length; i += 7)
        {
            hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(_dx[i])) * 1099511628211UL;
            hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(_dy[i])) * 1099511628211UL;
        }

        return hash;
    }

    /// <summary>Plus grand déplacement des nuages, en km (pour le bilan et les tests).</summary>
    public float MaxDisplacementKm()
    {
        var max = 0f;
        for (var i = 0; i < _dx.Length; i++)
        {
            var y = i / Width;
            var lat = (0.5f - ((y + 0.5f) / Height)) * MathF.PI;
            var east = _dx[i] * 2f * MathF.PI * TerreAtmosphere.GroundRadius * MathF.Cos(lat);
            var north = _dy[i] * MathF.PI * TerreAtmosphere.GroundRadius;
            max = MathF.Max(max, MathF.Sqrt((east * east) + (north * north)));
        }

        return max;
    }

    /// <summary>Vent à un endroit et un instant (m/s, vers l'est et vers le nord) : fond plus tourbillons.</summary>
    public Vector2 Wind(float latitude, float longitude, float time)
    {
        var wind = Background(latitude);
        foreach (var vortex in _vortices)
        {
            wind += vortex.Wind(latitude, longitude, time);
        }

        return wind;
    }

    /// <summary>Intensité des éclairs d'un orage à un instant (0 = noir), pour les tests.</summary>
    public float StormLight(int index, float time)
    {
        var sum = 0f;
        var storm = _storms[index];
        for (var k = 0; k < storm.Cells; k++)
        {
            sum += storm.CellFlash(k, time, out _);
        }

        return sum;
    }

    /// <summary>Centre d'un orage à un instant (degrés) et rayon de son enclume (km), pour les tests.</summary>
    public (float Latitude, float Longitude, float Radius) StormAt(int index, float time)
    {
        var (latitude, longitude) = _storms[index].Center(time);
        return (latitude, longitude, _storms[index].Radius);
    }

    // Vents de fond par latitude (m/s) : alizés d'est et descente vers l'équateur sous 28°, vents d'ouest culminant vers 45°.
    private static Vector2 Background(float latitude)
    {
        var a = MathF.Abs(latitude);
        var trades = -7f * Smooth(30f, 8f, a);
        var westerlies = 13f * MathF.Exp(-((a - 45f) * (a - 45f)) / 120f);
        var hadley = -2.2f * MathF.Sign(latitude) * Smooth(26f, 6f, a) * Smooth(0f, 6f, a);
        return new Vector2(trades + westerlies, hadley);
    }

    private static float Smooth(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    private static float Wrap(float degrees) => degrees - (360f * MathF.Floor((degrees + 180f) / 360f));

    private static Vortex[] CreateVortices()
    {
        // Tourbillons de la région vue (Atlantique, Europe, Afrique du Nord), tirés au sort une fois pour toutes.
        var random = new Random(0x7E22E);
        var list = new Vortex[40];
        for (var i = 0; i < list.Length; i++)
        {
            var latitude = -5f + (60f * random.NextSingle());
            var longitude = -70f + (110f * random.NextSingle());
            var cyclone = random.NextSingle() < 0.65f;
            var radius = 250f + (650f * random.NextSingle());
            var speed = (cyclone ? 10f : 5f) + (14f * random.NextSingle());
            var birth = -80f + (140f * random.NextSingle());
            var life = 70f + (120f * random.NextSingle());

            // Sens de rotation : cyclonique = inverse des aiguilles d'une montre au nord, dans le sens au sud.
            var sign = (cyclone ? 1f : -1f) * (latitude >= 0f ? 1f : -1f);
            list[i] = new Vortex(latitude, longitude, radius, speed * sign, birth, life, Background(latitude) * TimeLapse * Km / DegreeKm);
        }

        return list;
    }

    private static Storm[] CreateStorms()
    {
        // Orages d'été : Europe du Sud et Méditerranée, Atlas, Sahel ; quelques-uns sur l'Atlantique.
        var random = new Random(0x0A6E5);
        var list = new Storm[44];
        for (var i = 0; i < list.Length; i++)
        {
            float latitude;
            float longitude;
            var band = random.NextSingle();
            if (band < 0.55f)
            {
                latitude = 36f + (12f * random.NextSingle());
                longitude = -9f + (36f * random.NextSingle());
            }
            else if (band < 0.8f)
            {
                latitude = 8f + (10f * random.NextSingle());
                longitude = -16f + (40f * random.NextSingle());
            }
            else
            {
                latitude = 26f + (16f * random.NextSingle());
                longitude = -30f + (22f * random.NextSingle());
            }

            var cells = 2 + random.Next(4);
            var radius = 35f + (70f * random.NextSingle());
            var rate = 0.16f + (0.3f * random.NextSingle());
            var drift = Background(latitude) * TimeLapse * Km / DegreeKm;
            list[i] = new Storm(i, latitude, longitude, radius, 11f + (5f * random.NextSingle()), cells, rate, drift);
        }

        // Le tirage reste entier : une autre graine, ou un nombre tiré de plus, déplacerait tous les orages.
        foreach (var i in MovedStorms)
        {
            list[i] = list[i] with { Longitude = list[i].Longitude - MovedWest };
        }

        return list;
    }

    private long Integrate(long fromTick, int ticks)
    {
        _stepTime = fromTick * Step;
        _stepDt = ticks * Step;
        _pool!.Run(Height, _velocityBody);
        _pool.Run(Height, _advectBody);
        Array.Copy(_nextDx, _dx, _dx.Length);
        Array.Copy(_nextDy, _dy, _dy.Length);
        return Cells * (long)(_vortices.Length + 1);
    }

    // Vent de chaque case au milieu du pas, converti en coordonnées de texture par seconde de film.
    private void VelocityRow(int y)
    {
        var latitude = 90f - ((y + 0.5f) * 180f / Height);
        var cos = MathF.Max(MathF.Cos(latitude * MathF.PI / 180f), 0.08f);
        var polar = 1f - Smooth(68f, 82f, MathF.Abs(latitude));
        var time = _stepTime + (0.5f * _stepDt);
        var circumference = 2f * MathF.PI * TerreAtmosphere.GroundRadius;
        for (var x = 0; x < Width; x++)
        {
            var longitude = ((x + 0.5f) * 360f / Width) - 180f;
            var wind = Wind(latitude, longitude, time) * (TimeLapse * Km * polar);
            var k = (y * Width) + x;
            _velU[k] = wind.X / (circumference * cos);
            _velV[k] = -wind.Y / (0.5f * circumference);
        }
    }

    // Semi-lagrangien : la case va lire le déplacement là d'où vient l'air, puis y ajoute le chemin parcouru.
    private void AdvectRow(int y)
    {
        var dt = _stepDt;
        for (var x = 0; x < Width; x++)
        {
            var k = (y * Width) + x;
            var du = _velU[k] * dt;
            var dv = _velV[k] * dt;
            var sx = x - (du * Width);
            var sy = y - (dv * Height);
            Sample(sx, sy, out var dx, out var dy);
            _nextDx[k] = dx - du;
            _nextDy[k] = dy - dv;
        }
    }

    private void Sample(float x, float y, out float dx, out float dy)
    {
        y = Math.Clamp(y, 0f, Height - 1f);
        var x0 = (int)MathF.Floor(x);
        var y0 = Math.Min((int)y, Height - 2);
        var fx = x - x0;
        var fy = y - y0;
        x0 = ((x0 % Width) + Width) % Width;
        var x1 = (x0 + 1) % Width;
        var a = (y0 * Width) + x0;
        var b = (y0 * Width) + x1;
        var c = ((y0 + 1) * Width) + x0;
        var d = ((y0 + 1) * Width) + x1;
        dx = ((_dx[a] * (1f - fx)) + (_dx[b] * fx)) * (1f - fy) + (((_dx[c] * (1f - fx)) + (_dx[d] * fx)) * fy);
        dy = ((_dy[a] * (1f - fx)) + (_dy[b] * fx)) * (1f - fy) + (((_dy[c] * (1f - fx)) + (_dy[d] * fx)) * fy);
    }

    private void PackRow(int y)
    {
        var cells = _packTarget!;
        for (var x = 0; x < Width; x++)
        {
            var k = (y * Width) + x;
            cells[CellWords * k] = BitConverter.SingleToUInt32Bits(_dx[k]);
            cells[(CellWords * k) + 1] = BitConverter.SingleToUInt32Bits(_dy[k]);
            cells[(CellWords * k) + 2] = Half2(_anvil[k], _top[k]);
        }
    }

    private static uint Half2(float a, float b) => BitConverter.HalfToUInt16Bits((Half)a) | ((uint)BitConverter.HalfToUInt16Bits((Half)b) << 16);

    // Enclume d'un orage : couverture en cloche autour de sa position du moment, sommet de 11 à 16 km.
    private void Splat(Storm storm, float time)
    {
        var (latitude, longitude) = storm.Center(time);

        // Mode léger : un orage plus petit qu'une case (156 km) s'effaçait et revenait selon sa place entre les cases.
        var radius = MathF.Max(storm.Radius, 0.75f * 360f * DegreeKm / Width);
        var radiusDeg = radius * 2.2f / DegreeKm;
        var cos = MathF.Max(MathF.Cos(latitude * MathF.PI / 180f), 0.2f);
        var y0 = (int)MathF.Floor((90f - latitude - radiusDeg) * Height / 180f);
        var y1 = (int)MathF.Ceiling((90f - latitude + radiusDeg) * Height / 180f);
        var spanX = (int)MathF.Ceiling(radiusDeg / cos * Width / 360f);
        var cx = (int)MathF.Floor((longitude + 180f) * Width / 360f);
        var growth = Smooth(-30f, 10f, time - storm.Birth);
        for (var y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++)
        {
            var lat = 90f - ((y + 0.5f) * 180f / Height);
            for (var i = cx - spanX; i <= cx + spanX; i++)
            {
                var x = ((i % Width) + Width) % Width;
                var lon = ((i + 0.5f) * 360f / Width) - 180f;
                var e = Wrap(lon - longitude) * cos * DegreeKm;
                var n = (lat - latitude) * DegreeKm;
                var q = ((e * e) + (n * n)) / (radius * radius);
                if (q > 4.8f)
                {
                    continue;
                }

                var k = (y * Width) + x;
                var cover = MathF.Exp(-q) * growth;
                _anvil[k] = MathF.Max(_anvil[k], cover);
                _top[k] = MathF.Max(_top[k], storm.Top * cover);
            }
        }
    }

    // Éclairs du moment : position (km, à 7 km d'altitude) et intensité ; rayon de la lueur, part de lumière bleutée.
    private int Flashes(float time, Vector4[] output)
    {
        Span<(float Light, Vector4 A, Vector4 B)> best = stackalloc (float, Vector4, Vector4)[MaxFlashes];
        var count = 0;
        foreach (var storm in _storms)
        {
            for (var k = 0; k < storm.Cells; k++)
            {
                var light = storm.CellFlash(k, time, out var offset);
                if (light < 0.01f)
                {
                    continue;
                }

                var (latitude, longitude) = storm.Center(time);
                var cos = MathF.Max(MathF.Cos(latitude * MathF.PI / 180f), 0.2f);
                var position = TerreCamera.Direction(latitude + (offset.Y / DegreeKm), longitude + (offset.X / (DegreeKm * cos))) * (TerreAtmosphere.GroundRadius + 7f);
                var entry = (light, new Vector4(position, light), new Vector4(storm.Radius * 0.18f, 0.5f + (0.5f * storm.Hash(k * 7)), 0f, 0f));
                if (count < MaxFlashes)
                {
                    best[count++] = entry;
                }
                else
                {
                    var weakest = 0;
                    for (var i = 1; i < count; i++)
                    {
                        if (best[i].Light < best[weakest].Light)
                        {
                            weakest = i;
                        }
                    }

                    if (best[weakest].Light < light)
                    {
                        best[weakest] = entry;
                    }
                }
            }
        }

        for (var i = 0; i < count; i++)
        {
            output[2 * i] = best[i].A;
            output[(2 * i) + 1] = best[i].B;
        }

        return count;
    }

    /// <summary>Tourbillon de Lamb et Oseen qui dérive avec le vent de fond, et naît puis s'éteint en douceur.</summary>
    private readonly record struct Vortex(float Latitude, float Longitude, float Radius, float Speed, float Birth, float Life, Vector2 Drift)
    {
        public Vector2 Wind(float latitude, float longitude, float time)
        {
            var age = (time - Birth) / Life;
            if (age is <= 0f or >= 1f)
            {
                return Vector2.Zero;
            }

            var lat = Latitude + (Drift.Y * time);
            var lon = Longitude + (Drift.X * time / MathF.Max(MathF.Cos(Latitude * MathF.PI / 180f), 0.2f));
            var n = (latitude - lat) * DegreeKm;
            var reach = 4f * Radius;
            if (MathF.Abs(n) > reach)
            {
                return Vector2.Zero;
            }

            var e = Wrap(longitude - lon) * MathF.Cos(latitude * MathF.PI / 180f) * DegreeKm;
            if (MathF.Abs(e) > reach)
            {
                return Vector2.Zero;
            }

            var r2 = ((e * e) + (n * n)) / (Radius * Radius);
            if (r2 > 16f || r2 < 1e-6f)
            {
                return Vector2.Zero;
            }

            // Vitesse tangentielle de Lamb et Oseen, maximale (≈ Speed) vers 1,12 rayon ; enveloppe de vie en sinus.
            var r = MathF.Sqrt(r2);
            var tangential = Speed * 1.567f * (1f - MathF.Exp(-r2)) / r;
            var envelope = MathF.Sin(age * MathF.PI);
            var scale = tangential * envelope / (r * Radius);
            return new Vector2(-n * scale, e * scale);
        }
    }

    /// <summary>Orage : quelques cellules qui s'allument par coups (traits de retour de 30 ms) et s'entraînent l'une l'autre.</summary>
    private readonly record struct Storm(int Index, float Latitude, float Longitude, float Radius, float Top, int Cells, float Rate, Vector2 Drift)
    {
        public float Birth => -40f + (90f * Hash(0x51));

        public (float Latitude, float Longitude) Center(float time) =>
            (Latitude + (Drift.Y * time), Wrap(Longitude + (Drift.X * time / MathF.Max(MathF.Cos(Latitude * MathF.PI / 180f), 0.2f))));

        public float Hash(int salt)
        {
            var x = ((uint)Index * 0x9E3779B9u) ^ ((uint)salt * 0x85EBCA6Bu);
            x ^= x >> 16;
            x *= 0x7FEB352Du;
            x ^= x >> 15;
            x *= 0x846CA68Bu;
            x ^= x >> 16;
            return x / 4294967296f;
        }

        /// <summary>Lumière d'une cellule à un instant ; un éclair part d'une cellule et gagne les suivantes, 60 à 160 ms plus tard.</summary>
        public float CellFlash(int cell, float time, out Vector2 offset)
        {
            var angle = Hash(cell * 13) * 2f * MathF.PI;
            var distance = Radius * 0.6f * MathF.Sqrt(Hash((cell * 13) + 1));
            offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * distance;
            var slot = (int)MathF.Floor(time / FlashSlot);
            var light = 0f;
            for (var s = slot - 3; s <= slot; s++)
            {
                var salt = (s * 31) + 7;
                if (Hash(salt) > Rate)
                {
                    continue;
                }

                var origin = (int)(Hash(salt + 1) * Cells);
                var hops = Math.Abs(cell - origin);
                if (hops > (int)(Hash(salt + 2) * Cells))
                {
                    continue;
                }

                var start = (s * FlashSlot) + (Hash(salt + 3) * FlashSlot) + (hops * (0.06f + (0.1f * Hash(salt + 4))));
                var strokes = 1 + (int)(Hash(salt + 5) * 4f);
                var strength = 0.4f + (0.6f * Hash(salt + 6 + cell));
                for (var j = 0; j < strokes; j++)
                {
                    var tau = time - (start + (j * (0.05f + (0.05f * Hash(salt + 10 + j)))));
                    if (tau >= 0f)
                    {
                        // Trait de retour très bref, puis courant continu qui s'éteint en 150 ms.
                        light += strength * ((MathF.Exp(-tau / 0.035f) * 1.0f) + (MathF.Exp(-tau / 0.15f) * 0.25f));
                    }
                }
            }

            return light;
        }
    }
}
