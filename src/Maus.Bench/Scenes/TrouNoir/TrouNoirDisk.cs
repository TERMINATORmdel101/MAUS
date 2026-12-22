namespace Maus.Bench.Scenes.TrouNoir;

/// <summary>
/// Le trou noir et son disque, en unités du rayon de Schwarzschild (rs = 1, donc M = 1/2) : mêmes valeurs pour la simulation du
/// processeur et pour les shaders. Le temps est celui de la scène, en secondes : la masse est fixée par la période au bord intérieur.
/// </summary>
internal static class TrouNoirDisk
{
    /// <summary>Dernière orbite circulaire stable de Schwarzschild (3 rs) : le bord intérieur du disque.</summary>
    public const float InnerEdge = 3f;

    /// <summary>Bord extérieur, adouci sur quelques rayons.</summary>
    public const float OuterEdge = 14f;

    /// <summary>Demi-épaisseur relative du disque (H / r) au bord intérieur ; il s'évase vers l'extérieur.</summary>
    public const float Aspect = 0.03f;

    /// <summary>Période d'une orbite au bord intérieur, en secondes de la scène : le tourbillon se voit sans papillonner.</summary>
    public const float InnerPeriod = 9f;

    /// <summary>
    /// GM du potentiel de Paczyński et Wiita, Φ = −GM / (r − rs), qui reproduit la dernière orbite stable de Schwarzschild :
    /// Ω² = GM / (r (r − 1)²), réglé pour la période voulue au bord intérieur.
    /// </summary>
    public static readonly float Gm = Square(2f * MathF.PI / InnerPeriod) * InnerEdge * Square(InnerEdge - 1f);

    /// <summary>Vitesse angulaire képlérienne (radians par seconde de la scène).</summary>
    public static float Omega(float r) => MathF.Sqrt(Gm / r) / MathF.Max(r - 1f, 0.2f);

    /// <summary>Demi-épaisseur du disque au rayon <paramref name="r"/>.</summary>
    public static float HalfThickness(float r) => Aspect * r * (1f + (0.3f * SmoothStep(6f, 16f, r)));

    private static float Square(float x) => x * x;

    private static float SmoothStep(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - (2f * t));
    }
}

/// <summary>
/// Grille polaire publiée par le processeur et lue par les shaders : anneaux espacés en logarithme du rayon, secteurs réguliers, cases à peu près carrées (une case allongée se voit en traînée de près).
/// Deux mots par case, quatre demi-flottants : densité relative, chauffage, hauteur moyenne et épaisseur (en demi-épaisseurs du disque).
/// </summary>
internal readonly record struct TrouNoirGrid(int Rings, int Sectors)
{
    public const float MinRadius = 1.8f;
    public const float MaxRadius = 34f;

    public static readonly float LogMin = MathF.Log(MinRadius);
    public static readonly float LogSpan = MathF.Log(MaxRadius) - LogMin;

    public static TrouNoirGrid For(bool light) => light ? new TrouNoirGrid(96, 256) : new TrouNoirGrid(192, 512);

    public int Cells => Rings * Sectors;

    /// <summary>Rayon du centre de l'anneau <paramref name="ring"/>.</summary>
    public float RadiusOf(int ring) => MathF.Exp(LogMin + ((ring + 0.5f) / Rings * LogSpan));
}
