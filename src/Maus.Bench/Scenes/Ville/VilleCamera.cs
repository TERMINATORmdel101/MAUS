using System.Numerics;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Caméra, la seule de la scène : lent plan à hauteur d'épaule, 96 secondes pour environ 127 mètres. Elle remonte la chaussée près de la
/// bordure de droite, la traverse en biais, passe sur le trottoir côté x positif sous les enseignes en drapeau, dépasse le coin et entre
/// dans la ruelle (<see cref="VilleAlley"/>) le long de son mur sud. Objectif de 34 mm dans la rue, qui s'ouvre vers 29 mm pendant le
/// panoramique du coin, là où le changement ne se remarque pas. Point de fuite hors du centre : vers 70 % de la largeur au départ, au
/// premier tiers sur le trottoir et dans la ruelle ; il ne passe au centre que le temps d'un panoramique, vers t = 46 puis t = 71.
/// Tenue comme un stabilisateur : un souffle à peine visible, jamais de secousse. Ne dépend que du temps : mêmes images d'une passe à l'autre.
/// </summary>
internal static class VilleCamera
{
    /// <summary>Instants des plans de contrôle (--times 5,30,60,90).</summary>
    public static readonly double[] Shots = [5, 30, 60, 90];

    public const float NearPlane = 0.08f;

    public const float FarPlane = 1500f;

    /// <summary>Hauteur du capteur (mètres) : plein format 36 × 20,25 mm, au format de l'image.</summary>
    public const float SensorHeight = 0.02025f;

    /// <summary>Ouverture de l'objectif (nombre T) : grande, comme de nuit, mais sans mise en scène.</summary>
    public const float Aperture = 1.4f;

    /// <summary>Temps de pose : obturateur à 180 degrés, à 24 images par seconde, quelle que soit la cadence du calcul.</summary>
    public const float Shutter = 1f / 48f;

    // Points clés régulièrement espacés : les courbes de Catmull-Rom restent alors sans à-coup de vitesse d'un point au suivant.
    // Un champ vertical de 33 degrés vaut 34 mm sur ce capteur. Regard vers z croissant : x positif est à gauche de l'image.
    // De t = 0 à 32 : caméra à 1 à 3 m de la bordure de droite, visée de 12 degrés vers x positif, point de fuite vers 70 % de la largeur ;
    // le trottoir aux enseignes remplit la gauche. Panoramique lent vers t = 44, puis visée vers x négatif sur le trottoir (premier tiers).
    // Le coin : après la dernière enseigne, la caméra descend du trottoir et s'écarte à 4,5 m de la façade (le lampadaire de z = 109
    // reste à sa gauche), puis tourne par un seul panoramique de t = 72 à 88, 75 degrés environ, 10 par seconde au plus : la façade d'avant
    // ne fait qu'un bord du cadre. Elle remonte sur le trottoir devant l'ouverture et passe le coin à plus d'un mètre.
    // La ruelle : à 1,7 m du mur sud, visée vers le mur nord éclairé, point de fuite vers 40 % de la largeur, champ de 38 degrés.
    private static readonly CameraPath Path = new(
        (0, new CameraPose(new Vector3(-3.4f, 1.52f, 10f), new Vector3(14.2f, 3.0f, 90f), 33f)),
        (8, new CameraPose(new Vector3(-3.1f, 1.53f, 20.5f), new Vector3(14.4f, 3.1f, 100.5f), 33f)),
        (16, new CameraPose(new Vector3(-2.5f, 1.55f, 31f), new Vector3(14.6f, 3.3f, 111f), 33f)),
        (24, new CameraPose(new Vector3(-1.4f, 1.58f, 41.5f), new Vector3(14.8f, 3.5f, 120f), 33f)),
        (32, new CameraPose(new Vector3(0.6f, 1.61f, 52f), new Vector3(14.6f, 4.0f, 126f), 33f)),
        (40, new CameraPose(new Vector3(3.3f, 1.65f, 62.5f), new Vector3(10.0f, 4.6f, 128f), 33f)),
        (48, new CameraPose(new Vector3(5.9f, 1.70f, 73f), new Vector3(3.5f, 5.4f, 133f), 33f)),
        (56, new CameraPose(new Vector3(6.0f, 1.72f, 84.5f), new Vector3(-3.5f, 5.0f, 140f), 33f)),
        (64, new CameraPose(new Vector3(5.3f, 1.72f, 96.5f), new Vector3(-7.0f, 4.8f, 150f), 33f)),
        (72, new CameraPose(new Vector3(4.2f, 1.60f, 108.5f), new Vector3(6.8f, 4.0f, 138.5f), 33f)),
        (80, new CameraPose(new Vector3(3.8f, 1.60f, 119.4f), new Vector3(21.6f, 3.0f, 128.5f), 35f)),
        (88, new CameraPose(new Vector3(10.8f, 1.60f, 120.8f), new Vector3(31f, 2.8f, 124.4f), 38f)),
        (96, new CameraPose(new Vector3(19.5f, 1.56f, 121.0f), new Vector3(31f, 2.5f, 122.7f), 38f)));

    // Mise au point du pointeur (temps, distance en mètres) : elle suit ce que le plan regarde, sans jamais pomper. Sur le trottoir,
    // l'enseigne en drapeau qui vient (environ 12,5 m vers t = 61) : le distributeur, au bord du cadre, reste flou devant elle. Au coin, le bandeau
    // de l'entrée (6 m) ; dans la ruelle, l'enseigne du fond, que le pointeur rattrape à mesure que la caméra avance (11,5 m à la fin).
    private static readonly (double Time, float Value)[] Focus =
    [
        (0, 24f), (16, 20f), (32, 13f), (44, 9f), (52, 10f), (64, 13f), (72, 11f), (80, 6f), (88, 10f), (96, 11.5f),
    ];

    public static CameraPose At(double time)
    {
        var pose = Path.Evaluate(time);
        var t = (float)time;

        // Déplacement : deux dérives lentes et le pas de l'opérateur, amorti par le stabilisateur.
        var sway = new Vector3(
            (0.012f * MathF.Sin(t * 0.61f)) + (0.005f * MathF.Sin((t * 1.37f) + 0.4f)),
            (0.008f * MathF.Sin((t * 0.83f) + 1f)) + (0.0025f * MathF.Sin(t * 9.6f)),
            0.006f * MathF.Sin((t * 0.47f) + 2.2f));

        // Rotation : un dixième de degré au plus, pour que le cadre vive un peu.
        var forward = pose.Target - pose.Position;
        var reach = forward.Length();
        var right = Vector3.Normalize(new Vector3(forward.Z, 0f, -forward.X));
        var yaw = (0.0011f * MathF.Sin((t * 0.29f) + 0.7f)) + (0.0005f * MathF.Sin((t * 0.73f) + 2.9f));
        var pitch = (0.0009f * MathF.Sin((t * 0.37f) + 4.1f)) + (0.0004f * MathF.Sin(t * 0.91f));
        return pose with
        {
            Position = pose.Position + sway,
            Target = pose.Target + sway + (right * (yaw * reach)) + (Vector3.UnitY * (pitch * reach)),
            RollDegrees = 0.15f * MathF.Sin((t * 0.37f) + 2f),
        };
    }

    /// <summary>Distance de mise au point (mètres).</summary>
    public static float FocusAt(double time) => VilleKeys.Smooth(Focus, time);

    /// <summary>Faux si la caméra est imposée (--camera, repérages) : pas de pose ni de mise au point à simuler, l'image reste nette.</summary>
    public static bool IsOnPath(Vector3 position, double time) => Vector3.DistanceSquared(position, At(time).Position) < 0.0001f;
}

/// <summary>Temps qu'il fait : ne dépend que du temps de la scène, jamais du processeur.</summary>
internal static class VilleWeather
{
    /// <summary>x = pluie (0 à 1), y = mouillé général (0 à 1), z et w = vent dans le plan du sol (m/s).</summary>
    public static Vector4 At(float time)
    {
        var gust = 0.5f + (0.5f * MathF.Sin(time * 0.23f));
        return new Vector4(1f, 1f, 0.8f + (1.4f * gust), 0.3f * MathF.Sin(time * 0.17f));
    }
}
