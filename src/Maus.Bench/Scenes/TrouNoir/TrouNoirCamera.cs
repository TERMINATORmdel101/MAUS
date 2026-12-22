using System.Numerics;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.TrouNoir;

/// <summary>
/// Caméra du trou noir : une orbite lente qui se rapproche, de 34 à 12,5 rayons de Schwarzschild, en montant au-dessus du disque.
/// Le trou reste décalé du centre du cadre, et le disque le traverse en biais. Ne dépend que du temps.
/// </summary>
internal static class TrouNoirCamera
{
    public const float NearPlane = 0.05f;
    public const float FarPlane = 1000f;

    public static CameraPose At(double time)
    {
        var t = (float)Math.Clamp(time / 96.0, 0.0, 1.0);
        var ease = t * t * (3f - (2f * t));

        // Rapprochement plus rapide au début, posé à la fin : l'anneau de photons grandit sans à-coup.
        var approach = 1f - MathF.Pow(1f - t, 1.5f);
        var distance = Lerp(34f, 12.5f, approach);
        var azimuth = Radians(200f + (115f * t));
        var elevation = Radians(Lerp(6f, 16f, ease) + (0.8f * MathF.Sin(t * 5.1f)));
        var (se, ce) = MathF.SinCos(elevation);
        var (sa, ca) = MathF.SinCos(azimuth);
        var position = distance * new Vector3(ce * ca, se, ce * sa);

        // Visée décalée sur le côté et un peu vers le bas : le trou s'écarte du centre, le haut du disque courbé reste dans le cadre.
        var forward = Vector3.Normalize(-position);
        var side = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var target = (side * distance * Lerp(0.09f, 0.14f, ease)) - (Vector3.UnitY * distance * 0.015f);
        return new CameraPose(position, target, Lerp(44f, 56f, ease), Lerp(-6f, 2.5f, t));
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);

    private static float Radians(float degrees) => degrees * MathF.PI / 180f;
}
