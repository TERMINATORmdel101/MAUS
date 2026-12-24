using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// La ruelle, pour les rayons seulement. <see cref="VilleAlley"/> a son propre maillage, qui n'est pas un <see cref="VilleKitBatch"/> : sans
/// ceci, un reflet passerait au travers de ses murs. Les grandes formes y sont, aux mêmes places : murs, soubassement, climatiseurs, benne,
/// caisses, descentes d'eau, porte, lampes, enseignes. Un reflet lit presque toujours l'image elle-même, texte des néons compris ; ces
/// matières-ci ne servent que pour ce que la caméra ne voit pas. Dès qu'un module montre les murs de la ruelle avec le Kit, elles s'effacent.
/// </summary>
internal static class VilleRayAlley
{
    private const float Centre = (VilleAlley.ZMin + VilleAlley.ZMax) / 2f;

    // Un groupe plus bas n'est pas un mur : des débris au sol, des caisses. Les murs de la ruelle ont de 18 à 21 m.
    private const float WallHeight = 6f;

    /// <summary>Vrai si aucun lot n'a de mur dans la ruelle. Les parcelles voisines s'arrêtent aux siens.</summary>
    public static bool IsMissing(IEnumerable<VilleKitShape> shapes) => !shapes.SelectMany(s => s.Groups).Any(g =>
        g.Min.Z > VilleAlley.ZMin - 1f && g.Max.Z < VilleAlley.ZMax + 1f && g.Max.X > 12f && g.Max.Y > WallHeight);

    public static VilleKitBatch Create()
    {
        const float South = VilleAlley.ZMin;
        const float North = VilleAlley.ZMax;
        const float End = VilleAlley.XEnd;
        var kit = new VilleKitBatch(1f, 2f);
        var group = kit.Group(new Vector3(7.98f, 0f, South - 0.2f), new Vector3(End + 0.2f, 21f, North + 0.2f));

        // Murs (deux couronnements, 18 et 21 m), et leur soubassement de ciment.
        Piece(VilleMat.Brick, default, 0.21f, b =>
        {
            b.Box(new Vector3(7.98f, 0f, South - 0.2f), new Vector3(End, 18f, South), VilleMat.Own);
            b.Box(new Vector3(7.98f, 0f, North), new Vector3(End, 21f, North + 0.2f), VilleMat.Own);
            b.Box(new Vector3(End, 0f, South - 0.2f), new Vector3(End + 0.2f, 18f, North + 0.2f), VilleMat.Own);
        }, top: 18f, dirt: 0.7f);
        Piece(VilleMat.Concrete, default, 0.9f, b =>
        {
            b.Box(new Vector3(8.2f, 0f, South), new Vector3(End, 0.56f, South + 0.03f), VilleMat.Own);
            b.Box(new Vector3(8.2f, 0f, North - 0.03f), new Vector3(End, 0.56f, North), VilleMat.Own);
        }, top: 0.56f, dirt: 0.8f);

        // Tôle : climatiseurs, descentes d'eau.
        Piece(VilleMat.Galvanized, default, 0.4f, b =>
        {
            foreach (var (x, y, wall) in VilleAlley.AirConditioners)
            {
                Around(b, new Vector3(x, y, wall + (Away(wall) * 0.27f)), new Vector3(0.42f, 0.33f, 0.24f));
            }

            foreach (var (x, z) in new[] { (11.3f, South + 0.09f), (13.8f, North - 0.09f), (24.5f, South + 0.09f), (29.2f, North - 0.09f) })
            {
                b.Tube(new Vector3(x, 0.02f, z), new Vector3(x, 15f, z), 0.05f, 0.05f, 10, VilleMat.Own);
            }
        });

        // Tôle et bois peints : benne et ses couvercles, caisses, porte de service.
        Painted(new Vector3(0.05f, 0.11f, 0.08f), b => Around(b, new Vector3(27.4f, 0.7f, South + 0.62f), new Vector3(1.05f, 0.54f, 0.57f)));
        Painted(new Vector3(0.16f, 0.16f, 0.155f), b => Around(b, new Vector3(27.4f, 1.27f, South + 0.64f), new Vector3(1.05f, 0.025f, 0.6f)));
        Painted(new Vector3(0.16f, 0.11f, 0.07f), b =>
        {
            Around(b, new Vector3(10.5f, 0.27f, North - 0.42f), new Vector3(0.38f, 0.27f, 0.32f));
            Around(b, new Vector3(10.62f, 0.72f, North - 0.4f), new Vector3(0.3f, 0.18f, 0.27f));
        });
        Painted(new Vector3(0.07f, 0.11f, 0.12f), b => Around(b, new Vector3(25f, 1.16f, North - 0.045f), new Vector3(0.58f, 1.16f, 0.045f)));

        // Ce qui éclaire : fenêtre de cuisine et imposte, lampes de mur, faces des enseignes à leur lumière moyenne.
        Lit(new Vector3(2.9f, 1.8f, 0.87f), b =>
        {
            Around(b, VilleAlley.KitchenWindow with { Z = South + 0.03f }, new Vector3(0.42f, 0.3f, 0.02f));
            Around(b, new Vector3(25f, 2.2f, North - 0.09f), new Vector3(0.48f, 0.1f, 0.02f));
        });
        Lamp(13f, 3.5f, South, new Vector3(1f, 0.7f, 0.42f));
        Lamp(20.5f, 3.7f, North, new Vector3(1f, 0.66f, 0.38f));
        Lamp(27.2f, 3.4f, South, new Vector3(0.7f, 0.86f, 1f));
        Lamp(25f, 2.8f, North, new Vector3(1f, 0.72f, 0.46f));
        Lit(new Vector3(1f, 0.16f, 0.08f), b => Around(b, new Vector3(8.3f, 3.95f, Centre), new Vector3(0.09f, 0.4f, ((North - South) / 2f) - 0.02f)));
        Lit(new Vector3(0.35f, 1f, 0.5f), b => Around(b, new Vector3(16.1f, 3.5f, North - 0.52f), new Vector3(0.06f, 0.24f, 0.5f)));
        Lit(new Vector3(0.08f, 0.72f, 1f), b => Around(b, new Vector3(22.4f, 3.7f, South + 0.42f), new Vector3(0.06f, 0.85f, 0.34f)));
        Lit(new Vector3(1f, 0.1f, 0.32f), b => Around(b, new Vector3(End - 0.08f, 3.3f, Centre), new Vector3(0.05f, 0.42f, 0.95f)));
        return kit;

        void Piece(float material, Vector3 color, float seed, Action<VilleMeshBuilder> draw, float top = 0f, float dirt = 0f)
        {
            var mesh = kit.Mesh(draw);
            kit.Add(kit.Kind(mesh, mesh, mesh), group, VilleInstance.World(new Vector4(color, top), new Vector4(color, dirt), new Vector4(seed, material, 0f, 0f)));
        }

        void Painted(Vector3 color, Action<VilleMeshBuilder> draw) => Piece(VilleMat.Wood, color * 0.75f, 0.5f, draw);

        void Lit(Vector3 light, Action<VilleMeshBuilder> draw) => Piece(VilleMat.Emissive, light, 0.5f, draw);

        // Une ampoule de 14 cm, la seule chose qu'un rayon perdu trouverait une fois sur cent : sa lumière est étalée sur une surface six fois
        // plus grande. Quand la caméra la voit, c'est l'image qui est lue, à sa vraie taille.
        void Lamp(float x, float y, float wall, Vector3 light) =>
            Lit(light * 2.9f, b => Around(b, new Vector3(x, y, wall + (Away(wall) * 0.13f)), new Vector3(0.175f, 0.175f, 0.06f)));

        static float Away(float wall) => wall < Centre ? 1f : -1f;

        static void Around(VilleMeshBuilder b, Vector3 centre, Vector3 half) => b.Box(centre - half, centre + half, VilleMat.Own);
    }
}
