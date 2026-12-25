using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Dessin des fenêtres : chaque immeuble en choisit un, avec ses dimensions à lui.</summary>
internal enum VilleWindowStyle
{
    /// <summary>Guillotine : deux châssis superposés.</summary>
    Sash,

    /// <summary>Deux battants, hauts et étroits.</summary>
    French,

    /// <summary>Deux panneaux coulissants en aluminium.</summary>
    Sliding,

    /// <summary>Un seul verre, cadre fin.</summary>
    Picture,

    /// <summary>Battant surmonté d'une imposte.</summary>
    Transom,
}

/// <summary>Sorte de balcon.</summary>
internal enum VilleBalconyStyle
{
    Concrete,
    Rail,
    Panel,
}

/// <summary>
/// Le catalogue des pièces d'immeuble : chacune en maillage de près et de moyenne distance, fabriquée à la demande et une seule
/// fois par jeu de dimensions. Un repère de pièce de façade : x le long du mur, y vers le haut, z vers la rue.
/// </summary>
internal sealed class VilleBuildingParts
{
    private readonly VilleKitBatch _kit;
    private readonly bool _light;
    private readonly Dictionary<(VilleWindowStyle, int, int, int), int> _windows = [];
    private readonly Dictionary<(VilleBalconyStyle, int, int), int> _balconies = [];
    private readonly Dictionary<int, int> _balconets = [];
    private readonly Dictionary<(int, int, bool), int> _fireEscapes = [];

    public VilleBuildingParts(VilleKitBatch kit, bool light)
    {
        _kit = kit;
        _light = light;
        var box = kit.Mesh(b => b.Box(new Vector3(-0.5f), new Vector3(0.5f), VilleMat.Own));
        UnitBox = box;
        Facade = kit.Kind(box, box, -1, casts: true);
        Detail = kit.Kind(box, -1, -1);
        Proxy = kit.Kind(-1, -1, box);
        Far = kit.Kind(box, box, box);

        var quad = kit.Mesh(b => b.Quad(new(-0.5f, -0.5f, 0f), new(0.5f, -0.5f, 0f), new(0.5f, 0.5f, 0f), new(-0.5f, 0.5f, 0f), Vector3.UnitZ, VilleMat.Own, default, Vector2.One));
        Panel = kit.Kind(quad, quad, -1);
        Plate = kit.Kind(quad, quad, quad);

        var pipe = kit.Mesh(b => b.Tube(Vector3.Zero, Vector3.UnitY, 0.5f, 0.5f, 8, VilleMat.Own, caps: true));
        var pipeMid = kit.Mesh(b => b.Tube(Vector3.Zero, Vector3.UnitY, 0.5f, 0.5f, 4, VilleMat.Own));
        Pipe = kit.Kind(pipe, pipeMid, -1, casts: true);
        ThinPipe = kit.Kind(pipe, -1, -1);
        Collar = kit.Kind(kit.Mesh(b => VilleAlleyMeshes.Collar(b, PipeRadius, PipeWall)), -1, -1);
        PipeFoot = kit.Kind(kit.Mesh(b => VilleAlleyMeshes.PipeFoot(b, PipeRadius, PipeFootHeight, true)), kit.Mesh(b => VilleAlleyMeshes.PipeFoot(b, PipeRadius, PipeFootHeight, false)), -1, casts: true);

        AirUnit = kit.Kind(kit.Mesh(AirUnitNear), kit.Mesh(AirUnitMid), -1, casts: true);
        Awning = kit.Kind(kit.Mesh(b => AwningMesh(b, true)), kit.Mesh(b => AwningMesh(b, false)), -1);
        Cornice = kit.Kind(kit.Mesh(b => CorniceMesh(b, true)), kit.Mesh(b => CorniceMesh(b, false)), -1, casts: true);
        Door = kit.Kind(kit.Mesh(b => DoorMesh(b, true)), kit.Mesh(b => DoorMesh(b, false)), -1);
        Ladder = kit.Kind(kit.Mesh(LadderNear), kit.Mesh(b =>
        {
            b.Box(new(-0.24f, 0f, 0f), new(-0.21f, 1f, 0.03f), VilleMat.Iron);
            b.Box(new(0.21f, 0f, 0f), new(0.24f, 1f, 0.03f), VilleMat.Iron);
        }), -1);
        Mansard = kit.Kind(kit.Mesh(MansardMesh), kit.Mesh(MansardMesh), kit.Mesh(MansardMesh), casts: true);
        Dormer = kit.Kind(kit.Mesh(b => DormerMesh(b, true)), kit.Mesh(b => DormerMesh(b, false)), -1);
        WaterTank = kit.Kind(kit.Mesh(b => WaterTankMesh(b, 14)), kit.Mesh(b => WaterTankMesh(b, 7)), -1, casts: true);
        Vent = kit.Kind(kit.Mesh(b => VentMesh(b, 10)), kit.Mesh(b => VentMesh(b, 5)), -1);
        Chimney = kit.Kind(kit.Mesh(b => ChimneyMesh(b, true)), kit.Mesh(b => ChimneyMesh(b, false)), -1);
        Antenna = kit.Kind(kit.Mesh(AntennaMesh), -1, -1);
        Dish = kit.Kind(kit.Mesh(DishMesh), -1, -1);
        Billboard = kit.Kind(kit.Mesh(b => BillboardMesh(b, true)), kit.Mesh(b => BillboardMesh(b, false)), -1, casts: true);
        Pot = kit.Kind(kit.Mesh(PotMesh), -1, -1);
    }

    /// <summary>Maillage d'une boîte d'un mètre, de la matière de son instance : le volume des immeubles en fait sa propre sorte.</summary>
    public int UnitBox { get; }

    /// <summary>Piles et allèges : le relief de la façade, jusqu'à moyenne distance.</summary>
    public int Facade { get; }

    /// <summary>Petite modénature, de près seulement.</summary>
    public int Detail { get; }

    /// <summary>Façade réduite à une boîte peinte par le shader, de loin seulement.</summary>
    public int Proxy { get; }

    /// <summary>Immeuble du fond de ville.</summary>
    public int Far { get; }

    /// <summary>Surface plane d'un mètre sur un mètre : vitrine, rideau métallique, volet.</summary>
    public int Panel { get; }

    /// <summary>La même, gardée à toutes les distances : un mur peint par le shader (flanc d'un immeuble d'angle).</summary>
    public int Plate { get; }

    public int Pipe { get; }

    public int ThinPipe { get; }

    /// <summary>Collier d'une descente d'eau, et son dauphin de fonte : posés par <see cref="Downpipe"/>.</summary>
    public int Collar { get; }

    public int PipeFoot { get; }

    public int AirUnit { get; }

    public int Awning { get; }

    public int Cornice { get; }

    public int Door { get; }

    public int Ladder { get; }

    public int Mansard { get; }

    public int Dormer { get; }

    public int WaterTank { get; }

    public int Vent { get; }

    public int Chimney { get; }

    public int Antenna { get; }

    public int Dish { get; }

    public int Billboard { get; }

    public int Pot { get; }

    /// <summary>Fenêtre aux dimensions demandées, arrondies au décimètre : ni cadre étiré, ni deux immeubles au même dessin.</summary>
    /// <param name="style">Dessin.</param>
    /// <param name="width">Largeur de la baie.</param>
    /// <param name="height">Hauteur de la baie.</param>
    /// <param name="reveal">Distance entre le verre et le plan du mur.</param>
    public int Window(VilleWindowStyle style, float width, float height, float reveal)
    {
        var key = (style, (int)MathF.Round(width * 10f), (int)MathF.Round(height * 10f), (int)MathF.Round(reveal * 25f));
        if (_windows.TryGetValue(key, out var kind))
        {
            return kind;
        }

        var w = key.Item2 / 10f;
        var h = key.Item3 / 10f;
        var r = key.Item4 / 25f;
        var mid = _kit.Mesh(b => WindowMesh(b, style, w, h, r, false));
        kind = _kit.Kind(_light ? mid : _kit.Mesh(b => WindowMesh(b, style, w, h, r, true)), mid, -1);
        _windows[key] = kind;
        return kind;
    }

    /// <summary>Rayon d'une descente d'eau et distance de son axe au mur (m).</summary>
    public const float PipeRadius = 0.05f;

    public const float PipeWall = 0.09f;

    /// <summary>Hauteur du premier collier et écart des suivants (m) : ceux de WallCollarFirst et WallCollarStep, d'où part leur rouille.</summary>
    public const float CollarFirst = 0.9f;

    public const float CollarStep = 2.1f;

    private const float PipeFootHeight = 0.74f;

    /// <summary>
    /// Une descente d'eau : son dauphin de fonte si elle va jusqu'au sol (<paramref name="foot"/>), le tuyau, un collier tous les deux mètres.
    /// Personne ne l'a posée d'aplomb : <paramref name="lean"/> est l'écart de son sommet (m).
    /// </summary>
    public void Downpipe(int group, VilleFacadeFrame frame, float u, float from, float top, float lean, bool foot, Vector4 color, Vector4 trim, Vector4 parameters)
    {
        float At(float y) => u + (lean * (((y - from) / (top - from)) - 0.5f));
        var start = from;
        if (foot)
        {
            _kit.Add(PipeFoot, group, frame.Place(At(from), from, PipeWall, Vector3.One, color, trim, parameters));
            start = from + PipeFootHeight - 0.02f;
        }

        var up = (Vector3.UnitY * (top - start)) + (frame.Along * (At(top) - At(start)));
        _kit.Add(Pipe, group, VilleInstance.Place(frame.At(At(start), start, PipeWall), frame.Along * (2f * PipeRadius), up, frame.Out * (2f * PipeRadius), color, trim, parameters));
        for (var y = CollarFirst; y < top - 0.2f; y += CollarStep)
        {
            if (y > start + 0.1f)
            {
                _kit.Add(Collar, group, frame.Place(At(y), y, PipeWall, Vector3.One, color, trim, parameters));
            }
        }
    }

    /// <summary>Largeur réelle d'une baie telle que <see cref="Window"/> la dessine.</summary>
    public static float SnapWindow(float size) => MathF.Round(size * 10f) / 10f;

    /// <summary>Balcon saillant. Origine : milieu du bord contre le mur, au niveau du dessus de la dalle.</summary>
    public int Balcony(VilleBalconyStyle style, float width, float depth)
    {
        var key = (style, (int)MathF.Round(width * 5f), (int)MathF.Round(depth * 5f));
        if (_balconies.TryGetValue(key, out var kind))
        {
            return kind;
        }

        var w = key.Item2 / 5f;
        var d = key.Item3 / 5f;
        kind = _kit.Kind(_kit.Mesh(b => BalconyMesh(b, style, w, d, true)), _kit.Mesh(b => BalconyMesh(b, style, w, d, false)), -1, casts: true);
        _balconies[key] = kind;
        return kind;
    }

    /// <summary>Garde-corps de fer forgé d'une porte-fenêtre, large de la baie.</summary>
    public int Balconet(float width)
    {
        var key = (int)MathF.Round(width * 5f);
        if (_balconets.TryGetValue(key, out var kind))
        {
            return kind;
        }

        var w = key / 5f;
        kind = _kit.Kind(_kit.Mesh(b => BalconetMesh(b, w, true)), _kit.Mesh(b => BalconetMesh(b, w, false)), -1);
        _balconets[key] = kind;
        return kind;
    }

    /// <summary>Un niveau d'escalier de secours : palier et, sauf au dernier, volée jusqu'au palier du dessus.</summary>
    public int FireEscape(float width, float floorHeight, bool stair = true)
    {
        var key = ((int)MathF.Round(width * 5f), (int)MathF.Round(floorHeight * 10f), stair);
        if (_fireEscapes.TryGetValue(key, out var kind))
        {
            return kind;
        }

        var w = key.Item1 / 5f;
        var h = key.Item2 / 10f;
        kind = _kit.Kind(_kit.Mesh(b => FireEscapeMesh(b, w, h, true, stair)), _kit.Mesh(b => FireEscapeMesh(b, w, h, false, stair)), -1, casts: true);
        _fireEscapes[key] = kind;
        return kind;
    }

    // Origine au centre de la baie, sur le plan du verre. Le verre porte des coordonnées en mètres depuis son coin : le shader en
    // déduit la demi-taille de la baie sans rien demander à l'instance.
    private static void WindowMesh(VilleMeshBuilder b, VilleWindowStyle style, float w, float h, float reveal, bool near)
    {
        var hw = w / 2f;
        var hh = h / 2f;
        b.Quad(new(-hw, -hh, 0f), new(hw, -hh, 0f), new(hw, hh, 0f), new(-hw, hh, 0f), Vector3.UnitZ, VilleMat.Glass, default, new(w, h));

        const float frame = 0.055f;
        const float rail = 0.035f;
        var outer = near ? 0.05f : 0.03f;
        var omit = near ? BoxOmit.None : BoxOmit.Back | BoxOmit.Bottom;
        void Member(float x0, float y0, float x1, float y1, float depth) =>
            b.Box(new(x0, y0, -0.01f), new(x1, y1, depth), VilleMat.Trim, omit);

        Member(-hw, -hh, hw, -hh + frame, outer);
        Member(-hw, hh - frame, hw, hh, outer);
        Member(-hw, -hh + frame, -hw + frame, hh - frame, outer);
        Member(hw - frame, -hh + frame, hw, hh - frame, outer);

        switch (style)
        {
            case VilleWindowStyle.Sash:
                Member(-hw + frame, -rail, hw - frame, rail, outer + 0.015f);
                if (near)
                {
                    // Châssis du haut, légèrement en avant, et croisillon pour un bâti ancien.
                    Member(-hw + frame, hh - frame - rail, hw - frame, hh - frame, outer * 0.6f);
                    Member(-0.012f, 0f, 0.012f, hh - frame, 0.02f);
                    Member(-hw + frame, -hh + frame, hw - frame, -hh + frame + rail, outer * 0.6f);
                    Member(-hw + frame, -rail, -hw + frame + rail, hh * 0.1f, 0.02f);
                }

                break;
            case VilleWindowStyle.French:
                Member(-0.03f, -hh + frame, 0.03f, hh - frame, outer + 0.01f);
                if (near)
                {
                    foreach (var f in new[] { -0.33f, 0.33f })
                    {
                        Member(-hw + frame, (hh * f) - 0.012f, -0.03f, (hh * f) + 0.012f, 0.02f);
                        Member(0.03f, (hh * f) - 0.012f, hw - frame, (hh * f) + 0.012f, 0.02f);
                    }

                    // Crémone : la tige de la fermeture, sur un battant.
                    b.Box(new(0.05f, -hh + frame, 0.01f), new(0.066f, hh - frame, 0.045f), VilleMat.Iron);
                }

                break;
            case VilleWindowStyle.Sliding:
                Member(-0.035f, -hh + frame, 0.035f, hh - frame, outer + 0.02f);
                if (near)
                {
                    b.Box(new(-hw + frame, -hh + frame, 0.0f), new(hw - frame, -hh + frame + 0.03f, 0.03f), VilleMat.Galvanized, BoxOmit.Back);
                    b.Box(new(-hw + frame, hh - frame - 0.03f, 0.0f), new(hw - frame, hh - frame, 0.03f), VilleMat.Galvanized, BoxOmit.Back);
                    b.Box(new(0.05f, -0.1f, 0.03f), new(0.07f, 0.1f, 0.05f), VilleMat.Iron);
                }

                break;
            case VilleWindowStyle.Transom:
                {
                    var y = hh - MathF.Min(0.5f, h * 0.28f);
                    Member(-hw + frame, y - rail, hw - frame, y + rail, outer + 0.015f);
                    Member(-0.025f, -hh + frame, 0.025f, y - rail, outer);
                    break;
                }
        }

        // Appui, débordant du mur : c'est lui qui prend la pluie et marque l'ombre.
        var sill = reveal + (near ? 0.055f : 0.03f);
        var overhang = near ? 0.05f : 0.03f;
        b.Box(new(-hw - overhang, -hh - 0.07f, -0.02f), new(hw + overhang, -hh, sill), VilleMat.Own, near ? BoxOmit.Back : BoxOmit.Back | BoxOmit.Sides);
    }

    private static void BalconyMesh(VilleMeshBuilder b, VilleBalconyStyle style, float w, float d, bool near)
    {
        var hw = w / 2f;
        b.Box(new(-hw, -0.16f, -0.05f), new(hw, 0f, d), VilleMat.Concrete);
        if (near)
        {
            // Goutte d'eau sous la dalle et léger nez : ça se voit d'en bas.
            b.Box(new(-hw + 0.02f, -0.19f, d - 0.05f), new(hw - 0.02f, -0.16f, d - 0.02f), VilleMat.Concrete, BoxOmit.Top);
        }

        const float height = 1.05f;
        switch (style)
        {
            case VilleBalconyStyle.Concrete:
                b.Box(new(-hw, 0f, d - 0.11f), new(hw, height, d), VilleMat.Own, BoxOmit.Bottom);
                b.Box(new(-hw, 0f, 0f), new(-hw + 0.11f, height, d - 0.11f), VilleMat.Own, BoxOmit.Bottom | BoxOmit.Back);
                b.Box(new(hw - 0.11f, 0f, 0f), new(hw, height, d - 0.11f), VilleMat.Own, BoxOmit.Bottom | BoxOmit.Back);
                if (near)
                {
                    b.Box(new(-hw - 0.02f, height, d - 0.13f), new(hw + 0.02f, height + 0.04f, d + 0.02f), VilleMat.Iron);
                }

                break;
            case VilleBalconyStyle.Panel:
                b.Box(new(-hw + 0.02f, 0.08f, d - 0.05f), new(hw - 0.02f, height - 0.06f, d - 0.03f), VilleMat.Galvanized);
                b.Box(new(-hw + 0.02f, 0.08f, 0f), new(-hw + 0.04f, height - 0.06f, d - 0.05f), VilleMat.Galvanized);
                b.Box(new(hw - 0.04f, 0.08f, 0f), new(hw - 0.02f, height - 0.06f, d - 0.05f), VilleMat.Galvanized);
                RailFrame(b, hw, d, height, near);
                break;
            default:
                RailFrame(b, hw, d, height, near);
                var spacing = near ? 0.11f : 0.55f;
                var count = (int)(w / spacing);
                for (var k = 0; k <= count; k++)
                {
                    var x = -hw + 0.03f + ((w - 0.06f) * k / count);
                    b.Box(new(x - 0.008f, 0.06f, d - 0.05f), new(x + 0.008f, height - 0.02f, d - 0.034f), VilleMat.Iron, BoxOmit.Top | BoxOmit.Bottom);
                }

                var sideCount = (int)(d / spacing);
                for (var k = 1; k < sideCount; k++)
                {
                    var z = d * k / sideCount;
                    b.Box(new(-hw + 0.02f, 0.06f, z - 0.008f), new(-hw + 0.036f, height - 0.02f, z + 0.008f), VilleMat.Iron, BoxOmit.Top | BoxOmit.Bottom);
                    b.Box(new(hw - 0.036f, 0.06f, z - 0.008f), new(hw - 0.02f, height - 0.02f, z + 0.008f), VilleMat.Iron, BoxOmit.Top | BoxOmit.Bottom);
                }

                break;
        }
    }

    private static void RailFrame(VilleMeshBuilder b, float hw, float d, float height, bool near)
    {
        var t = near ? 0.025f : 0.03f;
        b.Box(new(-hw, height - 0.03f, d - 0.06f), new(hw, height + 0.01f, d - 0.02f), VilleMat.Iron);
        b.Box(new(-hw, height - 0.03f, 0f), new(-hw + 0.04f, height + 0.01f, d - 0.06f), VilleMat.Iron);
        b.Box(new(hw - 0.04f, height - 0.03f, 0f), new(hw, height + 0.01f, d - 0.06f), VilleMat.Iron);
        b.Box(new(-hw, 0.03f, d - 0.055f), new(hw, 0.03f + t, d - 0.03f), VilleMat.Iron);
        foreach (var x in new[] { -hw + 0.02f, hw - 0.02f })
        {
            b.Box(new(x - 0.02f, 0f, d - 0.06f), new(x + 0.02f, height, d - 0.02f), VilleMat.Iron);
        }
    }

    private static void BalconetMesh(VilleMeshBuilder b, float w, bool near)
    {
        var hw = (w / 2f) + 0.05f;
        const float front = 0.13f;
        const float height = 1f;
        b.Box(new(-hw, height - 0.035f, front - 0.02f), new(hw, height, front + 0.02f), VilleMat.Iron);
        b.Box(new(-hw, 0.02f, front - 0.015f), new(hw, 0.05f, front + 0.015f), VilleMat.Iron);
        b.Box(new(-hw, 0.22f, front - 0.012f), new(hw, 0.24f, front + 0.012f), VilleMat.Iron, BoxOmit.Back);
        b.Box(new(-hw - 0.02f, 0f, -0.02f), new(-hw + 0.02f, height, front), VilleMat.Iron, BoxOmit.Back);
        b.Box(new(hw - 0.02f, 0f, -0.02f), new(hw + 0.02f, height, front), VilleMat.Iron, BoxOmit.Back);
        var count = near ? (int)(w / 0.11f) : (int)(w / 0.35f);
        for (var k = 1; k < count; k++)
        {
            var x = -hw + (2f * hw * k / count);
            b.Box(new(x - 0.006f, 0.05f, front - 0.006f), new(x + 0.006f, height - 0.035f, front + 0.006f), VilleMat.Iron, BoxOmit.Top | BoxOmit.Bottom | BoxOmit.Back);
        }

        if (near)
        {
            // Frise d'anneaux entre les deux lisses, le motif des garde-corps de la fin du xixe siècle.
            var rings = (int)(w / 0.22f);
            for (var k = 0; k < rings; k++)
            {
                var x = -hw + 0.11f + (((2f * hw) - 0.22f) * k / Math.Max(1, rings - 1));
                b.Ring(new(x, 0.135f, front + 0.008f), Vector3.UnitZ, 0.08f, 0.009f, 10, VilleMat.Iron);
                b.Ring(new(x, 0.77f, front + 0.008f), Vector3.UnitZ, 0.075f, 0.009f, 10, VilleMat.Iron);
            }
        }
    }

    private static void FireEscapeMesh(VilleMeshBuilder b, float w, float h, bool near, bool stair)
    {
        var hw = w / 2f;
        const float depth = 0.95f;
        if (near)
        {
            // Plancher ajouré, vu d'en bas : un cadre et des lames.
            b.Box(new(-hw, -0.06f, 0f), new(hw, 0f, 0.04f), VilleMat.Iron, BoxOmit.Back);
            b.Box(new(-hw, -0.06f, depth - 0.04f), new(hw, 0f, depth), VilleMat.Iron);
            b.Box(new(-hw, -0.06f, 0f), new(-hw + 0.04f, 0f, depth), VilleMat.Iron);
            b.Box(new(hw - 0.04f, -0.06f, 0f), new(hw, 0f, depth), VilleMat.Iron);
            for (var z = 0.08f; z < depth - 0.04f; z += 0.075f)
            {
                b.Box(new(-hw, -0.02f, z), new(hw, 0f, z + 0.03f), VilleMat.Iron, BoxOmit.Sides);
            }

            // Consoles sous le palier.
            foreach (var f in new[] { -0.8f, 0f, 0.8f })
            {
                var x = hw * f;
                b.Bar(new(x, -0.05f, depth - 0.1f), new(x, -0.75f, 0f), 0.02f, VilleMat.Iron);
                b.Box(new(x - 0.02f, -0.1f, 0f), new(x + 0.02f, -0.05f, depth - 0.04f), VilleMat.Iron, BoxOmit.Back);
            }
        }
        else
        {
            b.Box(new(-hw, -0.05f, 0f), new(hw, 0f, depth), VilleMat.Iron, BoxOmit.Back);
        }

        // Garde-corps.
        const float rail = 1.02f;
        b.Box(new(-hw, rail - 0.03f, depth - 0.03f), new(hw, rail, depth), VilleMat.Iron);
        b.Box(new(-hw, rail - 0.03f, 0f), new(-hw + 0.03f, rail, depth), VilleMat.Iron, BoxOmit.Back);
        b.Box(new(hw - 0.03f, rail - 0.03f, 0f), new(hw, rail, depth), VilleMat.Iron, BoxOmit.Back);
        var posts = Math.Max(2, (int)(w / (near ? 0.75f : 1.8f)));
        for (var k = 0; k <= posts; k++)
        {
            var x = -hw + 0.015f + ((w - 0.03f) * k / posts);
            b.Box(new(x - 0.012f, 0f, depth - 0.028f), new(x + 0.012f, rail, depth - 0.004f), VilleMat.Iron, BoxOmit.Top | BoxOmit.Bottom);
        }

        if (near)
        {
            b.Box(new(-hw, 0.5f, depth - 0.022f), new(hw, 0.525f, depth - 0.006f), VilleMat.Iron);
            b.Box(new(-hw, 0.12f, depth - 0.022f), new(hw, 0.135f, depth - 0.006f), VilleMat.Iron);
        }

        if (!stair)
        {
            return;
        }

        // Volée, le long de la façade, du palier à celui du dessus.
        var start = new Vector3(-hw + 0.35f, 0f, 0f);
        var end = new Vector3(hw - 0.35f, h - 0.04f, 0f);
        foreach (var z in new[] { 0.14f, 0.72f })
        {
            b.Bar(start with { Z = z }, end with { Z = z }, near ? 0.03f : 0.035f, VilleMat.Iron);
            b.Bar(start with { Y = rail - 0.1f, Z = z }, end with { Y = end.Y + rail - 0.1f, Z = z }, 0.013f, VilleMat.Iron);
        }

        var steps = (int)(h / 0.2f);
        if (near)
        {
            for (var k = 1; k < steps; k++)
            {
                var f = k / (float)steps;
                var p = Vector3.Lerp(start, end, f);
                b.Box(new(p.X - 0.08f, p.Y - 0.015f, 0.14f), new(p.X + 0.08f, p.Y + 0.01f, 0.72f), VilleMat.Iron);
                if (k % 3 == 0)
                {
                    b.Box(new(p.X - 0.008f, p.Y, 0.712f), new(p.X + 0.008f, p.Y + rail - 0.1f, 0.728f), VilleMat.Iron, BoxOmit.Top | BoxOmit.Bottom);
                }
            }
        }
        else
        {
            // Le dessous de chaque marche suffit : la caméra passe toujours plus bas. Une rampe pleine cacherait le mur entre les marches.
            for (var k = 1; k < steps; k++)
            {
                var p = Vector3.Lerp(start, end, k / (float)steps);
                var (x0, x1, y) = (p.X - 0.08f, p.X + 0.08f, p.Y - 0.015f);
                b.Quad(new(x0, y, 0.14f), new(x1, y, 0.14f), new(x1, y, 0.72f), new(x0, y, 0.72f), -Vector3.UnitY, VilleMat.Iron);
            }
        }
    }

    private static void LadderNear(VilleMeshBuilder b)
    {
        b.Box(new(-0.24f, 0f, 0f), new(-0.21f, 1f, 0.03f), VilleMat.Iron);
        b.Box(new(0.21f, 0f, 0f), new(0.24f, 1f, 0.03f), VilleMat.Iron);
        for (var y = 0.06f; y < 1f; y += 0.1f)
        {
            b.Box(new(-0.21f, y, 0.008f), new(0.21f, y + 0.012f, 0.022f), VilleMat.Iron, BoxOmit.Sides);
        }
    }

    // Groupe extérieur de climatisation, 0,82 x 0,58 x 0,3 m. Origine : milieu du bas, contre le mur.
    private static void AirUnitNear(VilleMeshBuilder b)
    {
        const float hw = 0.41f;
        const float h = 0.58f;
        const float d = 0.3f;
        b.Box(new(-hw, 0f, 0f), new(hw, h, d), VilleMat.Trim, BoxOmit.Back | BoxOmit.Front);

        // Façade avant : un panneau avec l'ouverture du ventilateur, à droite le coffret.
        var c = new Vector3(-0.085f, h / 2f, d);
        const float r = 0.235f;

        // Le fond noir déborde de l'ouverture : de biais, on voyait la fenêtre allumée par la fente.
        b.Disc(c + new Vector3(0f, 0f, -0.012f), Vector3.UnitZ, r + 0.04f, 18, VilleMat.Void);
        b.Ring(c, Vector3.UnitZ, r + 0.012f, 0.012f, 18, VilleMat.Trim);
        b.Ring(c, Vector3.UnitZ, r * 0.66f, 0.004f, 14, VilleMat.Galvanized);
        b.Ring(c, Vector3.UnitZ, r * 0.34f, 0.004f, 10, VilleMat.Galvanized);
        b.Box(c + new Vector3(-r, -0.003f, -0.006f), c + new Vector3(r, 0.003f, 0.001f), VilleMat.Galvanized, BoxOmit.Back);
        b.Box(c + new Vector3(-0.003f, -r, -0.006f), c + new Vector3(0.003f, r, 0.001f), VilleMat.Galvanized, BoxOmit.Back);
        b.Disc(c + new Vector3(0f, 0f, 0.002f), Vector3.UnitZ, 0.05f, 8, VilleMat.Trim);

        // Tôle autour de l'ouverture, en bandes.
        b.Quad(new(-hw, 0f, d), new(hw, 0f, d), new(hw, c.Y - r - 0.024f, d), new(-hw, c.Y - r - 0.024f, d), Vector3.UnitZ, VilleMat.Trim);
        b.Quad(new(-hw, c.Y + r + 0.024f, d), new(hw, c.Y + r + 0.024f, d), new(hw, h, d), new(-hw, h, d), Vector3.UnitZ, VilleMat.Trim);
        b.Quad(new(c.X + r + 0.024f, c.Y - r - 0.024f, d), new(hw, c.Y - r - 0.024f, d), new(hw, c.Y + r + 0.024f, d), new(c.X + r + 0.024f, c.Y + r + 0.024f, d), Vector3.UnitZ, VilleMat.Trim);
        b.Quad(new(-hw, c.Y - r - 0.024f, d), new(c.X - r - 0.024f, c.Y - r - 0.024f, d), new(c.X - r - 0.024f, c.Y + r + 0.024f, d), new(-hw, c.Y + r + 0.024f, d), Vector3.UnitZ, VilleMat.Trim);

        // Les quatre coins, de l'angle au bord rond de l'ouverture : plus petits, on voyait la fenêtre à travers la tôle.
        const int arcs = 20;
        for (var k = 0; k < arcs; k++)
        {
            var (s0, c0) = MathF.SinCos(MathF.Tau * k / arcs);
            var (s1, c1) = MathF.SinCos(MathF.Tau * (k + 1) / arcs);
            var corner = c + new Vector3(MathF.Sign(c0 + c1) * (r + 0.024f), MathF.Sign(s0 + s1) * (r + 0.024f), 0f);
            b.Triangle(corner, c + (new Vector3(c0, s0, 0f) * (r + 0.024f)), c + (new Vector3(c1, s1, 0f) * (r + 0.024f)), Vector3.UnitZ, VilleMat.Trim);
        }

        // Pieds et cornière du support.
        b.Box(new(-hw + 0.05f, -0.03f, 0.04f), new(-hw + 0.1f, 0f, d - 0.02f), VilleMat.Iron);
        b.Box(new(hw - 0.1f, -0.03f, 0.04f), new(hw - 0.05f, 0f, d - 0.02f), VilleMat.Iron);
        b.Bar(new(-hw + 0.075f, -0.03f, d - 0.02f), new(-hw + 0.075f, -0.3f, 0f), 0.012f, VilleMat.Iron);
        b.Bar(new(hw - 0.075f, -0.03f, d - 0.02f), new(hw - 0.075f, -0.3f, 0f), 0.012f, VilleMat.Iron);

        // Tuyaux de cuivre gainés, sur le côté.
        b.Tube(new(hw + 0.015f, 0.12f, 0.08f), new(hw + 0.015f, 0.12f, 0f), 0.011f, 0.011f, 5, VilleMat.Galvanized);
        b.Tube(new(hw + 0.015f, 0.2f, 0.08f), new(hw + 0.015f, 0.2f, 0f), 0.009f, 0.009f, 5, VilleMat.Galvanized);
    }

    // Vu de cinquante mètres et plus : à deux millimètres de la caisse, le noir du ventilateur et sa tôle passaient l'un devant l'autre.
    private static void AirUnitMid(VilleMeshBuilder b)
    {
        const float hole = 0.33f;
        b.Box(new(-0.41f, 0f, 0f), new(0.41f, 0.58f, 0.3f), VilleMat.Trim, BoxOmit.Back);
        b.Quad(new(-0.32f, 0.06f, hole), new(0.15f, 0.06f, hole), new(0.15f, 0.52f, hole), new(-0.32f, 0.52f, hole), Vector3.UnitZ, VilleMat.Void);
    }

    // Store sur bras : largeur 1, descente 1, avancée 1 ; l'instance règle tout. Coordonnées x de 0 à 1 le long du store, y du mur au lambrequin
    // (et 1,5 de plus dessous). De près, la toile pend entre ses trois bras et le lambrequin ondule : une toile n'est jamais une planche.
    private static void AwningMesh(VilleMeshBuilder b, bool near)
    {
        var across = near ? 18 : 1;
        var down = near ? 5 : 1;
        Vector3 Cloth(float u, float v)
        {
            var between = MathF.Abs(MathF.Sin(MathF.PI * (u - 0.04f) / 0.46f));
            var sag = near ? (0.035f + (0.075f * between)) * MathF.Sin(MathF.PI * v) : 0f;
            return new(u - 0.5f, -v - sag, v);
        }

        Vector3 Hem(float u, float t)
        {
            var wave = near ? t * ((0.016f * MathF.Sin(u * 41f)) + (0.01f * MathF.Sin((u * 97f) + 1f))) : 0f;
            var end = near ? -1.25f - (0.02f * MathF.Sin((u * 23f) + 2f)) : -1.26f;
            return new(u - 0.5f, -1f + ((end + 1f) * t), 1f + wave);
        }

        void Patch(Vector3 p, Vector3 q, Vector3 r, Vector3 s, Vector2 uv, Vector2 size, bool under)
        {
            var n = Vector3.Normalize(Vector3.Cross(q - p, s - p));
            n = Vector3.Dot(n, new Vector3(0f, 0.3f, 1f)) < 0f ? -n : n;
            b.Quad(p, q, r, s, n, VilleMat.Awning, uv, uv + size);
            if (under)
            {
                b.Quad(p, q, r, s, -n, VilleMat.Awning, uv + new Vector2(0f, 1.5f), uv + size + new Vector2(0f, 1.5f));
            }
        }

        for (var i = 0; i < across; i++)
        {
            var u0 = (float)i / across;
            var u1 = (i + 1f) / across;
            for (var j = 0; j < down; j++)
            {
                var v0 = (float)j / down;
                var v1 = (j + 1f) / down;
                Patch(Cloth(u0, v0), Cloth(u1, v0), Cloth(u1, v1), Cloth(u0, v1), new(u0, v0), new(u1 - u0, v1 - v0), true);
            }

            Patch(Hem(u0, 0f), Hem(u1, 0f), Hem(u1, 1f), Hem(u0, 1f), new(u0, 1f), new(u1 - u0, 0.25f), true);
        }

        if (near)
        {
            // Bras et tringle : fins en largeur (l'instance les étire jusqu'à onze mètres) et sous la toile, qui ne les laisse pas passer.
            b.Box(new(-0.5f, -0.06f, -0.04f), new(0.5f, 0.09f, 0.1f), VilleMat.Galvanized, BoxOmit.Back);
            foreach (var x in new[] { -0.46f, 0f, 0.46f })
            {
                Arm(b, x, new(-0.14f, 0f), new(-1.1f, 0.95f), 0.0016f, 0.02f);
            }

            b.Box(new(-0.5f, -1.12f, 0.93f), new(0.5f, -1.07f, 0.965f), VilleMat.Iron);
        }
    }

    // Bras plat de from à to (y, z), large de 2 × hx et épais de 2 × t.
    private static void Arm(VilleMeshBuilder b, float x, Vector2 from, Vector2 to, float hx, float t)
    {
        var d = Vector2.Normalize(to - from);
        var m = new Vector2(d.Y, -d.X) * t;
        Vector3 At(float side, Vector2 p) => new(x + (side * hx), p.X, p.Y);
        var up = Vector3.Normalize(new Vector3(0f, m.X, m.Y));
        b.Quad(At(-1f, from + m), At(1f, from + m), At(1f, to + m), At(-1f, to + m), up, VilleMat.Iron);
        b.Quad(At(-1f, from - m), At(1f, from - m), At(1f, to - m), At(-1f, to - m), -up, VilleMat.Iron);
        b.Quad(At(-1f, from - m), At(-1f, from + m), At(-1f, to + m), At(-1f, to - m), -Vector3.UnitX, VilleMat.Iron);
        b.Quad(At(1f, from - m), At(1f, from + m), At(1f, to + m), At(1f, to - m), Vector3.UnitX, VilleMat.Iron);
    }

    // Corniche, un tronçon de 3 mètres : moulure en gradins et consoles.
    private static void CorniceMesh(VilleMeshBuilder b, bool near)
    {
        const float hw = 1.5f;
        b.Box(new(-hw, -0.1f, -0.02f), new(hw, 0f, 0.56f), VilleMat.Own, BoxOmit.Back | BoxOmit.Sides);
        b.Box(new(-hw, -0.22f, -0.02f), new(hw, -0.1f, 0.38f), VilleMat.Own, BoxOmit.Back | BoxOmit.Sides);
        b.Box(new(-hw, -0.55f, -0.02f), new(hw, -0.42f, 0.12f), VilleMat.Own, BoxOmit.Back | BoxOmit.Sides);
        b.Box(new(-hw, -0.42f, -0.02f), new(hw, -0.22f, 0.03f), VilleMat.Own, BoxOmit.Back | BoxOmit.Sides);
        if (near)
        {
            for (var k = 0; k < 6; k++)
            {
                var x = -hw + 0.25f + (k * 0.5f);
                b.Box(new(x - 0.075f, -0.42f, 0f), new(x + 0.075f, -0.22f, 0.24f), VilleMat.Own, BoxOmit.Back);
                b.Box(new(x - 0.06f, -0.5f, 0f), new(x + 0.06f, -0.42f, 0.16f), VilleMat.Own, BoxOmit.Back);
            }

            // Denticules sous la moulure basse.
            for (var k = 0; k < 20; k++)
            {
                var x = -hw + 0.075f + (k * 0.15f);
                b.Box(new(x - 0.03f, -0.6f, 0f), new(x + 0.03f, -0.55f, 0.08f), VilleMat.Own, BoxOmit.Back | BoxOmit.Top);
            }
        }
    }

    // Porte d'immeuble au fond d'un renfoncement. Origine : bas de la porte, milieu, plan du vantail. Vantail de la couleur de
    // l'instance (Color), huisserie dans la matière de l'instance (fer peint de Color), imposte vitrée : Trim = lumière du hall.
    private static void DoorMesh(VilleMeshBuilder b, bool near)
    {
        const float hw = 0.52f;
        const float h = 2.25f;
        const float glassTop = 2.05f;
        b.Quad(new(-hw, 0f, 0f), new(hw, 0f, 0f), new(hw, glassTop, 0f), new(-hw, glassTop, 0f), Vector3.UnitZ, VilleMat.Door, default, new(1.04f, glassTop));
        b.Quad(new(-hw, glassTop, 0.005f), new(hw, glassTop, 0.005f), new(hw, h, 0.005f), new(-hw, h, 0.005f), Vector3.UnitZ, VilleMat.ShopGlass, default, new(1.04f, 0.2f));
        b.Box(new(-hw - 0.06f, 0f, -0.02f), new(-hw, h, 0.05f), VilleMat.Own, BoxOmit.Back);
        b.Box(new(hw, 0f, -0.02f), new(hw + 0.06f, h, 0.05f), VilleMat.Own, BoxOmit.Back);
        b.Box(new(-hw - 0.06f, h, -0.02f), new(hw + 0.06f, h + 0.08f, 0.05f), VilleMat.Own, BoxOmit.Back);
        b.Box(new(-hw, glassTop, -0.01f), new(hw, glassTop + 0.03f, 0.03f), VilleMat.Own, BoxOmit.Back);
        if (near)
        {
            b.Box(new(0.34f, 0.95f, 0.01f), new(0.38f, 1.12f, 0.05f), VilleMat.Galvanized);
            b.Box(new(-0.35f, 0.25f, 0f), new(0.35f, 0.3f, 0.015f), VilleMat.Own, BoxOmit.Back);
            b.Box(new(-0.35f, 0.98f, 0f), new(0.35f, 1.03f, 0.015f), VilleMat.Own, BoxOmit.Back);

            // Plaque de sonnettes, à côté du vantail.
            b.Box(new(hw + 0.1f, 1.2f, -0.02f), new(hw + 0.24f, 1.5f, 0.02f), VilleMat.Galvanized, BoxOmit.Back);
        }
    }

    // Toit à la Mansart, pour un mètre de chaque : terrasson à plat, brisis incliné, avec sa base.
    private static void MansardMesh(VilleMeshBuilder b)
    {
        var aL = new Vector3(-0.5f, 0f, 0f);
        var aR = new Vector3(0.5f, 0f, 0f);
        var tL = new Vector3(-0.5f, 1f, -0.72f);
        var tR = new Vector3(0.5f, 1f, -0.72f);
        b.Quad(aL, aR, tR, tL, Vector3.Normalize(new Vector3(0f, 0.72f, 1f)), VilleMat.Zinc, default, new(1f, 1f));
        b.Quad(tL, tR, new(0.5f, 1f, -1.2f), new(-0.5f, 1f, -1.2f), Vector3.UnitY, VilleMat.Felt, default, new(1f, 1f));
        b.Triangle(aL, tL, aL with { Z = -0.72f }, -Vector3.UnitX, VilleMat.Zinc);
        b.Triangle(aR, tR, aR with { Z = -0.72f }, Vector3.UnitX, VilleMat.Zinc);
    }

    // Lucarne : joues, petite fenêtre, fronton pointu. Origine : bas du verre, milieu.
    private static void DormerMesh(VilleMeshBuilder b, bool near)
    {
        const float hw = 0.42f;
        const float h = 1.25f;
        b.Quad(new(-hw, 0f, 0f), new(hw, 0f, 0f), new(hw, h, 0f), new(-hw, h, 0f), Vector3.UnitZ, VilleMat.Glass, default, new(hw * 2f, h));
        b.Box(new(-hw - 0.12f, -0.1f, -0.9f), new(-hw, h + 0.05f, 0.03f), VilleMat.Own, BoxOmit.Back);
        b.Box(new(hw, -0.1f, -0.9f), new(hw + 0.12f, h + 0.05f, 0.03f), VilleMat.Own, BoxOmit.Back);
        b.Box(new(-hw - 0.14f, -0.16f, -0.2f), new(hw + 0.14f, -0.02f, 0.08f), VilleMat.Own, BoxOmit.Back);
        var apex = new Vector3(0f, h + 0.5f, 0.06f);
        var l = new Vector3(-hw - 0.18f, h + 0.02f, 0.06f);
        var r = new Vector3(hw + 0.18f, h + 0.02f, 0.06f);
        b.Triangle(l, r, apex, Vector3.UnitZ, VilleMat.Own);
        var backL = l with { Z = -0.95f };
        var backR = r with { Z = -0.95f };
        var backA = apex with { Z = -0.95f };
        b.Quad(l, apex, backA, backL, Vector3.Normalize(new Vector3(-0.5f, 0.68f, 0f)), VilleMat.Zinc);
        b.Quad(apex, r, backR, backA, Vector3.Normalize(new Vector3(0.5f, 0.68f, 0f)), VilleMat.Zinc);
        b.Box(new(-hw, 0f, 0f), new(hw, 0.05f, 0.025f), VilleMat.Trim, BoxOmit.Back);
        b.Box(new(-hw, h - 0.05f, 0f), new(hw, h, 0.025f), VilleMat.Trim, BoxOmit.Back);
        if (near)
        {
            b.Box(new(-0.025f, 0f, 0f), new(0.025f, h, 0.03f), VilleMat.Trim, BoxOmit.Back);
            b.Box(new(-hw, h * 0.6f, 0f), new(hw, (h * 0.6f) + 0.03f, 0.025f), VilleMat.Trim, BoxOmit.Back);
        }
    }

    // Réservoir d'eau en bois sur ses pieds, la silhouette des toits de Manhattan. Origine au pied, milieu.
    private static void WaterTankMesh(VilleMeshBuilder b, int sides)
    {
        const float r = 1.4f;
        const float legs = 2.4f;
        const float body = 3.1f;
        b.Tube(new(0f, legs, 0f), new(0f, legs + body, 0f), r, r * 1.02f, sides, VilleMat.Wood);
        b.Disc(new(0f, legs, 0f), -Vector3.UnitY, r, sides, VilleMat.Wood);
        var top = new Vector3(0f, legs + body, 0f);
        var apex = top + new Vector3(0f, 0.75f, 0f);
        for (var k = 0; k < sides; k++)
        {
            var a0 = MathF.Tau * k / sides;
            var a1 = MathF.Tau * (k + 1) / sides;
            var p0 = top + new Vector3(MathF.Cos(a0), 0f, MathF.Sin(a0)) * (r + 0.06f);
            var p1 = top + new Vector3(MathF.Cos(a1), 0f, MathF.Sin(a1)) * (r + 0.06f);
            var mid = (a0 + a1) / 2f;
            b.Triangle(p0, p1, apex, Vector3.Normalize(new Vector3(MathF.Cos(mid), 0.7f, MathF.Sin(mid))), VilleMat.Felt);
        }

        if (sides > 8)
        {
            for (var k = 0; k < 4; k++)
            {
                var y = legs + 0.35f + (k * 0.75f);
                b.Tube(new(0f, y, 0f), new(0f, y + 0.05f, 0f), r + 0.02f, r + 0.02f, sides, VilleMat.Iron);
            }

            b.Bar(new(-r - 0.04f, legs, 0f), new(-r - 0.04f, legs + body + 0.25f, 0f), 0.02f, VilleMat.Iron);
        }

        foreach (var (x, z) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
        {
            b.Box(new((x * r * 0.7f) - 0.06f, 0f, (z * r * 0.7f) - 0.06f), new((x * r * 0.7f) + 0.06f, legs, (z * r * 0.7f) + 0.06f), VilleMat.Iron);
        }

        b.Bar(new(-r * 0.7f, 0.2f, -r * 0.7f), new(r * 0.7f, legs, -r * 0.7f), 0.02f, VilleMat.Iron);
        b.Bar(new(r * 0.7f, 0.2f, r * 0.7f), new(-r * 0.7f, legs, r * 0.7f), 0.02f, VilleMat.Iron);
    }

    private static void VentMesh(VilleMeshBuilder b, int sides)
    {
        b.Tube(Vector3.Zero, new(0f, 0.75f, 0f), 0.22f, 0.22f, sides, VilleMat.Galvanized);
        b.Tube(new(0f, 0.8f, 0f), new(0f, 1.02f, 0f), 0.38f, 0.1f, sides, VilleMat.Galvanized, caps: true);
        b.Disc(new(0f, 0.785f, 0f), -Vector3.UnitY, 0.38f, sides, VilleMat.Void);
    }

    private static void ChimneyMesh(VilleMeshBuilder b, bool near)
    {
        b.Box(new(-0.65f, 0f, -0.25f), new(0.65f, 1.7f, 0.25f), VilleMat.Own, BoxOmit.Bottom);
        b.Box(new(-0.7f, 1.7f, -0.3f), new(0.7f, 1.82f, 0.3f), VilleMat.Own);
        var count = near ? 4 : 2;
        for (var k = 0; k < count; k++)
        {
            var x = -0.48f + (0.96f * k / (count - 1));
            b.Tube(new(x, 1.82f, 0f), new(x, 2.2f, 0f), 0.1f, 0.075f, near ? 8 : 4, VilleMat.Felt, caps: true);
        }
    }

    private static void AntennaMesh(VilleMeshBuilder b)
    {
        b.Tube(Vector3.Zero, new(0f, 5f, 0f), 0.022f, 0.014f, 5, VilleMat.Galvanized);
        foreach (var (y, l) in new[] { (4.8f, 0.95f), (4.45f, 0.8f), (4.1f, 0.65f), (3.7f, 0.5f) })
        {
            b.Tube(new(-l, y, 0f), new(l, y, 0f), 0.007f, 0.007f, 3, VilleMat.Galvanized);
        }
    }

    private static void DishMesh(VilleMeshBuilder b)
    {
        var center = new Vector3(0f, 1.05f, 0f);
        var axis = Vector3.Normalize(new Vector3(0f, 0.55f, 1f));
        var u = Vector3.UnitX;
        var v = Vector3.Cross(axis, u);
        for (var k = 0; k < 12; k++)
        {
            var a0 = MathF.Tau * k / 12f;
            var a1 = MathF.Tau * (k + 1) / 12f;
            var p0 = center + (((u * MathF.Cos(a0)) + (v * MathF.Sin(a0))) * 0.42f) + (axis * 0.09f);
            var p1 = center + (((u * MathF.Cos(a1)) + (v * MathF.Sin(a1))) * 0.42f) + (axis * 0.09f);
            b.Triangle(center, p0, p1, axis, VilleMat.Plastic);
            b.Triangle(center, p1, p0, -axis, VilleMat.Galvanized);
        }

        b.Tube(Vector3.Zero, center, 0.025f, 0.025f, 5, VilleMat.Galvanized);
        b.Bar(center + (axis * 0.05f) - (v * 0.35f), center + (axis * 0.45f), 0.007f, VilleMat.Galvanized);
    }

    // Grand panneau de toit, nu et sans message, sur sa charpente de fer. Largeur 8 m, hauteur 3,5 m. Origine au pied.
    private static void BillboardMesh(VilleMeshBuilder b, bool near)
    {
        const float hw = 4f;
        const float low = 1.6f;
        const float top = 5.1f;
        b.Box(new(-hw, low, -0.04f), new(hw, top, 0.04f), VilleMat.Galvanized);
        b.Box(new(-hw - 0.06f, top, -0.07f), new(hw + 0.06f, top + 0.12f, 0.07f), VilleMat.Iron);
        foreach (var x in new[] { -3f, 0f, 3f })
        {
            b.Box(new(x - 0.07f, 0f, -0.07f), new(x + 0.07f, top - 0.05f, 0f), VilleMat.Iron);
            b.Bar(new(x, 0f, -1.4f), new(x, top - 0.8f, -0.05f), 0.04f, VilleMat.Iron);
        }

        if (near)
        {
            b.Bar(new(-3f, 0.2f, -0.03f), new(0f, low, -0.03f), 0.02f, VilleMat.Iron);
            b.Bar(new(3f, 0.2f, -0.03f), new(0f, low, -0.03f), 0.02f, VilleMat.Iron);
            b.Box(new(-hw, low - 0.25f, 0.04f), new(hw, low - 0.2f, 0.7f), VilleMat.Iron);
            for (var x = -hw + 0.5f; x < hw; x += 1f)
            {
                b.Box(new(x - 0.01f, low - 0.2f, 0.65f), new(x + 0.01f, low + 0.9f, 0.68f), VilleMat.Iron);
            }
        }
    }

    // Petit pot, bidon ou caisse de balcon : ce qui s'accumule dehors. Le fond est à y = 0.
    private static void PotMesh(VilleMeshBuilder b)
    {
        b.Tube(Vector3.Zero, new(0f, 0.28f, 0f), 0.11f, 0.15f, 8, VilleMat.Own, caps: true);
        b.Box(new(0.22f, 0f, -0.15f), new(0.62f, 0.42f, 0.15f), VilleMat.Own, BoxOmit.Bottom);
    }
}
