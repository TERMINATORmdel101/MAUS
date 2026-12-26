using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>Géométrie de la ville (module ville) : la même à chaque lancement, rien sous le sol, et la façade peinte au loin montre les mêmes fenêtres que de près.</summary>
public class VilleVilleTests
{
    [Fact]
    public void The_city_geometry_is_the_same_at_every_build()
    {
        var layout = VilleLayout.Create(light: false);
        var first = VilleBuildings.Build(layout, false, out var count, out _).Pending().ToArray();
        var second = VilleBuildings.Build(layout, false, out _, out _).Pending().ToArray();
        Assert.True(count > 100, $"{count} immeubles seulement");
        Assert.Equal(first.Length, second.Length);
        Assert.Equal(first, second);
        Assert.Equal(VilleProps.Build(layout, false).Pending().ToArray(), VilleProps.Build(layout, false).Pending().ToArray());
    }

    [Fact]
    public void Lanterns_hang_on_the_sidewalk_and_the_camera_never_meets_them_nor_a_pole()
    {
        // Lanternes devant les restaurants et les bars, sur le trottoir, à hauteur de tête ; poteaux électriques du côté x négatif, au bord
        // du trottoir (VilleProps.Poles) : la caméra n'en approche aucun à moins de 80 cm.
        var layout = VilleLayout.Create(light: false);
        var lanterns = layout.Lanterns().ToArray();
        Assert.NotEmpty(lanterns);
        Assert.All(lanterns, l => Assert.InRange(MathF.Abs(l.Center.X), VilleLayout.RoadHalfWidth + 1f, VilleLayout.FacadeX - 0.2f));
        Assert.All(lanterns, l => Assert.InRange(l.Center.Y, 1.9f, 2.8f));
        const float PoleX = -(VilleLayout.RoadHalfWidth + 0.38f);
        for (var t = 0.0; t <= 96.0; t += 0.25)
        {
            var eye = VilleCamera.At(t).Position;
            Assert.True(eye.X - PoleX > 0.8f, $"poteau trop près à t = {t}");
            Assert.All(lanterns, l => Assert.True(Vector3.Distance(l.Center, eye) > 0.8f, $"lanterne trop près à t = {t}"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nothing_goes_under_the_ground_nor_out_of_its_group(bool light)
    {
        // Sous y = 0, le miroir le verrait ; hors de la boîte de son groupe, une pièce disparaîtrait au bord de l'image.
        var layout = VilleLayout.Create(light);
        foreach (var kit in new[] { VilleBuildings.Build(layout, light, out _, out _), VilleProps.Build(layout, light) })
        {
            var cache = new Dictionary<(int, int), Vector3[]>();
            foreach (var (kind, group, instance) in kit.Pending())
            {
                var (min, max) = kit.GroupBounds(group);
                for (var level = 0; level < 3; level++)
                {
                    if (!cache.TryGetValue((kind, level), out var positions))
                    {
                        positions = [.. kit.Positions(kind, level)];
                        cache[(kind, level)] = positions;
                    }

                    foreach (var p in positions)
                    {
                        var world = World(instance, p);
                        Assert.True(world.Y > -0.005f, $"sous le sol : {world}");
                        Assert.True(Vector3.Max(world, min - new Vector3(0.05f)) == world && Vector3.Min(world, max + new Vector3(0.05f)) == world, $"hors du groupe : {world}, boîte {min} à {max}");
                    }
                }
            }
        }
    }

    [Fact]
    public void A_painted_facade_lights_the_same_windows_as_the_real_ones()
    {
        // Même calcul que PaintFacade (ville_buildings.hlsl) : la fenêtre de l'étage k et de la travée j retombe sur la case (k, j).
        var layout = VilleLayout.Create(light: false);
        var kit = VilleBuildings.Build(layout, false, out _, out var parts);
        var pending = kit.Pending().ToArray();
        var painted = pending.Where(p => p.Kind == parts.Proxy || p.Kind == parts.Plate).ToLookup(p => p.Group, p => p.Instance);
        float[] sills = [VilleMat.Stone, VilleMat.Concrete, VilleMat.Trim];
        var windows = pending.Where(p => p.Instance.Params.W < 100f && sills.Contains(p.Instance.Params.Y) && p.Instance.Color.W > 5f && p.Instance.Color.Z is >= 3f and <= 6.6f).ToArray();
        Assert.True(windows.Length > 1000, $"{windows.Length} fenêtres seulement");
        foreach (var (_, group, window) in windows)
        {
            var center = new Vector3(window.AxisX.W, window.AxisY.W, window.AxisZ.W);
            var normal = Vector3.Normalize(new Vector3(window.AxisZ.X, window.AxisZ.Y, window.AxisZ.Z));

            // La façade peinte de la même face : la boîte du loin pour la façade, la plaque pour un flanc.
            var proxy = painted[group].Single(p => Vector3.Dot(Vector3.Normalize(new Vector3(p.AxisZ.X, p.AxisZ.Y, p.AxisZ.Z)), normal) > 0.9f);
            Assert.Equal(proxy.Params.X, window.Params.X);
            var a = MathF.Abs(normal.X) >= MathF.Abs(normal.Z) ? center.Z : center.X;
            var pitch = MathF.Abs(proxy.Trim.X);
            var floor = proxy.Trim.Y;
            var bays = MathF.Floor((proxy.Trim.Z / 10f) + 0.001f);
            var ground = proxy.Trim.Z - (bays * 10f);
            var code = proxy.Params.W - 100f;
            var wi = MathF.Floor(code + 0.001f);
            var w = wi / 10f;
            var h = MathF.Round((code - wi) * 100f) / 10f;
            var origin = proxy.Params.Z;
            var direction = 1f;
            if (origin > 5000f)
            {
                origin -= 10000f;
                direction = -1f;
            }

            var s = (a - origin) * direction / pitch;
            var j = MathF.Floor(s);
            var k = MathF.Floor((center.Y - ground) / floor);
            Assert.Equal(window.Params.W, j);
            Assert.Equal(window.Params.Z, k);
            Assert.Equal(window.Color.X, w, 3);
            Assert.Equal(window.Color.Y, h, 3);
            var yl = center.Y - ground - (k * floor);
            var sill = VilleBuildings.SillRise(floor, h);
            Assert.InRange(yl, sill, sill + h);
            Assert.InRange(j, 0f, bays - 1f);
        }
    }

    /// <summary>Ils sont compilés en fabriquant MAUS (tools/ShaderPack), qui échoue si l'un d'eux ne compile pas : les refaire ici prenait quatre minutes.</summary>
    [Fact]
    public void Building_and_street_furniture_shaders_are_shipped_compiled()
    {
        var missing = new List<string>();
        var shaders = new ShaderLibrary(missing.Add);
        foreach (var file in new[] { "ville_buildings.hlsl", "ville_props.hlsl" })
        {
            foreach (var (entry, profile) in new[] { ("KitVS", "vs_5_0"), ("KitShadowVS", "vs_5_0"), ("OpaquePS", "ps_5_0") })
            {
                Assert.True(ShaderCompiler.IsCompleteBytecode(shaders.Get(file, entry, profile).Bytecode.Span), $"{file}, {entry}");
            }

            // L'image dans le sol n'existe qu'en mode léger : ailleurs, les reflets viennent des rayons.
            Assert.True(ShaderCompiler.IsCompleteBytecode(shaders.Get(file, "MirrorPS", "ps_5_0", ShaderManifest.LightDefines).Bytecode.Span), $"{file}, MirrorPS");
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void The_lots_reach_the_corners_and_rise_above_the_alley_walls()
    {
        var layout = VilleLayout.Create(light: false);
        foreach (var c in VilleLayout.CrossStreets)
        {
            foreach (var side in new[] { -1f, 1f })
            {
                Assert.Contains(layout.Lots, lot => lot.Side == side && lot.ZMax == c - (VilleLayout.CrossStreetWidth / 2f));
                Assert.Contains(layout.Lots, lot => lot.Side == side && lot.ZMin == c + (VilleLayout.CrossStreetWidth / 2f));
            }
        }

        var neighbours = layout.Lots.Where(lot => lot.Side > 0f && lot.ZMax > VilleAlley.ZMin - 1f && lot.ZMin < VilleAlley.ZMax + 1f).ToArray();
        Assert.Equal(2, neighbours.Length);
        Assert.All(neighbours, lot => Assert.True(lot.Height > 21f));
        Assert.DoesNotContain(layout.Lamps, lamp => VilleLayout.CrossStreets.Any(c => MathF.Abs(lamp.Foot.Z - c) < VilleLayout.RoadHalfWidth));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_awning_touches_the_corner_of_the_alley(bool light)
    {
        // Un store sort de plus d'un mètre : au coin de la ruelle, la caméra verrait sa tranche dépasser du mur et s'arrêter dans le vide.
        var kit = VilleBuildings.Build(VilleLayout.Create(light), light, out _, out var parts);
        var corners = kit.Positions(parts.Awning, 0).ToArray();
        var awnings = kit.Pending().Where(p => p.Kind == parts.Awning).Select(p => corners.Select(c => World(p.Instance, c)).ToArray()).ToArray();
        Assert.NotEmpty(awnings);
        Assert.DoesNotContain(awnings, a => a[0].X > 0f && a.Max(c => c.Z) is > VilleAlley.ZMin - 2f and < VilleAlley.ZMin);
    }

    [Fact]
    public void The_painted_texts_are_real_signs_and_the_shader_reads_the_right_lines()
    {
        // Chaque ligne nommée dans ville_props.hlsl porte en commentaire le texte qu'elle attend : même texte, même sens d'écriture.
        Assert.All(VilleProps.Labels, l => Assert.True(l.Text.All(VilleSignFont.Has), $"signe absent : {l.Text}"));
        var source = ShaderLibrary.Resolve("ville_props.hlsl", 0);
        var lines = System.Text.RegularExpressions.Regex.Matches(source, @"static const float Label\w+ = (\d+)\.0;\s*// ([^\s,]+)(, vertical)?");
        Assert.Equal(VilleProps.Labels.Length, lines.Count);
        foreach (System.Text.RegularExpressions.Match line in lines)
        {
            var label = VilleProps.Labels[int.Parse(line.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)];
            Assert.Equal(label.Text, line.Groups[2].Value);
            Assert.Equal(label.Vertical, line.Groups[3].Success);
        }

        var pixels = VilleKitLabels.Bake(VilleProps.Labels);
        Assert.Contains(pixels.Where((_, i) => i % 4 == 0), b => b == 0);
    }

    [Fact]
    public void The_camera_passes_the_vending_machines_without_touching_them()
    {
        // Le distributeur tourné vers le trottoir (z = 98,2) est à moins d'un mètre du trajet : jamais à moins de 45 cm de sa caisse.
        var layout = VilleLayout.Create(light: false);
        var machines = layout.Fixtures.Where(f => f.Kind == 0).ToArray();
        Assert.Contains(machines, f => MathF.Abs(f.Normal.Z) > 0.5f);
        for (var t = 0.0; t <= 96.0; t += 0.1)
        {
            var eye = VilleCamera.At(t).Position;
            foreach (var f in machines)
            {
                var along = Vector3.Cross(Vector3.UnitY, f.Normal);
                var back = f.Center - (f.Normal * 0.72f);
                var d = new Vector2(eye.X, eye.Z) - new Vector2(back.X, back.Z);
                var u = MathF.Abs(Vector2.Dot(d, new Vector2(along.X, along.Z)));
                var v = Vector2.Dot(d, new Vector2(f.Normal.X, f.Normal.Z));
                var outside = new Vector2(MathF.Max(0f, u - 0.5f), MathF.Max(0f, MathF.Max(-v, v - 0.72f)));
                Assert.True(outside.Length() > 0.45f, $"distributeur trop près à t = {t}");
            }
        }
    }

    private static Vector3 World(in VilleInstance i, Vector3 p) => new(
        (p.X * i.AxisX.X) + (p.Y * i.AxisY.X) + (p.Z * i.AxisZ.X) + i.AxisX.W,
        (p.X * i.AxisX.Y) + (p.Y * i.AxisY.Y) + (p.Z * i.AxisZ.Y) + i.AxisY.W,
        (p.X * i.AxisX.Z) + (p.Y * i.AxisY.Z) + (p.Z * i.AxisZ.Z) + i.AxisZ.W);
}
