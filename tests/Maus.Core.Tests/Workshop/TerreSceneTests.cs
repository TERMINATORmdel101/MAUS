using System.Numerics;
using Maus.Bench;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Terre;
using Maus.Bench.Scenes.Ville;
using Vortice.WIC;

namespace Maus.Core.Tests.Workshop;

/// <summary>La Terre se lance seule par son nom ; son temps qu'il fait est reproductible, son atmosphère et sa caméra plausibles, sans carte graphique.</summary>
public class TerreSceneTests
{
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
    public void A_late_measure_catches_up_in_small_batches_and_never_starts_again_from_zero()
    {
        var weather = new FakeWeather { NextReset = TimeSpan.FromSeconds(3) };
        using var thread = new TerreCpuThread(weather, workers: 1, capture: false);
        thread.SetInput(0.0);
        thread.Start();
        Assert.Equal(0, thread.AcquireExact(0.0).Tick);

        // Deux secondes de retard d'un coup, puis l'horloge continue : une image de plus après chaque publication.
        var clock = 2.0;
        weather.Published = tick =>
        {
            weather.Lags.Add(TerreCpuThread.TickOf(clock) - tick);
            if (weather.Lags.Count < 60)
            {
                clock += 1.0 / 60.0;
                thread.SetInput(clock);
            }
        };
        thread.SetInput(clock);
        Assert.True(SpinWait.SpinUntil(() => weather.Lags.Count >= 60, TimeSpan.FromSeconds(20)), $"{weather.Lags.Count} publications seulement");
        var report = thread.Stop();

        // Un seul départ de zéro, celui du premier pas.
        Assert.Equal(1, weather.Resets);
        Assert.Equal(108, weather.Lags[0]);
        for (var i = 1; i < weather.Lags.Count; i++)
        {
            Assert.True(weather.Lags[i] < weather.Lags[i - 1] || weather.Lags[i] <= 1, $"le retard ne baisse pas : {string.Join(", ", weather.Lags)}");
        }

        Assert.True(weather.Lags[^1] <= 1);
        Assert.Contains("retard au plus 120 pas, plus d'une seconde de retard 1 fois", report, StringComparison.Ordinal);
    }

    [Fact]
    public void A_capture_and_a_step_back_start_again_from_zero()
    {
        // Une capture va d'un instant à l'autre : ses images ne dépendent pas de celles d'avant.
        var weather = new FakeWeather();
        using (var thread = new TerreCpuThread(weather, workers: 1, capture: true))
        {
            thread.SetInput(0.0);
            thread.Start();
            Assert.Equal(0, thread.AcquireExact(0.0).Tick);
            thread.SetInput(30.0);
            Assert.Equal(1800, thread.AcquireExact(30.0).Tick);
        }

        Assert.Equal(2, weather.Resets);

        weather = new FakeWeather();
        using (var thread = new TerreCpuThread(weather, workers: 1, capture: false))
        {
            thread.SetInput(5.0);
            thread.Start();
            Assert.Equal(300, thread.AcquireExact(5.0).Tick);
            thread.SetInput(1.0);
            Assert.Equal(60, thread.AcquireExact(1.0).Tick);
        }

        Assert.Equal(2, weather.Resets);
    }

    [Fact]
    public void A_failure_of_the_weather_is_named_in_the_report_and_nobody_waits_for_it()
    {
        // Une panne d'un type quelconque : le rendu garde le dernier état, la capture n'attend pas un fil arrêté.
        var weather = new FakeWeather { Failure = new NotSupportedException("panne d'essai") };
        using var thread = new TerreCpuThread(weather, workers: 1, capture: true);
        thread.SetInput(0.0);
        thread.Start();
        Assert.Equal(0, thread.AcquireExact(0.0).Tick);
        thread.SetInput(0.5);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(0, thread.AcquireExact(0.5).Tick);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed.TotalSeconds:0.0} s d'attente");
        Assert.Contains("panne : panne d'essai", thread.Stop(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_storm_clouds_near_sardinia_stay_apart_from_each_other()
    {
        // Couverture en cloche (exp(-d²/r²)) : le gros du nuage tient dans 1,35 rayon (couverture 0,16) ; au-delà, le bruit ne laisse que
        // des lambeaux, qui peuvent rejoindre l'orage voisin.
        const double Bulk = 1.35;
        var weather = new TerreWeather(light: true);
        int[] group = [5, 10, 28, 32, 41, 43];
        for (var t = 50f; t <= 70f; t += 1f)
        {
            foreach (var a in group)
            {
                foreach (var b in group.Where(b => b > a))
                {
                    var (one, two) = (weather.StormAt(a, t), weather.StormAt(b, t));
                    var gap = Kilometers(one, two) - (Bulk * (one.Radius + two.Radius));
                    Assert.True(gap > 10, $"à t = {t} s, les nuages des orages {a} et {b} se touchent (écart {gap:0} km)");
                }
            }
        }
    }

    [Fact]
    public void The_two_moved_storms_are_never_in_the_picture_and_the_others_keep_their_place()
    {
        var weather = new TerreWeather(light: true);
        Assert.Equal([10, 28], TerreWeather.MovedStorms);
        foreach (var storm in TerreWeather.MovedStorms)
        {
            for (var t = 0f; t <= 96f; t += 0.25f)
            {
                var (latitude, longitude, _) = weather.StormAt(storm, t);
                Assert.False(InPicture(latitude, longitude, t, marginKm: 300), $"orage {storm} dans l'image à t = {t} s");
            }
        }

        // La même mesure voit bien, vers 60 s, un orage resté en place.
        var seen = weather.StormAt(5, 60f);
        Assert.True(InPicture(seen.Latitude, seen.Longitude, 60f, marginKm: 0));

        // Places du tirage d'origine à t = 0 (degrés, km), calculées à part : le tirage n'a pas changé.
        foreach (var (storm, latitude, longitude, radius) in new[] { (0, 37.533f, -7.923f, 100.40f), (5, 39.054f, 6.048f, 59.08f), (32, 41.685f, 6.204f, 97.88f), (41, 37.920f, 4.740f, 68.62f), (43, 38.846f, 8.568f, 46.75f) })
        {
            var place = weather.StormAt(storm, 0f);
            Assert.Equal(latitude, place.Latitude, 0.01f);
            Assert.Equal(longitude, place.Longitude, 0.01f);
            Assert.Equal(radius, place.Radius, 0.1f);
        }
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
    public void Between_two_wind_maps_the_clouds_go_where_the_next_map_will_put_them()
    {
        var weather = new TerreWeather(light: true);
        using var pool = new VilleCpuPool(2, new VilleCpuLoad());
        weather.Prepare(pool);
        var tick = TerreCpuThread.TickOf(30.0);
        weather.Reset(tick);
        var maps = new uint[3][];
        for (var map = 0; map < maps.Length; map++)
        {
            maps[map] = new uint[weather.Cells * TerreWeather.CellWords];
            weather.Publish(tick, maps[map], new Vector4[TerreWeather.MaxFlashes * 2], out _);
            for (var k = 0; k < TerreWeather.FlowTicks; k++)
            {
                weather.Advance(++tick);
            }
        }

        // Déplacement vers l'est, en km, de 0 à 70° nord : ce que la caméra voit.
        double moved = 0, missed = 0;
        for (var y = weather.Height / 9; y < weather.Height / 2; y++)
        {
            var km = 2 * Math.PI * TerreAtmosphere.GroundRadius * Math.Cos((0.5 - ((y + 0.5) / weather.Height)) * Math.PI);
            for (var x = 0; x < weather.Width; x++)
            {
                var word = ((y * weather.Width) + x) * TerreWeather.CellWords;
                var (first, second, third) = (East(maps[0]), East(maps[1]), East(maps[2]));
                moved = Math.Max(moved, Math.Abs(third - second) * km);
                missed = Math.Max(missed, Math.Abs(third - (second + (second - first))) * km);

                double East(uint[] map) => BitConverter.UInt32BitsToSingle(map[word]);
            }
        }

        // Un pixel couvre environ 0,3 km au plus près : sans prolongation, le saut se voit ; avec elle, il reste plus petit qu'un pixel.
        Assert.True(moved > 0.6, $"les nuages n'avancent que de {moved:0.000} km d'une carte à l'autre");
        Assert.True(missed < 0.3, $"la carte prolongée se trompe de {missed:0.000} km");
    }

    [Fact]
    public void In_light_mode_no_storm_fades_away_between_two_cells()
    {
        // Mode léger : une case fait 156 km, un orage 35 à 105. Posé à sa vraie taille, il s'effaçait en passant entre deux cases.
        var weather = new TerreWeather(light: true);
        using var pool = new VilleCpuPool(2, new VilleCpuLoad());
        weather.Prepare(pool);
        var tick = TerreCpuThread.TickOf(50.0);
        weather.Reset(tick);
        var cells = new uint[weather.Cells * TerreWeather.CellWords];
        var strongest = new float[weather.StormCount];
        for (var t = 50; t <= 70; t++)
        {
            weather.Publish(tick, cells, new Vector4[TerreWeather.MaxFlashes * 2], out _);
            for (var storm = 0; storm < strongest.Length; storm++)
            {
                var (latitude, longitude, _) = weather.StormAt(storm, t);
                var cover = 0f;
                for (var y = -1; y <= 1; y++)
                {
                    for (var x = -1; x <= 1; x++)
                    {
                        var row = Math.Clamp((int)((90f - latitude) * weather.Height / 180f) + y, 0, weather.Height - 1);
                        var column = ((int)MathF.Floor((longitude + 180f) * weather.Width / 360f) + x + weather.Width) % weather.Width;
                        var word = cells[(((row * weather.Width) + column) * TerreWeather.CellWords) + 2];
                        cover = MathF.Max(cover, (float)BitConverter.UInt16BitsToHalf((ushort)word));
                    }
                }

                strongest[storm] = MathF.Max(strongest[storm], cover);
                Assert.True(cover > 0.35f * strongest[storm], $"orage {storm}, t = {t} s : couverture {cover:0.00} après {strongest[storm]:0.00}");
            }

            for (var k = 0; k < 60; k++)
            {
                weather.Advance(++tick);
            }
        }

        Assert.True(strongest.Count(s => s > 0.5f) > strongest.Length / 2, "presque aucun orage sur la carte");
    }

    [Fact]
    public void The_wind_map_is_carried_on_only_from_two_maps_close_in_time()
    {
        Assert.Equal(62.0, TerreWeather.FlowTime(TerreCpuThread.TickOf(62.0) + TerreWeather.FlowTicks - 1));
        Assert.Equal(0f, TerreScene.FlowAhead(62.0, 62.0, 61.9));
        Assert.Equal(0.5f, TerreScene.FlowAhead(62.05, 62.0, 61.9), 0.001f);

        // Processeur débordé : les nuages attendent la carte suivante.
        Assert.Equal(TerreScene.MaxAhead, TerreScene.FlowAhead(65.0, 62.0, 61.9));

        // Une seule carte, saut d'un instant à un autre, retour en arrière : la carte telle quelle.
        Assert.Equal(0f, TerreScene.FlowAhead(0.05, 0.0, double.NaN));
        Assert.Equal(0f, TerreScene.FlowAhead(90.05, 90.0, 62.0));
        Assert.Equal(0f, TerreScene.FlowAhead(10.05, 10.0, 62.0));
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
    public void The_nasa_images_are_shipped_and_stay_under_50_mb()
    {
        long total = 0;
        foreach (var name in new[] { TerreTextures.Surface, TerreTextures.Relief, TerreTextures.Lights, TerreTextures.Clouds })
        {
            using var stream = SceneFiles.Open(name);
            Assert.True(stream.Length > 100_000, name);
            total += stream.Length;
        }

        Assert.True(total < 50L * 1024 * 1024, $"{total} octets");
    }

    [Fact]
    public void The_grey_images_are_read_on_one_channel_with_the_same_values()
    {
        // Un JPEG à un canal se lit tel quel : les octets sont ceux de la lecture en quatre canaux.
        using (var stream = SceneFiles.Open(TerreTextures.Clouds))
        {
            var (rgba, width, height) = ImageFile.LoadRgba(stream);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var (gray, grayWidth, grayHeight) = TerreTextures.LoadGray(TerreTextures.Clouds);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal((width, height, width * height), (grayWidth, grayHeight, gray.Length));
            for (var i = 0; i < gray.Length; i++)
            {
                if (gray[i] != rgba[i * 4])
                {
                    Assert.Fail($"point {i} : {gray[i]} au lieu de {rgba[i * 4]}");
                }
            }

            Assert.True(allocated < 2L * gray.Length, $"{allocated} octets réservés pour une image de {gray.Length} points");
        }

        foreach (var name in new[] { TerreTextures.Relief, TerreTextures.Lights, TerreTextures.Clouds })
        {
            Assert.Equal(1, JpegChannels(name));
        }

        Assert.Equal(3, JpegChannels(TerreTextures.Surface));
    }

    [Fact]
    public void The_shallow_seas_send_the_sun_back_and_the_forests_do_not()
    {
        // Le relief range les fonds peu profonds avec les terres basses : c'est la couleur de la surface qui dit où est l'eau, sans quoi
        // le reflet du soleil s'arrête net en pleine mer (mer Noire, à la fin de la scène).
        var orbit = ShaderLibrary.Resolve("terre_orbit.hlsl", 0);
        Assert.Contains("seaMix = max(seaMix, WaterByColor(", orbit, StringComparison.Ordinal);
        var (redLow, redHigh) = (VilleMateriauxTests.Constant(orbit, "WaterRedLow"), VilleMateriauxTests.Constant(orbit, "WaterRedHigh"));
        var (excessLow, excessHigh) = (VilleMateriauxTests.Constant(orbit, "WaterExcessLow"), VilleMateriauxTests.Constant(orbit, "WaterExcessHigh"));

        var (pixels, width, height) = SmallSurface();
        float Water(float latitude, float longitude)
        {
            var at = (((int)((90f - latitude) / 180f * height) * width) + (int)((longitude + 180f) / 360f * width)) * 4;
            var (red, blue) = (Linear(pixels[at]), Linear(pixels[at + 2]));
            return (1f - Step(redLow, redHigh, red)) * (1f - Step(excessLow, excessHigh, red - blue));
        }

        foreach (var (place, latitude, longitude) in new[]
        {
            ("mer du Nord", 56f, 3f), ("Manche", 50.2f, -1.5f), ("Baltique", 55.6f, 17.5f), ("golfe de Botnie", 62f, 19.5f), ("mer d'Azov", 46.2f, 36.7f),
            ("nord-ouest de la mer Noire", 45.4f, 31f), ("nord de l'Adriatique", 44.6f, 13.2f), ("golfe de Gabès", 34.2f, 11.5f), ("golfe du Lion", 43.1f, 4f),
            ("mer d'Irlande", 53.7f, -5f), ("golfe Persique", 27.5f, 51f), ("milieu de l'Atlantique", 30f, -40f),
        })
        {
            Assert.True(Water(latitude, longitude) > 0.99f, $"{place} : {Water(latitude, longitude)}");
        }

        foreach (var (place, latitude, longitude) in new[]
        {
            ("Sahara", 25f, 5f), ("Forêt-Noire", 48.3f, 8.2f), ("plaine du Pô", 45.1f, 10f), ("Landes", 44.3f, -0.7f), ("Suède", 60.5f, 14f), ("Finlande", 63f, 28f),
            ("delta du Danube", 45.2f, 29.3f), ("Pays-Bas", 52.2f, 5.8f), ("Écosse", 57f, -4.5f), ("taïga", 62f, 45f), ("forêts de la mer Noire", 40.9f, 38.5f),
        })
        {
            Assert.True(Water(latitude, longitude) < 0.01f, $"{place} : {Water(latitude, longitude)}");
        }

        static float Linear(byte value) => value <= 10 ? value / 255f / 12.92f : MathF.Pow(((value / 255f) + 0.055f) / 1.055f, 2.4f);

        static float Step(float from, float to, float x)
        {
            var part = Math.Clamp((x - from) / (to - from), 0f, 1f);
            return part * part * (3f - (2f * part));
        }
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

        var cells = new uint[weather.Cells * TerreWeather.CellWords];
        var flashes = new Vector4[TerreWeather.MaxFlashes * 2];
        weather.Publish(tick, cells, flashes, out _);
        return (weather.Checksum(), cells, flashes);
    }

    /// <summary>Canaux de couleur d'un JPEG, lus dans son en-tête de trame (segments SOF0 à SOF2).</summary>
    private static int JpegChannels(string name)
    {
        using var stream = SceneFiles.Open(name);
        using var reader = new BinaryReader(stream);
        Assert.Equal(0xD8FF, reader.ReadUInt16());
        while (true)
        {
            Assert.Equal(0xFF, reader.ReadByte());
            var marker = reader.ReadByte();
            var length = (reader.ReadByte() << 8) | reader.ReadByte();
            var segment = reader.ReadBytes(length - 2);
            if (marker is >= 0xC0 and <= 0xC2)
            {
                return segment[5];
            }
        }
    }

    /// <summary>Surface au huitième (2 048 × 1 024, RVBA) : WIC la réduit en la décodant, l'image entière prendrait 512 Mo.</summary>
    private static (byte[] Pixels, int Width, int Height) SmallSurface()
    {
        using var stream = SceneFiles.Open(TerreTextures.Surface);
        using var factory = new IWICImagingFactory();
        using var decoder = factory.CreateDecoderFromStream(stream);
        using var frame = decoder.GetFrame(0);
        var (width, height) = (frame.Size.Width / 8, frame.Size.Height / 8);
        using var scaler = factory.CreateBitmapScaler();
        scaler.Initialize(frame, (uint)width, (uint)height, BitmapInterpolationMode.Fant);
        using var converter = factory.CreateFormatConverter();
        converter.Initialize(scaler, Vortice.WIC.PixelFormat.Format32bppRGBA);
        var pixels = new byte[width * height * 4];
        converter.CopyPixels((uint)(width * 4), pixels);
        return (pixels, width, height);
    }

    /// <summary>Distance au sol entre deux orages proches (km).</summary>
    private static double Kilometers((float Latitude, float Longitude, float Radius) a, (float Latitude, float Longitude, float Radius) b)
    {
        var cos = Math.Cos((a.Latitude + b.Latitude) * Math.PI / 360);
        return 111.195 * Math.Sqrt(Math.Pow(a.Latitude - b.Latitude, 2) + Math.Pow((a.Longitude - b.Longitude) * cos, 2));
    }

    /// <summary>Un nuage de 16 km de haut à cet endroit tombe dans l'image large, avec une marge autour de lui, devant l'horizon.</summary>
    private static bool InPicture(float latitude, float longitude, float time, float marginKm)
    {
        var pose = Pose(time);
        var view = pose.ViewMatrix();
        var tan = MathF.Tan(pose.FovYDegrees * MathF.PI / 360f);
        var up = TerreCamera.Direction(latitude, longitude);
        foreach (var height in new[] { 0f, TerreClouds.MaxTop })
        {
            var point = up * (TerreAtmosphere.GroundRadius + height);
            var toEye = Vector3.Normalize(pose.Position - point);
            var local = Vector3.Transform(point, view);
            var depth = -local.Z;

            // Horizon : un peu au-delà de la tangente (cosinus -0,09), un sommet élevé dépasse encore.
            if (depth > 0f && Vector3.Dot(toEye, up) > -0.09f
                && MathF.Abs(local.X) - marginKm < depth * tan * 16f / 9f && MathF.Abs(local.Y) - marginKm < depth * tan)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Fausse simulation, immédiate : au choix, un nouveau départ de zéro qui dure, ou une panne au premier pas.</summary>
    private sealed class FakeWeather : ITerreWeather
    {
        public int Resets { get; private set; }

        public TimeSpan NextReset { get; init; }

        public List<long> Lags { get; } = [];

        public Action<long>? Published { get; set; }

        public Exception? Failure { get; init; }

        public int Width => 2;

        public int Height => 1;

        public int Cells => 2;

        public int StormCount => 0;

        public int VortexCount => 0;

        public long FlowVersion { get; private set; }

        public void Prepare(VilleCpuPool pool)
        {
        }

        public long Reset(long tick)
        {
            if (++Resets > 1)
            {
                Thread.Sleep(NextReset);
            }

            FlowVersion++;
            return 1;
        }

        public long Advance(long tick) => Failure is { } failure ? throw failure : 1;

        public long Publish(long tick, uint[]? cells, Vector4[] flashes, out int flashCount)
        {
            flashCount = 0;
            Published?.Invoke(tick);
            return 1;
        }

        public ulong Checksum() => 0;

        public float MaxDisplacementKm() => 0f;
    }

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
