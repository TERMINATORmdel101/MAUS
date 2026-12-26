using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Ce que porte un verre allumé de la ruelle : même numéro, négatif, dans Extra.x du shader (ville_alley.hlsl).</summary>
internal static class VilleAlleyGlass
{
    /// <summary>Verre de lampe : la lumière vient du milieu.</summary>
    public const float Lamp = -1f;

    /// <summary>Verre éclairé de l'intérieur ; Extra.y = 0 armé, 1 dépoli, 2 embué.</summary>
    public const float Pane = -2f;
}

/// <summary>
/// La ruelle, pièce par pièce : sept pans de mur que rien n'accorde (chacun sa matière, son âge, son avancée), leurs baies, et tout ce qu'on y a
/// accroché en cinquante ans. Les traces de chaque pièce sur le mur (rouille, suie, humidité) partent dans <see cref="Traces"/>, lues par le
/// shader : une coulure a toujours sa cause au-dessus d'elle. Même ruelle à chaque lancement.
/// </summary>
internal sealed class VilleAlleyBuilder
{
    private const float ZMin = VilleAlley.ZMin;
    private const float ZMax = VilleAlley.ZMax;
    private const float XStart = 7.98f;
    private const float XEnd = VilleAlley.XEnd;
    private const float Center = (ZMin + ZMax) / 2f;

    private const float SouthHeight = 18f;
    private const float NorthHeight = 21f;

    // Avancée des pans du milieu : deux immeubles ne sont jamais alignés au centimètre.
    private const float SouthMiddle = 0.05f;
    private const float NorthMiddle = 0.04f;

    /// <summary>Genre d'une trace sur un mur : mêmes numéros que TRACE_ dans ville_alley.hlsl.</summary>
    internal const int Rust = 0;
    internal const int Damp = 1;
    internal const int Soot = 2;

    private static readonly VilleFacadeFrame South = VilleFacadeFrame.Facing(new Vector3(0f, 0f, ZMin), Vector3.UnitZ);
    private static readonly VilleFacadeFrame North = VilleFacadeFrame.Facing(new Vector3(0f, 0f, ZMax), -Vector3.UnitZ);
    private static readonly VilleFacadeFrame End = VilleFacadeFrame.Facing(new Vector3(XEnd, 0f, Center), -Vector3.UnitX);

    private static readonly Vector4 DarkIron = new(0.035f, 0.04f, 0.042f, 0f);

    // Les deux longs murs, et le sens où ils regardent.
    private static readonly (float Wall, float Side)[] Sides = [(ZMin, 1f), (ZMax, -1f)];

    private readonly VilleKitBatch _kit;
    private readonly VilleBuildingParts _parts;
    private readonly int[] _groups;
    private readonly List<Vector4> _traces = [];
    private readonly int _plate;

    public VilleAlleyBuilder(VilleKitBatch kit, bool light)
    {
        _kit = kit;
        _parts = new VilleBuildingParts(kit, light);
        _groups =
        [
            kit.Group(new Vector3(7.7f, 0f, ZMin - 0.45f), new Vector3(15.6f, NorthHeight + 0.2f, ZMax + 0.45f)),
            kit.Group(new Vector3(13.7f, 0f, ZMin - 0.45f), new Vector3(23.7f, NorthHeight + 0.2f, ZMax + 0.45f)),
            kit.Group(new Vector3(22.2f, 0f, ZMin - 0.45f), new Vector3(31.5f, NorthHeight + 0.2f, ZMax + 0.45f)),
        ];
        var quad = kit.Mesh(b => b.Quad(new(-0.5f, -0.5f, 0f), new(0.5f, -0.5f, 0f), new(0.5f, 0.5f, 0f), new(-0.5f, 0.5f, 0f), Vector3.UnitZ, VilleMat.Own, default, Vector2.One));
        _plate = kit.Kind(quad, quad, -1);
    }

    /// <summary>
    /// Les traces, deux vecteurs chacune : (place le long du mur, hauteur du départ, mur + 4 × genre, tirage) puis (demi-largeur, portée vers le
    /// bas, force, 0). Mur : 0 au sud, 1 au nord, 2 au fond.
    /// </summary>
    public IReadOnlyList<Vector4> Traces => _traces;

    /// <summary>Ce qui est posé au sol, en boîtes du monde : rien d'autre ne doit s'y poser, l'eau et les feuilles s'y arrêtent.</summary>
    public List<(Vector3 Min, Vector3 Max)> Clutter { get; } = [];

    /// <summary>Tout, sauf le sol et les enseignes.</summary>
    public void Everything()
    {
        Walls();
        Openings();
        Pipes();
        Machines();
        Lamps();
        Clutters();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Les murs.
    // ---------------------------------------------------------------------------------------------------------------

    private void Walls()
    {
        // Mur sud, d'ouest en est : la brique de l'immeuble du coin sous un vieil enduit gris ; un béton des années soixante-dix, éclaté ; une
        // brique cassée que plus personne n'entretient, sa descente percée.
        Panel(0, South, XStart, 15.3f, SouthHeight, 0f, new VilleWallRecipe(VilleMat.Brick, 2, 4, VilleWallCoat.Render, 0, 6, new(0.98f, 0.95f, 0.9f)) { PipeAtEnd = true, Posters = true, Base = true, FacesZ = true },
            0.6f, 41017f, 3.1f, 4.35f, 2, true, 1.0f, 1.4f, VilleWindowStyle.Sash, new(0.2f, 0.19f, 0.17f), [(11.2f, 0.7f, 1.5f, 2.3f, 0.16f)]);
        Panel(1, South, 15.3f, 23.2f, SouthHeight, SouthMiddle, new VilleWallRecipe(VilleMat.Concrete, 0, 0, VilleWallCoat.None, 0, 6, new(1f, 0.98f, 0.93f)) { FacesZ = true },
            0.55f, 52903f, 2.95f, 4.2f, 2, false, 1.1f, 1.1f, VilleWindowStyle.Sliding, new(0.4f, 0.41f, 0.42f), [(21.2f, 0.84f, 1.65f, 2.25f, 0.14f), (22.38f, 0.96f, 0.1f, 2.42f, 0.2f)]);
        Panel(2, South, 23.2f, XEnd, 18.8f, 0f, new VilleWallRecipe(VilleMat.Brick, 0, 1, VilleWallCoat.None, 0, 7, new(0.92f, 0.9f, 0.88f)) { Base = true, FacesZ = true },
            0.7f, 61211f, 3.05f, 4.35f, 2, true, 0.9f, 1.3f, VilleWindowStyle.Sash, new(0.06f, 0.1f, 0.075f), [(25.1f, 1.0f, 1.9f, 3.1f, 0.08f)]);

        // Mur nord : briques reprises de morceaux, puis le grand mur d'enduit tombé, puis des parpaings peints jusqu'à l'épaule.
        Panel(0, North, XStart, 13.9f, 20.6f, 0f, new VilleWallRecipe(VilleMat.Brick, 4, 1, VilleWallCoat.None, 0, 5, new(0.96f, 0.92f, 0.88f)) { PipeAtEnd = true, Posters = true, FacesZ = true },
            0.5f, 70123f, 3.1f, 4.35f, 1, true, 1.0f, 1.4f, VilleWindowStyle.Transom, new(0.16f, 0.06f, 0.04f), []);
        Panel(1, North, 13.9f, 22.4f, NorthHeight, NorthMiddle, new VilleWallRecipe(VilleMat.Plaster, 0, 0, VilleWallCoat.None, 0, 6, new(0.86f, 0.8f, 0.7f)) { FacesZ = true },
            0.5f, 83311f, 3.2f, 4.5f, 2, false, 0.9f, 1.4f, VilleWindowStyle.French, new(0.09f, 0.08f, 0.07f), [(18.4f, 0.7f, 1.5f, 2.3f, 0.16f), (16.9f, 1.0f, 0.1f, 2.42f, 0.2f)]);
        Panel(2, North, 22.4f, XEnd, NorthHeight, 0f, new VilleWallRecipe(VilleMat.Concrete, 3, 0, VilleWallCoat.Ground, 3, 4, new(0.95f, 0.97f, 1f)) { FacesZ = true },
            0.62f, 90407f, 3f, 2.0f, 2, false, 1.1f, 1.0f, VilleWindowStyle.Sliding, new(0.4f, 0.41f, 0.42f), [(25f, 1.16f, 0.1f, 2.42f, 0.2f)]);

        // Le fond, peint en sombre il y a longtemps.
        Panel(2, End, ZMin, ZMax, SouthHeight, 0f, new VilleWallRecipe(VilleMat.Brick, 1, 3, VilleWallCoat.Paint, 5, 5, new(0.9f, 0.9f, 0.92f)),
            0.6f, 97003f, 3.1f, 4.6f, 1, false, 1.2f, 1.2f, VilleWindowStyle.Sliding, new(0.035f, 0.038f, 0.036f), [(Center, 1.1f, 0.13f, 2.33f, 0.2f)]);

        // Bandeaux : un nez de pierre au premier plancher, sur les pans qui en ont un.
        var stone = new Vector4(0f, VilleMat.Stone, 0f, 0f);
        foreach (var (group, frame, x0, x1, y) in new[] { (0, South, 8.45f, 15.3f, 4.19f), (2, South, 23.2f, XEnd, 4.19f), (0, North, 8.45f, 13.9f, 4.19f) })
        {
            var (u0, u1) = Along(frame, x0, x1);
            _kit.Add(_parts.Facade, _groups[group], frame.Box(u0, u1, y, y + 0.2f, -0.1f, 0.07f, new Vector4(1f, 1f, 1f, SouthHeight), new Vector4(0f, 0f, 0f, 0.6f), stone with { X = x0 }));
        }

        // Linteau et appui de la fenêtre murée ; ses briques de remplacement ne sont pas celles du mur.
        var brick = new VilleWallRecipe(VilleMat.Brick, 3, 2, VilleWallCoat.None, 0, 3, new(0.8f, 0.74f, 0.7f)) { FacesZ = true };
        _kit.Add(_plate, _groups[2], South.Place(25.1f, 2.5f, -0.08f, new Vector3(1.0f, 1.2f, 1f), new Vector4(brick.Tint, 18f), new Vector4(0f, 0f, 0f, brick.Code(0.6f)), new Vector4(612f, VilleMat.Brick, 0f, 0f)));
        _kit.Add(_parts.Facade, _groups[2], South.Box(24.46f, 25.74f, 3.1f, 3.3f, -0.1f, 0.03f, new Vector4(1f, 1f, 1f, 18f), new Vector4(0f, 0f, 0f, 0.6f), stone with { X = 3f }));
        _kit.Add(_parts.Facade, _groups[2], South.Box(24.5f, 25.7f, 1.81f, 1.9f, -0.1f, 0.06f, new Vector4(1f, 1f, 1f, 18f), new Vector4(0f, 0f, 0f, 0.6f), stone with { X = 5f }));
        Trace(South, Damp, 24.58f, 1.81f, 0.05f, 1.2f, 0.7f);
        Trace(South, Damp, 25.63f, 1.81f, 0.06f, 1.5f, 0.9f);
    }

    // Un pan de mur de x0 à x1 (z pour le fond), ses étages de fenêtres et ses baies du bas (milieu, largeur, bas, haut, profondeur). La recette et
    // la grille voyagent comme celles des immeubles : le shader y trouve ses bouts, sa descente d'eau et ses appuis.
    private void Panel(int group, VilleFacadeFrame frame, float x0, float x1, float top, float front, VilleWallRecipe recipe, float dirt, float seed, float floor, float ground, int bays, bool pipe,
        float w, float h, VilleWindowStyle style, Vector3 tone, (float Center, float Width, float Low, float High, float Depth)[] low)
    {
        const float reveal = 0.16f;
        w = VilleBuildingParts.SnapWindow(w);
        h = VilleBuildingParts.SnapWindow(h);
        var width = x1 - x0;
        var pitch = (width - 1.2f) / bays;
        var sill = VilleBuildings.SillRise(floor, h);
        var (u0, _) = Along(frame, x0, x1);
        var openings = new List<VilleAlleyMeshes.Opening>();

        float U(float x) => Along(frame, x, x).From - u0;
        void Open(float center, float wide, float y0, float y1, float depth) => openings.Add(new(U(center) - (wide / 2f), U(center) + (wide / 2f), y0, y1, depth));

        foreach (var o in low)
        {
            Open(o.Center, o.Width, o.Low, o.High, o.Depth);
        }

        // Un pas négatif dit au shader : pas de descente d'eau ni de bandeau ici.
        var wall = new Vector4(recipe.Tint, top);
        var trim = new Vector4(pipe ? pitch : -pitch, floor, (bays * 10f) + ground, recipe.Code(dirt));
        var own = new Vector4(seed, recipe.Material, x0 + 0.6f, -(100f + MathF.Round(w * 10f) + (MathF.Round(h * 10f) / 100f)));
        var window = _parts.Window(style, w, h, reveal);
        for (var k = 0; ground + (k * floor) + sill + h < top - 0.6f; k++)
        {
            for (var j = 0; j < bays; j++)
            {
                // Au-dessus d'un étage caché par le bandeau d'entrée, rien ne change ; sous trois mètres, pas de fenêtre d'habitation.
                var y = ground + (k * floor) + sill;
                if (y < 3f)
                {
                    continue;
                }

                var x = x0 + 0.6f + (pitch * (j + 0.5f));
                Open(x, w, y, y + h, reveal + 0.02f);
                _kit.Add(window, _groups[group], frame.Place(u0 + U(x), y + (h / 2f), front - reveal, Vector3.One, new Vector4(w, h, 3.2f, top), new Vector4(tone, dirt), new Vector4(seed, VilleMat.Stone, k, j)));
            }
        }

        var face = _kit.Mesh(b => VilleAlleyMeshes.WallPanel(b, width, top, openings));
        var returns = _kit.Mesh(b => VilleAlleyMeshes.WallReturns(b, width, top, 0.1f, openings));
        var placed = VilleInstance.Place(frame.At(u0, 0f, front), frame.Along, Vector3.UnitY, frame.Out, wall, trim, own);
        // De loin, on ne voit que le premier mètre des murs de l'entrée, entre deux immeubles : eux seuls restent.
        _kit.Add(_kit.Kind(face, face, group == 0 ? face : -1), _groups[group], placed);

        // Un tableau de baie, un bout de mur : trop étroits pour une affiche.
        placed.Trim.W = (recipe with { Posters = false }).Code(dirt);
        _kit.Add(_kit.Kind(returns, returns, group == 0 ? returns : -1, casts: true), _groups[group], placed);
    }

    // Bornes le long de la façade d'un tronçon donné en coordonnées du monde (x, ou z au fond), dans l'ordre de la façade.
    private static (float From, float To) Along(VilleFacadeFrame frame, float x0, float x1)
    {
        if (frame == South)
        {
            return (x0, x1);
        }

        return frame == North ? (-x1, -x0) : (x0 - Center, x1 - Center);
    }

    private static float U(VilleFacadeFrame frame, float x) => Along(frame, x, x).From;

    private int GroupAt(float x) => _groups[x < 14.6f ? 0 : x < 22.9f ? 1 : 2];

    private void Trace(VilleFacadeFrame frame, int kind, float at, float y, float half, float reach, float strength)
    {
        var wall = frame == South ? 0 : frame == North ? 1 : 2;
        _traces.Add(new Vector4(at, y, wall + (4 * kind), (_traces.Count * 0.37f) % 1f));
        _traces.Add(new Vector4(half, reach, strength, 0f));
    }

    private void World(float x, Action<VilleMeshBuilder> draw, Vector4 color, Vector4 trim, float material, bool casts = false, float seed = 3f)
    {
        var mesh = _kit.Mesh(draw);
        _kit.Add(_kit.Kind(mesh, mesh, -1, casts), GroupAt(x), VilleInstance.World(color, trim, new Vector4(seed + x, material, 0f, 0f)));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Ce qui ferme les baies du bas.
    // ---------------------------------------------------------------------------------------------------------------

    private void Openings()
    {
        // Fenêtre de cuisine : embuée, son vantail du haut ouvert ; la buée en sort (VilleAtmosphere).
        var kitchen = VilleAlley.KitchenWindow;
        SmallWindow(South, kitchen.X, kitchen.Y, 0.84f, 0.6f, SouthMiddle - 0.1f, true, new Vector3(1f, 0.64f, 0.33f) * 1.5f, 2f, new(0.1f, 0.14f, 0.12f), 0.7f);
        Trace(South, Damp, kitchen.X - 0.36f, 1.65f, 0.06f, 1.1f, 0.8f);
        Trace(South, Rust, kitchen.X + 0.38f, 1.65f, 0.04f, 0.9f, 0.8f);
        Trace(South, Soot, kitchen.X, 3.0f, 0.42f, 0.75f, 0.8f);

        // Deux petites fenêtres à barreaux, l'une faiblement éclairée d'un néon de réserve, l'autre éteinte.
        SmallWindow(South, 11.2f, 1.9f, 0.7f, 0.8f, -0.13f, false, new Vector3(0.55f, 0.75f, 0.5f) * 0.2f, 1f, new(0.17f, 0.16f, 0.14f), 0.85f);
        SmallWindow(North, 18.4f, 1.9f, 0.7f, 0.8f, NorthMiddle - 0.13f, false, new Vector3(1f, 0.62f, 0.3f) * 0.32f, 1f, new(0.05f, 0.09f, 0.1f), 0.8f);
        var bars = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.Bars(b, 0.7f, 0.8f, true)), _kit.Mesh(b => VilleAlleyMeshes.Bars(b, 0.7f, 0.8f, false)), -1, casts: true);
        foreach (var (frame, x, front) in new[] { (South, 11.2f, 0f), (North, 18.4f, NorthMiddle) })
        {
            _kit.Add(bars, GroupAt(x), frame.Place(U(frame, x), 1.9f, front, Vector3.One, DarkIron, new Vector4(0f, 0f, 0f, 0.8f), new Vector4(x, VilleMat.Iron, 0f, 0f)));
            foreach (var side in new[] { -0.38f, 0.38f })
            {
                Trace(frame, Rust, x + side, 1.52f, 0.035f, 0.9f + side, 1f);
                Trace(frame, Rust, x + side, 2.27f, 0.025f, 0.5f, 0.7f);
            }
        }

        // Trois portes de service : celle du restaurant (nord), celle du café (sud, sous son enseigne), celle de la réserve (nord, sous la lampe).
        Door(North, 16.9f, 1.0f, NorthMiddle, new(0.2f, 0.05f, 0.035f), 0.75f, 0.34f, new Vector3(1f, 0.6f, 0.27f) * 0.55f);
        Door(South, 22.38f, 0.96f, SouthMiddle, new(0.06f, 0.13f, 0.14f), 0.55f, 0.34f, new Vector3(1f, 0.74f, 0.45f) * 0.8f);
        Door(North, 25f, 1.16f, 0f, new(0.13f, 0.135f, 0.125f), 0.9f, 0.3f, new Vector3(1f, 0.6f, 0.28f) * 1.2f);

        // Au fond, l'entrée du bar : deux marches, une porte à hublot, un auvent de tôle.
        const float w = 1.1f;
        var bar = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.ServiceDoor(b, w, 2.2f, 0.17f, true, 0f, true)), _kit.Mesh(b => VilleAlleyMeshes.ServiceDoor(b, w, 2.2f, 0.17f, true, 0f, false)), -1, casts: true);
        _kit.Add(bar, _groups[2], End.Place(0f, 0.13f, 0f, Vector3.One, DarkIron, new Vector4(0.11f, 0.018f, 0.022f, 0.6f), new Vector4(5f, VilleMat.Trim, 0f, 0f)));
        var glass = _kit.Mesh(b => b.Disc(Vector3.Zero, Vector3.UnitZ, VilleAlleyMeshes.PortholeRadius, 24, VilleMat.Own));
        _kit.Add(_kit.Kind(glass, glass, -1), _groups[2], End.Place(0f, 0.13f + VilleAlleyMeshes.PortholeHeight, -0.156f, Vector3.One, new Vector4(new Vector3(1f, 0.5f, 0.2f) * 1.1f, 0f), default, new Vector4(2f, VilleMat.Emissive, VilleAlleyGlass.Pane, 1f)));
        var cement = new Vector4(7f, VilleMat.Concrete, 0f, 0f);
        _kit.Add(_parts.Facade, _groups[2], End.Box(-0.78f, 0.78f, 0f, 0.13f, -0.25f, 0.42f, new Vector4(0.9f, 0.9f, 0.88f, 18f), new Vector4(0f, 0f, 0f, 0.5f), cement));
        Clutter.Add((new Vector3(XEnd - 0.42f, 0f, Center - 0.78f), new Vector3(XEnd, 0.13f, Center + 0.78f)));
        var canopy = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.Canopy(b, 1.7f, 0.66f, true)), _kit.Mesh(b => VilleAlleyMeshes.Canopy(b, 1.7f, 0.66f, false)), -1, casts: true);
        _kit.Add(canopy, _groups[2], End.Place(0f, 2.74f, 0f, Vector3.One, DarkIron, new Vector4(0.03f, 0.075f, 0.07f, 0.85f), new Vector4(9f, VilleMat.Trim, 0f, 0f)));
        Trace(End, Rust, Center - 0.73f, 2.36f, 0.05f, 1.9f, 1f);
        Trace(End, Rust, Center + 0.73f, 2.36f, 0.05f, 1.4f, 0.9f);
    }

    private void SmallWindow(VilleFacadeFrame frame, float x, float y, float w, float h, float d, bool open, Vector3 light, float frosted, Vector3 paint, float age)
    {
        var kind = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.SmallWindow(b, w, h, open, true)), _kit.Mesh(b => VilleAlleyMeshes.SmallWindow(b, w, h, open, false)), -1);
        _kit.Add(kind, GroupAt(x), frame.Place(U(frame, x), y, d, Vector3.One, new Vector4(light, 0f), new Vector4(paint, age), new Vector4(x, VilleMat.Emissive, VilleAlleyGlass.Pane, frosted)));

        // Appui de ciment, à partir de 5 cm derrière le verre.
        var front = Front(frame, x);
        var sill = _kit.Mesh(b => VilleAlleyMeshes.Sill(b, w + 0.1f, 0.07f, front - d + 0.05f));
        _kit.Add(_kit.Kind(sill, sill, -1, casts: true), GroupAt(x), frame.Place(U(frame, x), y - (h / 2f), front, Vector3.One,
            new Vector4(1f, 1f, 1f, 18f), new Vector4(0f, 0f, 0f, 0.7f), new Vector4(x, VilleMat.Stone, 0f, 0f)));
    }

    // Une porte de tôle au fond de son tableau, son imposte de verre armé allumée, son seuil.
    private void Door(VilleFacadeFrame frame, float x, float w, float front, Vector3 paint, float age, float transom, Vector3 light)
    {
        const float h = 2.32f;
        const float depth = 0.17f;
        const float foot = 0.1f;
        var u = U(frame, x);
        var kind = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.ServiceDoor(b, w, h, depth, false, transom, true)), _kit.Mesh(b => VilleAlleyMeshes.ServiceDoor(b, w, h, depth, false, transom, false)), -1, casts: true);
        _kit.Add(kind, GroupAt(x), frame.Place(u, foot, front, Vector3.One, new Vector4(paint * 0.7f, 0f), new Vector4(paint, age), new Vector4(x, VilleMat.Trim, 0f, 0f)));
        _kit.Add(_plate, GroupAt(x), frame.Place(u, foot + h - 0.055f - ((transom - 0.055f) / 2f), front - depth + 0.004f, new Vector3(w - 0.11f, transom - 0.055f, 1f), new Vector4(light, 0f), default,
            new Vector4(x, VilleMat.Emissive, VilleAlleyGlass.Pane, 0f)));
        _kit.Add(_parts.Facade, GroupAt(x), frame.Box(u - (w / 2f) - 0.04f, u + (w / 2f) + 0.04f, 0f, foot, -0.25f, front + 0.12f, new Vector4(0.9f, 0.9f, 0.88f, 18f), new Vector4(0f, 0f, 0f, 0.6f), new Vector4(x, VilleMat.Concrete, 0f, 0f)));
        var side = frame == South ? 1f : -1f;
        var wall = frame == South ? ZMin : ZMax;
        Clutter.Add((new Vector3(x - (w / 2f) - 0.04f, 0f, MathF.Min(wall, wall + (side * 0.18f))), new Vector3(x + (w / 2f) + 0.04f, foot, MathF.Max(wall, wall + (side * 0.18f)))));
        Trace(frame, Rust, x - (w / 2f) - 0.02f, 0.75f, 0.05f, 0.7f, 0.8f);
        Trace(frame, Soot, x, foot + h + 0.75f, (w / 2f) + 0.1f, 0.75f, 0.45f);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Tuyaux, gaines, câbles.
    // ---------------------------------------------------------------------------------------------------------------

    private void Pipes()
    {
        var zinc = new Vector4(0f, 0f, 0f, 1.55f);
        var painted = new Vector4(0.1f, 0.115f, 0.105f, 0.82f);
        var trim = new Vector4(0f, VilleMat.Trim, 0f, 0f);

        // Descentes d'eau aux jonctions des pans. Celle du mur est, au sud, a perdu son bas : elle crache sur le mur.
        _parts.Downpipe(GroupAt(14f), South, 15.16f, 0f, 16f, 0.03f, true, DarkIron, zinc, trim with { X = 11f, Z = VilleBuildingParts.PipeRadius });
        _parts.Downpipe(GroupAt(13f), North, U(North, 13.76f), 0f, 18f, -0.05f, true, DarkIron, painted, trim with { X = 13f, Z = VilleBuildingParts.PipeRadius });
        _parts.Downpipe(GroupAt(24f), South, 23.34f, 1.62f, 16f, 0.04f, false, DarkIron, painted with { W = 0.95f }, trim with { X = 17f, Z = VilleBuildingParts.PipeRadius });

        // Le pied des deux qui touchent le sol, coude compris.
        Clutter.Add((new Vector3(15.06f, 0f, ZMin), new Vector3(15.26f, 0.8f, ZMin + 0.3f)));
        Clutter.Add((new Vector3(13.66f, 0f, ZMax - 0.3f), new Vector3(13.86f, 0.8f, ZMax)));
        World(23.3f, b =>
        {
            // Le bout cassé, tordu vers dehors, et le collier du bas resté seul.
            VilleAlleyMeshes.Run(b, 0.052f, 12, VilleMat.Own, new(23.325f, 1.7f, ZMin + 0.09f), new(23.328f, 1.56f, ZMin + 0.092f), new(23.35f, 1.46f, ZMin + 0.115f));
            b.Disc(new(23.348f, 1.466f, ZMin + 0.112f), Vector3.Normalize(new(0.2f, -1f, 0.2f)), 0.047f, 12, VilleMat.Void);
        }, DarkIron, painted with { W = 0.95f }, VilleMat.Trim);
        Trace(South, Damp, 23.36f, 1.5f, 0.28f, 1.6f, 1f);

        // Gaine électrique du mur sud, colliers tous les 90 cm ; elle suit les redents des façades et contourne la descente.
        var conduit = new Vector4(0f, 0f, 0f, 1.4f);
        foreach (var (x0, x1, front) in new[] { (9.62f, 15.29f, 0f), (15.31f, 23.19f, SouthMiddle), (23.21f, 29.3f, 0f) })
        {
            var z = ZMin + front + 0.026f;
            World((x0 + x1) / 2f, b =>
            {
                var sagged = (x0 + x1) / 2f;
                VilleAlleyMeshes.Run(b, 0.013f, 7, VilleMat.Own, new(x0, 2.62f, z), new(sagged, 2.607f, z), new(x1, 2.62f, z));
                VilleAlleyMeshes.Run(b, 0.009f, 6, VilleMat.Own, new(x0, 2.655f, z - 0.004f), new(sagged + 0.4f, 2.648f, z - 0.004f), new(x1, 2.652f, z - 0.004f));
                for (var x = x0 + 0.35f; x < x1; x += 0.9f)
                {
                    b.Box(new(x - 0.011f, 2.59f, z - 0.02f), new(x + 0.011f, 2.672f, z + 0.016f), VilleMat.Galvanized, BoxOmit.Back);
                }
            }, DarkIron, conduit, VilleMat.Trim);
        }

        // Descentes de la gaine vers les coffrets, la fenêtre et les lampes.
        World(9.7f, b => VilleAlleyMeshes.Run(b, 0.013f, 7, VilleMat.Own, new(9.62f, 1.72f, ZMin + 0.026f), new(9.62f, 2.62f, ZMin + 0.026f)), DarkIron, conduit, VilleMat.Trim);
        World(13f, b => VilleAlleyMeshes.Run(b, 0.011f, 7, VilleMat.Own, new(13.02f, 2.64f, ZMin + 0.024f), new(13.0f, 3.4f, ZMin + 0.024f)), DarkIron, conduit, VilleMat.Trim);
        World(26.9f, b => VilleAlleyMeshes.Run(b, 0.011f, 7, VilleMat.Own, new(26.92f, 2.64f, ZMin + 0.024f), new(26.9f, 3.3f, ZMin + 0.024f)), DarkIron, conduit, VilleMat.Trim);

        // Mur nord : un paquet de câbles qui pend de crochet en crochet, jamais de la même longueur.
        var cable = new Vector4(0.018f, 0.018f, 0.02f, 0f);
        foreach (var (x0, x1, front) in new[] { (8.7f, 13.6f, 0f), (13.98f, 22.3f, NorthMiddle), (22.3f, 30.6f, 0f) })
        {
            var z = ZMax - front;
            var hooks = Math.Max(2, (int)MathF.Round((x1 - x0) / 1.45f));
            World((x0 + x1) / 2f, b =>
            {
                for (var k = 0; k < hooks; k++)
                {
                    var a = x0 + ((x1 - x0) * k / hooks);
                    var c = x0 + ((x1 - x0) * (k + 1) / hooks);
                    foreach (var (dy, dz, sag, r) in new[] { (0f, 0.035f, 0.055f, 0.011f), (0.024f, 0.045f, 0.09f, 0.0075f), (-0.02f, 0.05f, 0.035f, 0.006f), (0.04f, 0.03f, 0.13f, 0.005f) })
                    {
                        VilleAlleyMeshes.Cable(b, new(a, 3.1f + dy, z - dz), new(c, 3.1f + dy, z - dz), sag * (0.6f + (0.35f * ((k * 7) % 4))), r, 6, 5, VilleMat.Own);
                    }

                    b.Box(new(a - 0.012f, 3.06f, z - 0.07f), new(a + 0.012f, 3.075f, z), VilleMat.Galvanized);
                    b.Box(new(a - 0.012f, 3.06f, z - 0.07f), new(a + 0.012f, 3.16f, z - 0.062f), VilleMat.Galvanized);
                }
            }, cable, default, VilleMat.Plastic);
        }

        World(15f, b => VilleAlleyMeshes.Run(b, 0.011f, 7, VilleMat.Own, new(15.0f, 1.8f, ZMax - NorthMiddle - 0.022f), new(15.0f, 3.1f, ZMax - NorthMiddle - 0.022f)), DarkIron, conduit, VilleMat.Trim);

        // Câbles en travers, un peu détendus ; l'un d'eux traîne une boucle oubliée.
        foreach (var (x, y, sag) in new[] { (11.8f, 5.6f, 0.34f), (15.6f, 6.4f, 0.42f), (17.2f, 4.9f, 0.28f), (22.1f, 5.8f, 0.4f), (27.4f, 5.2f, 0.3f), (28.5f, 7.1f, 0.5f) })
        {
            World(x, b => VilleAlleyMeshes.Cable(b, new(x, y, ZMin), new(x + 0.5f, y + 0.15f, ZMax), sag, 0.009f, 12, 5, VilleMat.Own), cable, default, VilleMat.Plastic, casts: true);
        }

        // Gaz : deux tuyaux jaunes passés et leur compteur, entre la fenêtre murée et la lampe ; ils passent devant la gaine.
        var gas = new Vector4(0.36f, 0.25f, 0.06f, 0.72f);
        World(26.3f, b =>
        {
            VilleAlleyMeshes.Run(b, 0.017f, 9, VilleMat.Own, new(26.17f, 1.35f, ZMin + 0.07f), new(26.17f, 1.75f, ZMin + 0.065f), new(26.25f, 1.83f, ZMin + 0.062f), new(26.26f, 8.5f, ZMin + 0.062f));
            VilleAlleyMeshes.Run(b, 0.017f, 9, VilleMat.Own, new(26.43f, 1.35f, ZMin + 0.07f), new(26.43f, 8.5f, ZMin + 0.062f));
            for (var y = 2.3f; y < 8f; y += 1.7f)
            {
                b.Box(new(26.21f, y - 0.012f, ZMin - 0.01f), new(26.48f, y + 0.012f, ZMin + 0.085f), VilleMat.Galvanized, BoxOmit.Back);
            }
        }, DarkIron, gas, VilleMat.Trim, casts: true);
        Cabinet(South, 26.3f, 0.72f, 0.42f, 0.62f, 0.2f, 0f, new(0.3f, 0.3f, 0.27f), 0.7f);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Machines et coffrets.
    // ---------------------------------------------------------------------------------------------------------------

    private void Cabinet(VilleFacadeFrame frame, float x, float y, float w, float h, float d, float front, Vector3 paint, float age)
    {
        var kind = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.Cabinet(b, w, h, d, true)), _kit.Mesh(b => VilleAlleyMeshes.Cabinet(b, w, h, d, false)), -1, casts: true);
        _kit.Add(kind, GroupAt(x), frame.Place(U(frame, x), y, front, Vector3.One, new Vector4(0.3f, 0.29f, 0.24f, 0f), new Vector4(paint, age), new Vector4(x * 3f, VilleMat.Trim, 0f, 0f)));
        Trace(frame, Rust, x - (w * 0.42f), y, 0.04f, 0.8f, 1f);
        Trace(frame, Rust, x + (w * 0.38f), y, 0.03f, 0.55f, 0.8f);
        Trace(frame, Damp, x, y, w * 0.3f, 0.5f, 0.35f);
    }

    private void Machines()
    {
        // Climatiseurs : chacun sa tôle, blanche passée, crème, grise, et son âge.
        (Vector3 Paint, float Age)[] shells = [(new(0.42f, 0.4f, 0.34f), 0.21f), (new(0.4f, 0.41f, 0.4f), 0.14f), (new(0.32f, 0.31f, 0.28f), 0.3f), (new(0.45f, 0.44f, 0.4f), 0.17f)];
        const float gap = 0.17f;
        var unit = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.AirUnit(b, 0.84f, 0.66f, 0.35f, gap, true)), _kit.Mesh(b => VilleAlleyMeshes.AirUnit(b, 0.84f, 0.66f, 0.35f, gap, false)), -1, casts: true);
        for (var k = 0; k < VilleAlley.AirConditioners.Length; k++)
        {
            var (x, y, wall) = VilleAlley.AirConditioners[k];
            var frame = wall < Center ? South : North;
            _kit.Add(unit, GroupAt(x), frame.Place(U(frame, x), y - 0.33f, 0f, Vector3.One, DarkIron, new Vector4(shells[k].Paint, shells[k].Age), new Vector4(x * 7f, VilleMat.Trim, 0f, 0f)));

            // Les équerres rouillent, le bac déborde : une traînée sous chaque patte, une nappe verte au milieu.
            foreach (var side in new[] { -0.3f, 0.3f })
            {
                Trace(frame, Rust, x + side, y - 0.72f, 0.04f, 1.1f + (side * 0.8f), 1f);
            }

            Trace(frame, Damp, x + (0.13f * (k % 2 == 0 ? 1f : -1f)), y - 0.66f, 0.13f, 1.5f, 0.85f);
        }

        // Hotte de la cuisine : la gaine sort du mur et monte. Elle suinte la graisse par ses brides.
        var duct = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.Duct(b, 9f, true)), _kit.Mesh(b => VilleAlleyMeshes.Duct(b, 9f, false)), -1, casts: true);
        _kit.Add(duct, GroupAt(19.6f), South.Place(19.6f, 2.45f, SouthMiddle, Vector3.One, DarkIron, new Vector4(0f, 0f, 0f, 1.62f), new Vector4(29f, VilleMat.Trim, 0f, 0f)));
        Trace(South, Soot, 19.6f, 2.95f, 0.34f, 1.3f, 0.9f);
        Trace(South, Damp, 19.52f, 2.05f, 0.13f, 1.7f, 0.75f);
        Trace(South, Rust, 19.76f, 2.05f, 0.03f, 1.0f, 0.9f);

        // Extracteur du bar, arrêté, au bout du mur nord ; bouches d'aération.
        var fan = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.Fan(b, true)), _kit.Mesh(b => VilleAlleyMeshes.Fan(b, false)), -1, casts: true);
        _kit.Add(fan, GroupAt(29.9f), North.Place(U(North, 29.9f), 2.55f, 0f, Vector3.One, DarkIron, new Vector4(0.24f, 0.25f, 0.24f, 0.88f), new Vector4(37f, VilleMat.Trim, 0f, 0f)));
        Trace(North, Soot, 29.9f, 2.95f, 0.3f, 1.2f, 1f);
        Trace(North, Damp, 29.9f, 2.25f, 0.2f, 1.4f, 0.8f);
        Trace(North, Rust, 29.65f, 2.25f, 0.035f, 1.0f, 1f);
        foreach (var (frame, x, y, w, h, front) in new[] { (South, 14.3f, 2.1f, 0.42f, 0.3f, 0f), (South, 16.4f, 0.62f, 0.5f, 0.26f, SouthMiddle), (North, 10.2f, 2.35f, 0.4f, 0.4f, 0f), (North, 23.3f, 0.7f, 0.46f, 0.3f, 0f) })
        {
            var vent = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.Vent(b, w, h, true)), _kit.Mesh(b => VilleAlleyMeshes.Vent(b, w, h, false)), -1);
            var tone = new Vector3(0.2f, 0.2f, 0.18f) * (0.6f + ((x * 0.37f) % 0.7f));
            _kit.Add(vent, GroupAt(x), frame.Place(U(frame, x), y, front, Vector3.One, new Vector4(tone, 0f), new Vector4(tone, 0.85f), new Vector4(x, VilleMat.Trim, 0f, 0f)));
            Trace(frame, Soot, x, y + 0.5f, w * 0.55f, 0.6f, 0.8f);
            Trace(frame, Rust, x - (w * 0.45f), y - (h / 2f), 0.03f, 0.7f, 0.9f);
            Trace(frame, Rust, x + (w * 0.42f), y - (h / 2f), 0.025f, 0.45f, 0.8f);
        }

        // Coffrets : un grand gris au sud près de l'entrée, deux compteurs au nord.
        Cabinet(South, 9.62f, 0.95f, 0.56f, 0.78f, 0.24f, 0f, new(0.24f, 0.255f, 0.24f), 0.62f);
        Cabinet(North, 14.86f, 1.28f, 0.3f, 0.42f, 0.15f, NorthMiddle, new(0.27f, 0.26f, 0.22f), 0.8f);
        Cabinet(North, 15.22f, 1.22f, 0.28f, 0.5f, 0.17f, NorthMiddle, new(0.17f, 0.2f, 0.21f), 0.5f);
        Cabinet(South, 27.3f, 1.2f, 0.34f, 0.46f, 0.16f, 0f, new(0.1f, 0.13f, 0.15f), 0.85f);

        // Escalier de secours au-dessus de la porte de la réserve : son palier fait de l'ombre et goutte.
        var steps = _parts.FireEscape(4f, 3f);
        var iron = new Vector4(43f, VilleMat.Iron, 0f, 0f);
        foreach (var (k, y) in new[] { (0, 4.5f), (1, 7.5f), (2, 10.5f) })
        {
            _kit.Add(steps, _groups[2], North.Place(U(North, 25.4f), y, 0f, Vector3.One, new Vector4(0.05f, 0.075f, 0.065f, 0f), new Vector4(0.2f, 0.2f, 0.2f, 0.9f), iron with { X = 43f + k }));
        }

        foreach (var x in new[] { 23.8f, 25.4f, 27.0f })
        {
            Trace(North, Rust, x, 3.75f, 0.05f, 1.7f, 1f);
        }

        // Et les pattes des deux enseignes en drapeau (Signs).
        Trace(North, Rust, 16.1f, 3.6f, 0.05f, 1.4f, 1f);
        Trace(South, Rust, 22.4f, 3.03f, 0.04f, 0.5f, 0.9f);
        Trace(South, Rust, 22.4f, 4.33f, 0.04f, 1.2f, 0.9f);
    }

    private void Lamps()
    {
        var body = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.LampBody(b, true)), _kit.Mesh(b => VilleAlleyMeshes.LampBody(b, false)), -1);
        var glass = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.LampGlass(b, true)), _kit.Mesh(b => VilleAlleyMeshes.LampGlass(b, false)), -1);
        foreach (var lamp in VilleAlley.WallLamps)
        {
            var frame = lamp.Wall < Center ? South : North;
            var front = Front(frame, lamp.X);
            _kit.Add(body, GroupAt(lamp.X), frame.Place(U(frame, lamp.X), lamp.Y, front, Vector3.One, DarkIron, new Vector4(0f, 0f, 0f, 0.7f), new Vector4(lamp.X, VilleMat.Iron, 0f, 0f)));
            _kit.Add(glass, GroupAt(lamp.X), frame.Place(U(frame, lamp.X), lamp.Y, front, Vector3.One, new Vector4(lamp.Color * 15f, 0f), default, new Vector4(lamp.X, VilleMat.Emissive, VilleAlleyGlass.Lamp, 0f)));
            Trace(frame, Rust, lamp.X - 0.05f, lamp.Y - 0.12f, 0.035f, 0.9f, 0.9f);
            Trace(frame, Soot, lamp.X, lamp.Y + 0.6f, 0.16f, 0.5f, 0.5f);
        }
    }

    /// <summary>
    /// Les enseignes : le caisson de tôle, ses deux faces, ce qui les tient. Les traits des néons s'ajoutent à <paramref name="data"/>, à la place
    /// que la face donne au shader.
    /// </summary>
    public void Signs(List<Vector4> data)
    {
        foreach (var sign in VilleAlleySigns.All)
        {
            var strokes = VilleAlleySigns.Strokes(sign).ToArray();
            var group = GroupAt(sign.Center.X);
            var entrance = sign.Center.X < XStart + 1f;
            var plain = _kit.Mesh(b => VilleAlleyMeshes.SignCase(b, sign.Half, false));
            var box = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.SignCase(b, sign.Half, true)), plain, entrance ? plain : -1, casts: true);
            _kit.Add(box, group, VilleInstance.Place(sign.Center, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, DarkIron, new Vector4(0.05f, 0.052f, 0.055f, 0.75f), new Vector4(sign.Seed * 100f, VilleMat.Trim, 0f, 0f)));

            // Color : ce qu'un reflet lointain voit de la face, sa lumière moyenne ; puis la couleur du tube et son tirage. Trim : demi-largeur et
            // demi-hauteur de la face.
            var face = new Vector2(sign.Half.Z, sign.Half.Y) - new Vector2(VilleAlleyMeshes.SignLip);
            var length = strokes.Sum(s => (new Vector2(s.Z, s.W) - new Vector2(s.X, s.Y)).Length());
            var mean = VilleAlleySigns.Palette[sign.Color] * ((length * 0.032f * 11f / (4f * face.X * face.Y)) + 0.2f);
            var faces = _kit.Mesh(b => VilleAlleyMeshes.SignFaces(b, sign.Half));
            _kit.Add(_kit.Kind(faces, faces, entrance ? faces : -1), group, VilleInstance.Place(sign.Center, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
                new Vector4(mean, sign.Color + sign.Seed), new Vector4(face, 0f, 0f), new Vector4(sign.Seed, VilleMat.Emissive, data.Count + 1, strokes.Length)));
            data.AddRange(strokes);
        }

        // Le bandeau de l'entrée : deux équerres scellées, deux haubans.
        var iron = new Vector4(0.2f, 0.2f, 0.2f, 0.85f);
        World(8.3f, b =>
        {
            foreach (var (wall, side) in Sides)
            {
                Bracket(b, 8.3f, 3.6f, 0.03f, 0.025f, wall - (side * 0.05f), wall + (side * 0.14f));
                Bracket(b, 8.3f, 4.3f, 0.03f, 0.025f, wall - (side * 0.05f), wall + (side * 0.14f));
                b.Tube(new(8.3f, 4.34f, Center - (side * 0.95f)), new(8.42f, 5.5f, wall), 0.008f, 0.008f, 6, VilleMat.Iron);
            }
        }, DarkIron, iron, VilleMat.Iron, casts: true);

        // Les deux drapeaux : une potence au-dessus, une patte dessous, une jambe de force.
        World(16.1f, b =>
        {
            const float wall = ZMax - NorthMiddle;
            b.Box(new(16.085f, 3.745f, wall - 1.05f), new(16.115f, 3.775f, wall + 0.05f), VilleMat.Iron);
            b.Bar(new(16.1f, 4.2f, wall), new(16.1f, 3.77f, wall - 0.85f), 0.008f, VilleMat.Iron);
            b.Box(new(16.04f, 3.62f, wall - 0.012f), new(16.16f, 4.28f, wall + 0.02f), VilleMat.Iron);
            VilleAlleyMeshes.Run(b, 0.007f, 6, VilleMat.Plastic, new(16.1f, 3.3f, wall - 0.03f), new(16.09f, 3.2f, wall - 0.02f), new(16.02f, 3.12f, wall - 0.03f));
        }, new Vector4(0.02f, 0.02f, 0.022f, 0f), iron, VilleMat.Iron, casts: true);
        World(22.4f, b =>
        {
            const float wall = ZMin + SouthMiddle;
            Bracket(b, 22.4f, 3.05f, 0.015f, 0.015f, wall - 0.05f, wall + 0.12f);
            Bracket(b, 22.4f, 4.35f, 0.015f, 0.015f, wall - 0.05f, wall + 0.12f);
            b.Bar(new(22.4f, 5.05f, wall), new(22.4f, 4.56f, wall + 0.62f), 0.008f, VilleMat.Iron);
        }, DarkIron, iron, VilleMat.Iron, casts: true);
    }

    // Une patte de fer scellée dans le mur, de z0 à z1.
    private static void Bracket(VilleMeshBuilder b, float x, float y, float halfX, float halfY, float z0, float z1) =>
        b.Box(new Vector3(x - halfX, y - halfY, MathF.Min(z0, z1)), new Vector3(x + halfX, y + halfY, MathF.Max(z0, z1)), VilleMat.Iron);

    /// <summary>Avancée du mur à cet endroit (m).</summary>
    private static float Front(VilleFacadeFrame frame, float x) =>
        frame == South ? (x is > 15.3f and < 23.2f ? SouthMiddle : 0f) : frame == North && x is > 13.9f and < 22.4f ? NorthMiddle : 0f;

    // ---------------------------------------------------------------------------------------------------------------
    // Ce qui traîne au pied des murs. Jamais au milieu : la caméra passe de z = 119,4 à 121.
    // ---------------------------------------------------------------------------------------------------------------

    private void Clutters()
    {
        var bin = VilleAlley.Bin;
        var dumpster = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.Dumpster(b, true)), _kit.Mesh(b => VilleAlleyMeshes.Dumpster(b, false)), -1, casts: true);
        _kit.Add(dumpster, GroupAt(bin.X), VilleInstance.Place(bin, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector4(0.026f, 0.028f, 0.03f, 0f), new Vector4(0.095f, 0.22f, 0.155f, 0.8f), new Vector4(53f, VilleMat.Trim, 0f, 0f)));
        Clutter.Add((bin - new Vector3(VilleAlleyMeshes.DumpsterHalf.X, 0f, VilleAlleyMeshes.DumpsterHalf.Z), bin + new Vector3(VilleAlleyMeshes.DumpsterHalf.X, 1.3f, VilleAlleyMeshes.DumpsterHalf.Z)));

        // Casiers à bouteilles : une pile contre le mur nord, une autre près du bar, l'un d'eux de travers.
        var crate = _kit.Kind(_kit.Mesh(b => VillePropMeshes.Crate(b, true)), _kit.Mesh(b => VillePropMeshes.Crate(b, false)), -1, casts: true);
        (float X, float Y, float Z, float Turn, Vector3 Color)[] crates =
        [
            (10.35f, 0f, ZMax - 0.24f, 0.04f, new(0.2f, 0.035f, 0.025f)), (10.33f, 0.3f, ZMax - 0.25f, -0.05f, new(0.19f, 0.04f, 0.03f)), (10.37f, 0.6f, ZMax - 0.24f, 0.12f, new(0.03f, 0.06f, 0.14f)),
            (10.95f, 0f, ZMax - 0.27f, -0.3f, new(0.03f, 0.065f, 0.15f)), (30.55f, 0f, ZMin + 0.27f, 1.5f, new(0.17f, 0.12f, 0.03f)), (30.56f, 0.3f, ZMin + 0.27f, 1.62f, new(0.2f, 0.035f, 0.025f)),
            (18.3f, 0f, ZMax - 0.27f, 0.1f, new(0.035f, 0.08f, 0.05f)), (18.33f, 0.3f, ZMax - 0.26f, 0.02f, new(0.035f, 0.08f, 0.05f)),
        ];
        foreach (var c in crates)
        {
            var (sin, cos) = MathF.SinCos(c.Turn);
            _kit.Add(crate, GroupAt(c.X), VilleInstance.Place(new Vector3(c.X, c.Y, c.Z), new Vector3(cos, 0f, -sin), Vector3.UnitY, new Vector3(sin, 0f, cos), new Vector4(c.Color, 0f), default, new Vector4(c.X + (c.Y * 9f), VilleMat.Plastic, 0f, 0f)));
            if (c.Y == 0f)
            {
                Clutter.Add((new Vector3(c.X - 0.28f, 0f, MathF.Max(c.Z - 0.26f, ZMin)), new Vector3(c.X + 0.28f, 0.9f, MathF.Min(c.Z + 0.26f, ZMax))));
            }
        }

        // Fûts vides du bar, à droite de sa porte : de la vieille tôle peinte, écaillée et rouillée.
        var keg = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.Keg(b, true)), _kit.Mesh(b => VilleAlleyMeshes.Keg(b, false)), -1, casts: true);
        foreach (var (x, y, z) in new[] { (30.68f, 0f, ZMax - 0.28f), (30.26f, 0f, ZMax - 0.25f), (30.66f, 0.56f, ZMax - 0.3f), (30.7f, 0f, ZMax - 0.71f) })
        {
            _kit.Add(keg, _groups[2], VilleInstance.Place(new Vector3(x, y, z), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, DarkIron, new Vector4(0.2f, 0.21f, 0.215f, 0.8f), new Vector4(x * 11f, VilleMat.Trim, 0f, 0f)));
        }

        Clutter.Add((new Vector3(30.04f, 0f, ZMax - 0.92f), new Vector3(30.92f, 1.1f, ZMax - 0.05f)));

        // Une palette dressée contre le mur sud, une autre couchée sous elle.
        var pallet = _kit.Kind(_kit.Mesh(b => VilleAlleyMeshes.Pallet(b, true)), _kit.Mesh(b => VilleAlleyMeshes.Pallet(b, false)), -1, casts: true);
        _kit.Add(pallet, GroupAt(12.35f), South.Place(12.35f, 0f, 0.01f, Vector3.One, new Vector4(0.24f, 0.17f, 0.1f, 0f), new Vector4(0f, 0f, 0f, 0.8f), new Vector4(61f, VilleMat.Wood, 0f, 0f)));
        Clutter.Add((new Vector3(11.85f, 0f, ZMin), new Vector3(12.85f, 1.2f, ZMin + 0.42f)));
    }
}
