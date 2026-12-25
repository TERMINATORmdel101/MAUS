using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Ce que la pluie prépare une fois pour toutes au chargement, sans aucun fichier : la lumière dans l'air d'après le plan commun, la
/// tuile de stries et la tuile d'eau. Tirages fixes : mêmes données à chaque lancement.
/// </summary>
internal static class VilleRainAssets
{
    // Grille de la lumière dans l'air : mêmes valeurs dans ville_rain_common.hlsli. Côté x positif, elle va jusqu'au fond de la ruelle.
    private const float AirXMin = -12f;
    private const float AirXStep = 0.75f;
    private const int AirXCount = 59;
    private const float AirYStep = 1f;
    private const int AirYCount = 25;
    private const float AirZMin = -70f;
    private const float AirZStep = 1f;
    private const int AirZCount = 601;

    // Portée d'une enseigne dans la lumière de l'air (m).
    private const float SignAirReach = 8f;

    private const int StreakWidth = 512;
    private const int StreakHeight = 1024;
    private const int StreakMips = 7;
    private const int FlowSize = 256;
    private const int FlowMips = 6;

    // Carte des abris : mêmes valeurs dans ville_rain_common.hlsli.
    private const float ShelterXMin = -8.5f;
    private const float ShelterZMin = -62f;
    private const float ShelterStep = 0.25f;
    private const int ShelterXCount = 68;
    private const int ShelterZCount = 2336;

    /// <summary>
    /// Lumière reçue en chaque point de l'air : cônes des lampadaires, lumière des enseignes et des vitrines vers la rue, lumières de la
    /// ruelle (<see cref="VilleAlley.Lights"/>). Une tranche par hauteur dans une
    /// texture 2D, séparées par un texel vide : le filtrage de la carte fait x et z, le shader mélange deux tranches.
    /// </summary>
    public static ITexture CreateAirLight(IGpuDevice device, VilleLayout layout)
    {
        var width = AirZCount;
        var height = (AirXCount + 1) * AirYCount;
        var cells = new Vector3[width * height];
        foreach (var lamp in layout.Lamps)
        {
            AddLight(cells, lamp.Head, lamp.Color * 17f, lamp.Radius * 0.65f, Vector3.Zero, spot: true);
        }

        foreach (var light in VilleAlley.Lights)
        {
            AddLight(cells, light.Position, light.Color * light.Intensity, light.Radius, Vector3.Zero, spot: false, alley: light.Inside ? 1 : 0);
        }

        // Vitrines ouvertes : la pluie qui tombe devant une boutique en prend la lumière, sur un mètre ou deux.
        foreach (var shop in layout.Shops)
        {
            if (shop.Open && shop.Size.X > 0f && shop.Size.Y > 0f)
            {
                AddLight(cells, shop.Center + (shop.Normal * 0.5f), shop.Color * (0.9f * shop.Size.X * shop.Size.Y), 7f, shop.Normal, spot: false);
            }
        }

        foreach (var lantern in layout.Lanterns())
        {
            AddLight(cells, lantern.Center, lantern.Color * 3.5f, 5f, Vector3.Zero, spot: false);
        }

        // Distributeurs : la pluie qui passe devant leur vitrine en prend la lumière froide.
        foreach (var fixture in layout.Fixtures)
        {
            if (fixture.Kind == 0)
            {
                AddLight(cells, fixture.Center + (fixture.Normal * 0.4f), fixture.Color * 4f, 5f, fixture.Normal, spot: false);
            }
        }

        // Enseignes : la même règle que leurs lumières (éteinte, rien ; néon, la teinte de ses tubes). Assez fortes pour que les gouttes
        // prennent leur couleur à quelques mètres, rouge sous un néon rouge, cyan sous un cyan. Portée de 8 m : à 13, toutes les
        // enseignes ensemble allumaient un pan de pluie grise jusqu'en haut de l'image, loin de toute lampe.
        foreach (var (sign, tint, scale) in VilleLightList.LitSigns(layout))
        {
            var color = tint * ((12f + (5f * sign.Size.X)) * scale);
            if (sign.Across)
            {
                // Enseigne en drapeau : ses deux faces regardent le long de la rue.
                AddLight(cells, sign.Center + (Vector3.UnitZ * 0.4f), color, SignAirReach, Vector3.UnitZ, spot: false);
                AddLight(cells, sign.Center - (Vector3.UnitZ * 0.4f), color, SignAirReach, -Vector3.UnitZ, spot: false);
            }
            else
            {
                AddLight(cells, sign.Center + (sign.Normal * 0.4f), color, SignAirReach, sign.Normal, spot: false);
            }
        }

        var pixels = new Half[width * height * 4];
        for (var i = 0; i < cells.Length; i++)
        {
            pixels[i * 4] = (Half)cells[i].X;
            pixels[(i * 4) + 1] = (Half)cells[i].Y;
            pixels[(i * 4) + 2] = (Half)cells[i].Z;
            pixels[(i * 4) + 3] = (Half)1f;
        }

        var texture = device.CreateTexture(TextureDesc.Image(width, height, PixelFormat.Rgba16Float, "Ville : lumière dans l'air"));
        device.UploadTexture(texture, 0, MemoryMarshal.AsBytes(pixels.AsSpan()), width * 8);
        return texture;
    }

    /// <summary>Tuile de longs filets verticaux pour l'eau qui coule sur les murs, raccordée sur ses bords, avec ses niveaux de détail.</summary>
    public static ITexture CreateStreakTile(IGpuDevice device) => CreateStreakTile(device, 20261103, 2600, 22, 100, 0.3f, "Ville : tuile de filets");

    /// <summary>
    /// Tuile de pluie lointaine pour les voiles : beaucoup de stries courtes (14 à 33 texels, 22 à 52 cm à 64 texels par mètre : le chemin
    /// d'une goutte pendant la pose), d'éclat inégal. De loin, leurs niveaux de détail font un voile strié fin, pas des hachures.
    /// </summary>
    public static ITexture CreateDrizzleTile(IGpuDevice device) => CreateStreakTile(device, 20261108, 12000, 14, 20, 0f, "Ville : tuile de pluie lointaine");

    private static ITexture CreateStreakTile(IGpuDevice device, int seed, int count, int shortest, int spread, float wideShare, string name)
    {
        var random = new Random(seed);
        var field = new float[StreakWidth * StreakHeight];
        for (var n = 0; n < count; n++)
        {
            var x = random.Next(StreakWidth);
            var y = random.Next(StreakHeight);
            var length = shortest + random.Next(spread);
            var value = 0.18f + (0.82f * random.NextSingle() * random.NextSingle());
            var wide = random.NextSingle() < wideShare;
            for (var k = 0; k < length; k++)
            {
                var along = (k + 0.5f) / length;
                var shape = MathF.Sin(along * MathF.PI);
                var row = (y + k) % StreakHeight;
                Add(field, x, row, value * shape);
                if (wide)
                {
                    Add(field, (x + 1) % StreakWidth, row, value * shape * 0.5f);
                }
            }
        }

        var texture = device.CreateTexture(TextureDesc.Image(StreakWidth, StreakHeight, PixelFormat.R8Unorm, name, StreakMips));
        var w = StreakWidth;
        var h = StreakHeight;
        var bytes = new byte[w * h];
        for (var mip = 0; mip < StreakMips; mip++)
        {
            for (var i = 0; i < w * h; i++)
            {
                bytes[i] = (byte)Math.Clamp(field[i] * 255f, 0f, 255f);
            }

            device.UploadTexture(texture, mip, bytes.AsSpan(0, w * h), w);
            field = HalveSingle(field, w, h);
            w /= 2;
            h /= 2;
        }

        return texture;
    }

    /// <summary>
    /// Tuile d'eau, raccordée sur ses bords : pente du bruit (rg), bruit large (b), bruit fin (a), avec ses niveaux de détail. Lus : r, qui
    /// fait serpenter les filets des façades, et b, qui module les rideaux de pluie.
    /// </summary>
    public static ITexture CreateFlowTile(IGpuDevice device)
    {
        var broad = new float[FlowSize * FlowSize];
        var fine = new float[FlowSize * FlowSize];
        for (var y = 0; y < FlowSize; y++)
        {
            for (var x = 0; x < FlowSize; x++)
            {
                var u = x / (float)FlowSize;
                var v = y / (float)FlowSize;
                broad[(y * FlowSize) + x] = Fractal(u, v, 4, 5, 11u);
                fine[(y * FlowSize) + x] = Fractal(u, v, 16, 4, 77u);
            }
        }

        var pixels = new byte[FlowSize * FlowSize * 4];
        for (var y = 0; y < FlowSize; y++)
        {
            for (var x = 0; x < FlowSize; x++)
            {
                var i = (y * FlowSize) + x;
                var left = fine[(y * FlowSize) + ((x + FlowSize - 1) % FlowSize)];
                var right = fine[(y * FlowSize) + ((x + 1) % FlowSize)];
                var down = fine[(((y + FlowSize - 1) % FlowSize) * FlowSize) + x];
                var up = fine[(((y + 1) % FlowSize) * FlowSize) + x];
                pixels[i * 4] = ToByte(0.5f + ((right - left) * 6f));
                pixels[(i * 4) + 1] = ToByte(0.5f + ((up - down) * 6f));
                pixels[(i * 4) + 2] = ToByte(broad[i]);
                pixels[(i * 4) + 3] = ToByte(fine[i]);
            }
        }

        var texture = device.CreateTexture(TextureDesc.Image(FlowSize, FlowSize, PixelFormat.Rgba8Unorm, "Ville : tuile d'eau", FlowMips));
        var size = FlowSize;
        for (var mip = 0; mip < FlowMips; mip++)
        {
            device.UploadTexture(texture, mip, pixels.AsSpan(0, size * size * 4), size * 4);
            pixels = HalveColor(pixels, size);
            size /= 2;
        }

        return texture;
    }

    /// <summary>
    /// Points d'où l'eau goutte : bas des enseignes (le long de la façade, ou en travers pour une enseigne en drapeau) et têtes des
    /// lampadaires. x, y, z et période (s).
    /// </summary>
    public static Vector4[] CreateDripSources(VilleLayout layout, bool light)
    {
        var random = new Random(20261104);
        var sources = SignDrips(layout.Signs.Where(sign => sign.Choice is null), random, light);
        foreach (var lamp in layout.Lamps)
        {
            sources.Add(new Vector4(lamp.Head.X, lamp.Head.Y - 0.1f, lamp.Head.Z + (random.NextSingle() - 0.5f), 0.5f + random.NextSingle()));
        }

        return [.. sources];
    }

    /// <summary>Les mêmes sous les enseignes choisies à la main : un tirage à part, à lire après tous les autres, qui gardent leur place et leur rythme.</summary>
    public static Vector4[] CreateChosenDripSources(VilleLayout layout, bool light) =>
        [.. SignDrips(layout.Signs.Where(sign => sign.Choice is not null), new Random(20261109), light)];

    private static List<Vector4> SignDrips(IEnumerable<VilleSignSlot> signs, Random random, bool light)
    {
        var sources = new List<Vector4>();
        var perSign = light ? 1 : 3;
        foreach (var sign in signs)
        {
            for (var k = 0; k < perSign; k++)
            {
                var half = sign.HalfExtents(0.24f);
                var along = random.NextSingle() - 0.5f;
                var x = sign.Across ? sign.Center.X + (along * 2f * half.X) : sign.Center.X + (sign.Normal.X * 0.12f);
                var z = sign.Across ? sign.Center.Z : sign.Center.Z + (along * 2f * half.Z);
                sources.Add(new Vector4(x, sign.Center.Y - half.Y, z, 0.45f + (1.25f * random.NextSingle())));
            }
        }

        return sources;
    }

    /// <summary>Bords d'où l'eau tombe, d'après les pièces des immeubles (voir <see cref="CreateOverhangs"/>).</summary>
    public static VilleRainEdge[] CreateEdges(VilleLayout layout, bool light) => CreateEdges(CreateOverhangs(layout, light));

    /// <summary>
    /// Boîtes du monde des pièces des immeubles le long de la rue, entre la chaussée et un mètre derrière les façades, lues dans la
    /// géométrie même des immeubles (<see cref="VilleBuildings.Build"/>, mêmes tirages).
    /// </summary>
    public static (Vector3 Min, Vector3 Max)[] CreateOverhangs(VilleLayout layout, bool light)
    {
        var kit = VilleBuildings.Build(layout, light, out _, out _);
        var bounds = new Dictionary<int, (Vector3 Min, Vector3 Max)?>();
        var boxes = new List<(Vector3 Min, Vector3 Max)>();
        foreach (var (kind, _, instance) in kit.Pending())
        {
            if (!bounds.TryGetValue(kind, out var local))
            {
                var points = kit.Positions(kind, 0).ToArray();
                local = points.Length == 0 ? null : (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));
                bounds[kind] = local;
            }

            if (local is not { } box)
            {
                continue;
            }

            var (min, max) = WorldBox(instance, box.Min, box.Max);
            var x = MathF.Abs((min.X + max.X) / 2f);
            if (x > VilleLayout.RoadHalfWidth && x < VilleLayout.FacadeX + 1f && max.Z > VilleLayout.StreetStart && min.Z < VilleLayout.StreetEnd)
            {
                boxes.Add((min, max));
            }
        }

        return [.. boxes];
    }

    /// <summary>
    /// Bords d'où l'eau tombe : tout ce qui sort d'au moins 25 cm d'une façade de la rue, au-dessus de 2 m (stores, balcons, paliers,
    /// climatiseurs, corniches). Le bord est l'arête basse côté rue ; l'eau tombe jusqu'au dessus de la première pièce en dessous, ou
    /// jusqu'au sol.
    /// </summary>
    public static VilleRainEdge[] CreateEdges((Vector3 Min, Vector3 Max)[] boxes)
    {
        var random = new Random(20261105);
        var edges = new List<VilleRainEdge>();
        foreach (var (min, max) in boxes)
        {
            var side = min.X + max.X > 0f ? 1f : -1f;
            var outer = side > 0f ? min.X : -max.X;
            var reach = VilleLayout.FacadeX - outer;
            var length = max.Z - min.Z;
            if (reach < 0.25f || min.Y < 2f || length < 0.3f || length > 12f || max.X - min.X > 3f)
            {
                continue;
            }

            // Bord du toit : une corniche ne déborde que par endroits (gouttière qui déborde), sur un à trois mètres.
            var z0 = min.Z + 0.04f;
            var z1 = max.Z - 0.04f;
            var high = min.Y > 8f;
            if (high)
            {
                if (random.NextSingle() > 0.3f)
                {
                    continue;
                }

                var piece = MathF.Min(length - 0.08f, 1f + (2f * random.NextSingle()));
                z0 += random.NextSingle() * (length - 0.08f - piece);
                z1 = z0 + piece;
            }

            var x0 = side * (outer + 0.02f);
            var bottom = Below(boxes, x0, z0, z1, min.Y);
            var area = reach * length;
            edges.Add(new VilleRainEdge(new Vector3(x0, min.Y, z0), new Vector3(x0, min.Y, z1), bottom, MathF.Min(1f, area / 3f) * (high ? 0.5f : 1f)));
        }

        return [.. edges];
    }

    /// <summary>
    /// Rideaux d'eau le long des bords : trois nombres par rideau, début du bord et débit (0 à 1), fin du bord et tirage, bas de la chute
    /// et écart entre deux filets (m). Seuls les bords assez longs et assez chargés en font un.
    /// </summary>
    public static Vector4[] CreateCurtains(IReadOnlyList<VilleRainEdge> edges)
    {
        var random = new Random(20261106);
        var curtains = new List<Vector4>();
        foreach (var edge in edges)
        {
            if (edge.Length < 0.5f || edge.Flow < 0.15f)
            {
                continue;
            }

            // Quelques filets par mètre au plus, aux points bas et aux coins plutôt que partout : serrés, ils faisaient une trame.
            var spacing = 0.25f + (0.5f * (1f - edge.Flow)) + (0.35f * random.NextSingle());
            curtains.Add(new Vector4(edge.Start, edge.Flow));
            curtains.Add(new Vector4(edge.End, random.Next(1 << 20)));
            curtains.Add(new Vector4(edge.Bottom, spacing, 0f, 0f));
        }

        return [.. curtains];
    }

    /// <summary>
    /// Gouttes qui tombent des bords jusqu'au sol, avec leur éclaboussure : plus serrées sous un rideau. Les bords qui tombent sur une
    /// autre pièce n'en ont pas (le filtre de la carte ne connaît que le sol).
    /// </summary>
    public static Vector4[] CreateEdgeDrips(IReadOnlyList<VilleRainEdge> edges, bool light)
    {
        var random = new Random(20261107);
        var sources = new List<Vector4>();
        foreach (var edge in edges)
        {
            if (edge.Bottom > VilleLayout.SidewalkHeight + 0.05f)
            {
                continue;
            }

            var count = Math.Clamp((int)MathF.Round(edge.Length * edge.Flow * (light ? 1.5f : 4f)), 1, light ? 4 : 12);
            for (var k = 0; k < count; k++)
            {
                var at = Vector3.Lerp(edge.Start, edge.End, random.NextSingle());
                var period = edge.Flow > 0.15f ? 0.18f + (0.35f * random.NextSingle()) : 0.5f + (1.2f * random.NextSingle());
                sources.Add(new Vector4(at, period));
            }
        }

        return [.. sources];
    }

    /// <summary>
    /// Lumières de la ruelle pour la pluie : position et portée, couleur × intensité et sorte (1 si elle est enfermée dans la ruelle, plus 2
    /// pour une applique murale, qui éclaire vers le bas).
    /// </summary>
    public static Vector4[] CreateAlleyLights()
    {
        var lights = new List<Vector4>();
        foreach (var light in VilleAlley.Lights)
        {
            lights.Add(new Vector4(light.Position, light.Radius));
            lights.Add(new Vector4(light.Color * light.Intensity, (light.Inside ? 1f : 0f) + (light.Lamp ? 2f : 0f)));
        }

        return [.. lights];
    }

    /// <summary>
    /// Abris de la pluie, vus d'en haut : en chaque case de 25 cm entre les façades, la hauteur du dessous de la plus haute pièce en
    /// saillie (store, balcon, corniche) ; zéro à découvert. Une goutte plus basse que cette hauteur est à l'abri. Rangée par z, puis x.
    /// </summary>
    public static float[] CreateShelterHeights((Vector3 Min, Vector3 Max)[] boxes)
    {
        var heights = new float[ShelterXCount * ShelterZCount];
        foreach (var (min, max) in boxes)
        {
            var side = min.X + max.X > 0f ? 1f : -1f;
            var outer = side > 0f ? min.X : -max.X;
            if (VilleLayout.FacadeX - outer < 0.25f || min.Y < 2f)
            {
                continue;
            }

            var x0 = Math.Max(0, (int)MathF.Ceiling((min.X - ShelterXMin) / ShelterStep));
            var x1 = Math.Min(ShelterXCount - 1, (int)MathF.Floor((max.X - ShelterXMin) / ShelterStep));
            var z0 = Math.Max(0, (int)MathF.Ceiling((min.Z - ShelterZMin) / ShelterStep));
            var z1 = Math.Min(ShelterZCount - 1, (int)MathF.Floor((max.Z - ShelterZMin) / ShelterStep));
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var i = (z * ShelterXCount) + x;
                    heights[i] = MathF.Max(heights[i], min.Y);
                }
            }
        }

        return heights;
    }

    /// <summary>Carte des abris (<see cref="CreateShelterHeights"/>) pour la carte : mêmes valeurs dans ville_rain_common.hlsli.</summary>
    public static ITexture CreateShelter(IGpuDevice device, (Vector3 Min, Vector3 Max)[] boxes)
    {
        var heights = CreateShelterHeights(boxes);
        var pixels = new Half[heights.Length];
        for (var i = 0; i < heights.Length; i++)
        {
            pixels[i] = (Half)heights[i];
        }

        var texture = device.CreateTexture(TextureDesc.Image(ShelterXCount, ShelterZCount, PixelFormat.R16Float, "Ville : abris de la pluie"));
        device.UploadTexture(texture, 0, MemoryMarshal.AsBytes(pixels.AsSpan()), ShelterXCount * 2);
        return texture;
    }

    // Hauteur où tombe l'eau d'un bord : le dessus de la plus haute pièce sous lui, ou le sol.
    private static float Below((Vector3 Min, Vector3 Max)[] boxes, float x, float z0, float z1, float y)
    {
        var bottom = MathF.Abs(x) > VilleLayout.RoadHalfWidth ? VilleLayout.SidewalkHeight : 0f;
        foreach (var (min, max) in boxes)
        {
            if (max.Y < y - 0.05f && max.Y > bottom && x >= min.X - 0.02f && x <= max.X + 0.02f && max.Z > z0 && min.Z < z1)
            {
                bottom = max.Y;
            }
        }

        return bottom;
    }

    private static (Vector3 Min, Vector3 Max) WorldBox(in VilleInstance instance, Vector3 min, Vector3 max)
    {
        var origin = new Vector3(instance.AxisX.W, instance.AxisY.W, instance.AxisZ.W);
        var ax = new Vector3(instance.AxisX.X, instance.AxisY.X, instance.AxisZ.X);
        var ay = new Vector3(instance.AxisX.Y, instance.AxisY.Y, instance.AxisZ.Y);
        var az = new Vector3(instance.AxisX.Z, instance.AxisY.Z, instance.AxisZ.Z);
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        for (var corner = 0; corner < 8; corner++)
        {
            var p = new Vector3((corner & 1) == 0 ? min.X : max.X, (corner & 2) == 0 ? min.Y : max.Y, (corner & 4) == 0 ? min.Z : max.Z);
            var world = origin + new Vector3(Vector3.Dot(ax, p), Vector3.Dot(ay, p), Vector3.Dot(az, p));
            lo = Vector3.Min(lo, world);
            hi = Vector3.Max(hi, world);
        }

        return (lo, hi);
    }

    // alley : -1 pour une lumière de la rue, que les murs de la ruelle arrêtent ; 1 pour une lumière enfermée dans la ruelle (même
    // règle que LightAt dans ville_alley.hlsl, élargie d'une case pour le filtrage) ; 0 sans limite. Facing nul hors cône : dans
    // toutes les directions.
    private static void AddLight(Vector3[] cells, Vector3 position, Vector3 color, float radius, Vector3 facing, bool spot, int alley = -1)
    {
        var firstZ = Math.Max(0, (int)MathF.Floor((position.Z - radius - AirZMin) / AirZStep));
        var lastZ = Math.Min(AirZCount - 1, (int)MathF.Ceiling((position.Z + radius - AirZMin) / AirZStep));
        var squared = radius * radius;
        for (var slice = 0; slice < AirYCount; slice++)
        {
            var y = slice * AirYStep;
            for (var xIndex = 0; xIndex < AirXCount; xIndex++)
            {
                var x = AirXMin + (xIndex * AirXStep);
                var row = (slice * (AirXCount + 1)) + xIndex;
                for (var zIndex = firstZ; zIndex <= lastZ; zIndex++)
                {
                    var point = new Vector3(x, y, AirZMin + (zIndex * AirZStep));
                    var walls = Walls(point, alley);
                    if (walls <= 0f)
                    {
                        continue;
                    }

                    var toPoint = point - position;
                    var d2 = toPoint.LengthSquared();
                    if (d2 >= squared)
                    {
                        continue;
                    }

                    var window = 1f - (d2 / squared);
                    var shape = 1f;
                    var distance = MathF.Max(MathF.Sqrt(d2), 0.001f);
                    if (spot)
                    {
                        // Cône d'un lampadaire : presque tout vers le bas, rien au-dessus de la vasque, qui cache l'ampoule.
                        var down = -toPoint.Y / distance;
                        var t = Math.Clamp((down - 0.2f) / 0.5f, 0f, 1f);
                        shape = (down > 0f ? 0.02f : 0f) + (0.98f * t * t * (3f - (2f * t)));
                    }
                    else if (facing != Vector3.Zero)
                    {
                        shape = MathF.Max(0f, Vector3.Dot(facing, toPoint) / distance);
                    }

                    cells[(row * AirZCount) + zIndex] += color * (window * window * shape * walls / (d2 + 1f));
                }
            }
        }
    }

    // Part d'une lumière qui atteint un point, d'après les murs de la ruelle. Les cases au-delà de la façade, hors de la ruelle, sont
    // dans les immeubles : la pluie n'y est pas vue.
    private static float Walls(Vector3 point, int alley)
    {
        const float Margin = 1f;
        var inAlley = point.Z > VilleAlley.ZMin - Margin && point.Z < VilleAlley.ZMax + Margin;
        if (alley > 0)
        {
            return inAlley && point.X > VilleLayout.FacadeX - AirXStep ? 1f : 0f;
        }

        if (alley < 0 && inAlley && point.X > VilleLayout.FacadeX)
        {
            // La lumière de la rue entre par l'ouverture et s'éteint en quelques mètres.
            return 1f - Math.Clamp((point.X - VilleLayout.FacadeX) / 3f, 0f, 1f);
        }

        return 1f;
    }

    private static void Add(float[] field, int x, int y, float value)
    {
        var i = (y * StreakWidth) + x;
        field[i] = MathF.Min(1f, field[i] + value);
    }

    private static float[] HalveSingle(float[] source, int width, int height)
    {
        var w = width / 2;
        var h = height / 2;
        var result = new float[Math.Max(1, w) * Math.Max(1, h)];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var a = (y * 2 * width) + (x * 2);
                result[(y * w) + x] = (source[a] + source[a + 1] + source[a + width] + source[a + width + 1]) * 0.25f;
            }
        }

        return result;
    }

    private static byte[] HalveColor(byte[] source, int size)
    {
        var half = size / 2;
        var result = new byte[Math.Max(1, half) * Math.Max(1, half) * 4];
        for (var y = 0; y < half; y++)
        {
            for (var x = 0; x < half; x++)
            {
                for (var c = 0; c < 4; c++)
                {
                    var a = (((y * 2 * size) + (x * 2)) * 4) + c;
                    var sum = source[a] + source[a + 4] + source[a + (size * 4)] + source[a + (size * 4) + 4];
                    result[(((y * half) + x) * 4) + c] = (byte)(sum / 4);
                }
            }
        }

        return result;
    }

    private static byte ToByte(float value) => (byte)Math.Clamp(value * 255f, 0f, 255f);

    private static float Fractal(float u, float v, int cells, int octaves, uint salt)
    {
        var sum = 0f;
        var amplitude = 0.5f;
        var total = 0f;
        for (var i = 0; i < octaves; i++)
        {
            sum += amplitude * PeriodicNoise(u, v, cells << i, salt + ((uint)i * 13u));
            total += amplitude;
            amplitude *= 0.5f;
        }

        return sum / total;
    }

    // Bruit de valeur qui se raccorde : les indices bouclent sur le nombre de cases.
    private static float PeriodicNoise(float u, float v, int cells, uint salt)
    {
        var x = u * cells;
        var y = v * cells;
        var ix = (int)MathF.Floor(x);
        var iy = (int)MathF.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        var sx = fx * fx * (3f - (2f * fx));
        var sy = fy * fy * (3f - (2f * fy));
        var a = Corner(ix, iy, cells, salt);
        var b = Corner(ix + 1, iy, cells, salt);
        var c = Corner(ix, iy + 1, cells, salt);
        var d = Corner(ix + 1, iy + 1, cells, salt);
        return ((a + ((b - a) * sx)) * (1f - sy)) + ((c + ((d - c) * sx)) * sy);
    }

    private static float Corner(int x, int y, int cells, uint salt)
    {
        var h = (uint)(x % cells) * 1597334677u;
        h ^= (uint)(y % cells) * 3812015801u;
        h ^= salt * 2798796415u;
        h = (h * 747796405u) + 2891336453u;
        var w = ((h >> (int)((h >> 28) + 4u)) ^ h) * 277803737u;
        return ((w >> 22) ^ w) / (float)uint.MaxValue;
    }
}

/// <summary>Un bord d'où l'eau tombe : arête basse côté rue, bas de la chute, débit de 0 à 1 (surface qui l'alimente).</summary>
internal readonly record struct VilleRainEdge(Vector3 Start, Vector3 End, float Bottom, float Flow)
{
    public float Length => Vector3.Distance(Start, End);
}
