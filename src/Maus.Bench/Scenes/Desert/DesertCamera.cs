using System.Numerics;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Caméra de la scène, une seule : lent travelling au ras des dunes, vers le mur de sable. Elle avance d'environ 1,45 m/s vers z croissant
/// (x positif est à gauche de l'image), suit le sol de loin, à 1,2 à 2 m au-dessus des crêtes qu'elle frôle, et lève le regard à mesure
/// que le mur grandit. La hauteur se calcule une fois d'après le sol (<see cref="DesertTerrain"/>) : rien ne dépend du processeur.
/// </summary>
internal static class DesertCamera
{
    /// <summary>Instants des plans de contrôle (--times 5,30,60,90).</summary>
    public static readonly double[] Shots = [5, 30, 60, 90];

    public const float NearPlane = 0.05f;

    public const float FarPlane = 30000f;

    /// <summary>Hauteur du capteur (m) : plein format 36 × 20,25 mm, au format de l'image.</summary>
    public const float SensorHeight = 0.02025f;

    /// <summary>Ouverture (nombre T) : de jour, assez fermée pour garder les dunes nettes ; les grains tout près restent flous.</summary>
    public const float Aperture = 4f;

    /// <summary>Temps de pose : obturateur à 180 degrés à 24 images par seconde, filtre neutre de jour.</summary>
    public const float Shutter = 1f / 48f;

    /// <summary>Durée du trajet (s).</summary>
    public const double Duration = 96;

    private const double TableStep = 0.125;

    // Couloir entre deux crêtes, cherché une fois : le décalage en x où le trajet passe le plus bas.
    private static readonly Lazy<float> Corridor = new(FindCorridor);

    // Hauteur de la caméra au-dessus du sol, calculée une fois : le sol est fixe.
    private static readonly Lazy<float[]> Heights = new(BuildHeights);

    // Mise au point (temps, distance en mètres) : les dunes qui viennent, puis le mur lorsqu'il remplit le cadre.
    private static readonly (double Time, float Value)[] Focus =
    [
        (0, 60f), (40, 55f), (70, 45f), (96, 40f),
    ];

    // Champ vertical (degrés) : 38 au début pour le ciel, resserré à 33 quand le mur occupe le cadre.
    private static readonly (double Time, float Value)[] Field =
    [
        (0, 38f), (50, 36f), (96, 33f),
    ];

    // Regard levé (degrés) : le mur grandit, la caméra le suit ; elle monte aussi sur le dos de la dune, le regard reste bas.
    private static readonly (double Time, float Value)[] Pitch =
    [
        (0, 2.5f), (48, 3.5f), (96, 5f),
    ];

    /// <summary>
    /// Le point du sol sous la caméra (x, z) : elle part à 7 m à droite du pied de la grande face d'avalanche et s'en écarte en biais
    /// (0,2 m/s), en montant le long dos de la dune de droite ; la grande dune de gauche recule et s'abaisse dans le cadre, le lointain
    /// s'ouvre.
    /// </summary>
    public static Vector2 GroundPoint(double time)
    {
        var t = (float)Math.Clamp(time, 0, Duration);
        return new Vector2(Corridor.Value - 7f - (0.2f * t) + (1.5f * MathF.Sin(0.045f * t)), 4f + (1.45f * t));
    }

    /// <summary>Décalage en x du trajet (m) : le milieu du couloir.</summary>
    public static float PathOffset => Corridor.Value;

    public static CameraPose At(double time)
    {
        var t = (float)time;
        var ground = GroundPoint(time);
        var height = HeightAt(time);
        var position = new Vector3(ground.X, height, ground.Y);

        // Cap : vers le mur, un peu à gauche du soleil ; lentes dérives du travelling, comme une grue sur un véhicule.
        var yaw = (0.07f + (0.04f * MathF.Sin(t * 0.031f))) + (0.004f * MathF.Sin((t * 0.41f) + 0.7f));
        var pitch = (VilleKeys.Smooth(Pitch, time) * MathF.PI / 180f) + (0.002f * MathF.Sin((t * 0.37f) + 4.1f));
        var forward = new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
        var sway = new Vector3(0.02f * MathF.Sin(t * 0.53f), 0.015f * MathF.Sin((t * 0.71f) + 1f), 0f);
        return new CameraPose(position + sway, position + sway + (forward * 100f), VilleKeys.Smooth(Field, time), 0.2f * MathF.Sin((t * 0.23f) + 2f));
    }

    /// <summary>Distance de mise au point (m).</summary>
    public static float FocusAt(double time) => VilleKeys.Smooth(Focus, time);

    /// <summary>Faux si la caméra est imposée (--camera) : l'image reste nette.</summary>
    public static bool IsOnPath(Vector3 position, double time) => Vector3.DistanceSquared(position, At(time).Position) < 0.0001f;

    /// <summary>Hauteur de la caméra (m) à un instant, d'après la table.</summary>
    public static float HeightAt(double time)
    {
        var table = Heights.Value;
        var x = Math.Clamp(time, 0, Duration) / TableStep;
        var i = Math.Min((int)x, table.Length - 2);
        var f = (float)(x - i);
        return table[i] + ((table[i + 1] - table[i]) * f);
    }

    /// <summary>
    /// Le couloir : de x = -60 à 60 m, par pas de 2 m, celui où le sol reste le plus bas le long du trajet (moyenne et pire point) ; les
    /// crêtes filent alors des deux côtés vers le mur.
    /// </summary>
    private static float FindCorridor()
    {
        var best = 0f;
        var bestScore = float.MaxValue;
        for (var x0 = -60f; x0 <= 60f; x0 += 2f)
        {
            var sum = 0f;
            var top = float.MinValue;
            for (var z = 0f; z <= 150f; z += 3f)
            {
                var h = DesertTerrain.Height(x0 + (z * 0.035f), z);
                sum += h;
                top = MathF.Max(top, h);
            }

            var score = (sum / 51f) + (0.5f * top);
            if (score < bestScore)
            {
                bestScore = score;
                best = x0;
            }
        }

        return best;
    }

    /// <summary>
    /// Au-dessus du point le plus haut à 3 m alentour, plus 1,25 m ; lissé sur environ 3 s pour que la caméra glisse sur les crêtes
    /// au lieu de les suivre, puis jamais à moins de 0,9 m du sol.
    /// </summary>
    private static float[] BuildHeights()
    {
        var count = (int)(Duration / TableStep) + 1;
        var raw = new float[count];
        var ground = new float[count];
        for (var i = 0; i < count; i++)
        {
            var p = GroundPoint(i * TableStep);
            var top = float.MinValue;
            for (var k = 0; k < 9; k++)
            {
                var angle = k * MathF.Tau / 8f;
                var r = k == 0 ? 0f : 3f;
                top = MathF.Max(top, DesertTerrain.Height(p.X + (r * MathF.Cos(angle)), p.Y + (r * MathF.Sin(angle))));
            }

            raw[i] = top + 1.25f;
            ground[i] = DesertTerrain.Height(p.X, p.Y);
        }

        var smooth = new float[count];
        const int Reach = 24;
        for (var i = 0; i < count; i++)
        {
            var sum = 0f;
            var weight = 0f;
            for (var k = -Reach; k <= Reach; k++)
            {
                var j = Math.Clamp(i + k, 0, count - 1);
                var w = MathF.Exp(-k * k / (2f * 12f * 12f));
                sum += raw[j] * w;
                weight += w;
            }

            smooth[i] = MathF.Max(sum / weight, ground[i] + 0.9f);
        }

        return smooth;
    }
}
