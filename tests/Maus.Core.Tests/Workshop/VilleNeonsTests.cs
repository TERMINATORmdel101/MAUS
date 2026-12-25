using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;
using Xunit.Abstractions;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Les enseignes choisies en face du trottoir de la caméra, et l'eau qui les renvoie : la rue garde son tirage, les nouvelles lumières
/// restent celles d'une rue, et chacune se lit dans un trou pendant le film.
/// </summary>
public class VilleNeonsTests(ITestOutputHelper output)
{
    private static readonly VilleSignDesign[] Chosen = [.. VilleSignDesign.For(VilleLayout.Create(light: false)).Where(design => design.Slot.Choice is not null)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_chosen_signs_come_last_so_the_drawn_ones_keep_their_place(bool light)
    {
        // Le rang d'une enseigne sert à ses lumières, à ses gouttes et aux textes déjà vus dans la rue : une enseigne choisie glissée avant
        // les autres les changerait toutes.
        var signs = VilleLayout.Create(light).Signs;
        var chosen = signs.Count(sign => sign.Choice is not null);
        Assert.InRange(chosen, 4, 6);
        Assert.All(signs.Take(signs.Count - chosen), sign => Assert.Null(sign.Choice));
        Assert.All(signs.Skip(signs.Count - chosen), sign => Assert.InRange(sign.Center.X, -VilleLayout.FacadeX, -VilleLayout.RoadHalfWidth));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_chosen_sign_goes_through_a_drawn_one(bool light)
    {
        // Le mode léger tire une autre rue : un grand caisson y tient la place de deux des six, qui ne s'y posent pas. En mode normal, toutes y
        // sont.
        var signs = VilleLayout.Create(light).Signs;
        var chosen = signs.Where(sign => sign.Choice is not null).ToArray();
        Assert.True(light || chosen.Length == 6, $"{chosen.Length} enseignes choisies au lieu de six");
        foreach (var sign in chosen)
        {
            foreach (var drawn in signs.Where(other => other.Choice is null))
            {
                var gap = Vector3.Abs(sign.Center - drawn.Center) - sign.HalfExtents(0.3f) - drawn.HalfExtents(0.3f);
                Assert.True(
                    MathF.Max(gap.X, MathF.Max(gap.Y, gap.Z)) >= 0f,
                    $"{sign.Choice!.Text}, à z = {sign.Center.Z:F1}, traverse l'enseigne tirée de z = {drawn.Center.Z:F1}");
            }
        }
    }

    [Fact]
    public void The_chosen_signs_are_those_of_a_street_not_of_a_fair()
    {
        foreach (var kind in new[] { VilleSignKind.Neon, VilleSignKind.Lightbox })
        {
            Assert.Contains(Chosen, design => design.Kind == kind && design.Slot.Across);
            Assert.Contains(Chosen, design => design.Kind == kind && !design.Slot.Across);
        }

        // Une petite, basse, au-dessus d'une porte.
        Assert.Contains(Chosen, design => design.Slot.Size.Y < 0.5f && design.Slot.Center.Y < 3.2f);
        Assert.All(Chosen, design => Assert.True(design.Lit));
        Assert.Equal(Chosen.Length, Chosen.Select(design => design.Main.Text).Distinct().Count());
        Assert.True(Chosen.Max(design => design.Age) - Chosen.Min(design => design.Age) > 0.3f, "enseignes toutes du même âge");

        // Du noir entre elles : le long de la rue, plus de façade éteinte que de façade allumée.
        var along = Chosen.Select(design => (Center: design.Slot.Center.Z, Half: design.Slot.HalfExtents(0.3f).Z)).OrderBy(sign => sign.Center).ToArray();
        var lit = along.Sum(sign => 2f * sign.Half) / (along[^1].Center + along[^1].Half - along[0].Center + along[0].Half);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Chosen.Length} enseignes choisies, {lit * 100f:0} % de la longueur"));
        Assert.InRange(lit, 0.05f, 0.4f);
    }

    [Fact]
    public void One_of_them_flickers_rarely_and_another_has_a_dead_tube()
    {
        var nervous = Assert.Single(Chosen, design => Dips(design, 0f, 96f) > 0);
        var seen = Dips(nervous, 48f, 75f);
        output.WriteLine($"{nervous.Main.Text} faiblit {seen} fois quand la caméra la voit");
        Assert.InRange(seen, 1, 5);

        var tired = Assert.Single(Chosen, design => design.DeadTube >= 0);
        Assert.Equal(VilleSignKind.Lightbox, tired.Kind);
        Assert.NotEqual(nervous.Slot, tired.Slot);

        // Une baisse dure un douzième de seconde (VilleSignFlicker).
        static int Dips(VilleSignDesign design, float from, float to) =>
            Enumerable.Range((int)(from * 12f), (int)((to - from) * 12f)).Count(step => VilleSignLight.Flicker((uint)design.Seed, (step + 0.5f) / 12f) < 1f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_light_of_a_chosen_sign_has_the_colour_of_its_face(bool light)
    {
        // Un néon éclaire de la teinte de ses tubes, un caisson de celle de sa face : l'emplacement ne donne que la force.
        var layout = VilleLayout.Create(light);
        var designs = VilleSignDesign.For(layout);
        var lit = VilleLightList.LitSigns(layout).Where(sign => sign.Sign.Choice is not null).ToArray();
        Assert.Equal(designs.Count(design => design.Slot.Choice is not null), lit.Length);
        foreach (var (sign, color, _) in lit)
        {
            var design = designs.Single(d => d.Slot == sign);
            var face = design.Kind == VilleSignKind.Neon ? design.Ink : design.Ground;
            var same = Vector3.Dot(Vector3.Normalize(color), Vector3.Normalize(face));
            Assert.True(same > 0.95f, $"{design.Main.Text} : face {face}, lumière {color}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_sign_lights_the_street_with_the_colour_seen_on_it(bool light)
    {
        // Un caisson crème posé sur un emplacement vert éclairait son mur en vert.
        var layout = VilleLayout.Create(light);
        var designs = VilleSignDesign.For(layout).Where(design => design.Lit).ToArray();
        var lit = VilleLightList.LitSigns(layout).ToArray();
        Assert.Equal(designs.Length, lit.Length);
        var other = 0;
        foreach (var (design, (sign, color, _)) in designs.Zip(lit))
        {
            var face = design.Kind == VilleSignKind.Neon ? design.Ink : design.Ground;
            Assert.True(Alike(color, face) > 0.95f, $"{design.Main.Text}, z = {sign.Center.Z:F1} : face {face}, lumière {color}");
            Assert.Equal(Top(sign.Color), Top(color), 3);
            other += Alike(sign.Color, face) < 0.95f ? 1 : 0;
        }

        Assert.True(other > 2, "aucune face d'une autre couleur que son emplacement : cet essai ne prouve plus rien");

        static float Alike(Vector3 a, Vector3 b) => Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b));

        static float Top(Vector3 color) => MathF.Max(color.X, MathF.Max(color.Y, color.Z));
    }

    [Fact]
    public void Each_of_them_reads_in_the_water_of_a_hole_when_the_camera_walks_by()
    {
        foreach (var design in Chosen)
        {
            var sign = design.Slot;
            var half = sign.HalfExtents(0f);
            var times = new List<float>();
            for (var time = 40f; time < 76f; time += 0.5f)
            {
                var camera = VilleCamera.At(time);
                if (Mirrored(camera.Position, Vector3.Normalize(camera.Target - camera.Position), camera.FovYDegrees, sign.Center, half))
                {
                    times.Add(time);
                }
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{design.Main.Text} : {times.Count * 0.5f:0.0} s dans l'eau d'un trou, dès t = {times.FirstOrDefault():0.0}"));
            Assert.True(times.Count >= 4, $"{design.Main.Text} ne se reflète presque jamais dans un trou");
        }

        // Vrai si l'image d'un point de l'enseigne tombe, dans le cadre, sur l'eau d'un creux de la chaussée.
        static bool Mirrored(Vector3 eye, Vector3 forward, float fov, Vector3 center, Vector3 half)
        {
            var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward));
            var up = Vector3.Cross(forward, side);
            var tall = MathF.Tan(fov * MathF.PI / 360f);
            for (var k = 0; k < 25; k++)
            {
                var (u, v) = (((k % 5) / 2f) - 1f, ((k / 5) / 2f) - 1f);
                var point = center + new Vector3(half.X * u, half.Y * v, half.Z * u);
                var at = Vector3.Lerp(eye, point with { Y = -point.Y }, eye.Y / (eye.Y + point.Y));
                var ray = at - eye;
                var deep = Vector3.Dot(ray, forward);
                if (deep <= 0f || MathF.Abs(Vector3.Dot(ray, up)) > deep * tall || MathF.Abs(Vector3.Dot(ray, side)) > deep * tall * 16f / 9f || MathF.Abs(at.X) >= VilleLayout.RoadHalfWidth)
                {
                    continue;
                }

                var ground = VilleGroundShape.At(at.X, at.Z);
                if (ground.Level < ground.Depth)
                {
                    return true;
                }
            }

            return false;
        }
    }

    [Fact]
    public void Only_the_still_water_of_a_hole_takes_the_distant_rings_and_the_softer_mirror()
    {
        // Un caniveau et le bitume trempé d'à côté renvoient la même vitrine : assourdi, le caniveau faisait une tache grise bordée de blanc.
        var rain = ShaderLibrary.Resolve("ville_rain_ground.hlsl", 0);
        var running = Regex.Match(ShaderLibrary.Resolve("ville_street.hlsl", 0), @"waterRoughness = lerp\(waterRoughness, max\(waterRoughness, ([\d.]+) \+");
        Assert.True(running.Success, "rugosité de l'eau d'un caniveau");
        Assert.InRange(VilleMateriauxTests.Constant(rain, "StillWaterTo"), VilleMateriauxTests.Constant(rain, "StillWaterFrom"), float.Parse(running.Groups[1].Value, CultureInfo.InvariantCulture));

        var from = rain.IndexOf("float4 WaterRings(", StringComparison.Ordinal);
        var water = rain[from..rain.IndexOf("\n}", from, StringComparison.Ordinal)];
        Assert.Matches(@"open = [^;]*\* StillWater\(", water);
        Assert.Contains("chop *= open;", water, StringComparison.Ordinal);

        // Le reflet ne va jamais chercher la bordure ni un poteau, et la vapeur passée devant un trou n'est pas prise pour de l'eau.
        Assert.True(water.IndexOf("shift *= RingWater(", StringComparison.Ordinal) < water.IndexOf("SceneCopy.Sample", StringComparison.Ordinal));
        Assert.Contains("max(seen - veil, 0.0)", water, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Water_drips_from_them_without_moving_the_other_drops(bool light)
    {
        var layout = VilleLayout.Create(light);
        var chosen = layout.Signs.Where(sign => sign.Choice is not null).ToArray();
        var drops = VilleRainAssets.CreateChosenDripSources(layout, light);
        Assert.True(drops.Length >= chosen.Length);
        Assert.Equal(drops, VilleRainAssets.CreateChosenDripSources(layout, light));
        Assert.All(drops, drop => Assert.Contains(chosen, sign => Under(sign, drop)));
        Assert.DoesNotContain(VilleRainAssets.CreateDripSources(layout, light), drop => chosen.Any(sign => Under(sign, drop)));

        static bool Under(VilleSignSlot sign, Vector4 drop)
        {
            var half = sign.HalfExtents(0.24f);
            return MathF.Abs(drop.X - sign.Center.X) <= half.X + 0.2f
                && MathF.Abs(drop.Z - sign.Center.Z) <= half.Z + 0.2f
                && MathF.Abs(drop.Y - (sign.Center.Y - half.Y)) < 0.01f;
        }
    }
}
