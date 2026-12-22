using System.Numerics;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Terre;

/// <summary>
/// Caméra en orbite basse (400 km), en accéléré comme les films pris depuis une station : la trace au sol part de l'Atlantique
/// (20° N, 35° O) vers le nord-est et finit au-dessus de la Méditerranée. Le jour, on regarde en arrière, vers le soleil qui
/// descend et se couche derrière le bord de la Terre ; la nuit, éclairée par la lune, la caméra tourne lentement vers l'avant,
/// au-dessus des lumières de l'Europe et des orages ; le soleil se lève devant et le jour revient pour la fin. Monde en kilomètres, centre de la Terre à l'origine, pôle nord en +y,
/// longitude 0 en +x, est vers −z (repère de visée de main droite : l'est reste à droite quand on regarde le nord).
/// Ne dépend que du temps.
/// </summary>
internal static class TerreCamera
{
    public const float Altitude = 400f;
    public const float NearPlane = 1f;
    public const float FarPlane = 40000f;

    /// <summary>Vitesse angulaire de la trace au sol (degrés par seconde de film) : 0,55° par seconde, environ 120 fois le vrai.</summary>
    public const float DegreesPerSecond = 0.55f;

    /// <summary>
    /// Avance sur la trace (secondes de film) : la caméra part 4,4° plus loin sur le même grand cercle, pour que les lumières de
    /// l'Espagne et du Maroc arrivent au milieu de la nuit, raccourcie le 21/12/2026 (la nuit durait près d'une minute sur 96 s).
    /// </summary>
    public const double TrackLead = 8.0;

    private const float StartLatitude = 20f;
    private const float StartLongitude = -35f;
    private const float Heading = 50f;

    /// <summary>Inclinaison du soleil hors du plan de l'orbite (angle bêta), du côté où regarde la caméra au début.</summary>
    private const float Beta = 9f;

    // Angle du soleil depuis le zénith de la caméra, mesuré vers l'arrière de l'orbite (degrés) : jour, coucher vers t = 30
    // (le bord de la Terre est à 109,8° vu de 400 km ; incliné de bêta, le soleil y touche le bord et traverse l'air bas,
    // rougi et aplati), nuit courte (le soleil passe vite sous la Terre), lever vers t = 70, puis le jour revient : à la fin,
    // le soleil est à 20° au-dessus de l'horizontale et tout le sol en vue est éclairé.
    private static readonly (double Time, float Value)[] SunKeys =
    [
        (0, 58f), (13, 78f), (26, 103.5f), (30, 109.85f), (33.5, 112.5f), (38, 124f), (45, 160f), (52, 203f), (59, 232f), (64.5, 244f),
        (70, 250.2f), (73, 258f), (77, 268f), (84, 279f), (96, 290f),
    ];

    /// <summary>Milieu de la nuit (secondes de film) : la lune est placée d'après le repère de l'orbite à cet instant.</summary>
    private const double NightMiddle = 52.0;

    /// <summary>
    /// Direction de la lune (vers elle), fixe dans le monde : à 38° au-dessus de l'horizontale au milieu de la nuit, devant la
    /// caméra et un peu du côté opposé au soleil. Les nuages sont éclairés de trois quarts face et son reflet sur la mer tombe
    /// dans l'image.
    /// </summary>
    public static readonly Vector3 MoonDirection = MoonAt(NightMiddle, 38f, 25f);

    // Direction du regard dans le plan horizontal (degrés, 0 = vers l'avant, 180 = vers l'arrière) et plongée sous l'horizontale.
    private static readonly (double Time, float Value)[] YawKeys = [(0, 196f), (34, 192f), (40, 200f), (64, 352f), (74, 360f), (96, 364f)];

    private static readonly (double Time, float Value)[] PitchKeys = [(0, 30f), (20, 27f), (30, 24.5f), (40, 25f), (58, 26f), (70, 25.5f), (80, 24f), (96, 25f)];

    private static readonly (double Time, float Value)[] FovKeys = [(0, 54f), (30, 50f), (60, 56f), (96, 50f)];

    private static readonly (double Time, float Value)[] RollKeys = [(0, 3f), (30, -1.5f), (60, 2f), (96, -2f)];

    /// <summary>Repère de l'orbite à un instant : vertical, avant (sens du vol), normale à l'orbite.</summary>
    public static (Vector3 Up, Vector3 Forward, Vector3 Normal) Frame(double time)
    {
        var start = Direction(StartLatitude, StartLongitude);
        var north = Vector3.UnitY - (start * start.Y);
        north = Vector3.Normalize(north);
        var east = Vector3.Cross(north, start);
        var heading = Radians(Heading);
        var tangent = Vector3.Normalize((MathF.Cos(heading) * north) + (MathF.Sin(heading) * east));
        var angle = Radians(DegreesPerSecond * (float)(time + TrackLead));
        var (s, c) = MathF.SinCos(angle);
        var up = (c * start) + (s * tangent);
        var forward = (-s * start) + (c * tangent);
        return (up, forward, Vector3.Cross(up, forward));
    }

    /// <summary>Point de la surface vu en (latitude, longitude) en degrés : vecteur unitaire du repère du monde.</summary>
    public static Vector3 Direction(float latitude, float longitude)
    {
        var (sl, cl) = MathF.SinCos(Radians(latitude));
        var (so, co) = MathF.SinCos(Radians(longitude));
        return new Vector3(cl * co, sl, -cl * so);
    }

    /// <summary>Latitude et longitude (degrés) d'une direction du monde.</summary>
    public static (float Latitude, float Longitude) LatLon(Vector3 direction)
    {
        var d = Vector3.Normalize(direction);
        return (Degrees(MathF.Asin(Math.Clamp(d.Y, -1f, 1f))), Degrees(MathF.Atan2(-d.Z, d.X)));
    }

    /// <summary>Direction du soleil (vers lui), dans le plan de l'orbite incliné de bêta.</summary>
    public static Vector3 SunDirection(double time)
    {
        var (up, forward, normal) = Frame(time);
        var psi = Radians(VilleKeys.Smooth(SunKeys, time));
        var beta = Radians(Beta);
        var inPlane = (MathF.Cos(psi) * up) - (MathF.Sin(psi) * forward);
        return Vector3.Normalize((MathF.Cos(beta) * inPlane) - (MathF.Sin(beta) * normal));
    }

    /// <summary>Hauteur de la lune au-dessus de l'horizontale de la caméra (degrés), pour l'étalonnage et les tests.</summary>
    public static float MoonElevationDegrees(double time) => Degrees(MathF.Asin(Math.Clamp(Vector3.Dot(MoonDirection, Frame(time).Up), -1f, 1f)));

    private static Vector3 MoonAt(double time, float elevation, float azimuth)
    {
        var (up, forward, normal) = Frame(time);
        var (se, ce) = MathF.SinCos(Radians(elevation));
        var (sa, ca) = MathF.SinCos(Radians(azimuth));
        return Vector3.Normalize((ce * ((ca * forward) + (sa * normal))) + (se * up));
    }

    /// <summary>Angle du soleil depuis le zénith de la caméra (degrés), pour l'étalonnage et les tests.</summary>
    public static float SunZenithDegrees(double time) => Degrees(MathF.Acos(Math.Clamp(Vector3.Dot(SunDirection(time), Frame(time).Up), -1f, 1f)));

    public static CameraPose At(double time)
    {
        var (up, forward, normal) = Frame(time);
        var position = up * (TerreAtmosphere.GroundRadius + Altitude);
        var yaw = Radians(VilleKeys.Smooth(YawKeys, time));
        var pitch = Radians(VilleKeys.Smooth(PitchKeys, time));
        var horizontal = (MathF.Cos(yaw) * forward) + (MathF.Sin(yaw) * normal);
        var look = Vector3.Normalize((MathF.Cos(pitch) * horizontal) - (MathF.Sin(pitch) * up));

        // CameraPose garde +y en haut : le roulis ramène le haut de l'image vers la verticale du lieu, plus un léger roulis voulu.
        var worldUp = MathF.Abs(look.Y) > 0.999f ? Vector3.UnitZ : Vector3.UnitY;
        var a = Vector3.Normalize(worldUp - (look * Vector3.Dot(look, worldUp)));
        var b = Vector3.Normalize(up - (look * Vector3.Dot(look, up)));
        var roll = MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), look), Vector3.Dot(a, b));
        return new CameraPose(position, position + (look * 1000f), VilleKeys.Smooth(FovKeys, time), Degrees(roll) + VilleKeys.Smooth(RollKeys, time));
    }

    private static float Radians(float degrees) => degrees * MathF.PI / 180f;

    private static float Degrees(float radians) => radians * 180f / MathF.PI;
}
