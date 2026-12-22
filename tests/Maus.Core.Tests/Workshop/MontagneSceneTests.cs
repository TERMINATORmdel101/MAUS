using System.Numerics;
using Maus.Bench;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Montagne;
using Maus.Bench.Scenes.Montagne.Cpu;

namespace Maus.Core.Tests.Workshop;

/// <summary>La montagne reste hors de la passe normale, ses shaders compilent sans carte, son relief et son air rendent toujours la même chose.</summary>
public class MontagneSceneTests
{
    [Fact]
    public void The_normal_pass_does_not_contain_the_mountain()
    {
        var scenes = BenchmarkProgram.CreateScenes([]);
        try
        {
            Assert.DoesNotContain(scenes, s => s.Id == MontagneScene.SceneId);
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
    public void The_mountain_comes_only_when_asked_by_name()
    {
        var scenes = BenchmarkProgram.CreateScenes(new HashSet<string>(["MONTAGNE"], StringComparer.OrdinalIgnoreCase));
        var scene = Assert.Single(scenes);
        Assert.Equal(MontagneScene.SceneId, scene.Id);
        Assert.Equal(96, scene.Duration);
        scene.Dispose();
    }

    /// <summary>Chaque point d'entrée compile, en mode normal et léger, sans carte graphique (compilateur de Windows seulement).</summary>
    [Theory]
    [InlineData("montagne.hlsl", "MountainPS")]
    [InlineData("montagne.hlsl", "GroundBakePS")]
    [InlineData("montagne_lens.hlsl", "ReducePS")]
    [InlineData("montagne_lens.hlsl", "ComposePS")]
    public void The_shaders_compile(string file, string entry)
    {
        var shaders = new ShaderLibrary(useCache: false);
        Assert.NotEmpty(shaders.Get(file, entry, "ps_5_0").Bytecode.ToArray());
        Assert.NotEmpty(shaders.Get(file, entry, "ps_5_0", ("MAUS_LIGHT", "1")).Bytecode.ToArray());
    }

    /// <summary>Les photographies chargées sont exactement celles que la bibliothèque embarque : aucune ne manque, aucune ne reste sans emploi.</summary>
    [Fact]
    public void The_photographs_loaded_are_exactly_the_ones_embedded()
    {
        var embedded = typeof(MontagneScene).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith("Maus.Bench.Montagne.", StringComparison.Ordinal) && n.EndsWith(".jpg", StringComparison.Ordinal))
            .Select(n => n["Maus.Bench.Montagne.".Length..])
            .Order(StringComparer.Ordinal);
        Assert.Equal(MontagneImages.Files.Order(StringComparer.Ordinal), embedded);

        // Chaque image garde sa taille d'origine et descend jusqu'au niveau d'un seul point.
        var levels = MontagneImages.Levels("affleurements_normale.jpg", ImageRole.Normal);
        Assert.Equal((1024, 1024), (levels[0].Width, levels[0].Height));
        Assert.Equal((1, 1), (levels[^1].Width, levels[^1].Height));
    }

    /// <summary>Deux images de normales en une texture : les pentes de chacune, et le vert d'une image DirectX retourné.</summary>
    [Fact]
    public void Two_normal_images_share_one_texture_in_the_same_convention()
    {
        List<(byte[] Pixels, int Width, int Height)> openGl = [([200, 60, 250, 255], 1, 1)];
        List<(byte[] Pixels, int Width, int Height)> directX = [([90, 60, 240, 255], 1, 1)];
        var packed = Assert.Single(MontagneImages.Slopes(openGl, false, directX, true));
        Assert.Equal(new byte[] { 200, 60, 90, 195 }, packed.Pixels);

        // Deux images de tailles différentes ne se réunissent pas.
        List<(byte[] Pixels, int Width, int Height)> wide = [(new byte[16], 2, 2), ([0, 0, 0, 0], 1, 1)];
        Assert.Throws<InvalidOperationException>(() => MontagneImages.Slopes(openGl, false, wide, false));
    }

    /// <summary>Roche et éboulis en une texture : clarté de la roche autour de sa moyenne, sa chaleur, clarté des éboulis, leur part d'herbe.</summary>
    [Fact]
    public void Rock_and_scree_share_one_texture_of_grain()
    {
        // Deux niveaux : le dernier (un point) donne la moyenne de la roche. Roche : un point à la moyenne, un point rouge plus
        // clair. Éboulis : une pierre grise, une mousse verte.
        List<(byte[] Pixels, int Width, int Height)> rock = [([128, 100, 80, 255, 200, 100, 60, 255], 2, 1), ([128, 100, 80, 255], 1, 1)];
        List<(byte[] Pixels, int Width, int Height)> scree = [([128, 128, 128, 255, 60, 110, 30, 255], 2, 1), ([100, 120, 90, 255], 1, 1)];
        var levels = MontagneImages.Grains(rock, scree);
        Assert.Equal(2, levels.Count);
        var p = levels[0].Pixels;

        // À la moyenne : clarté 0,5 (racine du quart), chaleur nulle (0,5).
        Assert.InRange(p[0], 127, 128);
        Assert.InRange(p[1], 127, 128);
        // Plus rouge que la moyenne : plus clair et plus chaud.
        Assert.True(p[4] > p[0] + 15, $"clarté {p[4]}");
        Assert.True(p[5] > p[1] + 40, $"chaleur {p[5]}");
        // Pierre grise : pas d'herbe ; mousse : beaucoup, et plus sombre.
        Assert.InRange(p[3], 0, 2);
        Assert.True(p[7] > 150, $"part d'herbe {p[7]}");
        Assert.True(p[6] < p[2], $"clarté de la mousse {p[6]}, de la pierre {p[2]}");
    }

    /// <summary>La carte du sol a le côté du relief : la constante du shader est celle du processeur.</summary>
    [Fact]
    public void The_ground_map_of_the_shader_has_the_size_of_the_relief()
    {
        using var stream = typeof(MontagneScene).Assembly.GetManifestResourceStream("Maus.Bench.Shaders.montagne_matieres.hlsl");
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream);
        Assert.Contains($"static const float GroundSize = {MontagneRelief.Size}.0;", reader.ReadToEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_relief_is_the_real_massif_and_extends_without_a_step()
    {
        var relief = MontagneRelief.Instance;
        Assert.Equal(MontagneRelief.Size * MontagneRelief.Size, relief.Heights.Length);
        Assert.InRange(relief.Heights.Min(), 2500f, 3000f);
        Assert.InRange(relief.Heights.Max(), 8600f, 8900f);

        // Repli en miroir : continu au bord, et la même altitude de part et d'autre.
        var edge = MontagneRelief.HalfExtent;
        Assert.InRange(MathF.Abs(relief.HeightAt(edge - 30f, 1000f) - relief.HeightAt(edge + 30f, 1000f)), 0f, 20f);
        Assert.Equal(MontagneRelief.Size - 1, MontagneRelief.Mirror(MontagneRelief.Size - 1), 3);
        Assert.Equal(MontagneRelief.Size - 2, MontagneRelief.Mirror(MontagneRelief.Size), 3);
    }

    [Fact]
    public void The_camera_stays_well_above_the_ridges()
    {
        var relief = MontagneRelief.Instance;
        for (var t = 0.0; t <= 96.0; t += 0.5)
        {
            var pose = MontagneScene.Path.Evaluate(t * MontagneScene.Path.Duration / 96.0);
            var ground = relief.MaxAround(pose.Position, 400f);
            Assert.True(pose.Position.Y > ground + 200f, $"t = {t} : caméra à {pose.Position.Y:0} m, relief à {ground:0} m");
        }
    }

    [Fact]
    public void The_sun_lights_the_summit_before_the_valleys()
    {
        Assert.True(MontagneSky.SunElevationDegrees(5) < -4.5f);
        Assert.InRange(MontagneSky.SunElevationDegrees(23), -3.1f, -2.8f);
        Assert.True(MontagneSky.SunElevationDegrees(96) > 4.5f);
        Assert.Equal(0f, MontagneSky.Heating(10), 3);
        Assert.Equal(1f, MontagneSky.Heating(96), 3);
    }

    [Fact]
    public void The_valley_air_is_the_same_at_any_number_of_threads_and_melts_in_the_sun()
    {
        var one = new MontagneAir(MontagneRelief.Instance, 1);
        var many = new MontagneAir(MontagneRelief.Instance, 6);
        for (var i = 0; i < 20; i++)
        {
            one.Advance(MontagneAir.Step);
            many.Advance(MontagneAir.Step);
        }

        Assert.Equal(20, one.Steps);
        Assert.Equal(one.Checksum, many.Checksum);

        // À grands pas jusqu'à t = 96 s : la mer de nuages du matin a fondu en bonne partie.
        var before = one.Checksum;
        while (one.Steps * MontagneAir.Step < 96f)
        {
            one.Advance(MontagneAir.Step * 15);
        }

        Assert.True(one.Checksum < before * 0.8, $"air : {before:0} avant, {one.Checksum:0} après");
    }

    [Fact]
    public void A_failure_of_the_air_is_named_in_the_report_and_nobody_waits_for_it()
    {
        using var thread = new MontagneCpuThread(2, (_, _) => throw new NotSupportedException("panne d'essai"));
        thread.SetInput(0.0, exact: true);
        thread.Start();
        Assert.NotNull(thread.AcquireExact(0.0, out _));

        // Le fil s'est arrêté : la capture garde le dernier état sans l'attendre, et le bilan dit la panne.
        thread.SetInput(1.0, exact: true);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.NotNull(thread.AcquireExact(1.0, out var published));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed.TotalSeconds:0.0} s d'attente");
        Assert.Equal(0.0, published);
        Assert.Contains("panne : panne d'essai", thread.Stop(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_camera_does_not_shake_from_one_frame_to_the_next()
    {
        // Dérivée seconde à 60 images par seconde, en double : écart au mouvement régulier, en pixels de l'image à 1440 lignes.
        // La position est rapportée au sol le plus proche (crêtes à 300 m au moins), l'orientation au repère entier de
        // la vue (roulis compris), le champ au bord de l'image.
        const double h = 1.0 / 60.0;
        var worst = 0.0;
        for (var t = h; t < 96.0 - h; t += h)
        {
            var (a, b, c) = (Track.Of(Pose(t - h)), Track.Of(Pose(t)), Track.Of(Pose(t + h)));
            var pixel = 2 * Math.Tan(b.HalfFov) / 1440;
            worst = Math.Max(worst, Track.Bend(a.Position, b.Position, c.Position) / 300.0 / pixel);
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
                var (now, before) = Track.RayErrors(Pose(start + (k / 60.0)), 2560, 1440, MontagneScene.NearPlane, MontagneScene.FarPlane);
                steady = Math.Max(steady, now);
                former = Math.Max(former, before);
            }
        }

        Assert.True(steady < 0.01, $"rayons à {steady:F4} pixel du calcul en double");
        Assert.True(former > 0.2, $"l'ancienne voie ne s'écartait que de {former:F3} pixel");
    }

    [Fact]
    public void The_tree_bases_compile_for_the_compute_pass()
    {
        var shaders = new ShaderLibrary(useCache: false);
        Assert.NotEmpty(shaders.Get("montagne.hlsl", "ForestBaseCS", "cs_5_0").Bytecode.ToArray());
        Assert.NotEmpty(shaders.Get("montagne.hlsl", "ForestBaseCS", "cs_5_0", ("MAUS_LIGHT", "1")).Bytecode.ToArray());
    }

    /// <summary>
    /// La forêt ne dépend pas du nombre de fils, et aucun arbre n'est sur du très raide : 42° au plus sur le relief pour tous ;
    /// pour les arbres épars (au-dessus de la forêt, ceux que la caméra voit de près), 40° au plus sur le relief comme sur le
    /// sol dessiné au pied même (bosses du détail comprises), loin de la neige, pas sous une paroi ni dans une ravine.
    /// </summary>
    [Fact]
    public void The_forest_is_the_same_at_any_number_of_threads_and_grows_only_where_trees_grow()
    {
        var relief = MontagneRelief.Instance;
        var one = new MontagneForest(relief, 1);
        var many = new MontagneForest(relief, 6);
        Assert.Equal(one.Checksum, many.Checksum);
        Assert.Equal(one.Sparse, many.Sparse);
        Assert.InRange(one.Count, 100_000, 600_000);

        var soil = new MontagneSoil(relief);
        var species = new int[4];
        var sparse = 0;
        var high = 0;
        for (var i = 0; i < one.Count; i++)
        {
            var (x, z, y) = (one.X(i), one.Z(i), one.BaseY(i));
            species[one.Species(i)]++;
            Assert.InRange(one.Height(i), 3f, MontagneForest.MaxHeight + 0.1f);
            Assert.InRange(one.Radius(i), 0.75f, (one.Sparse[i] ? MontagneForest.SparseMaxRadius : MontagneForest.MaxRadius) + 0.05f);
            Assert.InRange(MathF.Abs(x), 0f, MontagneRelief.HalfExtent);
            Assert.InRange(MathF.Abs(z), 0f, MontagneRelief.HalfExtent);

            // Jamais sur une pente de plus de 42° (mesurée sur le relief, d'un pixel à l'autre).
            const float e = MontagneRelief.Cell;
            var gx = (relief.HeightAt(x + e, z) - relief.HeightAt(x - e, z)) / (2f * e);
            var gz = (relief.HeightAt(x, z + e) - relief.HeightAt(x, z - e)) / (2f * e);
            var steepness = (gx * gx) + (gz * gz);
            Assert.True(steepness <= MontagneForest.ForestSlopeSquared, $"arbre sur une pente de {Degrees(steepness):0}°");

            // Aucune cime au-dessus du plafond que la traversée des rayons suppose.
            Assert.True(y + MathF.Max(MontagneSoil.Detail(x, z), 0f) + one.Height(i) < MontagneForest.Ceiling, $"cime à {y + one.Height(i):0} m");

            if (!one.Sparse[i])
            {
                // La forêt et ses îlots de lisière : jamais au-dessus de la limite des arbres.
                Assert.True(y < 4600f, $"arbre de la forêt à {y:0} m");
                high += y > 4200f ? 1 : 0;
                continue;
            }

            // Arbre épars : 40° au plus sur le relief et sur le sol dessiné, au pied même ; ni neige, ni paroi, ni ravine.
            sparse++;
            Assert.True(y < MontagneForest.SparseTop + 60f, $"arbre épars à {y:0} m");
            Assert.True(steepness <= MontagneForest.SparseSlopeSquared, $"arbre épars sur un relief à {Degrees(steepness):0}°");
            var drawn = soil.SurfaceSlopeSquared(x, z, MontagneForest.SparseSlopeBase);
            Assert.True(drawn <= MontagneForest.SparseSlopeSquared, $"arbre épars sur un sol à {Degrees(drawn):0}°");
            var ground = soil.At(x, z, MontagneSoil.Detail(x, z));
            Assert.True(ground.Snow <= MontagneForest.SparseSnow, "arbre épars dans la neige");
            Assert.True(ground.Wall <= MontagneForest.SparseWall, "arbre épars sous une paroi");
            Assert.True(ground.Channel <= MontagneForest.SparseChannel, "arbre épars dans une ravine");
        }

        // Les deux limites de pente sont bien « pas sur du très raide » : 42° et 40°.
        Assert.InRange(Degrees(MontagneForest.ForestSlopeSquared), 41f, 42.1f);
        Assert.InRange(Degrees(MontagneForest.SparseSlopeSquared), 39f, 40.1f);

        // Surtout des sapins, mais les quatre essences ; dans la forêt, peu d'arbres au-dessus de 4 200 m (îlots de la lisière) ;
        // des arbres épars, mais « un peu » : bien moins que la forêt.
        Assert.True(species[MontagneForest.Fir] > one.Count / 3);
        Assert.All(species, n => Assert.True(n > 100));
        Assert.True(high < one.Count / 20, $"{high} arbres de la forêt au-dessus de 4 200 m");
        Assert.InRange(sparse, 20_000, one.Count / 2);
    }

    [Fact]
    public void Each_tree_is_found_in_the_bucket_of_its_trunk_with_the_shader_layout()
    {
        var forest = MontagneForest.Instance;
        var flags = forest.PageFlags();
        for (var i = 0; i < forest.Count; i += 97)
        {
            var bx = (int)MathF.Floor((forest.X(i) + MontagneRelief.HalfExtent) / MontagneForest.BucketMeters);
            var bz = (int)MathF.Floor((forest.Z(i) + MontagneRelief.HalfExtent) / MontagneForest.BucketMeters);
            var at = ((bz / MontagneForest.PageBuckets) * MontagneForest.PagesPerSide) + (bx / MontagneForest.PageBuckets);
            var page = forest.PageTable[at];
            Assert.NotEqual(0u, page);
            var entry = forest.Buckets[((int)(page - 1) * 256) + ((bz % 16) * 16) + (bx % 16)];
            var refs = forest.Refs.AsSpan((int)(entry >> 8), (int)(entry & 255));
            Assert.Contains((uint)i, refs.ToArray());

            // La table envoyée à la carte : même rang, la page est dite proche d'arbres et non vide, et l'altitude qu'elle
            // annonce est au-dessus de la cime de l'arbre (un rayon qui passe plus haut saute la page).
            var flag = flags[at];
            Assert.Equal(page, flag & MontagneForest.PageIndexMask);
            Assert.NotEqual(0u, flag & MontagneForest.PageNear);
            Assert.Equal(0u, flag & MontagneForest.PageBlockEmpty);
            var top = ((flag >> MontagneForest.PageTopShift) & MontagneForest.PageTopMask) * MontagneForest.PageTopStep;
            Assert.True(top >= forest.BaseY(i) + MathF.Max(MontagneSoil.Detail(forest.X(i), forest.Z(i)), 0f) + forest.Height(i), $"page à {top:0} m sous une cime");
            Assert.True(top < MontagneForest.Ceiling + MontagneForest.PageTopMargin);
        }

        // Les constantes du shader sont celles du processeur.
        using var stream = typeof(MontagneScene).Assembly.GetManifestResourceStream("Maus.Bench.Shaders.montagne_foret.hlsl");
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        Assert.Contains($"static const int ForestBucketsPerSide = {MontagneForest.BucketsPerSide};", text, StringComparison.Ordinal);
        Assert.Contains($"static const int ForestPageBuckets = {MontagneForest.PageBuckets};", text, StringComparison.Ordinal);
        Assert.Contains("static const float ForestBucket = 8.0;", text, StringComparison.Ordinal);
        Assert.Equal(8f, MontagneForest.BucketMeters);
        Assert.Contains($"static const uint ForestPageNear = 0x{MontagneForest.PageNear:x8}u;", text, StringComparison.Ordinal);
        Assert.Contains($"static const uint ForestBlockEmpty = 0x{MontagneForest.PageBlockEmpty:x8}u;", text, StringComparison.Ordinal);
        Assert.Contains($"static const uint ForestPageIndex = 0x{MontagneForest.PageIndexMask:x4}u;", text, StringComparison.Ordinal);
        Assert.Contains($"static const int ForestPageTopShift = {MontagneForest.PageTopShift};", text, StringComparison.Ordinal);
        Assert.Contains($"static const uint ForestPageTopMask = 0x{MontagneForest.PageTopMask:x4}u;", text, StringComparison.Ordinal);
        Assert.Contains("static const float ForestPageTopStep = 0.5;", text, StringComparison.Ordinal);
        Assert.Equal(0.5f, MontagneForest.PageTopStep);
        Assert.Contains("static const float ForestCeiling = 5400.0;", text, StringComparison.Ordinal);
        Assert.Equal(5400f, MontagneForest.Ceiling);

        // La hauteur sous laquelle un rayon cherche des arbres couvre le plus grand arbre et les bosses du détail du relief.
        Assert.Contains("static const float ForestTop = 75.0;", text, StringComparison.Ordinal);
        Assert.True(MontagneForest.MaxHeight + 30f <= 75f);
    }

    private static float Degrees(float slopeSquared) => MathF.Atan(MathF.Sqrt(slopeSquared)) * 180f / MathF.PI;

    /// <summary>Pose de la caméra en double, et rayons de l'image calculés comme le shader, comme l'ancienne voie et en double.</summary>

    /// <summary>Pose de la caméra à un instant du film.</summary>
    private static CameraPose Pose(double time) => MontagneScene.Path.Evaluate(time * MontagneScene.Path.Duration / 96.0);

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
