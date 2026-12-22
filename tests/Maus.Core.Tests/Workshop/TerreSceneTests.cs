using System.Numerics;
using Maus.Bench;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Terre;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>La Terre reste hors de la passe normale ; son temps qu'il fait est reproductible, son atmosphère et sa caméra plausibles, sans carte graphique.</summary>
public class TerreSceneTests
{
    [Fact]
    public void The_normal_pass_does_not_contain_the_earth()
    {
        var scenes = BenchmarkProgram.CreateScenes([]);
        try
        {
            Assert.DoesNotContain(scenes, s => s.Id == TerreScene.SceneId);
        }
        finally
        {
            foreach (var scene in scenes)
            {
                scene.Dispose();
            }
        }
    }

    [Fact]
    public void The_earth_comes_only_when_asked_by_name()
    {
        var scenes = BenchmarkProgram.CreateScenes(new HashSet<string>(["TERRE"], StringComparer.OrdinalIgnoreCase));
        var scene = Assert.Single(scenes);
        Assert.Equal(TerreScene.SceneId, scene.Id);
        scene.Dispose();
    }

    [Fact]
    public void The_same_step_gives_the_same_weather_whatever_the_number_of_threads()
    {
        var (one, cellsOne, flashesOne) = Simulate(workers: 1);
        var (four, cellsFour, flashesFour) = Simulate(workers: 4);

        Assert.Equal(one, four);
        Assert.True(cellsOne.AsSpan().SequenceEqual(cellsFour), "la carte du vent dépend du nombre de fils");
        Assert.Equal(flashesOne, flashesFour);
    }

    [Fact]
    public void The_wind_pushes_the_clouds_and_storms_flash()
    {
        var weather = new TerreWeather(light: true);
        using var pool = new VilleCpuPool(2, new VilleCpuLoad());
        weather.Prepare(pool);
        weather.Reset(TerreCpuThread.TickOf(60.0));
        var drift = weather.MaxDisplacementKm();
        Assert.InRange(drift, 50f, 3000f);

        // Sur 20 s, chaque orage s'allume au moins une fois en moyenne.
        var lit = 0;
        for (var s = 0; s < weather.StormCount; s++)
        {
            for (var t = 0f; t < 20f; t += 1f / 60f)
            {
                if (weather.StormLight(s, t) > 0.1f)
                {
                    lit++;
                    break;
                }
            }
        }

        Assert.True(lit > weather.StormCount / 2, $"seulement {lit} orages allumés sur {weather.StormCount}");
    }

    [Fact]
    public void The_atmosphere_lets_through_less_light_near_the_horizon_and_more_red_than_blue()
    {
        var zenith = TerreAtmosphere.Transmittance(TerreAtmosphere.GroundRadius, 1f);
        var horizon = TerreAtmosphere.Transmittance(TerreAtmosphere.GroundRadius + 0.1f, 0.02f);

        // Au zénith : environ 0,9 en rouge et 0,6 à 0,75 en bleu (Rayleigh, Mie, ozone) ; au ras de l'horizon, presque rien en bleu.
        Assert.InRange(zenith.X, 0.8f, 0.97f);
        Assert.InRange(zenith.Z, 0.55f, 0.8f);
        Assert.True(horizon.X > horizon.Z * 5f, "le soleil couchant doit rougir");
        Assert.True(horizon.Z < 0.05f);
    }

    [Fact]
    public void The_camera_flies_at_400_km_and_the_sun_sets_near_30_s_and_rises_near_70_s()
    {
        for (var t = 0.0; t <= 96.0; t += 4.0)
        {
            var pose = TerreCamera.At(t);
            Assert.InRange(pose.Position.Length() - TerreAtmosphere.GroundRadius, 399f, 401f);
        }

        // Le bord de la Terre est à 109,8° du zénith vu de 400 km : jour avant, nuit pendant, lever vers 70 s, et le jour
        // revenu à la fin (soleil franchement au-dessus de l'horizontale : tout le sol en vue est éclairé).
        Assert.True(TerreCamera.SunZenithDegrees(5) < 90f);
        Assert.InRange(TerreCamera.SunZenithDegrees(30), 106f, 112f);
        Assert.True(TerreCamera.SunZenithDegrees(52) > 130f);
        Assert.InRange(TerreCamera.SunZenithDegrees(70), 106f, 112f);
        Assert.True(TerreCamera.SunZenithDegrees(96) < 80f);
    }

    [Fact]
    public void The_night_is_short_and_lit_by_the_moon()
    {
        // La nuit (soleil derrière la Terre pour la caméra) ne prend pas plus de 42 s sur 96 : elle en prenait près de 50,
        // sur un sol noir. La lune reste haute pendant toute cette nuit, et la pose de nuit ne dure que le temps de la nuit.
        var night = 0;
        for (var t = 0; t <= 96; t++)
        {
            if (TerreCamera.SunZenithDegrees(t) > 110f)
            {
                night++;
                Assert.InRange(TerreCamera.MoonElevationDegrees(t), 20f, 60f);
            }
        }

        Assert.InRange(night, 30, 42);
        Assert.True(TerreLook.Moonlight > 0f);
        Assert.True(TerreLook.Moonlight < TerreLook.SunIrradiance / 20f);
        Assert.True(TerreLook.ExposureAt(52) > 30f);
        Assert.True(TerreLook.ExposureAt(10) < 1.5f);
        Assert.True(TerreLook.ExposureAt(90) < 1.5f);
    }

    [Fact]
    public void The_nasa_images_are_embedded_and_stay_under_50_mb()
    {
        long total = 0;
        foreach (var name in new[] { TerreTextures.Surface, TerreTextures.Relief, TerreTextures.Lights, TerreTextures.Clouds })
        {
            using var stream = TerreTextures.Open(name);
            Assert.True(stream.Length > 100_000, name);
            total += stream.Length;
        }

        Assert.True(total < 50L * 1024 * 1024, $"{total} octets");
    }

    [Fact]
    public void The_camera_does_not_shake_from_one_frame_to_the_next()
    {
        // Dérivée seconde à 60 images par seconde, en double : écart au mouvement régulier, en pixels de l'image à 1440 lignes.
        // La position est rapportée au sol le plus proche (400 km sous la caméra), l'orientation au repère entier de
        // la vue (roulis compris), le champ au bord de l'image.
        const double h = 1.0 / 60.0;
        var worst = 0.0;
        for (var t = h; t < 96.0 - h; t += h)
        {
            var (a, b, c) = (Track.Of(Pose(t - h)), Track.Of(Pose(t)), Track.Of(Pose(t + h)));
            var pixel = 2 * Math.Tan(b.HalfFov) / 1440;
            worst = Math.Max(worst, Track.Bend(a.Position, b.Position, c.Position) / 400.0 / pixel);
            for (var axis = 0; axis < 3; axis++)
            {
                worst = Math.Max(worst, Track.Bend(a.Axes[axis], b.Axes[axis], c.Axes[axis]) / pixel);
            }

            worst = Math.Max(worst, Math.Abs(Math.Tan(a.HalfFov) - (2 * Math.Tan(b.HalfFov)) + Math.Tan(c.HalfFov)) / pixel);
        }

        Assert.True(worst < 0.05, $"secousse de {worst:F3} pixel d'une image à l'autre");
    }

    [Fact]
    public void The_rays_follow_the_camera_to_a_hundredth_of_a_pixel()
    {
        // Rayons du shader (ViewRayDirection : rotation de la vue seule, en float) comparés au calcul en double. L'ancienne voie
        // (RayDirection, par InvViewProj avec la position et la profondeur) s'en écartait d'une fraction de pixel à plusieurs pixels,
        // autrement à chaque image : c'était le tremblement.
        double steady = 0, former = 0;
        foreach (var start in new[] { 30.0, 60.0 })
        {
            for (var k = 0; k < 30; k++)
            {
                var (now, before) = Track.RayErrors(Pose(start + (k / 60.0)), 2560, 1440, TerreCamera.NearPlane, TerreCamera.FarPlane);
                steady = Math.Max(steady, now);
                former = Math.Max(former, before);
            }
        }

        Assert.True(steady < 0.01, $"rayons à {steady:F4} pixel du calcul en double");
        Assert.True(former > 0.2, $"l'ancienne voie ne s'écartait que de {former:F3} pixel");
    }

    private static (ulong Checksum, uint[] Cells, Vector4[] Flashes) Simulate(int workers)
    {
        var weather = new TerreWeather(light: true);
        using var pool = new VilleCpuPool(workers, new VilleCpuLoad());
        weather.Prepare(pool);
        var tick = TerreCpuThread.TickOf(40.0);
        weather.Reset(tick);
        for (var k = 0; k < 13; k++)
        {
            weather.Advance(++tick);
        }

        var cells = new uint[weather.Cells * 2];
        var flashes = new Vector4[TerreWeather.MaxFlashes * 2];
        weather.Publish(tick, cells, flashes, out _);
        return (weather.Checksum(), cells, flashes);
    }

    /// <summary>Pose de la caméra en double, et rayons de l'image calculés comme le shader, comme l'ancienne voie et en double.</summary>

    /// <summary>Pose de la caméra à un instant du film.</summary>
    private static CameraPose Pose(double time) => TerreCamera.At(time);

    private static class Track
    {
        public static (double[] Position, double[][] Axes, double HalfFov) Of(CameraPose pose)
        {
            var (forward, right, above) = Axes(pose);
            return (Of(pose.Position), [forward, right, above], pose.FovYDegrees * Math.PI / 360);
        }

        /// <summary>Repère exact de CreateLookAt, roulis compris : avant, droite, haut de l'image.</summary>
        public static (double[] Forward, double[] Right, double[] Above) Axes(CameraPose pose)
        {
            var back = Unit(Sub(Of(pose.Position), Of(pose.Target)));
            var forward = Scale(back, -1);
            var up = Math.Abs(forward[1]) > 0.999 ? new double[] { 0, 0, 1 } : [0, 1, 0];
            var roll = pose.RollDegrees * Math.PI / 180;
            up = Add(Add(Scale(up, Math.Cos(roll)), Scale(Cross(forward, up), Math.Sin(roll))), Scale(forward, Dot(forward, up) * (1 - Math.Cos(roll))));
            var right = Unit(Cross(up, back));
            return (forward, right, Cross(back, right));
        }

        /// <summary>Écart au milieu de trois points successifs : |a − 2b + c|.</summary>
        public static double Bend(double[] a, double[] b, double[] c) =>
            Math.Sqrt(Enumerable.Range(0, 3).Sum(i => Math.Pow(a[i] - (2 * b[i]) + c[i], 2)));

        /// <summary>Plus grand écart (pixels) aux rayons exacts, sur les coins et le centre : voie du shader, ancienne voie.</summary>
        public static (double Steady, double Former) RayErrors(CameraPose pose, int width, int height, float near, float far)
        {
            var view = pose.ViewMatrix();
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(pose.FovYDegrees * MathF.PI / 180f, width / (float)height, near, far);
            Matrix4x4.Invert(view * proj, out var inverseViewProj);
            Matrix4x4.Invert(view, out var inverseView);

            var (forward, right, above) = Axes(pose);
            var tan = Math.Tan(pose.FovYDegrees * Math.PI / 360);
            var pixel = 2 * tan / height;

            double steady = 0, former = 0;
            foreach (var (x, y) in new[] { (0.0, 0.0), (-1.0, -1.0), (1.0, -1.0), (-1.0, 1.0), (1.0, 1.0) })
            {
                var exact = Unit(Add(Add(Scale(right, x * tan * width / height), Scale(above, y * tan)), forward));
                var local = new Vector3(((float)x + proj.M31) / proj.M11, ((float)y + proj.M32) / proj.M22, -1f);
                var shader = Vector3.Normalize(Vector3.TransformNormal(local, inverseView));
                var farPoint = Vector4.Transform(new Vector4((float)x, (float)y, 1f, 1f), inverseViewProj);
                var old = Vector3.Normalize((new Vector3(farPoint.X, farPoint.Y, farPoint.Z) / farPoint.W) - pose.Position);
                steady = Math.Max(steady, Angle(exact, shader) / pixel);
                former = Math.Max(former, Angle(exact, old) / pixel);
            }

            return (steady, former);
        }

        private static double Angle(double[] exact, Vector3 v) => Math.Sqrt(Math.Max(0, Dot(Sub(Of(v), exact), Sub(Of(v), exact))));

        private static double[] Of(Vector3 v) => [v.X, v.Y, v.Z];

        private static double[] Add(double[] a, double[] b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];

        private static double[] Sub(double[] a, double[] b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];

        private static double[] Scale(double[] a, double s) => [a[0] * s, a[1] * s, a[2] * s];

        private static double Dot(double[] a, double[] b) => (a[0] * b[0]) + (a[1] * b[1]) + (a[2] * b[2]);

        private static double[] Cross(double[] a, double[] b) => [(a[1] * b[2]) - (a[2] * b[1]), (a[2] * b[0]) - (a[0] * b[2]), (a[0] * b[1]) - (a[1] * b[0])];

        private static double[] Unit(double[] a) => Scale(a, 1 / Math.Sqrt(Dot(a, a)));
    }
}
