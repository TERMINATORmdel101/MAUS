using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Pièces de mobilier proche, en coordonnées de la pièce, sans placement : distributeur de boissons, vélo, casiers à bouteilles, plantes en
/// pot, cône, chevalet de menu, bacs de tri. Faites pour tenir à deux mètres : arêtes arrondies, épaisseurs vraies, pas de carton plat.
/// Toutes sans marque ni personnage ; leurs dessins (étiquettes, prix, menus) sont peints par ville_props.hlsl avec de vrais signes.
/// </summary>
internal static class VillePropMeshes
{
    /// <summary>Distributeur : largeur, hauteur, profondeur de la caisse jusqu'à la face de la porte.</summary>
    public static readonly Vector3 VendingSize = new(1f, 1.83f, 0.72f);

    /// <summary>Bas des trois rangées d'échantillons, au-dessus du pied (même valeurs que ville_props.hlsl).</summary>
    public static readonly float[] VendingRows = [0.87f, 1.132f, 1.394f];

    /// <summary>Échantillons par rangée.</summary>
    public const int VendingSlots = 8;

    // Vitrine : de x = -0,44 à 0,44, de y = 0,845 à 1,655, fond à z = 0,56 ; face de la porte à z = 0,72.
    private const float WindowHalf = 0.44f;
    private const float WindowBottom = 0.845f;
    private const float WindowTop = 1.655f;
    private const float Back = 0.56f;
    private const float Front = 0.72f;

    // Décalage des coordonnées pour l'inox brossé (monnayeur, tablettes, cadre de la trappe) : jamais de rouille sur une machine en service.
    private static readonly Vector2 Steel = new(60f, 0f);

    /// <summary>
    /// Distributeur, pied à l'origine, dos contre le mur (z = 0), face vers z. Coordonnées de la face : u depuis le bord gauche, v depuis
    /// le sol, en mètres ; décalées de 10 (laque nue), 20 (réglette des prix), 30 (afficheur), 40 (bouton d'une case : 40 + case / 8) ou
    /// 50 (trappe en plastique fumé) ou 60 (inox brossé) pour que le shader sache ce qu'il peint.
    /// </summary>
    public static void Vending(VilleMeshBuilder b, bool near)
    {
        var steps = near ? 3 : 1;

        // Ce qui passe l'un derrière l'autre s'écarte d'autant plus que la machine est loin : à quarante mètres, la profondeur ne distingue
        // plus deux millimètres, et la vitrine perdrait des morceaux d'une image à l'autre.
        var gap = near ? 0.006f : 0.024f;
        var door = Back - 0.004f - gap;

        // Caisse : arêtes arrondies de 3,5 cm, flancs imprimés (v = hauteur au-dessus du pied). Elle s'arrête derrière le fond de la vitrine.
        b.RoundedBox(new Vector3(-0.5f, 0.05f, 0f), new Vector3(0.5f, 1.83f, Back - gap), 0.035f, steps, VilleMat.VendingCase, new Vector2(0f, 0.05f));
        b.Box(new Vector3(-0.47f, 0f, 0.05f), new Vector3(0.47f, 0.05f, 0.64f), VilleMat.Void, BoxOmit.Bottom);

        // Porte : bas peint, bandeau allumé, montants de la vitrine.
        b.RoundedBox(new Vector3(-0.5f, 0.05f, door), new Vector3(0.5f, WindowBottom, Front), 0.03f, steps, VilleMat.VendingPanel, new Vector2(0f, 0.05f));
        b.RoundedBox(new Vector3(-0.5f, WindowTop, door), new Vector3(0.5f, 1.83f, Front), 0.03f, steps, VilleMat.Vending, new Vector2(0f, WindowTop));
        b.RoundedBox(new Vector3(-0.5f, WindowBottom - 0.01f, door), new Vector3(-WindowHalf, WindowTop + 0.01f, Front + 0.004f), 0.01f, steps, VilleMat.VendingCase, new Vector2(10f, 0f));
        b.RoundedBox(new Vector3(WindowHalf, WindowBottom - 0.01f, door), new Vector3(0.5f, WindowTop + 0.01f, Front + 0.004f), 0.01f, steps, VilleMat.VendingCase, new Vector2(10f, 0f));

        // Creux de la vitrine : fond, parois, plafond où sont les tubes ; coordonnées de la face.
        b.Quad(new Vector3(-WindowHalf, WindowBottom, Back), new Vector3(WindowHalf, WindowBottom, Back), new Vector3(WindowHalf, WindowTop, Back), new Vector3(-WindowHalf, WindowTop, Back), Vector3.UnitZ, VilleMat.Vending, new Vector2(0.06f, WindowBottom), new Vector2(0.94f, WindowTop));
        var wall = WindowHalf - gap;
        var ceiling = WindowTop - gap;
        b.Quad(new Vector3(-wall, WindowBottom, Front), new Vector3(-wall, WindowBottom, Back), new Vector3(-wall, ceiling, Back), new Vector3(-wall, ceiling, Front), Vector3.UnitX, VilleMat.Vending, new Vector2(0.06f, WindowBottom), new Vector2(0.06f, WindowTop));
        b.Quad(new Vector3(wall, WindowBottom, Back), new Vector3(wall, WindowBottom, Front), new Vector3(wall, ceiling, Front), new Vector3(wall, ceiling, Back), -Vector3.UnitX, VilleMat.Vending, new Vector2(0.94f, WindowBottom), new Vector2(0.94f, WindowTop));
        b.Quad(new Vector3(-wall, ceiling, Back), new Vector3(wall, ceiling, Back), new Vector3(wall, ceiling, Front), new Vector3(-wall, ceiling, Front), -Vector3.UnitY, VilleMat.Vending, new Vector2(0.06f, 1.65f), new Vector2(0.94f, 1.65f));
        if (!near)
        {
            return;
        }

        // Rangées : tablette, réglette des prix avec un bouton par case, échantillons (canettes et bouteilles) debout dessus.
        for (var row = 0; row < VendingRows.Length; row++)
        {
            var y = VendingRows[row];
            b.RoundedBox(new Vector3(-WindowHalf + 0.004f, y - 0.012f, Back + 0.004f), new Vector3(WindowHalf - 0.004f, y, Front - 0.02f), 0.003f, 1, VilleMat.VendingCase, Steel);
            b.Quad(new Vector3(-WindowHalf, y - 0.058f, Front - 0.008f), new Vector3(WindowHalf, y - 0.058f, Front - 0.008f), new Vector3(WindowHalf, y + 0.004f, Front - 0.008f), new Vector3(-WindowHalf, y + 0.004f, Front - 0.008f), Vector3.UnitZ, VilleMat.Vending, new Vector2(20.06f, y - 0.058f), new Vector2(20.94f, y + 0.004f));
            b.Quad(new Vector3(-WindowHalf, y + 0.004f, Front - 0.02f), new Vector3(WindowHalf, y + 0.004f, Front - 0.02f), new Vector3(WindowHalf, y + 0.004f, Front - 0.008f), new Vector3(-WindowHalf, y + 0.004f, Front - 0.008f), Vector3.UnitY, VilleMat.VendingCase, new Vector2(10f, 0f), new Vector2(10.1f, 0.1f));
            for (var slot = 0; slot < VendingSlots; slot++)
            {
                var x = -WindowHalf + ((slot + 0.5f) * (2f * WindowHalf / VendingSlots));
                var index = (row * VendingSlots) + slot;
                b.RoundedBox(new Vector3(x - 0.016f, y - 0.05f, Front - 0.008f), new Vector3(x + 0.016f, y - 0.037f, Front + 0.002f), 0.004f, 1, VilleMat.Vending, new Vector2(40f + ((index + 0.3f) / VendingSlots), 0f));
                Sample(b, new Vector3(x, y, 0.635f), row, slot, index);
            }
        }

        // Monnayeur : plaque, fente, levier de rendu ; lecteur de billets ; afficheur ; trappe de sortie et godet de la monnaie.
        b.RoundedBox(new Vector3(0.27f, 0.66f, Front - 0.004f), new Vector3(0.42f, 0.79f, Front + 0.012f), 0.006f, 1, VilleMat.VendingCase, Steel);
        b.Box(new Vector3(0.332f, 0.7f, Front + 0.012f), new Vector3(0.342f, 0.752f, Front + 0.014f), VilleMat.Void, BoxOmit.Back);
        b.RoundedBox(new Vector3(0.368f, 0.69f, Front + 0.01f), new Vector3(0.402f, 0.735f, Front + 0.03f), 0.006f, 1, VilleMat.Void);
        b.RoundedBox(new Vector3(0.27f, 0.5f, Front - 0.004f), new Vector3(0.42f, 0.63f, Front + 0.022f), 0.008f, 1, VilleMat.Void);
        b.RoundedBox(new Vector3(0.29f, 0.563f, Front + 0.02f), new Vector3(0.4f, 0.571f, Front + 0.025f), 0.002f, 1, VilleMat.VendingCase, Steel);
        b.Quad(new Vector3(0.28f, 0.8f, Front + 0.003f), new Vector3(0.41f, 0.8f, Front + 0.003f), new Vector3(0.41f, 0.832f, Front + 0.003f), new Vector3(0.28f, 0.832f, Front + 0.003f), Vector3.UnitZ, VilleMat.Vending, new Vector2(30.78f, 0.8f), new Vector2(30.91f, 0.832f));
        b.RoundedBox(new Vector3(-0.41f, 0.12f, Front - 0.004f), new Vector3(0.21f, 0.38f, Front + 0.008f), 0.01f, 1, VilleMat.VendingCase, Steel);
        b.RoundedBox(new Vector3(-0.39f, 0.14f, Front + 0.006f), new Vector3(0.19f, 0.36f, Front + 0.014f), 0.006f, 1, VilleMat.VendingCase, new Vector2(50f, 0f));
        b.RoundedBox(new Vector3(-0.12f, 0.33f, Front + 0.012f), new Vector3(-0.08f, 0.345f, Front + 0.024f), 0.004f, 1, VilleMat.VendingCase, Steel);
        b.RoundedBox(new Vector3(0.28f, 0.16f, Front - 0.004f), new Vector3(0.41f, 0.27f, Front + 0.01f), 0.008f, 1, VilleMat.VendingCase, Steel);
        b.Box(new Vector3(0.295f, 0.175f, Front + 0.01f), new Vector3(0.395f, 0.245f, Front + 0.014f), VilleMat.Void, BoxOmit.Back);
    }

    // Un échantillon : la rangée du haut tient des bouteilles, celle du milieu de grandes canettes et quelques bouteilles, celle du bas
    // de petites canettes (café chaud). u = case × 4 + pièce (0 corps, 1 épaule, 2 goulot, 3 bouchon ou couvercle) + tour.
    private static void Sample(VilleMeshBuilder b, Vector3 foot, int row, int slot, int index)
    {
        const int sides = 12;
        var u = index * 4f;
        var bottle = row == 2 || (row == 1 && slot % 3 == 1);
        if (bottle)
        {
            var r = 0.031f;
            b.Tube(foot, foot + new Vector3(0f, 0.012f, 0f), r * 0.82f, r, sides, VilleMat.VendingSample, uOffset: u);
            b.Tube(foot + new Vector3(0f, 0.012f, 0f), foot + new Vector3(0f, 0.125f, 0f), r, r, sides, VilleMat.VendingSample, uOffset: u);
            b.Tube(foot + new Vector3(0f, 0.125f, 0f), foot + new Vector3(0f, 0.16f, 0f), r, 0.013f, sides, VilleMat.VendingSample, uOffset: u + 1f);
            b.Tube(foot + new Vector3(0f, 0.16f, 0f), foot + new Vector3(0f, 0.172f, 0f), 0.013f, 0.012f, sides, VilleMat.VendingSample, uOffset: u + 2f);
            b.Tube(foot + new Vector3(0f, 0.172f, 0f), foot + new Vector3(0f, 0.19f, 0f), 0.0145f, 0.0145f, sides, VilleMat.VendingSample, caps: true, uOffset: u + 3f);
            return;
        }

        var tall = row == 1;
        var radius = tall ? 0.033f : 0.0265f;
        var height = tall ? 0.122f : 0.098f;
        b.Tube(foot, foot + new Vector3(0f, 0.008f, 0f), radius * 0.86f, radius, sides, VilleMat.VendingSample, uOffset: u + 1f);
        b.Tube(foot + new Vector3(0f, 0.008f, 0f), foot + new Vector3(0f, height, 0f), radius, radius, sides, VilleMat.VendingSample, uOffset: u);
        b.Tube(foot + new Vector3(0f, height, 0f), foot + new Vector3(0f, height + 0.01f, 0f), radius, radius * 0.84f, sides, VilleMat.VendingSample, uOffset: u + 1f);
        b.Tube(foot + new Vector3(0f, height + 0.01f, 0f), foot + new Vector3(0f, height + 0.0105f, 0f), radius * 0.84f, 0.001f, sides, VilleMat.VendingSample, uOffset: u + 3f);
    }

    /// <summary>Mur de parpaings bas contre lequel s'adosse un distributeur tourné vers le trottoir : 1,05 m de long, 1,95 m de haut, chaperon.</summary>
    public static void BlockWall(VilleMeshBuilder b)
    {
        b.Box(new Vector3(0f, 0f, 0f), new Vector3(1.05f, 1.9f, 0.15f), VilleMat.Own, BoxOmit.Bottom);
        b.RoundedBox(new Vector3(-0.015f, 1.9f, -0.02f), new Vector3(1.065f, 1.96f, 0.17f), 0.012f, 2, VilleMat.Concrete);
    }

    /// <summary>
    /// Vélo de ville (cadre ouvert, panier, garde-boue, béquille), pied à l'origine : x vers l'avant, y vers le haut, z en travers.
    /// Cadre de la couleur de l'instance (Trim), pneus noirs, métal nu.
    /// </summary>
    public static void Bicycle(VilleMeshBuilder b, bool near)
    {
        var sides = near ? 8 : 4;
        var wheel = 0.33f;
        var rear = new Vector3(-0.52f, wheel, 0f);
        var front = new Vector3(0.53f, wheel, 0f);
        foreach (var center in new[] { rear, front })
        {
            Torus(b, center, wheel - 0.018f, 0.019f, near ? 32 : 12, sides, VilleMat.Void);
            Torus(b, center, wheel - 0.045f, 0.008f, near ? 32 : 12, 4, VilleMat.Galvanized);
            b.Tube(center - new Vector3(0f, 0f, 0.05f), center + new Vector3(0f, 0f, 0.05f), 0.018f, 0.018f, sides, VilleMat.Galvanized, caps: true);
            if (near)
            {
                for (var k = 0; k < 18; k++)
                {
                    var a = MathF.Tau * k / 18f;
                    var side = (k % 2 == 0 ? 1f : -1f) * 0.035f;
                    b.Bar(center + new Vector3(0f, 0f, side), center + new Vector3(MathF.Cos(a) * (wheel - 0.05f), MathF.Sin(a) * (wheel - 0.05f), 0f), 0.0012f, VilleMat.Galvanized);
                }
            }

            // Garde-boue : un arc au-dessus de la roue.
            var previous = center + new Vector3(MathF.Cos(0.25f) * 0.37f, MathF.Sin(0.25f) * 0.37f, 0f);
            for (var k = 1; k <= (near ? 10 : 4); k++)
            {
                var a = 0.25f + (2.4f * k / (near ? 10f : 4f));
                var next = center + new Vector3(MathF.Cos(a) * 0.37f, MathF.Sin(a) * 0.37f, 0f);
                b.Tube(previous, next, 0.024f, 0.024f, 4, VilleMat.Trim);
                previous = next;
            }
        }

        var bracket = new Vector3(-0.04f, 0.29f, 0f);
        var seat = new Vector3(-0.23f, 0.86f, 0f);
        var head = new Vector3(0.36f, 0.64f, 0f);
        var headTop = new Vector3(0.32f, 0.86f, 0f);
        const float frame = 0.019f;
        b.Tube(head, new Vector3(0.14f, 0.36f, 0f), frame, frame, sides, VilleMat.Trim);
        b.Tube(new Vector3(0.14f, 0.36f, 0f), bracket, frame, frame, sides, VilleMat.Trim);
        b.Tube(bracket, seat, frame, frame * 0.9f, sides, VilleMat.Trim);
        b.Tube(head, headTop, 0.022f, 0.022f, sides, VilleMat.Trim);
        foreach (var z in new[] { -0.045f, 0.045f })
        {
            var offset = new Vector3(0f, 0f, z);
            b.Tube(bracket + (offset * 0.5f), rear + offset, 0.01f, 0.01f, 4, VilleMat.Trim);
            b.Tube(new Vector3(-0.2f, 0.76f, 0f), rear + offset, 0.01f, 0.01f, 4, VilleMat.Trim);
            b.Tube(head + (offset * 0.3f), front + offset, 0.012f, 0.011f, 4, VilleMat.Trim);

            // Béquille dépliée.
            b.Bar(rear + offset, new Vector3(-0.6f, 0.005f, z * 2.2f), 0.008f, VilleMat.Galvanized);
        }

        // Carter de chaîne, plateau, pédales.
        b.RoundedBox(new Vector3(-0.52f, 0.25f, 0.05f), new Vector3(0.06f, 0.36f, 0.075f), 0.02f, 1, VilleMat.Trim);
        b.Tube(bracket + new Vector3(0f, 0f, -0.08f), bracket + new Vector3(0f, 0f, 0.08f), 0.015f, 0.015f, sides, VilleMat.Galvanized);
        b.Box(new Vector3(-0.08f, 0.12f, 0.08f), new Vector3(0f, 0.14f, 0.18f), VilleMat.Void);
        b.Box(new Vector3(-0.08f, 0.44f, -0.18f), new Vector3(0f, 0.46f, -0.08f), VilleMat.Void);

        // Selle et tige, potence, guidon relevé vers l'arrière, poignées, phare.
        b.Tube(seat, seat + new Vector3(-0.01f, 0.07f, 0f), 0.012f, 0.012f, sides, VilleMat.Galvanized);
        b.RoundedBox(new Vector3(-0.36f, 0.93f, -0.085f), new Vector3(-0.1f, 0.99f, 0.085f), 0.028f, near ? 2 : 1, VilleMat.Void);
        b.Tube(headTop, new Vector3(0.3f, 1.0f, 0f), 0.013f, 0.013f, sides, VilleMat.Galvanized);
        foreach (var z in new[] { -1f, 1f })
        {
            var grip = new Vector3(0.12f, 1.02f, 0.27f * z);
            b.Tube(new Vector3(0.3f, 1.0f, 0f), new Vector3(0.26f, 1.01f, 0.14f * z), 0.011f, 0.011f, sides, VilleMat.Galvanized);
            b.Tube(new Vector3(0.26f, 1.01f, 0.14f * z), grip, 0.011f, 0.011f, sides, VilleMat.Galvanized);
            b.Tube(grip, grip + new Vector3(-0.1f, 0f, 0.03f * z), 0.016f, 0.016f, sides, VilleMat.Void, caps: true);
        }

        b.Tube(new Vector3(0.38f, 0.82f, 0f), new Vector3(0.45f, 0.83f, 0f), 0.03f, 0.035f, sides, VilleMat.Galvanized, caps: true);

        // Panier de fil devant le guidon, porte-bagages derrière la selle.
        var basketMin = new Vector3(0.42f, 0.76f, -0.18f);
        var basketMax = new Vector3(0.74f, 1.0f, 0.18f);
        var wires = near ? 7 : 3;
        for (var k = 0; k <= wires; k++)
        {
            var t = k / (float)wires;
            var x = basketMin.X + ((basketMax.X - basketMin.X) * t);
            var z = basketMin.Z + ((basketMax.Z - basketMin.Z) * t);
            b.Bar(new Vector3(x, basketMin.Y, basketMin.Z), new Vector3(x, basketMax.Y, basketMin.Z), 0.002f, VilleMat.Galvanized);
            b.Bar(new Vector3(x, basketMin.Y, basketMax.Z), new Vector3(x, basketMax.Y, basketMax.Z), 0.002f, VilleMat.Galvanized);
            b.Bar(new Vector3(basketMin.X, basketMin.Y, z), new Vector3(basketMin.X, basketMax.Y, z), 0.002f, VilleMat.Galvanized);
            b.Bar(new Vector3(basketMax.X, basketMin.Y, z), new Vector3(basketMax.X, basketMax.Y, z), 0.002f, VilleMat.Galvanized);
            b.Bar(new Vector3(x, basketMin.Y, basketMin.Z), new Vector3(x, basketMin.Y, basketMax.Z), 0.002f, VilleMat.Galvanized);
        }

        foreach (var y in new[] { basketMin.Y, basketMax.Y })
        {
            b.Bar(new Vector3(basketMin.X, y, basketMin.Z), new Vector3(basketMax.X, y, basketMin.Z), 0.004f, VilleMat.Galvanized);
            b.Bar(new Vector3(basketMin.X, y, basketMax.Z), new Vector3(basketMax.X, y, basketMax.Z), 0.004f, VilleMat.Galvanized);
            b.Bar(new Vector3(basketMin.X, y, basketMin.Z), new Vector3(basketMin.X, y, basketMax.Z), 0.004f, VilleMat.Galvanized);
            b.Bar(new Vector3(basketMax.X, y, basketMin.Z), new Vector3(basketMax.X, y, basketMax.Z), 0.004f, VilleMat.Galvanized);
        }

        b.Bar(new Vector3(0.36f, 0.78f, 0f), new Vector3(0.44f, 0.8f, 0f), 0.006f, VilleMat.Galvanized);
        foreach (var z in new[] { -0.07f, 0.07f })
        {
            b.Bar(new Vector3(-0.2f, 0.8f, z), new Vector3(-0.72f, 0.74f, z), 0.006f, VilleMat.Galvanized);
            b.Bar(new Vector3(-0.68f, 0.74f, z), rear + new Vector3(0f, 0f, z * 0.7f), 0.005f, VilleMat.Galvanized);
        }

        b.Bar(new Vector3(-0.72f, 0.74f, -0.07f), new Vector3(-0.72f, 0.74f, 0.07f), 0.006f, VilleMat.Galvanized);
    }

    /// <summary>Tore couché dans le plan x, y (roue), autour de center.</summary>
    private static void Torus(VilleMeshBuilder b, Vector3 center, float radius, float tube, int pieces, int sides, float mat)
    {
        var previous = center + new Vector3(radius, 0f, 0f);
        for (var k = 1; k <= pieces; k++)
        {
            var a = MathF.Tau * k / pieces;
            var next = center + new Vector3(MathF.Cos(a) * radius, MathF.Sin(a) * radius, 0f);
            b.Tube(previous, next, tube, tube, sides, mat);
            previous = next;
        }
    }

    /// <summary>Casier à bouteilles en plastique, 45 × 30 × 33 cm, pied à l'origine : parois, fond, croisillons, poignées évidées.</summary>
    public static void Crate(VilleMeshBuilder b, bool near)
    {
        const float hx = 0.225f;
        const float hz = 0.165f;
        const float h = 0.3f;
        const float wall = 0.012f;
        var steps = near ? 2 : 1;
        b.RoundedBox(new Vector3(-hx, 0f, -hz), new Vector3(hx, 0.025f, hz), 0.012f, steps, VilleMat.Own);
        b.RoundedBox(new Vector3(-hx, 0f, -hz), new Vector3(hx, h, -hz + wall), 0.008f, steps, VilleMat.Own);
        b.RoundedBox(new Vector3(-hx, 0f, hz - wall), new Vector3(hx, h, hz), 0.008f, steps, VilleMat.Own);
        b.RoundedBox(new Vector3(-hx, 0f, -hz), new Vector3(-hx + wall, h, hz), 0.008f, steps, VilleMat.Own);
        b.RoundedBox(new Vector3(hx - wall, 0f, -hz), new Vector3(hx, h, hz), 0.008f, steps, VilleMat.Own);
        if (!near)
        {
            return;
        }

        // Croisillons des vingt cases, poignées (évidements sombres) sur les petits côtés, nervures sur les grands.
        for (var k = 1; k < 5; k++)
        {
            var x = -hx + (2f * hx * k / 5f);
            b.Box(new Vector3(x - 0.004f, 0.025f, -hz + wall), new Vector3(x + 0.004f, h * 0.82f, hz - wall), VilleMat.Own, BoxOmit.Bottom);
        }

        for (var k = 1; k < 4; k++)
        {
            var z = -hz + (2f * hz * k / 4f);
            b.Box(new Vector3(-hx + wall, 0.025f, z - 0.004f), new Vector3(hx - wall, h * 0.82f, z + 0.004f), VilleMat.Own, BoxOmit.Bottom);
        }

        foreach (var s in new[] { -1f, 1f })
        {
            b.RoundedBox(new Vector3((s * hx) - 0.002f, h - 0.075f, -0.06f), new Vector3((s * hx) + 0.002f, h - 0.035f, 0.06f), 0.0015f, 1, VilleMat.Void);
            for (var k = -2; k <= 2; k++)
            {
                var x = k * 0.07f;
                b.Box(new Vector3(x - 0.006f, 0.04f, (s * hz) - 0.003f), new Vector3(x + 0.006f, h - 0.03f, (s * hz) + 0.003f), VilleMat.Own, BoxOmit.Bottom | BoxOmit.Top);
            }
        }
    }

    /// <summary>Pot de terre cuite ou de plastique (matière de l'instance, teinte Trim) et sa terre, rebord arrondi ; diamètre 40 cm, 34 cm de haut.</summary>
    public static void Pot(VilleMeshBuilder b, bool near)
    {
        var sides = near ? 20 : 8;
        b.Tube(Vector3.Zero, new Vector3(0f, 0.3f, 0f), 0.15f, 0.19f, sides, VilleMat.Trim, caps: true);
        b.Tube(new Vector3(0f, 0.29f, 0f), new Vector3(0f, 0.34f, 0f), 0.205f, 0.205f, sides, VilleMat.Trim);
        b.Tube(new Vector3(0f, 0.34f, 0f), new Vector3(0f, 0.345f, 0f), 0.205f, 0.18f, sides, VilleMat.Trim);
        b.Disc(new Vector3(0f, 0.32f, 0f), Vector3.UnitY, 0.182f, sides, VilleMat.Felt);
    }

    /// <summary>
    /// Buis en boule au-dessus d'un pot, taillé il y a longtemps : quelques bosses sombres, et par-dessus des centaines de petites feuilles
    /// tournées vers dehors, dont quelques pousses qui dépassent. La partie entière de la coordonnée v numérote la feuille (FoliageMaterial).
    /// </summary>
    public static void Shrub(VilleMeshBuilder b, bool near, int seed)
    {
        var random = new Random(seed);
        var lumps = new (Vector3 Center, float Radius)[5];
        for (var k = 0; k < lumps.Length; k++)
        {
            var a = MathF.Tau * k / (lumps.Length - 1);
            var reach = k == 0 ? 0f : 0.09f + (0.04f * random.NextSingle());
            lumps[k] = (new Vector3(MathF.Cos(a) * reach, 0.61f + (0.1f * random.NextSingle()) - (reach * 0.7f), MathF.Sin(a) * reach), k == 0 ? 0.2f : 0.14f + (0.03f * random.NextSingle()));
            Blob(b, lumps[k].Center, new Vector3(lumps[k].Radius * 0.9f), near ? 6 : 4, near ? 9 : 6, random.Next(1000));
        }

        var leaves = near ? 1350 : 220;
        for (var k = 0; k < leaves; k++)
        {
            var (center, radius) = lumps[random.Next(lumps.Length)];
            var out3 = Direction(random);
            var shoot = random.NextSingle() > 0.94f ? 1.16f : 1f;
            var root = center + (out3 * radius * (0.84f + (0.16f * random.NextSingle())) * shoot);
            var along = Vector3.Normalize((out3 * 0.55f) + (Direction(random) * 0.75f) + new Vector3(0f, 0.25f, 0f));
            var side = Vector3.Normalize(Vector3.Cross(along, out3 + (Direction(random) * 0.35f)));
            var length = (near ? 0.029f : 0.055f) * (0.7f + (0.6f * random.NextSingle()));
            var wide = side * (length * 0.34f);
            var face = Vector3.Cross(side, along);
            face *= Vector3.Dot(face, out3) < 0f ? -1f : 1f;
            // Normale relevée : une feuille du dessous laisse passer la lumière de celles du dessus.
            var n = Vector3.Normalize((face * 0.5f) + (out3 * 0.45f) + new Vector3(0f, 0.35f, 0f));
            var id = 2f + (k % 61);
            var tip = root + (along * length);
            var belly = root + (along * length * 0.45f);
            Leaf(root, belly - wide, tip, new Vector2(0.5f, id), new Vector2(0f, id + 0.45f), new Vector2(0.5f, id + 0.94f));
            Leaf(root, tip, belly + wide, new Vector2(0.5f, id), new Vector2(0.5f, id + 0.94f), new Vector2(1f, id + 0.45f));

            // Le sens du triangle suit sa vraie face, tournée vers dehors ; la normale, elle, est adoucie.
            void Leaf(Vector3 p0, Vector3 p1, Vector3 p2, Vector2 t0, Vector2 t1, Vector2 t2)
            {
                var shade = Vector3.Dot(n, face) > 0.05f ? n : face;
                b.Triangle(p0, p1, p2, shade, VilleMat.Foliage, t0, t1, t2);
            }
        }

        static Vector3 Direction(Random random)
        {
            var y = (2f * random.NextSingle()) - 1f;
            var a = MathF.Tau * random.NextSingle();
            var r = MathF.Sqrt(MathF.Max(0f, 1f - (y * y)));
            return new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r);
        }
    }

    /// <summary>Plante à feuilles en lames (dracéna) : quelques tiges et des lames retombantes, des deux côtés.</summary>
    public static void BladePlant(VilleMeshBuilder b, bool near, int seed)
    {
        var random = new Random(seed);
        var stems = near ? 4 : 2;
        for (var s = 0; s < stems; s++)
        {
            var top = new Vector3((random.NextSingle() - 0.5f) * 0.2f, 0.75f + (0.6f * random.NextSingle()), (random.NextSingle() - 0.5f) * 0.2f);
            b.Tube(new Vector3(top.X * 0.25f, 0.32f, top.Z * 0.25f), top, 0.016f, 0.011f, near ? 6 : 3, VilleMat.Wood);

            // Une touffe en haut de la tige, les lames du dessus dressées, celles du dessous retombantes.
            var blades = near ? 22 : 7;
            for (var k = 0; k < blades; k++)
            {
                var a = (MathF.Tau * k * 0.618f) + random.NextSingle();
                var dir = new Vector3(MathF.Cos(a), 0f, MathF.Sin(a));
                var layer = k / (float)blades;
                var rise = Lerp(1.1f, -0.1f, layer) + (0.2f * random.NextSingle());
                var length = 0.3f + (0.28f * random.NextSingle());
                var root = top - new Vector3(0f, 0.1f * layer, 0f);
                var mid = root + (dir * length * 0.45f) + new Vector3(0f, rise * length * 0.55f, 0f);
                var tip = root + (dir * length * (0.75f + (0.2f * layer))) + new Vector3(0f, (rise - 0.6f) * length * 0.7f, 0f);
                var across = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, dir)) * (0.026f + (0.012f * random.NextSingle()));
                Blade(b, root, mid, tip, across);
            }
        }

        static float Lerp(float x, float y, float t) => x + ((y - x) * t);
    }

    // Une lame en ruban : quatre tronçons qui suivent la courbe racine, milieu, pointe (courbe de Bézier), larges jusqu'au bout puis
    // effilés ; faces avant et arrière (pas de face cachée à l'envers).
    private static void Blade(VilleMeshBuilder b, Vector3 root, Vector3 mid, Vector3 tip, Vector3 across)
    {
        const int pieces = 4;
        float[] widths = [0.55f, 0.95f, 1f, 0.75f, 0.05f];
        for (var k = 0; k < pieces; k++)
        {
            var p0 = Curve(k / (float)pieces);
            var p1 = Curve((k + 1) / (float)pieces);
            var a0 = p0 - (across * widths[k]);
            var a1 = p0 + (across * widths[k]);
            var c0 = p1 - (across * widths[k + 1]);
            var c1 = p1 + (across * widths[k + 1]);
            var n = Vector3.Normalize(Vector3.Cross(across, p1 - p0));
            if (n.Y < 0f)
            {
                n = -n;
            }

            var v0 = k / (float)pieces;
            var v1 = (k + 1) / (float)pieces;
            b.Quad(a0, a1, c1, c0, n, VilleMat.Foliage, new Vector2(0f, v0), new Vector2(1f, v1));
            b.Quad(a1, a0, c0, c1, -n, VilleMat.Foliage, new Vector2(0f, v0), new Vector2(1f, v1));
        }

        Vector3 Curve(float t) => (root * (1f - t) * (1f - t)) + (mid * 2f * t * (1f - t)) + (tip * t * t);
    }

    // Cœur d'une bosse de feuillage : ellipsoïde cabossé, sombre (v entre 1 et 2) ; on ne le voit qu'entre les feuilles.
    private static void Blob(VilleMeshBuilder b, Vector3 center, Vector3 radii, int rings, int sides, int seed)
    {
        var points = new Vector3[rings + 1, sides + 1];
        for (var i = 0; i <= rings; i++)
        {
            var phi = MathF.PI * i / rings;
            for (var j = 0; j <= sides; j++)
            {
                var theta = MathF.Tau * (j % sides) / sides;
                var d = new Vector3(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
                var bump = 1f + (0.12f * MathF.Sin((theta * 3f) + seed) * MathF.Sin((phi * 4f) + (seed * 0.37f)));
                points[i, j] = center + (d * radii * bump);
            }
        }

        for (var i = 0; i < rings; i++)
        {
            for (var j = 0; j < sides; j++)
            {
                var n = Vector3.Normalize(points[i, j] + points[i + 1, j + 1] - (2f * center));
                b.Quad(points[i, j], points[i, j + 1], points[i + 1, j + 1], points[i + 1, j], n, VilleMat.Foliage, new Vector2(j / (float)sides, 1.02f + (0.9f * i / rings)), new Vector2((j + 1) / (float)sides, 1.02f + (0.9f * (i + 1) / rings)));
            }
        }
    }

    /// <summary>Cône de chantier de 70 cm : socle carré noir, corps orange de l'instance, deux bandes blanches réfléchissantes (Trim).</summary>
    public static void Cone(VilleMeshBuilder b, bool near)
    {
        var sides = near ? 16 : 6;
        b.RoundedBox(new Vector3(-0.18f, 0f, -0.18f), new Vector3(0.18f, 0.035f, 0.18f), 0.015f, 1, VilleMat.Void);
        float[] heights = [0.035f, 0.3f, 0.38f, 0.5f, 0.56f, 0.7f];
        for (var k = 0; k + 1 < heights.Length; k++)
        {
            var r0 = 0.125f - (0.1f * (heights[k] - 0.035f) / 0.665f);
            var r1 = 0.125f - (0.1f * (heights[k + 1] - 0.035f) / 0.665f);
            b.Tube(new Vector3(0f, heights[k], 0f), new Vector3(0f, heights[k + 1], 0f), r0, r1, sides, k is 1 or 3 ? VilleMat.Trim : VilleMat.Own, caps: k == heights.Length - 2);
        }
    }

    /// <summary>
    /// Chevalet de menu : deux panneaux d'ardoise de 50 × 80 cm dans un cadre de bois, ouverts en A, pied à l'origine, faces vers ±z.
    /// L'ardoise est en matière RoadSign (dessin d'après Params.z de l'instance), coordonnées en mètres depuis son coin bas gauche vu de face.
    /// </summary>
    public static void MenuBoard(VilleMeshBuilder b, bool near)
    {
        const float half = 0.27f;
        const float height = 0.92f;
        const float spread = 0.2f;
        foreach (var s in new[] { -1f, 1f })
        {
            // Panneau incliné : du bas (z = s × spread) vers le haut (z = 0).
            var bottom = new Vector3(0f, 0f, s * spread);
            var top = new Vector3(0f, height, s * 0.02f);
            var up = Vector3.Normalize(top - bottom);
            var normal = Vector3.Normalize(Vector3.Cross(Vector3.UnitX, up) * s);
            if (Vector3.Dot(normal, new Vector3(0f, 0f, s)) < 0f)
            {
                normal = -normal;
            }

            var right = Vector3.Cross(Vector3.UnitY, normal).X > 0f ? Vector3.UnitX : -Vector3.UnitX;
            var lift = normal * 0.012f;
            Vector3 P(float x, float y) => bottom + (right * x) + (up * y);
            b.Quad(P(-half + 0.035f, 0.1f) + lift, P(half - 0.035f, 0.1f) + lift, P(half - 0.035f, 0.88f) + lift, P(-half + 0.035f, 0.88f) + lift, normal, VilleMat.RoadSign, new Vector2(0f, 0f), new Vector2((2f * half) - 0.07f, 0.78f));

            // Cadre : deux montants qui descendent jusqu'au sol, traverses haute et basse.
            foreach (var x in new[] { -half, half - 0.035f })
            {
                Slat(b, P(x, 0f), P(x + 0.035f, 0f), up, normal, height + 0.02f, near);
            }

            Slat(b, P(-half, 0.07f), P(half, 0.07f), up, normal, 0.035f, near);
            Slat(b, P(-half, 0.88f), P(half, 0.88f), up, normal, 0.04f, near);
            b.Quad(P(-half, 0.1f) + (lift * 0.5f), P(half, 0.1f) + (lift * 0.5f), P(half, 0.88f) + (lift * 0.5f), P(-half, 0.88f) + (lift * 0.5f), -normal, VilleMat.Wood, default, new Vector2(2f * half, 0.78f));
        }

        b.Bar(new Vector3(-0.2f, 0.45f, -0.1f), new Vector3(-0.2f, 0.45f, 0.1f), 0.003f, VilleMat.Galvanized);
        b.Bar(new Vector3(0.2f, 0.45f, -0.1f), new Vector3(0.2f, 0.45f, 0.1f), 0.003f, VilleMat.Galvanized);
    }

    /// <summary>D'où une planche a été tirée dans son tronc, d'après sa place : deux planches n'ont jamais le même fil.</summary>
    public static Vector2 Trunk(Vector3 at) => new(Vector3.Dot(at, new Vector3(3.17f, 5.71f, 2.39f)), Vector3.Dot(at, new Vector3(1.73f, 4.37f, 6.13f)));

    // Latte de bois : de a à c (bas de la latte), sur la hauteur h le long de up, 2 cm d'épaisseur vers normal. Le fil suit sa longueur (v).
    private static void Slat(VilleMeshBuilder b, Vector3 a, Vector3 c, Vector3 up, Vector3 normal, float h, bool near)
    {
        var thick = normal * 0.02f;
        var top = up * h;
        var w = (c - a).Length();
        var from = Trunk(a);
        if (h > w)
        {
            b.Quad(a + thick, c + thick, c + thick + top, a + thick + top, normal, VilleMat.Wood, from, from + new Vector2(w, h));
        }
        else
        {
            b.Quad(c + thick, c + thick + top, a + thick + top, a + thick, normal, VilleMat.Wood, from, from + new Vector2(h, w));
        }

        b.Quad(c + top, c + top + thick, a + top + thick, a + top, up, VilleMat.Wood, from, from + new Vector2(0.02f, w));
        if (near)
        {
            b.Quad(c, c + thick, c + thick + top, c + top, Vector3.Normalize(c - a), VilleMat.Wood, from, from + new Vector2(0.02f, h));
            b.Quad(a + thick, a, a + top, a + thick + top, Vector3.Normalize(a - c), VilleMat.Wood, from, from + new Vector2(0.02f, h));
        }
    }

    /// <summary>Bac de tri en plastique (canettes, bouteilles), 36 × 95 × 45 cm, face vers z : couvercle bombé, ouverture ronde, pied à l'origine.</summary>
    public static void RecycleBin(VilleMeshBuilder b, bool near)
    {
        var steps = near ? 3 : 1;
        b.RoundedBox(new Vector3(-0.18f, 0f, 0f), new Vector3(0.18f, 0.8f, 0.45f), 0.03f, steps, VilleMat.Own);
        b.RoundedBox(new Vector3(-0.19f, 0.8f, -0.01f), new Vector3(0.19f, 0.95f, 0.46f), 0.05f, steps, VilleMat.Trim);

        // Le noir de l'ouverture, assez en avant du couvercle pour que les deux ne passent pas l'un devant l'autre.
        b.Disc(new Vector3(0f, 0.875f, near ? 0.466f : 0.48f), Vector3.UnitZ, 0.055f, near ? 18 : 8, VilleMat.Void);
        if (near)
        {
            b.Ring(new Vector3(0f, 0.875f, 0.462f), Vector3.UnitZ, 0.06f, 0.007f, 18, VilleMat.Own);
        }
    }
}
