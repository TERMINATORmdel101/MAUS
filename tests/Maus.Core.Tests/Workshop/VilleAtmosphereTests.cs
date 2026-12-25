using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;
using Vortice.D3DCompiler;

namespace Maus.Core.Tests.Workshop;

/// <summary>Atmosphère de la ville : grille de lumière dans l'air, lampes, dérive de la brume, et shader compilé dans les deux modes.</summary>
public partial class VilleAtmosphereTests
{
    [Fact]
    public void The_shader_reads_the_air_grid_with_the_same_numbers_as_the_module()
    {
        var source = ShaderLibrary.Resolve("ville_atmosphere.hlsl", 0);
        Assert.Equal(VilleAtmosphere.GridXMin, Constant(source, "GridXMin"));
        Assert.Equal(VilleAtmosphere.GridXStep, Constant(source, "GridXStep"));
        Assert.Equal(VilleAtmosphere.GridXCount, Constant(source, "GridXCount"));
        Assert.Equal(VilleAtmosphere.GridYStep, Constant(source, "GridYStep"));
        Assert.Equal(VilleAtmosphere.GridYCount, Constant(source, "GridYCount"));
        Assert.Equal(VilleAtmosphere.GridZMin, Constant(source, "GridZMin"));
        Assert.Equal(VilleAtmosphere.GridZStep, Constant(source, "GridZStep"));
        Assert.Equal(VilleAtmosphere.GridZCount, Constant(source, "GridZCount"));
        Assert.Equal(VilleAtmosphere.GridYCount * (VilleAtmosphere.GridXCount + 1), Constant(source, "GridHeight"));
        Assert.Equal(VilleLayout.FacadeX, Constant(source, "FacadeX"));
        Assert.Equal(VilleAlley.ZMin, Constant(source, "AlleyZMin"));
        Assert.Equal(VilleAlley.ZMax, Constant(source, "AlleyZMax"));

        // La grille couvre toute la rue et le fond de la ruelle.
        Assert.True(VilleAtmosphere.GridZMin + (VilleAtmosphere.GridZStep * (VilleAtmosphere.GridZCount - 1)) >= 520f);
        Assert.True(VilleAtmosphere.GridXMin + (VilleAtmosphere.GridXStep * (VilleAtmosphere.GridXCount - 1)) >= VilleAlley.XEnd);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_air_grid_is_the_same_at_every_load_and_stays_out_of_the_buildings(bool light)
    {
        var first = VilleAtmosphere.GridCells(VilleLayout.Create(light));
        var second = VilleAtmosphere.GridCells(VilleLayout.Create(light));
        Assert.Equal(first, second);
        Assert.Contains(first, cell => cell.X > 0.01f);

        for (var slice = 0; slice < VilleAtmosphere.GridYCount; slice++)
        {
            for (var x = 0; x < VilleAtmosphere.GridXCount; x++)
            {
                for (var z = 0; z < VilleAtmosphere.GridZCount; z++)
                {
                    var cell = first[(((slice * VilleAtmosphere.GridXCount) + x) * VilleAtmosphere.GridZCount) + z];
                    Assert.True(float.IsFinite(cell.X) && float.IsFinite(cell.Y) && float.IsFinite(cell.Z), $"case {x}, {slice}, {z} : {cell}");
                    Assert.True(cell.X >= 0f && cell.Y >= 0f && cell.Z >= 0f, $"case {x}, {slice}, {z} : {cell}");

                    // Dans un immeuble (au-delà de la façade, hors de la ruelle et des rues transversales) : aucune lumière.
                    var at = new Vector3(VilleAtmosphere.GridXMin + (x * VilleAtmosphere.GridXStep), 0f, VilleAtmosphere.GridZMin + (z * VilleAtmosphere.GridZStep));
                    var cross = VilleLayout.CrossStreets.Any(c => MathF.Abs(at.Z - c) < 8f);
                    var alley = at.Z > VilleAlley.ZMin - 0.5f && at.Z < VilleAlley.ZMax + 0.5f;
                    if (MathF.Abs(at.X) > VilleLayout.FacadeX + 0.01f && !cross && !alley)
                    {
                        Assert.Equal(Vector3.Zero, cell);
                    }
                }
            }
        }
    }

    [Fact]
    public void Every_street_lamp_and_only_the_caged_alley_lamps_light_the_mist_one_by_one()
    {
        var layout = VilleLayout.Create(light: false);
        var lamps = VilleAtmosphere.Lamps(layout);
        var street = lamps.Where(l => l.PositionKind.W == 0f).ToArray();
        var alley = lamps.Where(l => l.PositionKind.W != 0f).ToArray();
        Assert.Equal(layout.Lamps.Count, street.Length);

        // Quatre lampes sous cage dans la ruelle ; ni les enseignes (leur halo est au module des enseignes), ni l'imposte.
        Assert.Equal(4, alley.Length);
        foreach (var lamp in alley)
        {
            Assert.InRange(lamp.PositionKind.X, VilleLayout.FacadeX, VilleAlley.XEnd);
            Assert.InRange(lamp.PositionKind.Z, VilleAlley.ZMin, VilleAlley.ZMax);
            Assert.True(MathF.Abs(lamp.PositionKind.W) == 1f);
        }

        foreach (var lamp in lamps)
        {
            Assert.True(lamp.ColorRange.X > 0f && lamp.ColorRange.W > 0f);
            Assert.True(lamp.PositionKind.Y > 0f);
        }
    }

    [Fact]
    public void The_mist_drift_depends_only_on_time_and_follows_the_wind()
    {
        Assert.Equal(VilleAtmosphere.Drift(37.25f), VilleAtmosphere.Drift(37.25f));
        foreach (var time in new[] { 0f, 12f, 30f, 61f, 95f })
        {
            // La dérive est l'intégrale du vent : sa dérivée retrouve le vent de VilleWeather.
            const float h = 0.01f;
            var speed = (VilleAtmosphere.Drift(time + h) - VilleAtmosphere.Drift(time - h)) / (2f * h);
            var wind = VilleWeather.At(time);
            Assert.Equal(wind.Z, speed.X, 2);
            Assert.Equal(wind.W, speed.Y, 2);
        }
    }

    [Fact]
    public void The_atmosphere_shader_compiles_in_both_modes()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var flags = ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor;
        var source = ShaderLibrary.Resolve("ville_atmosphere.hlsl", 0);
        Assert.NotEmpty(Compiler.Compile(source, "ResolvePS", "ville_atmosphere.hlsl", "ps_5_0", flags).ToArray());
        Assert.NotEmpty(Compiler.Compile("#define MAUS_LIGHT\n" + source, "ResolvePS", "ville_atmosphere.hlsl", "ps_5_0", flags).ToArray());
    }

    [Fact]
    public void The_volumetric_light_shaders_compile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Marche, historique et pose : hors mode léger seulement.
        var flags = ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor;
        var source = ShaderLibrary.Resolve("ville_atmosphere.hlsl", 0);
        foreach (var entry in new[] { "MarchPS", "SettlePS", "ComposePS" })
        {
            Assert.NotEmpty(Compiler.Compile(source, entry, "ville_atmosphere.hlsl", "ps_5_0", flags).ToArray());
        }
    }

    [Fact]
    public void The_volumetric_march_covers_half_of_the_image()
    {
        // En 1440p, 1280 × 720 rayons (voir MarchScale : plus ne se voit pas). Jamais une image vide, même minuscule.
        Assert.Equal(new RenderSize(1280, 720), VilleAtmosphere.MarchSize(new RenderSize(2560, 1440)));
        Assert.Equal(new RenderSize(960, 540), VilleAtmosphere.MarchSize(new RenderSize(1920, 1080)));
        Assert.Equal(new RenderSize(1, 1), VilleAtmosphere.MarchSize(new RenderSize(1, 1)));
    }

    [Fact]
    public void The_alley_grid_of_the_volumetric_light_holds_only_the_alley()
    {
        // Les lumières de la rue sont dans le tampon des lumières : la grille de la lumière volumique ne garde que celles de la ruelle.
        var layout = VilleLayout.Create(light: false);
        var alley = VilleAtmosphere.GridCells(layout, alleyOnly: true);
        var all = VilleAtmosphere.GridCells(layout);
        Assert.Contains(alley, cell => cell.X > 0.01f);
        var middle = (VilleAlley.ZMin + VilleAlley.ZMax) / 2f;
        for (var slice = 0; slice < VilleAtmosphere.GridYCount; slice++)
        {
            for (var x = 0; x < VilleAtmosphere.GridXCount; x++)
            {
                for (var z = 0; z < VilleAtmosphere.GridZCount; z++)
                {
                    var i = (((slice * VilleAtmosphere.GridXCount) + x) * VilleAtmosphere.GridZCount) + z;
                    Assert.True(alley[i].X <= all[i].X + 1e-4f && alley[i].Y <= all[i].Y + 1e-4f && alley[i].Z <= all[i].Z + 1e-4f);
                    if (MathF.Abs(VilleAtmosphere.GridZMin + (z * VilleAtmosphere.GridZStep) - middle) > 30f)
                    {
                        Assert.Equal(Vector3.Zero, alley[i]);
                    }
                }
            }
        }
    }

    [Fact]
    public void Every_plume_rises_from_a_drawn_mouth()
    {
        var plumes = VilleAtmosphere.PlumeSources();
        Assert.InRange(plumes.Length, 5, VilleAtmosphere.PlumeMost);
        var kitchen = VilleAlley.KitchenWindow;
        foreach (var plume in plumes)
        {
            var m = plume.Mouth;
            var resting = plume.What switch
            {
                // Sur la plaque ou la grille, à peine au-dessus : jamais du bitume nu.
                "plaque d'égout" => VilleProps.Ground.Any(g => g.Kind == VilleGroundKind.Manhole && Flat(g.At, m) < 0.01f && m.Y - g.At.Y is >= 0f and < 0.05f),
                "avaloir" => VilleProps.Ground.Any(g => g.Kind == VilleGroundKind.Drain && Flat(g.At, m) < 0.01f && m.Y - g.At.Y is >= 0f and < 0.05f),

                // Haut du cadre de la fenêtre de cuisine, contre le mur sud.
                "fenêtre de cuisine" => MathF.Abs(m.X - kitchen.X) < 0.45f && MathF.Abs(m.Y - (kitchen.Y + 0.3f)) < 0.1f && m.Z - VilleAlley.ZMin is > 0f and < 0.2f,

                // Devant la grille d'un climatiseur (face à 0,51 m du mur), à sa hauteur.
                "climatiseur" => VilleAlley.AirConditioners.Any(a => MathF.Abs(a.X - m.X) < 0.42f && MathF.Abs(a.Y - m.Y) < 0.33f && MathF.Abs(MathF.Abs(m.Z - a.Wall) - 0.55f) < 0.06f),
                _ => false,
            };
            Assert.True(resting, $"{plume.What} en {m} : aucune bouche dessinée à cette place");
            Assert.True(plume.Density > 0f && plume.Rise > 0f && plume.Life > 0f && plume.Radius > 0f && plume.PushTime > 0f, plume.What);
        }

        // Rue : des sources inégalement espacées (jamais à intervalle régulier), dont une nettement devant la caméra vers t = 30.
        var street = plumes.Where(p => p.Mouth.X < VilleLayout.FacadeX).Select(p => p.Mouth.Z).Order().ToArray();
        Assert.True(street.Length >= 3);
        var gaps = street.Zip(street.Skip(1), (a, b) => b - a).ToArray();
        Assert.All(gaps.Zip(gaps.Skip(1), (a, b) => MathF.Abs(b - a)), d => Assert.True(d > 2f, $"écarts trop réguliers : {string.Join(", ", gaps)}"));
        Assert.Contains(plumes, p => p.Mouth.X < VilleLayout.FacadeX && Ahead(30, p.Mouth, 40f));

        // Ruelle : au moins une source devant la caméra à t = 90.
        Assert.Contains(plumes, p => p.Mouth.X > VilleLayout.FacadeX && Ahead(90, p.Mouth, 20f));

        // Sans mobilier ni ruelle : pas de bouche, pas de panache.
        Assert.Empty(VilleAtmosphere.PlumeSources(street: false, alley: false));
        Assert.All(VilleAtmosphere.PlumeSources(street: false), p => Assert.True(p.Mouth.X > VilleLayout.FacadeX));
    }

    [Fact]
    public void The_ground_dries_around_every_steaming_mouth_of_the_street()
    {
        // La chaleur sort avec la vapeur : une zone sèche par bouche de la rue (StreetWarmth en lit quatre, une par constante du module), à sa
        // place, plus large que la bouche sans gagner toute la chaussée.
        var mouths = VilleAtmosphere.PlumeSources(alley: false);
        Assert.InRange(mouths.Length, 1, 4);
        Assert.Equal(mouths.Length, VilleStreet.WarmSpots.Length);
        foreach (var (spot, mouth) in VilleStreet.WarmSpots.Zip(mouths))
        {
            Assert.Equal(new Vector2(mouth.Mouth.X, mouth.Mouth.Z), new Vector2(spot.X, spot.Y));
            Assert.InRange(spot.Z, mouth.Radius * 2f, VilleLayout.RoadHalfWidth / 3f);
            Assert.True(MathF.Abs(spot.X) < VilleLayout.RoadHalfWidth, $"{mouth.What} : hors de la chaussée");
        }
    }

    [Fact]
    public void The_plumes_depend_only_on_time_and_stay_in_their_boxes()
    {
        var sources = VilleAtmosphere.PlumeSources();
        foreach (var time in new[] { 0f, 5f, 30f, 61.3f, 90f })
        {
            var first = new VilleAtmosphere.AirPlume[VilleAtmosphere.PlumeMost];
            var second = new VilleAtmosphere.AirPlume[VilleAtmosphere.PlumeMost];
            VilleAtmosphere.Fill(sources, time, first);
            VilleAtmosphere.Fill(sources, time, second);
            Assert.Equal(first, second);

            for (var i = 0; i < first.Length; i++)
            {
                var plume = first[i];
                var low = new Vector3(plume.Low.X, plume.Low.Y, plume.Low.Z);
                var high = new Vector3(plume.High.X, plume.High.Y, plume.High.Z);
                if (i >= sources.Length)
                {
                    // Place vide : une boîte que nul rayon ne traverse.
                    Assert.Equal(low, high);
                    continue;
                }

                // La vapeur est là juste au-dessus de sa bouche.
                Assert.True(VilleAtmosphere.PlumeEnvelope(plume, time, sources[i].Mouth + new Vector3(0f, 0.05f, 0f)) > 0f, sources[i].What);

                // Partout où l'enveloppe n'est pas nulle, le point est dans la boîte : la marche ne la manque jamais.
                var from = low - new Vector3(3f);
                var size = high - low + new Vector3(6f);
                const int N = 36;
                for (var x = 0; x <= N; x++)
                {
                    for (var y = 0; y <= N; y++)
                    {
                        for (var z = 0; z <= N; z++)
                        {
                            var p = from + (size * new Vector3(x, y, z) / N);
                            if (VilleAtmosphere.PlumeEnvelope(plume, time, p) > 0f)
                            {
                                Assert.True(p.X >= low.X && p.Y >= low.Y && p.Z >= low.Z && p.X <= high.X && p.Y <= high.Y && p.Z <= high.Z, $"{sources[i].What} à t = {time} : {p} hors de [{low}, {high}]");
                            }
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void The_plume_record_has_the_shader_layout()
    {
        Assert.Equal(VilleAtmosphere.AirPlume.Size, System.Runtime.InteropServices.Marshal.SizeOf<VilleAtmosphere.AirPlume>());
        Assert.Equal(0, VilleAtmosphere.AirPlume.Size % 16);
        var source = ShaderLibrary.Resolve("ville_atmosphere.hlsl", 0);
        var most = Regex.Match(source, @"static const uint PlumeMost = (\d+);");
        Assert.True(most.Success);
        Assert.Equal(VilleAtmosphere.PlumeMost, int.Parse(most.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_ground_pieces_are_the_same_at_every_load()
    {
        // Ce que la brume lit (VilleProps.Ground) et ce que le mobilier dessine sortent du même tirage, à chaque chargement le même.
        var again = VilleProps.GroundPieces(new Random(20261105));
        Assert.Equal(VilleProps.Ground, again);
        Assert.Contains(again, g => g.Kind == VilleGroundKind.Manhole);
        Assert.Contains(again, g => g.Kind == VilleGroundKind.Drain);
        Assert.All(again.Where(g => g.Kind == VilleGroundKind.Manhole), g => Assert.True(MathF.Abs(g.At.X) < VilleLayout.RoadHalfWidth - 0.4f));
    }

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    // Vrai si le point est devant la caméra du trajet à cet instant, dans son champ horizontal et à moins de reach mètres.
    private static bool Ahead(double time, Vector3 point, float reach)
    {
        var pose = VilleCamera.At(time);
        var forward = Vector3.Normalize(pose.Target - pose.Position);
        var to = point - pose.Position;
        var flat = Vector2.Normalize(new Vector2(to.X, to.Z));
        var look = Vector2.Normalize(new Vector2(forward.X, forward.Z));
        return to.Length() < reach && Vector2.Dot(flat, look) > MathF.Cos(25f * MathF.PI / 180f);
    }

    private static float Constant(string source, string name)
    {
        var match = ConstantLine().Matches(source).FirstOrDefault(m => m.Groups[1].Value == name);
        Assert.True(match is not null, $"constante {name} absente du shader");
        return float.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"static const float (\w+) = (-?[0-9.]+);")]
    private static partial Regex ConstantLine();
}
