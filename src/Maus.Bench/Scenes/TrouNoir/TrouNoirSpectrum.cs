using System.Numerics;

namespace Maus.Bench.Scenes.TrouNoir;

/// <summary>
/// Couleur du corps noir selon la température, calculée au chargement : loi de Planck intégrée sur les fonctions colorimétriques
/// CIE 1931 (approximation analytique de Wyman, Sloan et Shirley, 2013), puis passage en sRGB linéaire. Le disque et les étoiles
/// la lisent après le décalage Doppler et gravitationnel : la température vue, pas celle émise.
/// </summary>
internal static class TrouNoirSpectrum
{
    public const int Entries = 256;
    public const float MinKelvin = 800f;
    public const float MaxKelvin = 60000f;

    public static readonly float LogMin = MathF.Log(MinKelvin);
    public static readonly float LogSpan = MathF.Log(MaxKelvin) - LogMin;

    /// <summary>
    /// Une entrée par température (espacement logarithmique) : rgb = couleur de luminance 1 ; w = luminance relative à celle d'un
    /// corps noir de 6 500 K (blanc du sRGB), pour qui veut la vraie loi en T⁴ du visible.
    /// </summary>
    public static Vector4[] Build()
    {
        var table = new Vector4[Entries];
        var reference = Xyz(6500f).Y;
        for (var i = 0; i < Entries; i++)
        {
            var kelvin = MathF.Exp(LogMin + (i / (Entries - 1f) * LogSpan));
            var xyz = Xyz(kelvin);
            var rgb = new Vector3(
                (3.2406f * xyz.X) - (1.5372f * xyz.Y) - (0.4986f * xyz.Z),
                (-0.9689f * xyz.X) + (1.8758f * xyz.Y) + (0.0415f * xyz.Z),
                (0.0557f * xyz.X) - (0.2040f * xyz.Y) + (1.0570f * xyz.Z));
            rgb = Vector3.Max(rgb, Vector3.Zero);
            var luminance = Vector3.Dot(rgb, new Vector3(0.2126f, 0.7152f, 0.0722f));
            table[i] = new Vector4(rgb / MathF.Max(luminance, 1e-30f), xyz.Y / reference);
        }

        return table;
    }

    private static Vector3 Xyz(float kelvin)
    {
        const double h = 6.62607015e-34;
        const double c = 2.99792458e8;
        const double k = 1.380649e-23;
        var sum = Vector3.Zero;
        for (var nm = 380; nm <= 780; nm += 5)
        {
            var lambda = nm * 1e-9;
            var planck = 2.0 * h * c * c / Math.Pow(lambda, 5) / (Math.Exp(h * c / (lambda * k * kelvin)) - 1.0);
            var w = (float)(planck * 1e-12);
            sum += w * new Vector3(
                (1.056f * Lobe(nm, 599.8f, 37.9f, 31.0f)) + (0.362f * Lobe(nm, 442.0f, 16.0f, 26.7f)) - (0.065f * Lobe(nm, 501.1f, 20.4f, 26.2f)),
                (0.821f * Lobe(nm, 568.8f, 46.9f, 40.5f)) + (0.286f * Lobe(nm, 530.9f, 16.3f, 31.1f)),
                (1.217f * Lobe(nm, 437.0f, 11.8f, 36.0f)) + (0.681f * Lobe(nm, 459.0f, 26.0f, 13.8f)));
        }

        return sum;
    }

    private static float Lobe(float x, float mean, float below, float above)
    {
        var t = (x - mean) / (x < mean ? below : above);
        return MathF.Exp(-0.5f * t * t);
    }
}
