using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// L'air de la ville : vapeur qui fuit des plaques, bruit bleu de la marche, lueur des enseignes jusqu'au mur, eau profonde, pluie que le vent
/// pousse et ses voiles, flou de l'objectif au bord d'une lampe.
/// </summary>
[Collection(WarpAlone.Name)]
public partial class VilleAirTests
{
    // Une barre de 4 m, sa portée et l'épaisseur de sa source : l'ordre de grandeur d'une grande enseigne en drapeau.
    private const float HalfLength = 2f;
    private const float Reach = 2.7f;
    private const float Soft = 0.4f;

    /// <summary>La plus grande valeur que les images de la lueur savent garder.</summary>
    private const float Most = 2f;

    // La lueur sur 16 bits : le rouge, puis ce qui reste dans le vert. L'œil est à 50 m de la barre.
    private const string GlowShader = """
        float4 Packed(float value)
        {
            float v = saturate(value / 2.0) * 255.0;
            return float4(floor(v) / 255.0, frac(v), 0.0, 1.0);
        }

        HaloInfo Bar()
        {
            HaloInfo h;
            h.CenterReach = float4(0.0, 0.0, 0.0, 2.7);
            h.ColorSeed = 1.0.xxxx;
            h.AxisSoft = float4(0.0, 2.0, 0.0, 0.4);
            return h;
        }

        """;

    // Vue de face, rayons parallèles, rien derrière : la moitié de l'image fait la demi-barre et sa portée.
    private const string FaceShader = GlowShader + """
        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float2 at = (input.UV * 2.0 - 1.0) * (2.0 + 2.7);
            return Packed(HaloGlow(Bar(), float3(at, -50.0), float3(0.0, 0.0, 1.0), 1e4));
        }
        """;

    // Une surface à 40 m de l'œil à gauche de l'image, à 60 m à droite ; le rayon passe de plus en plus loin de la barre vers le bas.
    private const string WallShader = GlowShader + """
        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            return Packed(HaloGlow(Bar(), float3(input.UV.y * 2.7, 0.3, -50.0), float3(0.0, 0.0, 1.0), 40.0 + 20.0 * input.UV.x));
        }
        """;

    // Ce que la vapeur laisse voir de la rue (rouge), lue comme dans l'image, en moyenne sur huit tirages, comme l'historique ; et son
    // mouvement à l'écran (vert et bleu, un quart de l'image de chaque côté).
    private const string SteamShader = """
        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float3 direction = ViewRayDirection(input.UV);
            float3 spans[PlumeMost];
            uint hits = PlumeSpans(CameraPos, direction, direction.y < -1e-4 ? -CameraPos.y / direction.y : 60.0, spans);
            float3 light = 0.0;
            float3 steam = 0.0;
            float street = 0.0;
            [loop]
            for (uint k = 0; k < 8; k++)
            {
                float through = 1.0;
                [loop]
                for (uint i = 0; i < hits; i++)
                {
                    SteamBlock((uint)spans[i].z, CameraPos, direction, spans[i].x, spans[i].y, (k + 0.5) / 8.0, 0.0, 1u, light, through, steam);
                }

                street += through / 8.0;
            }

            return float4(street, steam.xy / max(steam.z, 1e-4) * 2.0 + 0.5, 1.0);
        }
        """;

    // Vapeur d'une plaque, sur une tranche de quatre mètres : vue de loin (rouge), et dès que la caméra commence à en être proche (vert).
    private const string NearShader = """
        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            uint cover = 0;
            [loop]
            while (Plumes[cover].Wind.w < 0.5)
            {
                cover++;
            }

            Plume plume = Plumes[cover];
            float3 p = plume.Source.xyz + float3((input.UV.x - 0.5) * 4.0, input.UV.y * 4.0, 0.0);
            return float4(PlumeSteam(plume, p, 0.0).x, PlumeSteam(plume, p, 0.01).x, 0.0, 1.0);
        }
        """;

    // Tous les panaches sur une grille de 24 points de côté, qui dépasse leur boîte d'un mètre partout : un panache sous l'autre, une tranche à
    // côté de l'autre. Là où il y a de la vapeur, vue de loin (rouge) et de près (vert).
    private const string GridShader = """
        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            uint2 pixel = (uint2)input.Position.xy;
            Plume plume = Plumes[pixel.y / 24];
            float3 cell = (float3(pixel.x % 24, pixel.y % 24, pixel.x / 24) + 0.5) / 24.0;
            float3 p = lerp(plume.Low.xyz - 1.0, plume.High.xyz + 1.0, cell);
            return float4(PlumeSteam(plume, p, 0.0).x > 1e-5 ? 1.0 : 0.0, PlumeSteam(plume, p, 1.0).x > 1e-5 ? 1.0 : 0.0, 0.0, 1.0);
        }
        """;

    // Une lampe de 5 m derrière l'œil à 60 m devant lui (de gauche à droite), à 10 m du rayon au plus (de haut en bas), et une surface à 45 m :
    // écart avec la somme exacte de sa lumière, à trois points (rouge) et à six (vert).
    private const string LampShader = """
        float Fixed(float2 ends, float along, float h, uint count)
        {
            float sum = 0.0;
            for (uint i = 0; i < count; i++)
            {
                LampPoint q = LampAt(ends, (i + 0.5) / count, along, h);
                sum += Phase(q.Cosine) * q.Weight;
            }

            return sum / count;
        }

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float along = lerp(-5.0, 60.0, input.UV.x);
            float h = lerp(0.1, 10.0, input.UV.y);
            float first = atan2(h, along);
            float last = atan2(h, along - 45.0);
            float exact = 0.0;
            [loop]
            for (uint i = 0; i < 1500; i++)
            {
                exact += Phase(cos(lerp(first, last, (i + 0.5) / 1500.0)));
            }

            exact *= (last - first) / (1500.0 * h);
            float2 ends = LampEnds(0.0, 45.0, along, h);
            return float4(abs(Fixed(ends, along, h, 3) / exact - 1.0), abs(Fixed(ends, along, h, 6) / exact - 1.0), 0.0, 1.0);
        }
        """;

    // Part pâle d'une clarté : lue sur place (rouge) et pour une colonne entière (vert).
    private const string PaleShader = """
        static const float3 Seen[16] =
        {
            float3(0.469, 0.304, 0.201), float3(0.394, 0.416, 0.433), float3(0.169, 0.162, 0.154), float3(0.210, 0.107, 0.036),
            float3(0.123, 0.062, 0.023), float3(0.320, 0.229, 0.061), float3(0.237, 0.156, 0.131),
            float3(0.117, 0.427, 0.057), float3(0.350, 0.012, 0.012), float3(0.443, 0.109, 0.066), float3(0.168, 0.069, 0.009),
            float3(0.234, 0.093, 0.036), float3(0.091, 0.237, 0.459), float3(0.086, 0.092, 0.144), float3(0.075, 0.029, 0.045),
            float3(0.004, 0.003, 0.003),
        };

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float3 light = Seen[(uint)input.Position.x];
            return float4(PaleShare(light, PaleHere), PaleShare(light, PaleColumn), 0.0, 1.0);
        }
        """;

    // Brillance gardée selon l'eau (de gauche à droite) : sol en haut de l'image, mur en bas.
    private const string WaterShader = """
        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float roughness;
            float keep;
            WetSpecular(0.5, input.UV.x, input.UV.y < 0.5 ? 1.0 : 0.0, roughness, keep);
            return float4(keep, roughness, 0.0, 1.0);
        }
        """;

    [Fact]
    public void The_steam_moves_with_the_same_numbers_in_csharp_and_in_the_shader()
    {
        var source = ShaderLibrary.Resolve("ville_atmosphere.hlsl", 0);
        Assert.Equal(VilleAtmosphere.PlumeSway, Constant(source, "PlumeSway"));
        Assert.Equal(VilleAtmosphere.PlumeAgeWidening, Constant(source, "PlumeAgeWidening"));
        Assert.Equal(VilleAtmosphere.PlumeWindTop, Constant(source, "PlumeWindTop"));
    }

    [Fact]
    public void The_steam_of_a_cover_is_barely_seen_at_the_ground_and_condenses_above()
    {
        // Jamais un bloc posé sur la route : presque rien à cinq centimètres, le plus de vapeur entre un demi-mètre et deux mètres et demi.
        const float Time = 30f;
        var sources = VilleAtmosphere.PlumeSources();
        var plumes = new VilleAtmosphere.AirPlume[sources.Length];
        VilleAtmosphere.Fill(sources, Time, plumes);
        var covers = sources.Zip(plumes).Where(p => p.First.What == "plaque d'égout").ToArray();
        Assert.NotEmpty(covers);
        foreach (var (source, plume) in covers)
        {
            Assert.True(source.Leaks, "la vapeur d'une plaque fuit par son joint, pas par tout son disque");
            var mass = Enumerable.Range(1, 80).Select(i => (Height: i * 0.05f, Steam: Steam(plume, Time, source.Mouth, i * 0.05f))).ToArray();
            var most = mass.MaxBy(m => m.Steam);
            Assert.True(mass[0].Steam < 0.05f * most.Steam, $"au ras de la plaque : {mass[0].Steam / most.Steam:P0} de la vapeur la plus dense");
            Assert.InRange(most.Height, 0.5f, 2.5f);
        }
    }

    [WarpFact]
    public void The_steam_drawn_never_leaves_the_envelope_nor_the_box_that_csharp_gives_it()
    {
        // Le shader et C# suivent chacun la même vapeur (PlumeCenter ; Fill et PlumeEnvelope). Une formule changée d'un seul côté dessinerait de
        // la vapeur là où C# n'en attend pas : sa boîte la couperait net.
        const int Side = 24;
        var sources = VilleAtmosphere.PlumeSources();
        var plumes = new VilleAtmosphere.AirPlume[sources.Length];
        foreach (var time in new[] { 5f, 36.5f, 90f })
        {
            VilleAtmosphere.Fill(sources, time, plumes);
            var seen = DrawSteam(GridShader, time, Side * Side, Side * plumes.Length);
            var steam = 0;
            for (var i = 0; i < seen.Length; i++)
            {
                if (seen[i].X + seen[i].Y == 0f)
                {
                    continue;
                }

                var (x, y) = (i % (Side * Side), i / (Side * Side));
                var plume = plumes[y / Side];
                var low = new Vector3(plume.Low.X, plume.Low.Y, plume.Low.Z);
                var high = new Vector3(plume.High.X, plume.High.Y, plume.High.Z);
                var cell = (new Vector3(x % Side, y % Side, x / Side) + new Vector3(0.5f)) / Side;
                var p = low - Vector3.One + ((high - low + new Vector3(2f)) * cell);
                var said = $"t = {time}, {sources[y / Side].What}, vapeur en {p}";
                Assert.True(VilleAtmosphere.PlumeEnvelope(plume, time, p) > 0f, said + " : hors de son enveloppe");
                Assert.True(Vector3.Min(p, low) == low && Vector3.Max(p, high) == high, said + " : hors de sa boîte");
                steam++;
            }

            Assert.True(steam > 500, $"t = {time} : {steam} points de vapeur seulement");
        }
    }

    [WarpFact]
    public void The_camera_goes_through_curls_and_holes_never_an_even_veil()
    {
        // La caméra traverse la vapeur d'une plaque, qui prend alors la droite de l'image. Moyennée par l'épaisseur, elle n'y faisait qu'un gris
        // presque égal : 5 à 8 % de trous, un écart de 0,15.
        foreach (var time in new[] { 36f, 36.5f, 37f, 37.5f })
        {
            const int Width = 96;
            const int Height = 54;
            var seen = StreetThroughSteam(time, Width, Height).Select(v => v.X).ToArray();
            var side = Enumerable.Range(0, Width * Height).Where(i => i % Width >= Width / 2).Select(i => seen[i]).ToArray();
            var mean = side.Average();
            var contrast = MathF.Sqrt(side.Average(v => (v - mean) * (v - mean)));
            var holes = side.Count(v => v > 0.8f) / (float)side.Length;
            var hidden = side.Count(v => v < 0.2f) / (float)side.Length;
            var said = $"t = {time} : {1f - mean:P0} de voile, écart {contrast:F2}, {holes:P0} de trous, {hidden:P0} de caché";
            Assert.True(mean is > 0.5f and < 0.9f, said);
            Assert.True(contrast > 0.165f && holes > 0.3f && hidden < 0.2f, said);
        }
    }

    [WarpFact]
    public void From_inside_the_steam_is_soft_and_never_striped()
    {
        // Attachée à une colonne couchée par le vent, la matière faisait de près un drap rayé : 0,05 de cassure d'un pixel au suivant.
        foreach (var time in new[] { 36f, 36.5f, 37f, 37.5f })
        {
            const int Width = 160;
            var seen = StreetThroughSteam(time, Width, 90).Select(v => v.X).ToArray();
            var steam = Enumerable.Range(0, seen.Length).Where(i => i % Width is > 0 and < Width - 1 && seen[i] < 0.9f).ToArray();
            var broken = steam.Average(i => MathF.Abs(seen[i - 1] - (2f * seen[i]) + seen[i + 1]));
            Assert.True(broken < 0.02f, $"t = {time} : cassure moyenne {broken:F3}");
        }
    }

    [WarpFact]
    public void The_steam_does_not_thicken_at_once_when_the_camera_gets_near()
    {
        // La vapeur vue de près a d'autres volutes que de loin : le passage de l'une à l'autre ne doit pas se voir comme une coquille.
        var seen = DrawSteam(NearShader, 30f, 96, 96);
        var far = seen.Average(v => v.X);
        var near = seen.Average(v => v.Y);
        Assert.True(far > 0.02f, $"presque pas de vapeur : {far:F3}");
        Assert.True(MathF.Abs((near / far) - 1f) < 0.05f, $"{near / far:P0} de la vapeur vue de loin");
    }

    [WarpFact]
    public void The_steam_says_where_it_was_in_the_previous_image()
    {
        // L'historique de l'air relit la vapeur là où elle était : si ce mouvement était faux, ses volutes se moyenneraient en un voile.
        const int Width = 160;
        const int Height = 90;
        const float Past = 0.05f;
        foreach (var time in new[] { 34.5f, 36f, 37f })
        {
            var before = StreetThroughSteam(time - Past, Width, Height);
            var now = StreetThroughSteam(time, Width, Height, Past);
            float still = 0f, followed = 0f;
            var count = 0;
            for (var i = 0; i < now.Length; i++)
            {
                var motion = (new Vector2(now[i].Y, now[i].Z) - new Vector2(0.5f)) / 2f * new Vector2(Width, Height);
                var from = new Vector2(i % Width, i / Width) - motion;
                if (now[i].X > 0.9f || from.X < 0f || from.Y < 0f || from.X >= Width - 1 || from.Y >= Height - 1)
                {
                    continue;
                }

                var x = (int)from.X;
                var y = (int)from.Y;
                float At(int dx, int dy) => before[((y + dy) * Width) + x + dx].X;
                var there = float.Lerp(float.Lerp(At(0, 0), At(1, 0), from.X - x), float.Lerp(At(0, 1), At(1, 1), from.X - x), from.Y - y);
                still += MathF.Abs(now[i].X - before[i].X);
                followed += MathF.Abs(now[i].X - there);
                count++;
            }

            Assert.True(count > 0.15f * now.Length, $"t = {time} : {count} pixels de vapeur");
            Assert.True(followed < 0.5f * still, $"t = {time} : écart {followed / count:F3} en suivant la vapeur, {still / count:F3} sans la suivre");
        }
    }

    [Fact]
    public void Each_plume_knows_where_its_light_comes_from()
    {
        var sources = VilleAtmosphere.PlumeSources();
        var layout = VilleLayout.Create(light: false);
        var keys = VilleAtmosphere.PlumeKeys(sources, layout);
        Assert.Equal(keys, VilleAtmosphere.PlumeKeys(sources, layout));
        Assert.Equal(sources.Length, keys.Length);
        Assert.All(keys, key =>
        {
            Assert.Equal(1f, new Vector3(key.X, key.Y, key.Z).Length(), 3);
            Assert.InRange(key.W, 0.01f, 1f);
        });

        var plumes = new VilleAtmosphere.AirPlume[sources.Length];
        VilleAtmosphere.Fill(sources, 12f, plumes, keys);
        Assert.Equal(keys, plumes.Select(p => p.Key));
    }

    [Fact]
    public void The_march_noise_is_fixed_and_even_at_every_scale()
    {
        const int Size = VilleBlueNoise.Size;
        var noise = VilleBlueNoise.Create();
        Assert.Equal(noise, VilleBlueNoise.Create());
        Assert.Equal(Enumerable.Range(0, 256).SelectMany(v => Enumerable.Repeat((byte)v, Size * Size / 256)), noise.Order());

        // Au hasard, deux voisins s'écartent de 85 en moyenne, et la moyenne d'un bloc de 8 × 8 s'éloigne de 9 de la moyenne de tous : ce sont
        // les taches et les rayures que l'historique ne sait pas fondre. Ici : 3.
        var beside = 0.0;
        var blocks = 0.0;
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                beside += Math.Abs(At(x, y) - At(x + 1, y)) + Math.Abs(At(x, y) - At(x, y + 1));
                var block = 0.0;
                for (var k = 0; k < 64; k++)
                {
                    block += At(x + (k % 8), y + (k / 8)) / 64.0;
                }

                blocks += (block - 127.5) * (block - 127.5);
            }
        }

        Assert.True(beside / (2 * Size * Size) > 95, $"écart moyen entre voisins : {beside / (2 * Size * Size):F1}");
        Assert.True(Math.Sqrt(blocks / (Size * Size)) < 4, $"écart des blocs : {Math.Sqrt(blocks / (Size * Size)):F1}");

        int At(int x, int y) => noise[((y % Size) * Size) + (x % Size)];
    }

    [Fact]
    public void The_mist_tile_holds_two_shifted_layers_and_the_march_noise()
    {
        const int Size = 256;
        var tile = VilleAtmosphere.NoiseTile();
        var blue = VilleBlueNoise.Create();
        for (var z = 0; z < Size; z++)
        {
            for (var x = 0; x < Size; x++)
            {
                var i = ((z * Size) + x) * 4;
                var above = ((((z + 17) % Size) * Size) + ((x + 37) % Size)) * 4;
                Assert.True(tile[i + 1] == tile[above], $"couche du dessus en {x}, {z}");
                Assert.True(tile[i + 2] == blue[((z % VilleBlueNoise.Size) * VilleBlueNoise.Size) + (x % VilleBlueNoise.Size)], $"bruit bleu en {x}, {z}");
            }
        }
    }

    [WarpFact]
    public void The_lamps_in_the_mist_are_summed_right_without_any_draw()
    {
        // Deux points tirés au hasard laissaient des hachures en biais sur les murs de la ruelle : des points fixes, mais bien placés.
        const int Width = 64;
        const int Height = 32;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_atmosphere.hlsl", 0) + LampShader, Width, Height);
        var three = Enumerable.Range(0, Width * Height).Select(i => pixels[i * 4] / 255.0).ToArray();
        var six = Enumerable.Range(0, Width * Height).Select(i => pixels[(i * 4) + 1] / 255.0).ToArray();
        Assert.True(three.Average() < 0.03 && three.Max() < 0.25, $"trois points : {three.Average():P1} en moyenne, {three.Max():P0} au pire");
        Assert.True(six.Average() < 0.01 && six.Max() < 0.1, $"six points : {six.Average():P1} en moyenne, {six.Max():P0} au pire");
    }

    [Fact]
    public void Every_lit_sign_glows_along_its_long_side()
    {
        Assert.Equal(VilleSignHalo.Size, Marshal.SizeOf<VilleSignHalo>());
        var designs = VilleSignDesign.For(VilleLayout.Create(light: false));
        foreach (var (halo, design) in VilleSigns.Halos(designs).Zip(designs.Where(d => d.Lit)))
        {
            var half = design.Slot.HalfExtents(0f);
            var bar = Vector3.Abs(new Vector3(halo.AxisSoft.X, halo.AxisSoft.Y, halo.AxisSoft.Z));

            // La barre reste dans la face, sur un seul axe : le grand côté. Sa source n'est jamais un point, sa portée jamais nulle.
            Assert.True(bar.X <= half.X + 0.05f && bar.Y <= half.Y + 0.05f && bar.Z <= half.Z + 0.05f, $"barre {bar} hors de la face {half}");
            Assert.Equal(1, new[] { bar.X, bar.Y, bar.Z }.Count(v => v > 0f));
            Assert.Equal(design.FaceSize.Y > design.FaceSize.X, bar.Y > 0f);
            Assert.True(halo.AxisSoft.W > 0.05f && halo.CenterReach.W > 1.5f);
            Assert.True(float.IsFinite(halo.ColorSeed.X + halo.ColorSeed.Y + halo.ColorSeed.Z) && halo.ColorSeed.X >= 0f && halo.ColorSeed.Y >= 0f && halo.ColorSeed.Z >= 0f);
        }
    }

    [WarpFact]
    public void The_glow_sent_to_the_image_is_the_one_the_strengths_were_set_for()
    {
        const int Size = 128;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_signs.hlsl", 0) + FaceShader, Size, Size);
        var side = 2f * (HalfLength + Reach) / Size;
        var sum = 0f;
        for (var i = 0; i < Size * Size; i++)
        {
            sum += Unpacked(pixels, i) * side * side;
        }

        var expected = VilleSigns.HaloSpread(HalfLength, Reach, Soft);
        Assert.InRange(sum, expected * 0.96f, expected * 1.04f);

        // Au bord de l'image, à la fin de la portée, il ne reste rien : pas de bord visible.
        Assert.True(Unpacked(pixels, Size * Size / 2) < 0.002f);
    }

    [WarpFact]
    public void A_wall_stops_the_glow_softly_and_never_cuts_it()
    {
        const int Width = 512;
        const int Height = 16;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_signs.hlsl", 0) + WallShader, Width, Height);
        for (var y = 0; y < Height - 1; y++)
        {
            var row = Enumerable.Range(0, Width).Select(x => Unpacked(pixels, (y * Width) + x)).ToArray();
            var most = row.Max();
            Assert.True(most > 0f, $"ligne {y} : aucune lueur");
            for (var x = 1; x < Width; x++)
            {
                // Plus la surface est loin, plus il y a d'air éclairé devant elle ; quatre centimètres de relief ne font jamais une marche.
                Assert.True(row[x] >= row[x - 1] - 1e-4f, $"ligne {y}, colonne {x} : la lueur baisse quand le mur recule");
                Assert.True(row[x] - row[x - 1] < 0.05f * most, $"ligne {y}, colonne {x} : la lueur est coupée");
            }

            // Cinq mètres devant l'enseigne, presque rien ; à sa hauteur, la moitié.
            Assert.True(row[Width / 4] < 0.2f * most, $"ligne {y} : {row[Width / 4] / most:P0} de la lueur devant un obstacle");
            Assert.InRange(row[Width / 2], 0.45f * most, 0.62f * most);
        }
    }

    [WarpFact]
    public void Deep_water_keeps_almost_no_shine_of_its_bottom()
    {
        const int Size = 64;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_lights.hlsli", 0) + WaterShader, Size, Size);
        float Keep(int x, int y) => pixels[((y * Size) + x) * 4] / 255f;

        // Sol : tout quand il est sec, la moitié mouillé, presque rien sous une flaque. Un mur mouillé garde toute sa brillance.
        Assert.True(Keep(0, 0) > 0.95f);
        Assert.InRange(Keep(48, 0), 0.54f, 0.56f);
        Assert.True(Keep(Size - 1, 0) < 0.14f);
        for (var x = 0; x < Size; x++)
        {
            Assert.True(x == 0 || Keep(x, 0) <= Keep(x - 1, 0) + 0.005f, $"eau {x / (float)Size:F2}");
            Assert.True(Keep(x, Size - 1) > 0.995f, $"mur, eau {x / (float)Size:F2}");
        }
    }

    [WarpFact]
    public void Only_a_pale_reflection_is_spread_in_a_puddle_and_a_neon_keeps_its_shape()
    {
        // Clartés relevées dans les flaques de la rue : un caisson blanc, un distributeur, un ciel gris, une façade beige, un mur brun, une enseigne
        // jaune, une blanche à lettres roses ; puis un néon vert, un rouge, un rouge au cœur blanc, un orange, une enseigne orange, un néon bleu,
        // une enseigne bleue à lettres blanches, un néon rose, et le noir.
        const int Count = 16;
        const int Pale = 7;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_rain_ground.hlsl", 0) + PaleShader, Count, 1);
        for (var i = 0; i < Count; i++)
        {
            Assert.InRange(pixels[i * 4] / 255f, i < Pale ? 0.9f : 0f, i < Pale ? 1f : 0.05f);
        }

        // Une colonne entière : la même enseigne blanche à lettres roses est pâle, aucun néon ne l'est.
        for (var i = Pale - 1; i < Count; i++)
        {
            Assert.InRange(pixels[(i * 4) + 1] / 255f, i < Pale ? 0.9f : 0f, i < Pale ? 1f : 0.05f);
        }
    }

    [Fact]
    public void The_wind_carries_the_rain_without_a_step_back()
    {
        // Le chemin du vent pousse toutes les gouttes à la fois : il part de zéro et grandit comme le vent, image après image. Un pas de travers,
        // et toute la pluie saute d'un coup.
        const float Step = 1f / 60f;
        Assert.Equal(Vector2.Zero, VilleRain.WindTravel(0f));
        var before = Vector2.Zero;
        for (var i = 1; i <= 96 * 60; i++)
        {
            var travel = VilleRain.WindTravel(i * Step);
            var weather = VilleWeather.At(i * Step);
            var jump = (travel - before - (new Vector2(weather.Z, weather.W) * Step)).Length();
            Assert.True(jump < 0.03f, $"t = {i * Step:F2} : {jump * 100f:F1} cm de trop en une image");
            before = travel;
        }
    }

    [WarpFact]
    public void A_thin_cable_in_the_lit_rain_never_breaks_into_dots()
    {
        // Un câble d'un pixel, à 20 m, devant les voiles de pluie : il descend d'une ligne toutes les six colonnes. Le voile se calcule en
        // demi-image : sous chaque colonne, le câble doit lui prendre un demi-pixel, jamais tout un pixel puis rien.
        const int Width = 96;
        const int Height = 48;
        var frame = Eye(5f, Width, Height);
        var near = Vector4.Transform(new Vector4(0f, 0f, -20f, 1f), frame.Proj);
        var sky = new float[Width * Height];
        Array.Fill(sky, 1f);
        var cable = (float[])sky.Clone();
        for (var x = 0; x < Width; x++)
        {
            cable[((15 + (x / 6)) * Width) + x] = near.Z / near.W;
        }

        const string Shader = "float4 CheckPS(FullscreenOut input) : SV_Target { return VeilPS(input) * 400.0; }";
        var shared = default(VilleShared) with { Module0 = Vector4.UnitX };
        byte[] Veil(float[] depth) => DrawOver(
            ShaderLibrary.Resolve("ville_rain_veil.hlsl", 0) + Shader, Width / 2, Height / 2, frame, shared,
            (1, 1, PixelFormat.Rgba8Unorm, [255, 255, 255, 255]),
            (8, Width, PixelFormat.R32Float, MemoryMarshal.AsBytes(depth.AsSpan()).ToArray()));
        var open = Veil(sky);
        var crossed = Veil(cable);
        for (var x = 0; x < Width / 2; x++)
        {
            var lost = 0f;
            for (var y = 0; y < Height / 2; y++)
            {
                var i = ((y * Width / 2) + x) * 4;
                Assert.InRange(open[i], 60, 250);
                lost += 1f - (crossed[i] / (float)open[i]);
            }

            Assert.True(lost is > 0.4f and < 0.6f, $"colonne {x} : le câble prend {lost:F2} pixel de pluie au lieu d'un demi");
        }
    }

    [WarpFact]
    public void A_post_takes_from_the_splash_mist_only_the_share_it_hides()
    {
        // Un, deux, puis trois des quatre pixels d'un bloc cachés par un mât, à mi-chemin du sol : il reste trois quarts, la moitié, puis un quart
        // de la brume au ras du sol. Si un seul en ôtait plus que sa part, le pied des mâts serait cerné d'un trait sombre.
        const int Width = 64;
        const int Height = 36;
        const string Shader = """
            float4 CheckPS(FullscreenOut input) : SV_Target
            {
                float3 ray = ViewRayDirection(input.UV);
                float ground = CameraPos.y / max(-ray.y, 1e-3);
                float whole = GroundSpray(ray, ground.xxxx).x;
                if (whole <= 0.0 || ground > 30.0 || abs(CameraPos.x + ray.x * ground) > 8.0)
                {
                    return 0.0;
                }

                float post = ground * 0.5;
                float one = GroundSpray(ray, float4(post, ground.xxx)).x;
                float two = GroundSpray(ray, float4(post.xx, ground.xx)).x;
                float three = GroundSpray(ray, float4(post.xxx, ground)).x;
                return float4(one / whole, two / whole, three / whole, 1.0);
            }
            """;
        var pixels = DrawOver(
            ShaderLibrary.Resolve("ville_rain_veil.hlsl", 0) + Shader, Width, Height, Eye(5f, Width, Height), default(VilleShared),
            (2, 1, PixelFormat.Rgba8Unorm, [255, 255, 255, 255]));
        var seen = 0;
        for (var i = 0; i < Width * Height; i++)
        {
            if (pixels[(i * 4) + 3] == 0)
            {
                continue;
            }

            seen++;
            var (one, two, three) = (pixels[i * 4] / 255f, pixels[(i * 4) + 1] / 255f, pixels[(i * 4) + 2] / 255f);
            Assert.True(
                MathF.Abs(one - 0.75f) < 0.02f && MathF.Abs(two - 0.5f) < 0.02f && MathF.Abs(three - 0.25f) < 0.02f,
                $"colonne {i % Width}, ligne {i / Width} : il reste {one:P0}, {two:P0} et {three:P0} de la brume");
        }

        Assert.True(seen > 200, $"{seen} pixels de brume seulement");
    }

    [WarpFact]
    public void The_blur_around_a_bright_lamp_has_no_teeth_and_keeps_to_its_own_side()
    {
        // Une lampe blanche en haut à gauche et un mât gris à droite, nets tous deux, devant un fond flou et noir. Juste sous la lampe, le fond est
        // blanc là où la première lecture de la spirale (GatherPS) tombe dans la lampe, selon l'angle du pixel : des dents.
        const int Width = 64;
        const int Height = 16;
        const int LampWidth = 40;
        const int LampHeight = 6;
        const int Mast = 48;
        var blurred = new byte[Width * Height * 4];
        var prepared = new byte[blurred.Length];
        for (var i = 0; i < Width * Height; i++)
        {
            var (x, y) = (i % Width, i / Width);
            var noise = ((x + 0.5f) * 0.06711056f) + ((y + 0.5f) * 0.00583715f);
            var angle = MathF.Tau * 52.9829189f * (noise - MathF.Floor(noise));
            var tooth = y == LampHeight && MathF.Sin(angle) * 81f / 64f < -0.5f;
            blurred[i * 4] = x >= Mast ? (byte)40 : x < LampWidth && (y < LampHeight || tooth) ? (byte)255 : (byte)0;
            blurred[(i * 4) + 3] = (byte)(x * 4);
            prepared[(i * 4) + 3] = x >= Mast || (x < LampWidth && y < LampHeight) ? (byte)0 : (byte)255;
        }

        const string Shader = "float4 CheckPS(FullscreenOut input) : SV_Target { return SmoothPS(input); }";
        var lens = new VilleLensBlur.LensConstants(default, default, default, new Vector4(9f, 1.27f, 1f / Width, 1f / Height), default);
        var pixels = DrawOver(
            ShaderLibrary.Resolve("ville_lens_blur.hlsl", 0) + Shader, Width, Height, Eye(50f, Width, Height), lens,
            (0, Width, PixelFormat.Rgba8Unorm, blurred),
            (2, Width, PixelFormat.Rgba8Unorm, prepared));
        for (var i = 0; i < Width * Height; i++)
        {
            // Lampe et mât ne reçoivent rien et ne donnent rien. Sous la lampe, de une à trois dents parmi cinq pixels : jamais un trou, et une de
            // plus ou de moins d'un pixel au suivant.
            var (x, y) = (i % Width, i / Width);
            var sharp = prepared[(i * 4) + 3] == 0;
            var under = (y is LampHeight or LampHeight + 1) && (x is >= 2 and < LampWidth - 2);
            Assert.True(!sharp || pixels[i * 4] == blurred[i * 4], $"colonne {x}, ligne {y} : {pixels[i * 4]} au lieu de {blurred[i * 4]}");
            Assert.True(!under || pixels[i * 4] is >= 17 and <= 77, $"colonne {x}, ligne {y} : {pixels[i * 4]} sous la lampe");
            Assert.True(!under || Math.Abs(pixels[i * 4] - pixels[(i - 1) * 4]) <= 26, $"colonne {x}, ligne {y} : une dent");
            Assert.Equal(blurred[(i * 4) + 3], pixels[(i * 4) + 3]);
        }
    }

    // Part de la rue qui reste visible à travers la vapeur (x), par pixel, vue de la caméra de la scène ; et mouvement de cette vapeur depuis
    // l'image d'avant (y et z, comme SteamShader), prise past secondes plus tôt.
    private static Vector3[] StreetThroughSteam(float time, int width, int height, float past = 0f) => DrawSteam(SteamShader, time, width, height, past);

    // Constantes de l'image vue de la caméra de la scène ; l'image d'avant, prise past secondes plus tôt.
    private static FrameConstants Eye(float time, int width, int height, float past = 0f)
    {
        var pose = VilleCamera.At(time);
        var view = pose.ViewMatrix();
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(pose.FovYDegrees * MathF.PI / 180f, (float)width / height, VilleCamera.NearPlane, VilleCamera.FarPlane);
        var before = VilleCamera.At(time - past);
        var projBefore = Matrix4x4.CreatePerspectiveFieldOfView(before.FovYDegrees * MathF.PI / 180f, (float)width / height, VilleCamera.NearPlane, VilleCamera.FarPlane);
        Assert.True(Matrix4x4.Invert(view, out var inverseView));
        Assert.True(Matrix4x4.Invert(view * proj, out var inverse));
        return new FrameConstants
        {
            View = view,
            Proj = proj,
            ViewProj = view * proj,
            InvViewProj = inverse,
            ViewProjNoJitter = view * proj,
            PrevViewProjNoJitter = before.ViewMatrix() * projBefore,
            InvView = inverseView,
            CameraPos = pose.Position,
            Time = time,
            Resolution = new Vector2(width, height),
            InvResolution = new Vector2(1f / width, 1f / height),
        };
    }

    // Un shader de la ville en plein cadre, sur des images toutes faites : registre, largeur, format (quatre octets par pixel) et pixels.
    private static byte[] DrawOver<T>(
        string source,
        int width,
        int height,
        FrameConstants frame,
        T module,
        params (int Slot, int Width, PixelFormat Format, byte[] Pixels)[] images)
        where T : unmanaged
    {
        byte[] pixels = [];
        Warp.Run(() =>
        {
            var vs = Warp.Compile(source, "FullscreenVS", "vs_5_0");
            var ps = Warp.Compile(source, "CheckPS", "ps_5_0");
            using var device = Warp.Device(GpuApi.Direct3D11, width, height);
            using var pipeline = device.CreatePipeline(PostProcess.Fullscreen("Essai", vs, ps, PixelFormat.Rgba8Unorm, BlendMode.Opaque));
            device.BeginFrame();
            var cmd = device.Commands;
            cmd.SetRenderTarget(device.BackBuffer);
            cmd.SetPipeline(pipeline);
            cmd.SetConstants(0, frame);
            cmd.SetConstants(1, module);
            var textures = new List<ITexture>();
            foreach (var image in images)
            {
                var pitch = image.Width * 4;
                var texture = device.CreateTexture(TextureDesc.Image(image.Width, image.Pixels.Length / pitch, image.Format, "Image de l'essai"));
                textures.Add(texture);
                device.UploadTexture(texture, 0, image.Pixels, pitch);
                cmd.SetTexture(image.Slot, texture);
            }

            cmd.Draw(3);
            pixels = device.ReadTexture(device.BackBuffer);
            device.Present();
            device.WaitIdle();
            textures.ForEach(texture => texture.Dispose());
        });
        return pixels;
    }

    // Rouge, vert et bleu d'un shader d'essai qui lit les panaches de la scène, vus de sa caméra.
    private static Vector3[] DrawSteam(string shader, float time, int width, int height, float past = 0f)
    {
        var constants = Eye(time, width, height, past);
        var sources = VilleAtmosphere.PlumeSources();
        var plumes = new VilleAtmosphere.AirPlume[sources.Length];
        VilleAtmosphere.Fill(sources, time, plumes, past: past);
        var source = ShaderLibrary.Resolve("ville_atmosphere.hlsl", 0) + shader;
        byte[] pixels = [];
        Warp.Run(() =>
        {
            using var device = Warp.Device(GpuApi.Direct3D11, width, height);
            using var pipeline = device.CreatePipeline(PostProcess.Fullscreen(
                "Vapeur", Warp.Compile(source, "FullscreenVS", "vs_5_0"), Warp.Compile(source, "CheckPS", "ps_5_0"), PixelFormat.Rgba8Unorm, BlendMode.Opaque));
            using var noise = device.CreateTexture(TextureDesc.Image(256, 256, PixelFormat.Rgba8Unorm, "Bruit"));
            device.UploadTexture(noise, 0, VilleAtmosphere.NoiseTile(), 256 * 4);
            using var buffer = device.CreateBuffer(
                new BufferDesc(plumes.Length * (long)VilleAtmosphere.AirPlume.Size, BufferUsage.Structured, VilleAtmosphere.AirPlume.Size, "Panaches"), MemoryMarshal.AsBytes(plumes.AsSpan()));
            device.BeginFrame();
            var cmd = device.Commands;
            cmd.SetRenderTarget(device.BackBuffer);
            cmd.SetPipeline(pipeline);
            cmd.SetConstants(0, constants);
            cmd.SetTexture(2, noise);
            cmd.SetBuffer(5, buffer);
            cmd.Draw(3);
            pixels = device.ReadTexture(device.BackBuffer);
            device.Present();
            device.WaitIdle();
        });
        return Enumerable.Range(0, width * height).Select(i => new Vector3(pixels[i * 4], pixels[(i * 4) + 1], pixels[(i * 4) + 2]) / 255f).ToArray();
    }

    private static float Unpacked(byte[] pixels, int i) => (pixels[i * 4] + (pixels[(i * 4) + 1] / 255f)) / 255f * Most;

    // Vapeur traversée par une tranche horizontale du panache, à la hauteur donnée au-dessus de sa bouche.
    private static float Steam(in VilleAtmosphere.AirPlume plume, float time, Vector3 mouth, float height)
    {
        const float Side = 0.1f;
        var sum = 0f;
        for (var x = -40; x <= 40; x++)
        {
            for (var z = -40; z <= 40; z++)
            {
                sum += VilleAtmosphere.PlumeEnvelope(plume, time, mouth + new Vector3(x * Side, height, z * Side));
            }
        }

        return sum * Side * Side;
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
