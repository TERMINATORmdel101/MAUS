using System.Numerics;
using System.Runtime.InteropServices;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Genre d'enseigne.</summary>
internal enum VilleSignKind
{
    /// <summary>Caisson rétroéclairé : plastique translucide, tubes fluorescents derrière, lettres peintes ou découpées dans le film.</summary>
    Lightbox,

    /// <summary>Tubes de néon pliés selon les lettres, sur un panneau de tôle peinte.</summary>
    Neon,
}

/// <summary>Une ligne de texte posée sur la face : centre de la première case, côté d'une case et pas entre deux signes (mètres).</summary>
internal readonly record struct VilleSignLine(string Text, Vector2 First, float Cell, float Pitch, bool Vertical)
{
    public static readonly VilleSignLine None = new(string.Empty, Vector2.Zero, 0f, 1f, false);

    /// <summary>Centre de la case <paramref name="index"/>, sur la face.</summary>
    public Vector2 CellCenter(int index) => Vertical ? First - new Vector2(0f, index * Pitch) : First + new Vector2(index * Pitch, 0f);
}

/// <summary>Données d'une enseigne pour ville_signs.hlsl (SignInfo), même ordre.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VilleSignGpu
{
    public uint Text0;
    public uint Text1;
    public uint Text2;
    public uint Text3;
    public uint Sub0;
    public uint Sub1;
    public uint Sub2;
    public uint Sub3;
    public Vector4 Face;
    public Vector4 Main;
    public Vector4 SubLine;
    public Vector4 Style;
    public Vector4 Ink;
    public Vector4 Ground;
    public Vector4 Accent;
    public Vector4 Wear;
    public Vector4 Stroke;
    public Vector4 Paint;
    public Vector4 Band;

    public const int Stride = 208;
}

/// <summary>
/// Ce qu'une enseigne montre, tiré de son emplacement seul, ou choisi avec lui (<see cref="VilleSignChoice"/>) : genre, texte inventé,
/// couleurs, usure, pannes. Mêmes valeurs à chaque lancement. L'éclairage lit ces couleurs-là (VilleLightList.LitSigns), pas celle de
/// l'emplacement : la rue prend la teinte de ce qu'on voit.
/// </summary>
internal sealed class VilleSignDesign
{
    // Commerces de la rue : une rue de bars et de petits restaurants d'une ville japonaise inventée. Chaque enseigne dit un seul
    // commerce, dans une écriture qu'il emploierait vraiment, et sa petite ligne lui va (étage, entrée, horaires, ce qu'il sert) :
    // jamais de mot pris au hasard dans une autre langue. Aucune marque ni nom propre réel ; les noms des patrons sont des noms de
    // famille courants.
    private static readonly VilleSignTrade[] Trades =
    [
        new("スナック", "SNACK", "SNACK", ["入口", "2F", "3F", "4F", "B1"], true, 3f, OwnerFirst: true),
        new("バー", "BAR", "BAR", ["2F", "3F", "B1", "OPEN", "入口"], true, 2.5f, OwnerFirst: true),
        new("居酒屋", "IZAKAYA", string.Empty, ["生ビール", "入口", "2F", "OPEN"], true, 3f, OwnerFirst: true),
        new("ヤキトリ", "YAKITORI", string.Empty, ["生ビール", "OPEN", "1F"], true, 2f, OwnerFirst: true),
        new("ラーメン", "RAMEN", "RAMEN", ["OPEN", "24H", "1F"], true, 2f, OwnerFirst: true),
        new("スシ", "SUSHI", "SUSHI", ["1F", "OPEN", "2F"], true, 1.2f, OwnerFirst: true),
        new("カレー", "CURRY", "CURRY", ["OPEN", "1F"], true, 0.8f, OwnerFirst: true),
        new("ステーキ", "STEAK", "STEAK", ["OPEN", "2F"], true, 0.6f, OwnerFirst: true),
        new("カラオケ", "KARAOKE", string.Empty, ["24H", "2F", "3F", "OPEN"], false, 1.5f),
        new("ダーツバー", "DARTS BAR", "DARTS", ["2F", "3F", "24H"], false, 0.8f),
        new("ワインバー", "WINE BAR", "WINE", ["2F", "B1", "OPEN"], false, 0.8f),
        new("ホテル", "HOTEL", "HOTEL", ["HOTEL", "ホテル", "入口"], true, 1.2f, OwnerFirst: true),
        new("日本酒", "SAKE", "SAKE", ["SAKE", "2F", "B1"], false, 1f),
        new("酒", "LIQUOR", string.Empty, ["タバコ", "24H"], true, 1.2f),
        new("タバコ", "TOBACCO", string.Empty, ["酒", "24H"], false, 0.8f),
        new("本", "BOOKS", "BOOKS", ["BOOKS", "1F", "2F"], false, 0.6f),
        new("コーヒー", "COFFEE", string.Empty, ["SINCE 1971", "1F", "2F", "OPEN"], true, 1.2f, OwnerFirst: true),
        new("カフェ", "CAFÉ", "CAFÉ", ["OPEN", "1F", "2F"], true, 1.2f),
        new("生ビール", "BEER", "BEER", [], false, 0.8f),
        new("ゲーム", "GAME", "GAME", ["24H", "2F"], false, 0.6f),
        new("コインランドリー", "LAUNDRY", string.Empty, ["24H"], false, 0.5f),
        new(string.Empty, "JAZZ BAR", "JAZZ", ["B1", "2F", "OPEN", "LIVE"], false, 1.2f),
        new(string.Empty, "LIVE MUSIC", "LIVE", ["B1", "OPEN"], false, 0.5f),
        new(string.Empty, "COCKTAILS", string.Empty, ["2F", "3F", "OPEN"], false, 0.5f),
        new(string.Empty, "PIZZA", "PIZZA", ["OPEN", "1F"], false, 0.4f),

        // Clins d'œil français, comme en ont les boulangeries et les bistrots de Tokyo : deux au plus dans toute la rue.
        new(string.Empty, "BOULANGERIE", string.Empty, ["SINCE 1987", "1F", "OPEN"], false, 0.6f, French: true),
        new(string.Empty, "BISTRO", string.Empty, ["2F", "OPEN"], false, 0.5f, French: true),
    ];

    private static readonly string[] Owners =
    [
        "山田", "上田", "大山", "中田", "小田", "山口", "中山", "田中", "山下", "木下", "大木", "小山", "川口", "大川", "小川", "中川", "上山",
    ];

    /// <summary>Au plus tant d'enseignes françaises dans toute la rue.</summary>
    private const int FrenchSigns = 2;

    /// <summary>Distance (m, le long de la rue) sous laquelle un même commerce ou un même nom ne revient pas.</summary>
    private const float Neighbourhood = 45f;

    // Familles de néon : le gaz et le verre donnent quelques teintes vraies, voisines de la couleur de l'emplacement.
    private static readonly Vector3[][] NeonFamilies =
    [
        [new(1f, 0.16f, 0.42f), new(1f, 0.06f, 0.08f), new(1f, 0.3f, 0.62f), new(1f, 0.1f, 0.25f)],
        [new(0.1f, 0.75f, 1f), new(0.12f, 0.38f, 1f), new(0.08f, 0.95f, 0.85f), new(0.3f, 0.6f, 1f)],
        [new(1f, 0.55f, 0.12f), new(1f, 0.78f, 0.18f), new(1f, 0.36f, 0.06f), new(1f, 0.66f, 0.3f)],
        [new(0.45f, 1f, 0.55f), new(0.3f, 1f, 0.22f), new(0.72f, 1f, 0.3f), new(0.2f, 1f, 0.6f)],
        [new(0.7f, 0.3f, 1f), new(0.5f, 0.22f, 1f), new(0.92f, 0.3f, 1f), new(0.62f, 0.4f, 1f)],

        // Blanc froid et jaune citron : jamais choisis par un emplacement, seulement pour casser la palette.
        [new(0.78f, 0.88f, 1f), new(0.92f, 0.94f, 1f), new(0.7f, 0.95f, 1f)],
        [new(1f, 0.92f, 0.2f), new(0.95f, 1f, 0.3f), new(1f, 0.85f, 0.35f)],
    ];

    private static readonly Vector3[] WarmTubes = [new(1f, 0.78f, 0.55f), new(1f, 0.85f, 0.68f), new(1f, 0.72f, 0.45f)];

    // Encres d'un caisson : film coloré ou peinture opaque sur le plastique (filtres, de 0 à 1).
    private static readonly Vector3[] Inks =
    [
        new(0.85f, 0.04f, 0.03f), new(0.04f, 0.42f, 0.16f), new(0.04f, 0.16f, 0.62f), new(0.025f, 0.025f, 0.025f),
        new(0.32f, 0.1f, 0.03f), new(0.95f, 0.36f, 0.02f), new(0.4f, 0.05f, 0.4f), new(0.75f, 0.02f, 0.2f),
    ];

    private static readonly Vector3[] WarmGrounds = [new(1f, 0.93f, 0.8f), new(1f, 0.88f, 0.7f), new(0.98f, 0.95f, 0.88f), new(1f, 0.9f, 0.76f)];

    private static readonly Vector3[] FramePaints =
    [
        new(0.62f, 0.62f, 0.6f), new(0.3f, 0.3f, 0.31f), new(0.035f, 0.035f, 0.04f), new(0.5f, 0.52f, 0.55f), new(0.45f, 0.08f, 0.05f), new(0.06f, 0.14f, 0.3f),
    ];

    private static readonly Vector3[] PanelPaints =
    [
        new(0.012f, 0.012f, 0.013f), new(0.02f, 0.008f, 0.008f), new(0.008f, 0.012f, 0.024f), new(0.009f, 0.018f, 0.012f), new(0.03f, 0.027f, 0.024f),
    ];

    private VilleSignStreet _street = new();

    private VilleSignDesign(VilleSignSlot slot)
    {
        Slot = slot;
    }

    public VilleSignSlot Slot { get; }

    public VilleSignKind Kind { get; private set; }

    /// <summary>Faux : enseigne éteinte (panne, ou fermée pour de bon).</summary>
    public bool Lit { get; private set; }

    /// <summary>Largeur et hauteur de la face (mètres) : l'emplacement entier.</summary>
    public Vector2 FaceSize => Slot.Size;

    /// <summary>Épaisseur du caisson ou du panneau (mètres), de la façade vers la rue, ou d'une face à l'autre en drapeau.</summary>
    public float Depth { get; private set; }

    public VilleSignLine Main { get; private set; } = VilleSignLine.None;

    public VilleSignLine Sub { get; private set; } = VilleSignLine.None;

    /// <summary>Teinte des lettres (filtre d'un caisson, gaz d'un néon) et sa puissance (luminance d'un tube, ou part du fond).</summary>
    public Vector3 Ink { get; private set; }

    public float InkPower { get; private set; }

    /// <summary>Fond : filtre du caisson, ou peinture sombre sous les néons ; luminance du fond allumé.</summary>
    public Vector3 Ground { get; private set; }

    public float GroundLuminance { get; private set; }

    /// <summary>Seconde couleur : bande, sous-titre, tube du cadre.</summary>
    public Vector3 Accent { get; private set; }

    public float AccentPower { get; private set; }

    /// <summary>Peinture du cadre, des côtés et des équerres.</summary>
    public Vector3 Paint { get; private set; }

    /// <summary>Âge, de 0 (neuve) à 1 (très vieille) : rouille, plastique jauni, saleté.</summary>
    public float Age { get; private set; }

    public float Yellowing { get; private set; }

    public float Dirt { get; private set; }

    /// <summary>Encre d'un caisson passée au soleil, de 0 à 0,5 environ : le texte se lit toujours.</summary>
    public float Fade { get; private set; }

    /// <summary>Lettres éteintes, un bit par signe du texte principal.</summary>
    public int DeadLetters { get; private set; }

    /// <summary>Signe dont le tube grésille (-1 : aucun).</summary>
    public int BuzzLetter { get; private set; } = -1;

    /// <summary>Tube fluorescent mort dans un caisson (-1 : aucun).</summary>
    public int DeadTube { get; private set; } = -1;

    /// <summary>Demi-épaisseur des lettres d'un caisson, ou rayon d'un tube de néon (mètres).</summary>
    public float Stroke { get; private set; }

    /// <summary>Bande de couleur d'un caisson, de y0 à y1 sur la face (mètres) ; vide si y1 ≤ y0.</summary>
    public Vector2 Band { get; private set; }

    /// <summary>Retrait du tube ou du filet qui cadre la face (mètres) ; 0 : aucun.</summary>
    public float Border { get; private set; }

    public float Slant { get; private set; }

    /// <summary>Lumière que l'enseigne verse sur la rue, en part de la force de son emplacement (pour le module des lumières).</summary>
    public float LightScale => !Lit ? 0f : Kind == VilleSignKind.Lightbox ? 1f : 0.65f * (1f - (0.5f * BitCount(DeadLetters) / MathF.Max(1f, Main.Text.Length)));

    /// <summary>Tirage de l'enseigne, le même que son clignotement (VilleSignFlicker).</summary>
    public int Seed => Slot.Seed;

    /// <summary>Commerce que l'enseigne annonce : son nom en lettres latines, pour les tests et les autres modules.</summary>
    public string Trade { get; private set; } = string.Empty;

    /// <summary>Noms des patrons qu'une enseigne japonaise peut porter.</summary>
    internal static IReadOnlyList<string> OwnerNames => Owners;

    /// <summary>Le commerce d'après son nom latin (<see cref="Trade"/>).</summary>
    internal static VilleSignTrade TradeNamed(string latin) => Trades.First(t => t.Latin == latin);

    /// <summary>Toutes les enseignes du plan, dans son ordre : un commerce ou un nom déjà vus près de là cèdent la place à d'autres.</summary>
    public static VilleSignDesign[] For(VilleLayout layout)
    {
        var street = new VilleSignStreet();
        return [.. layout.Signs.Select(slot => Create(slot, street))];
    }

    /// <summary>Une enseigne d'après son emplacement : même résultat à chaque appel.</summary>
    public static VilleSignDesign Create(VilleSignSlot slot) => Create(slot, new VilleSignStreet());

    private static VilleSignDesign Create(VilleSignSlot slot, VilleSignStreet street)
    {
        var design = new VilleSignDesign(slot);
        design._street = street;
        design.Draw(new Random(slot.Seed ^ 0x3E19A5));
        return design;
    }

    public VilleSignGpu ToGpu()
    {
        var text = Pack(Main);
        var sub = Pack(Sub);
        return new VilleSignGpu
        {
            Text0 = text[0],
            Text1 = text[1],
            Text2 = text[2],
            Text3 = text[3],
            Sub0 = sub[0],
            Sub1 = sub[1],
            Sub2 = sub[2],
            Sub3 = sub[3],
            Face = new Vector4(FaceSize, (float)Kind, Slot.Seed),
            Main = new Vector4(Main.First, Main.Cell, Main.Pitch),
            SubLine = new Vector4(Sub.First, Sub.Cell, Sub.Pitch),
            Style = new Vector4(Main.Text.Length, Sub.Text.Length, Main.Vertical ? 1f : 0f, Slant),
            Ink = new Vector4(Ink, InkPower),
            Ground = new Vector4(Ground, Lit ? GroundLuminance : 0f),
            Accent = new Vector4(Accent, AccentPower),
            Wear = new Vector4(Yellowing, Dirt, Age, DeadLetters),
            Stroke = new Vector4(Stroke, Fade, BuzzLetter, DeadTube),
            Paint = new Vector4(Paint, Depth),
            Band = new Vector4(Band, Border, Lit ? 1f : 0f),
        };
    }

    private static uint[] Pack(VilleSignLine line) => VilleSignFont.Pack(line.Text, line.Vertical);

    private static int BitCount(int mask) => System.Numerics.BitOperations.PopCount((uint)mask);

    private static T Pick<T>(Random random, T[] items) => items[random.Next(items.Length)];

    // Commerce, texte et petite ligne. Le commerce est tiré parmi neuf d'après son poids : le moins vu jusqu'ici l'emporte, et
    // surtout le moins vu alentour, pour qu'aucune image ne montre deux fois le même commerce ni le même nom.
    private (string Text, string Sub, VilleSignTrade Trade) Words(Random random, bool vertical)
    {
        var z = Slot.Center.Z;
        if (Slot.Choice is { } choice)
        {
            _street.Add(choice.Trade, z);
            _street.Add(choice.Text, z);
            return (choice.Text, choice.Sub, TradeNamed(choice.Trade));
        }

        var best = (Text: string.Empty, Owner: string.Empty, Japanese: false, Trade: Trades[1]);
        var bestScore = float.MaxValue;
        for (var k = 0; k < 40 && (k < 9 || best.Text.Length == 0); k++)
        {
            var trade = Weighted(random);
            if (trade.French && _street.French >= FrenchSigns)
            {
                continue;
            }

            var (text, owner, japanese) = Spell(trade, random, vertical);
            var score = _street.Count(trade.Latin) + (4f * _street.Near(trade.Latin, z, Neighbourhood)) + (3f * _street.Count(text)) + (0.5f * random.NextSingle());
            if (text.Length > 0 && score < bestScore)
            {
                bestScore = score;
                best = (text, owner, japanese, trade);
            }
        }

        if (best.Text.Length == 0)
        {
            best = ("BAR", string.Empty, false, Trades[1]);
        }

        _street.Add(best.Trade.Latin, z);
        _street.Add(best.Text, z);
        if (best.Owner.Length > 0)
        {
            _street.Add(best.Owner, z);
        }

        if (best.Trade.French)
        {
            _street.French++;
        }

        // Petite ligne : jamais le texte lui-même, rien de long sur une enseigne étroite.
        var text0 = best.Text;
        string[] subs = [.. best.Trade.Subs.Where(s => !text0.Contains(s, StringComparison.Ordinal) && (!vertical || s.Length <= 4))];
        var sub = subs.Length > 0 && random.NextSingle() < 0.6f ? Pick(random, subs) : string.Empty;
        return (best.Text, sub, best.Trade);
    }

    private static VilleSignTrade Weighted(Random random)
    {
        var roll = random.NextSingle() * Trades.Sum(t => t.Weight);
        foreach (var trade in Trades)
        {
            roll -= trade.Weight;
            if (roll < 0f)
            {
                return trade;
            }
        }

        return Trades[^1];
    }

    // Le nom d'un commerce : en japonais le plus souvent, avec le nom du patron devant ou derrière ; en lettres latines sinon. Une
    // enseigne haute s'écrit de haut en bas, sept signes au plus. Vide si ce commerce ne peut pas s'écrire sur cette enseigne.
    private (string Text, string Owner, bool Japanese) Spell(VilleSignTrade trade, Random random, bool vertical)
    {
        var japanese = trade.Kana.Length > 0 && (trade.Latin.Length == 0 || random.NextSingle() < 0.72f);
        if (vertical && !japanese && trade.Upright.Length == 0)
        {
            japanese = trade.Kana.Length > 0;
        }

        if (!japanese)
        {
            return (vertical ? trade.Upright : trade.Latin, string.Empty, false);
        }

        var owner = trade.Named && random.NextSingle() < 0.7f ? Owner(random) : string.Empty;
        var text = owner.Length == 0 ? trade.Kana : !trade.OwnerFirst || random.NextSingle() < 0.65f ? trade.Kana + " " + owner : owner + trade.Kana;
        if (vertical)
        {
            text = text.Replace(" ", string.Empty, StringComparison.Ordinal);
            if (text.Length > 7)
            {
                (text, owner) = (trade.Kana, string.Empty);
            }

            if (text.Length > 7)
            {
                return (trade.Upright, string.Empty, false);
            }
        }

        return (text, owner, true);
    }

    // Nom du patron : le moins vu, surtout alentour.
    private string Owner(Random random)
    {
        var z = Slot.Center.Z;
        var best = Pick(random, Owners);
        for (var k = 0; k < 6; k++)
        {
            var other = Pick(random, Owners);
            if (_street.Count(other) + (4 * _street.Near(other, z, Neighbourhood)) < _street.Count(best) + (4 * _street.Near(best, z, Neighbourhood)))
            {
                best = other;
            }
        }

        return best;
    }

    private void Draw(Random random)
    {
        var warm = MathF.Min(Slot.Color.X, MathF.Min(Slot.Color.Y, Slot.Color.Z)) > 0.4f;
        var roll = random.NextSingle();
        Kind = Slot.Choice?.Kind ?? (warm ? (roll < 0.8f ? VilleSignKind.Lightbox : VilleSignKind.Neon) : (roll < 0.66f ? VilleSignKind.Neon : VilleSignKind.Lightbox));
        Lit = random.NextSingle() >= 0.08f;
        Age = MathF.Pow(random.NextSingle(), 0.8f);
        Yellowing = Kind == VilleSignKind.Lightbox ? Age * (0.3f + (0.7f * random.NextSingle())) : 0f;
        Dirt = 0.15f + (0.85f * Age * random.NextSingle());
        Slant = random.NextSingle() < 0.2f ? 0.18f : 0f;
        Paint = Pick(random, FramePaints);

        var family = NeonFamilies[Math.Clamp(FamilyOf(Slot.Color), 0, NeonFamilies.Length - 1)];
        if (Kind == VilleSignKind.Neon)
        {
            // À plat, le panneau passe devant le bandeau des boutiques (7 cm) : ses tubes ne flottent jamais sur la façade.
            Depth = Slot.Across ? 0.07f + (0.03f * random.NextSingle()) : 0.1f + (0.03f * random.NextSingle());
            // Un néon sur deux garde la famille de son emplacement, les autres prennent n'importe quel gaz : l'éclairage suit la teinte
            // des tubes (VilleLighting.LitSigns), la rue ne répète pas sa palette.
            var anyGas = NeonFamilies[random.Next(NeonFamilies.Length)];
            Ink = warm ? (random.NextSingle() < 0.7f ? Pick(random, WarmTubes) : Pick(random, anyGas)) : Pick(random, random.NextSingle() < 0.5f ? family : anyGas);
            Accent = random.NextSingle() < 0.5f ? Ink : Pick(random, NeonFamilies[random.Next(NeonFamilies.Length)]);
            InkPower = TubePower(Ink, 7f + (6f * random.NextSingle()));
            AccentPower = TubePower(Accent, 6f + (5f * random.NextSingle()));
            Ground = Pick(random, PanelPaints) * (0.6f + (0.7f * random.NextSingle()));
            Stroke = 0.0055f + (0.002f * random.NextSingle());
            Border = random.NextSingle() < 0.45f ? 0.05f + (0.04f * random.NextSingle()) : 0f;
            if (random.NextSingle() < 0.3f)
            {
                DeadLetters = 1 << random.Next(16);
            }

            if (random.NextSingle() < 0.25f)
            {
                BuzzLetter = random.Next(16);
            }
        }
        else
        {
            Depth = Slot.Across ? 0.18f + (0.07f * random.NextSingle()) : 0.12f + (0.08f * random.NextSingle());
            if (warm)
            {
                // Fond blanc chaud et lettres de couleur ; parfois fond jaune et lettres noires.
                var yellow = random.NextSingle() < 0.12f;
                Ground = yellow ? new Vector3(1f, 0.74f, 0.12f) : Pick(random, WarmGrounds);
                Ink = yellow ? Inks[3] : Pick(random, Inks);
                Accent = Pick(random, Inks);
                GroundLuminance = (yellow ? 2.4f : 1.5f + (0.8f * random.NextSingle())) * (1f - (0.3f * Age));
            }
            else
            {
                // Fond coloré, lettres blanches : la couleur reste vive parce que le fond reste sous 1,2 de luminance.
                // Fond plus dense que les lettres : elles se lisent en clair sur la couleur, sans dépasser de beaucoup le seuil du halo.
                // Teinte resserrée (carré des composantes) : un film coloré filtre plus qu'un tube ne brille.
                var hue = Pick(random, family);
                Ground = Vector3.Normalize(hue * hue) * 0.8f;
                Ink = new Vector3(0.62f, 0.6f, 0.56f);
                Accent = Pick(random, WarmGrounds);
                // Un diaphragme sous les caissons blancs : à plus, la couleur saturée sort en aplat brûlé, sans le modelé des tubes.
                GroundLuminance = (1.5f + (0.6f * random.NextSingle())) * (1f - (0.25f * Age));
            }

            InkPower = 1f;
            AccentPower = 1f;

            // Encre passée au soleil sur les vieux caissons : le rouge vire au rose, le noir au gris.
            Fade = Age > 0.45f ? (Age - 0.45f) * (0.3f + (0.6f * random.NextSingle())) : 0f;
            Border = random.NextSingle() < 0.35f ? 0.05f + (0.03f * random.NextSingle()) : 0f;
            if (random.NextSingle() < 0.22f)
            {
                DeadTube = random.Next(4);
            }
        }

        if (Slot.Choice is { } choice)
        {
            Choose(choice);
        }

        Layout(random);
    }

    // Une enseigne choisie à la main : allumée, son genre, sa teinte, son âge et ses pannes remplacent ceux du tirage.
    private void Choose(VilleSignChoice choice)
    {
        (Lit, DeadLetters, BuzzLetter, DeadTube) = (true, 0, -1, choice.DeadTube);
        Age = choice.Age;
        Dirt = 0.15f + (0.5f * Age);
        Border = choice.Framed ? 0.07f : 0f;
        if (Kind == VilleSignKind.Neon)
        {
            (Ink, Accent) = (choice.Tint, choice.Tint);
            InkPower = TubePower(Ink, 9f);
            AccentPower = TubePower(Accent, 7f);
            return;
        }

        Yellowing = Age * 0.6f;
        Fade = MathF.Max(0f, Age - 0.45f) * 0.3f;
        if (MathF.Min(Slot.Color.X, MathF.Min(Slot.Color.Y, Slot.Color.Z)) > 0.4f)
        {
            (Ink, Accent) = (choice.Tint, choice.Tint);
        }
        else
        {
            Ground = Vector3.Normalize(choice.Tint * choice.Tint) * 0.8f;
        }
    }

    // Pictogramme d'après le commerce : une tasse pour le café, un bol pour les nouilles, une étoile pour la nuit ; rien sinon.
    private static char Icon(VilleSignTrade trade) => trade.Latin switch
    {
        "COFFEE" or "CAFÉ" => '☕',
        "RAMEN" => '◒',
        "SNACK" or "BAR" or "KARAOKE" or "JAZZ BAR" or "COCKTAILS" => '★',
        _ => '\0',
    };

    // Famille de néon la plus proche de la couleur de l'emplacement.
    private static int FamilyOf(Vector3 color)
    {
        var best = 0;
        var distance = float.MaxValue;
        for (var i = 0; i < NeonFamilies.Length; i++)
        {
            var d = Vector3.DistanceSquared(NeonFamilies[i][0], color);
            if (d < distance)
            {
                distance = d;
                best = i;
            }
        }

        return best;
    }

    // Puissance d'un tube : jamais sous 1,4 de luminance, même en bleu ou rouge profond (échelle de PLAN.md).
    private static float TubePower(Vector3 color, float power)
    {
        var gas = new Vector3(MathF.Pow(color.X, 1.3f), MathF.Pow(color.Y, 1.3f), MathF.Pow(color.Z, 1.3f));
        var luminance = Vector3.Dot(gas, new Vector3(0.2126f, 0.7152f, 0.0722f)) * power * 0.75f;
        return luminance < 1.6f ? power * 1.6f / MathF.Max(luminance, 1e-3f) : power;
    }

    // Texte et mise en page : une ligne principale, et souvent une petite ligne ou une bande.
    private void Layout(Random random)
    {
        var size = FaceSize;
        var lip = Kind == VilleSignKind.Lightbox ? 0.04f : 0f;
        var margin = lip + MathF.Max(Border + 0.04f, 0.05f + (0.06f * MathF.Min(size.X, size.Y)));
        var tall = size.Y > size.X * 1.3f;
        // Enseigne haute et étroite : texte vertical, japonais ou capitales empilées.
        var vertical = tall;
        var (text, sub, trade) = Words(random, vertical);
        Trade = trade.Latin;

        // Long bandeau lumineux : un pictogramme de chaque côté du texte, et un filet de couleur en bas s'il n'a pas de petite ligne,
        // pour qu'il ne reste pas de grand blanc uni.
        var fascia = !vertical && Kind == VilleSignKind.Lightbox && size.X > 4.5f * size.Y;
        if (fascia && text.Length <= 12 && Icon(trade) != '\0' && random.NextSingle() < 0.7f)
        {
            var icon = Icon(trade);
            text = icon + " " + text + " " + icon;
        }

        var inner = new Vector2(size.X - (2f * margin), size.Y - (2f * margin));
        var top = size.Y - margin;
        var bottom = margin;
        if (fascia && sub.Length == 0)
        {
            var stripe = MathF.Max(0.06f, 0.13f * size.Y);
            Band = new Vector2(lip, lip + stripe);
            bottom = Band.Y + (0.3f * margin);
        }
        var subBox = (Origin: Vector2.Zero, Size: Vector2.Zero);
        var bandAtTop = false;
        if (sub.Length > 0)
        {
            var subHeight = MathF.Min(0.28f * inner.Y, MathF.Max(0.12f, 0.16f * inner.Y));
            if (vertical)
            {
                subHeight = MathF.Min(subHeight, inner.X * 0.45f);
            }

            var bandRoll = Kind == VilleSignKind.Lightbox && random.NextSingle() < 0.5f;
            var subAtTop = vertical && random.NextSingle() < 0.6f;
            float lineY;
            if (bandRoll)
            {
                var bandHeight = subHeight * 1.6f;
                Band = subAtTop ? new Vector2(size.Y - lip - bandHeight, size.Y - lip) : new Vector2(lip, lip + bandHeight);
                lineY = (Band.X + Band.Y) / 2f;
                bandAtTop = subAtTop;
                if (subAtTop)
                {
                    top = Band.X - (0.4f * margin);
                }
                else
                {
                    bottom = Band.Y + (0.4f * margin);
                }
            }
            else
            {
                lineY = subAtTop ? top - (subHeight / 2f) : bottom + (subHeight / 2f);
                if (subAtTop)
                {
                    top -= subHeight * 1.35f;
                }
                else
                {
                    bottom += subHeight * 1.35f;
                }
            }

            subBox = (new Vector2(margin, lineY - (subHeight / 2f)), new Vector2(inner.X, subHeight));
            Sub = Fit(sub, subBox.Origin, subBox.Size, false, 0f, 0.5f, random);
        }

        // Inclinaison : capitales latines couchées seulement.
        if (vertical || text.Any(VilleSignFont.IsSquare))
        {
            Slant = 0f;
        }

        Main = Fit(text, new Vector2(margin, bottom), new Vector2(inner.X, top - bottom), vertical, Slant, random.NextSingle() < 0.75f ? 0.5f : 0f, random);

        // La petite ligne reste petite : jamais plus de 55 % de la taille des signes du texte, sur sa ligne. Fit tire encore sa taille
        // entre 82 et 100 % de la place : la boîte se resserre d'autant.
        for (var k = 0; k < 8 && Sub.Text.Length > 0 && Sub.Cell > 0.55f * Main.Cell; k++)
        {
            var height = subBox.Size.Y * 0.82f * 0.55f * Main.Cell / Sub.Cell;
            subBox = (subBox.Origin + new Vector2(0f, (subBox.Size.Y - height) / 2f), new Vector2(subBox.Size.X, height));
            Sub = Fit(sub, subBox.Origin, subBox.Size, false, 0f, 0.5f, random);
        }

        // Une bande qui porte la petite ligne se resserre sur elle, contre son bord : pas de grand blanc vide au-dessus du texte.
        if (Sub.Text.Length > 0 && Band.Y > Band.X)
        {
            var glyph = Sub.Cell * (Sub.Text.Any(VilleSignFont.IsSquare) ? VilleSignFont.SquareHeight : VilleSignFont.LatinHeight);
            var height = MathF.Min(Band.Y - Band.X, MathF.Max(2.1f * glyph, 0.1f));
            var band = bandAtTop ? new Vector2(Band.Y - height, Band.Y) : new Vector2(Band.X, Band.X + height);
            Sub = Sub with { First = Sub.First + new Vector2(0f, ((band.X + band.Y) / 2f) - ((Band.X + Band.Y) / 2f)) };
            Band = band;
        }

        // Lettre éteinte ou qui grésille : toujours un vrai signe du texte, jamais une espace ni une case vide.
        // Ni le trait d'allongement ni un pictogramme : seul, le mot se lirait comme une faute.
        int[] letters = [.. Enumerable.Range(0, text.Length).Where(i => text[i] is not ' ' and not 'ー' and not '☕' and not '◒' and not '★')];
        if (DeadLetters != 0)
        {
            DeadLetters = letters.Length > 2 ? 1 << letters[BitOperations.TrailingZeroCount(DeadLetters) % letters.Length] : 0;
        }

        if (BuzzLetter >= 0)
        {
            BuzzLetter = letters.Length > 0 ? letters[BuzzLetter % letters.Length] : -1;
        }
        var cellHeight = Main.Cell * (Main.Text.Any(VilleSignFont.IsSquare) ? VilleSignFont.SquareHeight : VilleSignFont.LatinHeight);
        // Lettrage maigre ou gras d'un caisson à l'autre ; les kanji, plus serrés, restent assez maigres pour ne pas boucher.
        var weight = Main.Text.Any(VilleSignFont.IsSquare) ? 0.045f + (0.03f * random.NextSingle()) : 0.045f + (0.06f * random.NextSingle());
        Stroke = Kind == VilleSignKind.Lightbox ? Main.Cell * weight : MathF.Min(Stroke, MathF.Max(0.003f, cellHeight * 0.035f));
    }

    // Plus grande taille de texte qui tient dans la boîte (coin bas gauche, taille), d'après l'encombrement réel des signes, accents et
    // inclinaison compris ; align : 0 à gauche (ou en haut), 0,5 au centre.
    private static VilleSignLine Fit(string text, Vector2 origin, Vector2 box, bool vertical, float slant, float align, Random random)
    {
        // Écriture japonaise si aucun signe latin : un pictogramme seul ne change pas l'espacement des lettres.
        var latin = text.Where(c => c != ' ' && !VilleSignFont.IsSquare(c)).ToArray();
        var square = latin.Length == 0;
        var n = text.Length;
        var letters = (square ? text : new string(latin)).SelectMany(c => VilleSignFont.Strokes(VilleSignFont.Code(c, vertical)).SelectMany(s => s)).ToArray();
        var letterSize = letters.Length > 0 ? letters.Aggregate(Vector2.Max) - letters.Aggregate(Vector2.Min) : Vector2.Zero;
        var points = text.SelectMany(c => VilleSignFont.Strokes(VilleSignFont.Code(c, vertical)).SelectMany(s => s)).Select(p => p - new Vector2(0.5f)).ToArray();
        var min = points.Length > 0 ? points.Aggregate(Vector2.Min) : Vector2.Zero;
        var max = points.Length > 0 ? points.Aggregate(Vector2.Max) : Vector2.Zero;
        var shear = new Vector2(MathF.Min(min.Y * slant, max.Y * slant), MathF.Max(min.Y * slant, max.Y * slant));
        min.X += shear.X;
        max.X += shear.Y;
        var size = max - min;
        float pitch;
        if (vertical)
        {
            // Capitales empilées : un interligne franc, sinon les lettres se touchent et se lisent mal.
            pitch = MathF.Max(letterSize.Y + (square ? 0.06f : 0.2f), square ? 0.8f + (0.12f * random.NextSingle()) : 0.82f + (0.08f * random.NextSingle()));
        }
        else
        {
            pitch = MathF.Max(letterSize.X + 0.08f, square ? 0.8f + (0.14f * random.NextSingle()) : 0.5f + (0.12f * random.NextSingle()));
        }

        var length = ((n - 1) * pitch) + (vertical ? size.Y : size.X);
        var cell = MathF.Min((vertical ? box.X : box.Y) / MathF.Max(vertical ? size.X : size.Y, 0.05f), (vertical ? box.Y : box.X) / length);

        // Le bloc n'occupe pas toujours toute la place : des lettres plus petites sur les grands caissons.
        cell = MathF.Max(0.01f, cell * (0.82f + (0.18f * random.NextSingle())));
        var slack = (vertical ? box.Y : box.X) - (length * cell);
        if (vertical)
        {
            var y = origin.Y + box.Y - (slack * align) - (max.Y * cell);
            return new VilleSignLine(text, new Vector2(origin.X + (box.X / 2f) - ((min.X + max.X) / 2f * cell), y), cell, pitch * cell, true);
        }

        var x = origin.X + (slack * align) - (min.X * cell);
        return new VilleSignLine(text, new Vector2(x, origin.Y + (box.Y / 2f) - ((min.Y + max.Y) / 2f * cell)), cell, pitch * cell, false);
    }
}

/// <summary>
/// Un commerce de la rue : nom japonais (vide : il ne s'écrit qu'en lettres latines), nom latin, mot court pour une enseigne haute
/// (vide : aucun), petites lignes qui lui vont, s'il prend le nom du patron (devant le sien aussi : OwnerFirst), et son poids dans la rue.
/// </summary>
internal sealed record VilleSignTrade(string Kana, string Latin, string Upright, string[] Subs, bool Named, float Weight, bool OwnerFirst = false, bool French = false);

/// <summary>Ce que la rue montre déjà : commerces et noms, avec leur place le long de la rue (z).</summary>
internal sealed class VilleSignStreet
{
    private readonly List<(string Word, float Z)> _seen = [];

    public int French { get; set; }

    public int Count(string word) => _seen.Count(s => s.Word == word);

    public int Near(string word, float z, float reach) => _seen.Count(s => s.Word == word && MathF.Abs(s.Z - z) < reach);

    public void Add(string word, float z) => _seen.Add((word, z));
}
