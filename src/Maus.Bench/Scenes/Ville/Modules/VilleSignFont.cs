using System.Globalization;
using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Écriture des enseignes, dessinée ici trait par trait, sans police reprise : capitales latines, chiffres, accents français,
/// quelques katakana et kanji simples, et trois pictogrammes. Un signe est une suite de lignes brisées, comme un tube de néon plié ;
/// le même tracé donne les tubes en relief de près et la carte de distance que peint le shader (<see cref="Bake"/>).
/// </summary>
internal static class VilleSignFont
{
    /// <summary>Côté d'une case de la carte, en pixels.</summary>
    public const int CellPixels = 128;

    public const int Columns = 16;

    public const int Rows = 8;

    /// <summary>Portée de la distance fine (canal R) et large (canal G), en côtés de case : mêmes valeurs que ville_signs.hlsl.</summary>
    public const float FineRange = 0.12f;

    public const float BroadRange = 0.5f;

    /// <summary>Hauteur des capitales latines et des signes japonais, en côtés de case.</summary>
    public const float LatinHeight = 0.6f;

    public const float SquareHeight = 0.706f;

    // Tracés. Latin : boîte de 4 sur 6 ; japonais et pictogrammes : boîte de 6 sur 6. « x,y » est un point, « | » coupe le tube,
    // « @cx,cy,rx,ry,a0,a1 » ajoute un arc d'ellipse, angles en degrés, dans le sens de a0 vers a1.
    private static readonly (char Glyph, bool Square, string Strokes)[] Table =
    [
        ('A', false, "0,0 2,6 4,0 | 0.65,2 3.35,2"),
        ('B', false, "0,0 0,6 2.4,6 @2.4,4.5,1.4,1.5,90,-90 0,3 | 0,3 2.5,3 @2.5,1.5,1.5,1.5,90,-90 0,0"),
        ('C', false, "@2,3,2,3,48,312"),
        ('D', false, "0,0 0,6 1.6,6 @1.6,3,2.4,3,90,-90 0,0"),
        ('E', false, "4,6 0,6 0,0 4,0 | 0,3 3,3"),
        ('F', false, "4,6 0,6 0,0 | 0,3 3,3"),
        ('G', false, "@2,3,2,3,45,360 2.2,3"),
        ('H', false, "0,0 0,6 | 4,0 4,6 | 0,3 4,3"),
        ('I', false, "2,0 2,6 | 1,6 3,6 | 1,0 3,0"),
        ('J', false, "4,6 4,1.5 @2,1.5,2,1.5,0,-180"),
        ('K', false, "0,0 0,6 | 4,6 0,2.2 | 1.3,3.4 4,0"),
        ('L', false, "0,6 0,0 4,0"),
        ('M', false, "-0.3,0 -0.3,6 2,2.2 4.3,6 4.3,0"),
        ('N', false, "0,0 0,6 4,0 4,6"),
        ('O', false, "@2,3,2,3,0,360"),
        ('P', false, "0,0 0,6 2.5,6 @2.5,4.5,1.5,1.5,90,-90 0,3"),
        ('Q', false, "@2,3,2,3,0,360 | 2.6,1.2 4.2,-0.3"),
        ('R', false, "0,0 0,6 2.5,6 @2.5,4.5,1.5,1.5,90,-90 0,3 | 2,3 4,0"),
        ('S', false, "@2,4.5,1.9,1.5,20,270 @2,1.5,2,1.5,90,-160"),
        ('T', false, "0,6 4,6 | 2,6 2,0"),
        ('U', false, "0,6 0,2 @2,2,2,2,180,360 4,6"),
        ('V', false, "0,6 2,0 4,6"),
        ('W', false, "-0.4,6 0.8,0 2,4.2 3.2,0 4.4,6"),
        ('X', false, "0,0 4,6 | 0,6 4,0"),
        ('Y', false, "0,6 2,3 4,6 | 2,3 2,0"),
        ('Z', false, "0,6 4,6 0,0 4,0"),
        ('0', false, "@2,3,1.8,3,0,360"),
        ('1', false, "1,4.6 2.2,6 2.2,0 | 1,0 3.4,0"),
        ('2', false, "@2,4.3,1.8,1.7,150,-35 0.1,0 4,0"),
        ('3', false, "@2,4.5,1.8,1.5,150,-90 @2,1.5,1.9,1.5,90,-150"),
        ('4', false, "3,0 3,6 0,1.8 4,1.8"),
        ('5', false, "3.8,6 0.4,6 0.2,3.3 @1.9,1.9,1.9,1.8,130,-150"),
        ('6', false, "@2,3,2,3,60,190 @2,1.8,1.95,1.8,180,540"),
        ('7', false, "0,6 4,6 1.5,0"),
        ('8', false, "@2,4.5,1.6,1.5,-90,270 @2,1.5,1.9,1.5,90,450"),
        ('9', false, "@2,4.2,1.9,1.8,0,360 | 3.9,4.2 3.9,1.5 @2.2,1.5,1.7,1.5,0,-150"),
        ('-', false, "1,3 3,3"),
        ('.', false, "@2,0.3,0.25,0.25,0,360"),
        (':', false, "@2,0.6,0.25,0.25,0,360 | @2,3.6,0.25,0.25,0,360"),
        ('\'', false, "2,6 1.7,4.8"),
        ('!', false, "2,6 2,1.8 | @2,0.3,0.25,0.25,0,360"),
        ('&', false, "4,0 0.8,3.8 @1.8,4.8,1,1.1,225,-45 0.6,1.6 @1.8,1.4,1.3,1.4,180,320 4,2.6"),
        ('/', false, "0.5,0 3.5,6"),
        ('+', false, "2,0.6 2,5.4 | -0.4,3 4.4,3"),
        ('É', false, "4,6 0,6 0,0 4,0 | 0,3 3,3 | 1.8,6.6 2.8,7.4"),
        ('È', false, "4,6 0,6 0,0 4,0 | 0,3 3,3 | 1.2,7.4 2.2,6.6"),
        ('Ê', false, "4,6 0,6 0,0 4,0 | 0,3 3,3 | 1,6.7 2,7.5 3,6.7"),
        ('À', false, "0,0 2,6 4,0 | 0.65,2 3.35,2 | 1.4,7.4 2.4,6.6"),
        ('Ô', false, "@2,3,2,3,0,360 | 1,6.7 2,7.5 3,6.7"),
        ('Ç', false, "@2,3,2,3,48,312 | 2,0 2.2,-0.6 1.6,-1"),

        ('ラ', true, "1,5.6 5,5.6 | 0.8,3.8 5,3.8 4.6,2 3,0.6 1,0"),
        ('ー', true, "0.4,3 5.6,3"),
        ('｜', true, "3,5.6 3,0.4"),
        ('メ', true, "4.6,5.6 3.4,2.8 1.4,0.8 0.4,0.3 | 1.4,3.8 5,0.8"),
        ('ン', true, "0.7,5 2.5,4.4 | 0.8,0.5 2.8,1.4 4.3,2.9 5.4,4.8"),
        ('カ', true, "0.6,4.2 4.8,4.2 4.6,1.6 3.8,0.4 2.8,0.6 | 2.6,5.8 2.4,3 1.6,1.2 0.4,0"),
        ('オ', true, "0.4,4.4 5.6,4.4 | 3.6,5.8 3.6,0 2.6,0.4 | 3.4,3.6 0.4,0.8"),
        ('ケ', true, "1.8,5.8 1.2,4.2 0.2,2.8 | 1.4,4.4 5.6,4.4 | 3.8,4.4 3.4,2 1.8,0"),
        ('バ', true, "2,4.6 1.2,2.2 0.2,0.6 | 3.6,4.6 4.8,2.4 5.6,0.6 | 4.8,5.8 5.2,5 | 5.5,6 5.9,5.2"),
        ('ホ', true, "0.6,4.2 5.4,4.2 | 3,5.8 3,0 2.4,0.3 | 1.6,2.6 0.4,0.8 | 4.2,2.6 5.6,0.8"),
        ('テ', true, "1.2,5.6 4.8,5.6 | 0.4,3.8 5.6,3.8 | 3,3.8 3,2 1.8,0.2"),
        ('ル', true, "1.8,5.4 1.8,2.6 0.4,0.2 | 3.4,5.4 3.4,0.6 5.6,2.2"),
        ('フ', true, "0.6,5 5,5 4.4,2.8 2.4,0.2"),
        ('ェ', true, "1.4,3.6 4.6,3.6 | 3,3.6 3,0.8 | 1,0.8 5,0.8"),
        ('ス', true, "1,5.2 4.6,5.2 3.4,3 1.6,1 0.2,0.2 | 3,2.6 5.4,0.4"),
        ('シ', true, "1,5.2 2,4.6 | 0.6,3.6 1.6,3 | 0.8,0.4 3.2,1.6 5.4,4.8"),
        ('ナ', true, "0.4,4 5.6,4 | 3.4,5.8 3.4,2.6 2.6,1 1.2,0.2"),
        ('ッ', true, "1.4,3.4 1.8,2.4 | 2.8,3.6 3.2,2.6 | 4.6,3.6 4.2,1.6 2.4,0.2"),
        ('ク', true, "2.2,5.8 1,3.8 | 1.6,4.8 5,4.8 4.4,2.4 2.8,0.8 1.2,0"),
        ('コ', true, "0.8,4.8 5,4.8 5,0.8 0.8,0.8"),
        ('ヒ', true, "1.2,5.6 1.2,1 2,0.6 5.2,0.6 | 1.2,3.4 4.6,4.2"),
        ('ト', true, "2,5.8 2,0 | 2,3.6 5,2.4"),
        ('キ', true, "0.8,4.4 5,4.8 | 0.4,2.6 5.6,3 | 2.6,5.8 3.2,0"),
        ('ヨ', true, "0.8,5.2 5,5.2 5,0.4 0.8,0.4 | 1,2.8 5,2.8"),
        ('ミ', true, "1.4,5.4 4.4,4.6 | 1.6,3.4 4,2.8 | 0.8,1.4 4.8,0.4"),
        ('タ', true, "2.4,5.8 0.6,3.4 | 1.6,4.8 5,4.8 4.2,2.4 2.4,0.6 0.8,0 | 1.8,3 4,1.8"),
        ('イ', true, "5,5.6 3,3.6 0.6,2.2 | 3,3.8 3,0"),
        ('酒', true, "0.4,5.4 1,4.8 | 0.2,3.6 1,3 | 0.2,0.4 1.2,2.2 | 1.8,5.6 5.9,5.6 | 2.2,4.4 2.2,0 | 2.2,4.4 5.6,4.4 5.6,0 | 3.3,5.6 3.3,2.7 2.4,2.6 | 4.5,5.6 4.5,2.7 5.4,2.6 | 2.2,1.6 5.6,1.6 | 2.2,0.2 5.6,0.2"),
        ('本', true, "0.3,4.4 5.7,4.4 | 3,5.9 3,0 | 3,4.4 0.4,1 | 3,4.4 5.6,1 | 1.8,1.4 4.2,1.4"),
        ('日', true, "1,5.6 1,0 | 1,5.6 5,5.6 5,0 | 1,2.9 5,2.9 | 1,0.2 5,0.2"),
        ('中', true, "0.6,4.4 0.6,1.6 | 0.6,4.4 5.4,4.4 5.4,1.6 | 0.6,1.8 5.4,1.8 | 3,5.9 3,0"),
        ('大', true, "0.3,3.8 5.7,3.8 | 3,5.9 3,3.8 2,1.6 0.3,0 | 3.2,3.4 4.2,1.6 5.8,0.2"),
        ('小', true, "3,5.9 3,0.2 2.4,0.6 | 1.6,4 0.4,1.2 | 4.4,4 5.6,1.6"),
        ('山', true, "3,5.6 3,0.4 | 0.6,3.8 0.6,0.4 5.4,0.4 5.4,3.8"),
        ('口', true, "1,5 1,0.6 | 1,5 5,5 5,0.6 | 1,0.8 5,0.8"),
        ('入', true, "1.6,5.6 3,4.6 | 3,4.6 0.4,0.2 | 3,4.6 5.6,0.2"),
        ('ロ', true, "0.9,4.8 0.9,0.5 | 0.9,4.8 5.1,4.8 5.1,0.5 | 0.9,0.7 5.1,0.7"),
        ('田', true, "0.8,5.4 0.8,0.4 | 0.8,5.4 5.2,5.4 5.2,0.4 | 0.8,2.9 5.2,2.9 | 0.8,0.6 5.2,0.6 | 3,5.4 3,0.6"),
        ('上', true, "3,5.8 3,0.4 | 3,3.2 5,3.2 | 0.4,0.4 5.6,0.4"),
        ('下', true, "0.4,5.4 5.6,5.4 | 3,5.4 3,0 | 3,3.8 4.8,2.6"),
        ('円', true, "1,5.4 1,0 | 1,5.4 5,5.4 5,0 4.2,0.2 | 3,5.4 3,2.6 | 1,2.6 5,2.6"),
        ('二', true, "1,4.4 5,4.4 | 0.4,1.2 5.6,1.2"),
        ('十', true, "0.4,3.4 5.6,3.4 | 3,5.8 3,0"),

        // De quoi écrire de vrais mots de la rue : ヤキトリ, 生ビール, 居酒屋, ゲーム, コインランドリー, et des noms en 川 et 木.
        ('ヤ', true, "0.4,3.4 5.4,4.5 4.3,3 | 1.8,5.8 3,0"),
        ('リ', true, "1.6,5.2 1.6,2.2 | 4.4,5.6 4.4,2.6 3.6,1 2,0"),
        ('ビ', true, "0.8,5.6 0.8,1 1.6,0.6 4.8,0.6 | 0.8,3.4 4,4.2 | 4.6,5.8 4.9,5 | 5.4,6 5.8,5.2"),
        ('ム', true, "2.8,5.8 0.6,0.8 5,1.4 | 4,3 5.6,0.4"),
        ('ゲ', true, "1.8,5.8 1.2,4.2 0.2,2.8 | 1.4,4.4 4.6,4.4 | 3.4,4.4 3,2 1.6,0 | 4.4,5.8 4.8,5.1 | 5.2,5.9 5.6,5.2"),
        ('ド', true, "2,5.8 2,0 | 2,3.6 4.6,2.4 | 3.8,5.8 4.2,5 | 4.8,5.9 5.2,5.1"),
        ('レ', true, "1.6,5.6 1.6,0.6 5.4,3.2"),
        ('ワ', true, "1,5 1,3.6 | 1,5 5,5 4.4,2.6 2.2,0.2"),
        ('ツ', true, "0.8,4.4 1.4,3 | 2.6,4.8 3,3.4 | 5.2,4.8 4.6,2.4 2.4,0.2"),
        ('ダ', true, "2.2,5.8 0.4,3.4 | 1.4,4.8 4.4,4.8 3.8,2.4 2.2,0.6 0.6,0 | 1.6,3 3.6,1.8 | 4.6,5.9 5,5.2 | 5.4,6 5.8,5.3"),
        ('生', true, "1.8,5.6 0.6,3.4 | 1.2,4.4 5.2,4.4 | 3,5.9 3,0.3 | 1.4,2.4 4.8,2.4 | 0.3,0.3 5.7,0.3"),
        ('川', true, "1,5.6 1,2.4 0.4,0.2 | 3,5.2 3,1 | 5,5.8 5,0"),
        ('木', true, "0.4,4.2 5.6,4.2 | 3,5.9 3,0 | 3,4.2 0.4,1 | 3,4.2 5.6,1"),
        ('居', true, "1,5.6 5.2,5.6 5.2,4.5 1,4.5 | 1,5.6 1,2.4 0.2,0 | 1.8,3.4 5.8,3.4 | 3.8,4.3 3.8,1.8 | 2.2,1.8 2.2,0.2 | 2.2,1.8 5.4,1.8 5.4,0.2 | 2.2,0.3 5.4,0.3"),
        ('屋', true, "1,5.6 5.2,5.6 5.2,4.5 1,4.5 | 1,5.6 1,2.4 0.2,0 | 1.8,3.7 5.6,3.7 | 3.6,3.7 2.4,2.3 5,2.3 | 4.5,3 5.4,1.9 | 3.7,2.3 3.7,0.3 | 2.2,1.3 5.2,1.3 | 1.6,0.2 5.8,0.2"),

        // Pictogrammes : tasse, bol et baguettes, étoile.
        ('☕', true, "1,4 1.4,1 4.2,1 4.6,4 1,4 | 4.5,3.4 @4.9,2.6,0.8,0.8,90,-90 4.3,1.8 | 2,4.8 2.4,5.6 | 3.2,4.8 3.6,5.6"),
        ('◒', true, "@3,3,2.7,2.5,180,360 0.3,3 5.7,3 | 3.4,3.6 5.4,5.8 | 2.6,3.6 4.4,5.9"),
        ('★', true, "3,5.9 3.7,3.9 5.9,3.9 4.1,2.6 4.8,0.4 3,1.8 1.2,0.4 1.9,2.6 0.1,3.9 2.3,3.9 3,5.9"),
    ];

    private static readonly Dictionary<char, int> Codes = Table.Select((g, i) => (g.Glyph, Code: i + 1)).ToDictionary(g => g.Glyph, g => g.Code);

    private static readonly Lazy<List<Vector2[]>[]> Shapes = new(() => [[], .. Table.Select(g => Parse(g.Strokes, g.Square))]);

    /// <summary>Nombre de signes de la carte, case vide comprise (code 0 : l'espace).</summary>
    public static int GlyphCount => Table.Length + 1;

    /// <summary>Vrai si le signe est dessiné (l'espace l'est toujours : case vide).</summary>
    public static bool Has(char c) => c == ' ' || Codes.ContainsKey(c);

    /// <summary>Signe japonais ou pictogramme : boîte carrée, pas plus large.</summary>
    public static bool IsSquare(char c) => Codes.TryGetValue(c, out var code) && Table[code - 1].Square;

    /// <summary>Numéro du signe dans la carte ; en écriture verticale, le trait d'allongement se dresse.</summary>
    public static int Code(char c, bool vertical) => c == ' ' ? 0 : Codes[vertical && c == 'ー' ? '｜' : c];

    /// <summary>
    /// Un texte de 16 signes au plus pour le shader (ville_enseignes_texte.hlsli) : quatre mots de 32 bits, le premier signe dans les
    /// bits de poids faible du premier mot. Toute écriture de la scène (enseignes, lanternes, affiches) passe par là.
    /// </summary>
    public static uint[] Pack(string text, bool vertical)
    {
        if (text.Length > 16)
        {
            throw new ArgumentException($"texte de plus de 16 signes : {text}", nameof(text));
        }

        var words = new uint[4];
        for (var i = 0; i < text.Length; i++)
        {
            words[i / 4] |= (uint)Code(text[i], vertical) << (8 * (i % 4));
        }

        return words;
    }

    /// <summary>
    /// La carte des signes sur la carte graphique, prête à lire par ville_enseignes_texte.hlsli : les niveaux s'arrêtent à 4 pixels
    /// par case, pour que deux signes voisins ne se mêlent pas. À libérer par qui la crée.
    /// </summary>
    public static ITexture CreateTexture(IGpuDevice device, string name)
    {
        var width = Columns * CellPixels;
        var height = Rows * CellPixels;
        var levels = ImageAssets.MipChain(Bake(), width, height, ImageRole.Data).Take(6).ToList();
        var texture = device.CreateTexture(TextureDesc.Image(width, height, PixelFormat.Rgba8Unorm, name, levels.Count));
        for (var i = 0; i < levels.Count; i++)
        {
            device.UploadTexture(texture, i, levels[i].Pixels, levels[i].Width * 4);
        }

        return texture;
    }

    /// <summary>Tubes d'un signe, en côtés de case : (0, 0) en bas à gauche, (1, 1) en haut à droite.</summary>
    public static IReadOnlyList<Vector2[]> Strokes(int code) => Shapes.Value[code];

    /// <summary>
    /// Carte des distances au tracé, RVBA 8 bits, <see cref="Columns"/> × <see cref="Rows"/> cases, la ligne du haut en premier.
    /// R : distance fine jusqu'à <see cref="FineRange"/> case ; G : distance large jusqu'à <see cref="BroadRange"/> ; B et A : 255.
    /// </summary>
    public static byte[] Bake()
    {
        var width = Columns * CellPixels;
        var pixels = new byte[width * Rows * CellPixels * 4];
        Array.Fill(pixels, (byte)255);
        for (var code = 1; code < GlyphCount; code++)
        {
            var segments = Shapes.Value[code].SelectMany(line => line.Zip(line.Skip(1))).ToArray();
            var x0 = code % Columns * CellPixels;
            var y0 = code / Columns * CellPixels;
            for (var y = 0; y < CellPixels; y++)
            {
                for (var x = 0; x < CellPixels; x++)
                {
                    // Ligne du haut de la case = haut du signe.
                    var p = new Vector2((x + 0.5f) / CellPixels, 1f - ((y + 0.5f) / CellPixels));
                    var best = float.MaxValue;
                    foreach (var (a, b) in segments)
                    {
                        best = MathF.Min(best, SegmentDistanceSquared(p, a, b));
                    }

                    var d = MathF.Sqrt(best);
                    var o = (((y0 + y) * width) + x0 + x) * 4;
                    pixels[o] = (byte)MathF.Round(255f * MathF.Min(1f, d / FineRange));
                    pixels[o + 1] = (byte)MathF.Round(255f * MathF.Min(1f, d / BroadRange));
                }
            }
        }

        return pixels;
    }

    private static float SegmentDistanceSquared(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var t = Math.Clamp(Vector2.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-9f), 0f, 1f);
        return Vector2.DistanceSquared(p, a + (ab * t));
    }

    // Du tracé écrit dans la table aux lignes brisées, en côtés de case, signe centré.
    private static List<Vector2[]> Parse(string strokes, bool square)
    {
        var lines = new List<Vector2[]>();
        foreach (var part in strokes.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var points = new List<Vector2>();
            foreach (var token in part.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var numbers = token.TrimStart('@').Split(',').Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();
                if (token[0] != '@')
                {
                    points.Add(new Vector2(numbers[0], numbers[1]));
                    continue;
                }

                // Arc : un point tous les 9 degrés au plus.
                var (from, to) = (numbers[4] * MathF.PI / 180f, numbers[5] * MathF.PI / 180f);
                var steps = Math.Max(2, (int)MathF.Ceiling(MathF.Abs(to - from) / (MathF.PI / 20f)));
                for (var k = 0; k <= steps; k++)
                {
                    var angle = from + ((to - from) * k / steps);
                    points.Add(new Vector2(numbers[0] + (numbers[2] * MathF.Cos(angle)), numbers[1] + (numbers[3] * MathF.Sin(angle))));
                }
            }

            lines.Add([.. points.Select(p => square ? new Vector2(((p.X - 3f) / 8.5f) + 0.5f, ((p.Y - 3f) / 8.5f) + 0.5f) : new Vector2(((p.X - 2f) / 10f) + 0.5f, ((p.Y - 3f) / 10f) + 0.5f))]);
        }

        return lines;
    }
}
