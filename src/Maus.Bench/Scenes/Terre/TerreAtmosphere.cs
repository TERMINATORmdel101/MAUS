using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Terre;

/// <summary>
/// Atmosphère de la Terre, en kilomètres : diffusion de Rayleigh (molécules), de Mie (aérosols) et absorption par l'ozone, avec les
/// coefficients publiés pour le ciel clair au niveau de la mer (Bruneton 2017, Hillaire 2020). La transmittance vers le soleil est
/// intégrée ici une fois pour toutes, au chargement, dans une table (cosinus de l'angle zénithal × altitude) ; la carte la lit à chaque
/// pas de sa marche le long des rayons. Mêmes formules que terre_common.hlsli : les deux restent dans le même ordre.
/// </summary>
internal static class TerreAtmosphere
{
    public const float GroundRadius = 6371f;
    public const float TopRadius = 6471f;

    /// <summary>Diffusion de Rayleigh au sol (par km, rouge, vert, bleu) et hauteur d'échelle (km).</summary>
    public static readonly Vector4 Rayleigh = new(5.802e-3f, 13.558e-3f, 33.1e-3f, 8f);

    /// <summary>Mie : diffusion, extinction (par km), hauteur d'échelle (km), anisotropie g de Cornette et Shanks.</summary>
    public static readonly Vector4 Mie = new(3.996e-3f, 4.44e-3f, 1.2f, 0.8f);

    /// <summary>
    /// Absorption de l'ozone (par km au maximum, couche en tente de 25 ± 15 km). Le vert est pris à 1,3e-3 au lieu de 1,881e-3
    /// (Bruneton) : sur trois couleurs seulement, la bande de Chappuis mangeait tout le vert des rayons rasants et le bord de la
    /// Terre virait au violet au coucher et à l'aube.
    /// </summary>
    public static readonly Vector4 Ozone = new(0.65e-3f, 1.3e-3f, 0.085e-3f, 0f);

    public const int LutWidth = 256;
    public const int LutHeight = 64;

    /// <summary>Altitude (km) et cosinus zénithal d'une case de la table, paramétrage de Bruneton (2017), dense près de l'horizon.</summary>
    public static (float Radius, float Mu) LutCoordinates(float xMu, float xR)
    {
        var h = MathF.Sqrt((TopRadius * TopRadius) - (GroundRadius * GroundRadius));
        var rho = h * xR;
        var r = MathF.Sqrt((rho * rho) + (GroundRadius * GroundRadius));
        var dMin = TopRadius - r;
        var dMax = rho + h;
        var d = dMin + (xMu * (dMax - dMin));
        var mu = d == 0f ? 1f : ((h * h) - (rho * rho) - (d * d)) / (2f * r * d);
        return (r, Math.Clamp(mu, -1f, 1f));
    }

    /// <summary>Transmittance de r vers le haut de l'atmosphère, direction de cosinus zénithal mu (sans le sol), en 500 pas.</summary>
    public static Vector3 Transmittance(float r, float mu)
    {
        var discriminant = (r * r * ((mu * mu) - 1f)) + (TopRadius * TopRadius);
        var length = MathF.Max(0f, -(r * mu) + MathF.Sqrt(MathF.Max(discriminant, 0f)));
        const int Steps = 500;
        var dt = length / Steps;
        var depth = Vector3.Zero;
        for (var i = 0; i < Steps; i++)
        {
            var t = (i + 0.5f) * dt;
            var height = MathF.Sqrt((r * r) + (t * t) + (2f * r * mu * t)) - GroundRadius;
            depth += Extinction(height) * dt;
        }

        return new Vector3(MathF.Exp(-depth.X), MathF.Exp(-depth.Y), MathF.Exp(-depth.Z));
    }

    /// <summary>Extinction (par km) à une altitude : Rayleigh, Mie, ozone.</summary>
    public static Vector3 Extinction(float height)
    {
        var rayleigh = MathF.Exp(-height / Rayleigh.W);
        var mie = MathF.Exp(-height / Mie.Z);
        var ozone = MathF.Max(0f, 1f - (MathF.Abs(height - 25f) / 15f));
        return (new Vector3(Rayleigh.X, Rayleigh.Y, Rayleigh.Z) * rayleigh) + new Vector3(Mie.Y * mie) + (new Vector3(Ozone.X, Ozone.Y, Ozone.Z) * ozone);
    }

    /// <summary>Table de transmittance, RGBA en flottants (a = 1).</summary>
    public static Vector4[] BuildLut()
    {
        var lut = new Vector4[LutWidth * LutHeight];
        Parallel.For(0, LutHeight, y =>
        {
            for (var x = 0; x < LutWidth; x++)
            {
                var (r, mu) = LutCoordinates(x / (LutWidth - 1f), y / (LutHeight - 1f));
                lut[(y * LutWidth) + x] = new Vector4(Transmittance(r, mu), 1f);
            }
        });
        return lut;
    }

    public static ITexture CreateLut(IGpuDevice device)
    {
        var lut = BuildLut();
        var texture = device.CreateTexture(TextureDesc.Image(LutWidth, LutHeight, PixelFormat.Rgba32Float, "Terre : transmittance de l'atmosphère"));
        device.UploadTexture(texture, 0, MemoryMarshal.AsBytes(lut.AsSpan()), LutWidth * 16);
        return texture;
    }
}
