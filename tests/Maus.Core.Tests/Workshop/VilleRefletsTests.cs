using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>Les reflets de la ville : le vrai HLSL du module, exécuté par le rendu logiciel de Windows, hors écran (aucune fenêtre).</summary>
[Collection(WarpAlone.Name)]
public class VilleRefletsTests
{
    /// <summary>Un cas par colonne de pixels : rouge si le cas échoue. Table des reflets et Fresnel de l'eau (PLAN.md, « Les reflets »).</summary>
    private const string TableShader = """

        bool Near(float a, float b, float tolerance)
        {
            return abs(a - b) <= tolerance;
        }

        bool Case(int i)
        {
            switch (i)
            {
                case 0: return Near(FresnelDielectric(1.0, WaterIndex), 0.0204, 0.0005);
                case 1: return Near(FresnelDielectric(0.0, WaterIndex), 1.0, 1e-4);
                case 2: return Near(FresnelDielectric(1.0, GlassIndex), 0.04, 0.0005);
                case 3: return FresnelDielectric(0.1, WaterIndex) > FresnelDielectric(0.3, WaterIndex) && FresnelDielectric(0.3, WaterIndex) > FresnelDielectric(0.6, WaterIndex);
                case 4: return Near(WaterReflectance(0.08, 0.08, 0.0, WaterIndex), FresnelDielectric(0.08, WaterIndex), 1e-4);
                case 5: return WaterReflectance(0.08, 0.08, 0.5, WaterIndex) < 0.75 * WaterReflectance(0.08, 0.08, 0.04, WaterIndex);
                case 6: return Near(4.0 * StreakSpread(0.15), 0.04, 0.004);
                case 7: return Near(4.0 * StreakSpread(0.35), 0.12, 0.006);
                case 8: return StreakSpread(0.04) == 0.0 && 4.0 * StreakSpread(0.08) < 0.015;
                case 9: return StreakKeep(0.35) == 1.0 && StreakKeep(0.62) == 0.0 && StreakKeep(0.5) > 0.0 && StreakKeep(0.5) < 1.0;
                case 10: return StreakTail(0.06) == 0.0 && StreakTail(0.3) > 0.2;
                case 11: return Near(StreakSpot(float2(0.0, 0.0), 2.0, 0.0, 0.0), 1.0, 1e-5);
                case 12: return Near(StreakSpot(float2(0.0, 0.0), 2.0, 6.0, 1.0) * sqrt(40.0 * 5.0), 4.0, 1e-3);
                case 13: return StreakSpot(float2(8.0, 0.0), 2.0, 6.0, 1.0) > StreakSpot(float2(0.0, 8.0), 2.0, 6.0, 1.0);
                case 14: return Near(SmithMasking(0.0, 0.05), 1.0, 1e-4) && SmithMasking(0.5, 0.1) < 0.6 && SmithMasking(0.3, 0.1) > 0.8;
                default: return true;
            }
        }

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            return float4(Case((int)input.Position.x) ? 0.0 : 1.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>
    /// Avec une vraie caméra du trajet : la droite de l'horizon sépare les rayons qui montent de ceux qui descendent (à un pixel près),
    /// la direction des traînées descend et reste presque verticale, et un point du monde retombe sur son pixel. Vert = juste, rouge = faux.
    /// </summary>
    private const string CameraShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float2 size = Resolution;
            float2 uv = input.UV;
            float height = dot(float3(uv, 1.0), HorizonLine(size));
            float rise = RayDirection(uv).y;
            bool horizon = abs(height) < 1.0 || (height > 0.0) == (rise > 0.0);

            float2 along = StreakDirection(uv, NadirPoint(), size);
            bool streak = along.y > 0.99;

            float3 world = CameraPos + RayDirection(uv) * 17.0;
            bool back = all(abs((ProjectUV(world) - uv) * size) < 0.1);
            return horizon && streak && back ? float4(0.0, 1.0, 0.0, 1.0) : float4(1.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>Un nombre de 0 à 1 dans les trois couleurs, à seize millions de niveaux.</summary>
    private const string PackShader = """

        float4 Packed(float value)
        {
            float3 parts = frac(saturate(value) * 0.9999 * float3(1.0, 255.0, 65025.0));
            return float4(parts - float3(parts.yz / 255.0, 0.0), 1.0);
        }
        """;

    /// <summary>
    /// Une source à 2,2 m d'un mur noir et mouillé, vu de 3 m : son éclat sur trois mètres de mur. Moitié gauche, un point ; moitié droite,
    /// une enseigne de même force, de 0,42 m de rayon.
    /// </summary>
    private const string GlossShader = PackShader + """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            bool panel = input.UV.x > 0.5;
            float3 p = float3((frac(input.UV.x * 2.0) - 0.5) * 3.0, (input.UV.y - 0.5) * 3.0, 0.0);
            VilleLight light = (VilleLight)0;
            light.PositionRadius = float4(0.0, 0.0, 2.2, 12.0);
            light.Kind = float4(panel ? 1.0 : 0.0, -1.0, 0.42, 0.0);
            float3 l = normalize(light.PositionRadius.xyz - p);
            float3 v = normalize(float3(0.0, 0.0, 3.0) - p);
            float gloss = PanelRoughness(light, p, 0.24);
            return Packed(ShadeDirectKeep(0.0, 0.0, gloss, float3(0.0, 0.0, 1.0), v, l, 1.0, 1.0).x * 0.5);
        }
        """;

    /// <summary>
    /// Un cas par colonne : rouge s'il échoue. L'éclairage reconnaît une vitre à ce que l'image garde d'elle : ici la vraie matière, puis
    /// ses bornes, puis ce qui lui ressemble et n'en est pas.
    /// </summary>
    private const string GlassShader = """

        float Seen(float3 albedo, float roughness, float3 n, float wet, float metallic, float x)
        {
            GBufferOut o = PackSurface(albedo, roughness, n, wet, metallic, 0.0, 0.0);
            return IsGlass(UnpackSurface(o.Albedo, o.Normal), float3(x, 4.0, 20.0));
        }

        bool Case(int i)
        {
            float3 wall = float3(-1.0, 0.0, 0.0);
            VilleMaterial glass = MatGlass(float3(8.1, 4.0, 20.0), wall, 0.3, 0.0, 5.0);
            switch (i)
            {
                case 0: return Seen(glass.Albedo, glass.Roughness, glass.Normal, glass.Wet, glass.Metallic, 8.1) > 0.99;
                // Un peu de poussière, une goutte, une vitrine peinte au loin (PaintFacade), l'autre côté de la rue.
                case 1: return Seen(0.036, 0.107, wall, 0.75, 0.0, 8.1) > 0.99;
                case 2: return Seen(0.036, 0.04, normalize(float3(-1.0, 0.3, 0.3)), 0.55, 0.0, 8.1) > 0.99;
                case 3: return Seen(0.014, 0.08, wall, 0.6, 0.0, 8.0) > 0.99;
                case 4: return Seen(0.02, 0.07, -wall, 0.75, 0.0, -8.2) > 0.99;
                // Un mur peint, une tôle noire mouillée, du métal nu ; un filet d'eau sur un poteau ; l'eau du sol ; un mur de la ruelle.
                case 5: return Seen(0.1, 0.1, wall, 0.8, 0.0, 8.0) == 0.0;
                case 6: return Seen(0.03, 0.142, wall, 0.6, 0.0, 8.0) == 0.0;
                case 7: return Seen(0.03, 0.1, wall, 0.6, 1.0, 8.0) == 0.0;
                case 8: return Seen(0.03, 0.07, wall, 0.8, 0.0, 6.0) == 0.0;
                case 9: return Seen(0.02, 0.05, float3(0.0, 1.0, 0.0), 1.0, 0.0, 9.0) == 0.0;
                case 10: return Seen(0.03, 0.07, float3(0.0, 0.0, 1.0), 0.8, 0.0, 12.0) == 0.0;
                // Une vitre sous sa poussière la plus épaisse, puis sous une goutte : sinon l'éclat y reste, découpé au bord de la tache.
                case 11: return Seen(float3(0.04, 0.042, 0.042), 0.14, wall, 0.75, 0.0, 8.1) > 0.99;
                case 12: return Seen(float3(0.04, 0.042, 0.042), 0.042, wall, 0.55, 0.0, 8.1) > 0.99;
                // Une moulure noire sous son film d'eau : aussi sombre qu'une vitre poussiéreuse, mais plus terne.
                case 13: return Seen(0.042, 0.17, wall, 0.6, 0.0, 8.0) < 0.05;
                default: return true;
            }
        }

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            return float4(Case((int)input.Position.x) ? 0.0 : 1.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>
    /// Une vitrine sous l'averse, à 2,5 mm par pixel, telle que l'image la garde. Rouge : ce que l'éclairage ne prend plus pour une vitre ;
    /// vert : les gouttes, au poli qu'elles donnent au verre.
    /// </summary>
    private const string DropShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float3 world = float3(8.1, 1.5 + input.Position.y * 0.0025, 20.0 + input.Position.x * 0.0025);
            VilleMaterial pane = MatGlass(world, float3(-1.0, 0.0, 0.0), 0.3, 0.5, 5.0);
            GBufferOut o = PackMaterial(pane, world);
            return float4(1.0 - IsGlass(UnpackSurface(o.Albedo, o.Normal), world), (0.05 - pane.Roughness) / 0.035, 0.0, 1.0);
        }
        """;

    /// <summary>Un cas par colonne : rouge s'il échoue. Shop et Door sont les vraies lumières d'une vitrine et de la porte voisine.</summary>
    private const string OpeningShader = """

        // Au bord de la vitrine, à x mètres du milieu de la rue.
        float Edge(float x)
        {
            return OpeningPass(Shop, float3(x, 1.0, Shop.PositionRadius.z + Shop.Shape.y));
        }

        bool Case(int i)
        {
            float wide = Shop.Shape.y;
            switch (i)
            {
                // Le trottoir devant la vitrine, et le bord de son renfoncement.
                case 0: return OpeningPass(Shop, float3(6.0, 0.14, Shop.PositionRadius.z)) > 0.9;
                case 1: return OpeningPass(Shop, float3(8.1, 1.5, Shop.PositionRadius.z + wide)) > 0.99;
                // Derrière la pile : dessous du coffre d'un rideau voisin, joue et fond de la porte d'à côté.
                case 2: return OpeningPass(Shop, float3(7.92, 2.75, Shop.PositionRadius.z + wide + 0.45)) < 0.01;
                case 3: return OpeningPass(Shop, float3(8.6, 1.2, Door.PositionRadius.z + 0.66)) == 0.0;
                case 4: return OpeningPass(Shop, float3(8.89, 1.2, Door.PositionRadius.z)) == 0.0;
                // Aucune marche en passant la face de la façade.
                case 5: return abs(Edge(7.975) - Edge(7.965)) < 0.02;
                // La lumière de la porte : tout son renfoncement, jusqu'à ses deux joues et ses piles, rien derrière elles.
                case 6: return OpeningPass(Door, float3(8.89, 1.4, Door.PositionRadius.z)) == 1.0;
                case 7: return OpeningPass(Door, float3(8.6, 1.4, Door.PositionRadius.z + 0.66)) == 1.0;
                case 8: return OpeningPass(Door, float3(8.1, 0.3, Door.PositionRadius.z - 0.72)) == 1.0;
                case 9: return OpeningPass(Door, float3(8.5, 1.4, Door.PositionRadius.z + 0.85)) == 0.0;
                default: return true;
            }
        }

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            return float4(Case((int)input.Position.x) ? 0.0 : 1.0, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>
    /// Une lettre pleine de 0,3 m (aucune carte posée : distance nulle dans toute sa case), et l'air autour d'elle, sur 1,2 m : rouge, la
    /// distance que lit sa lueur ; vert, 1 si la lettre elle-même déborde de sa case ; bleu, 1 si le signe est connu.
    /// </summary>
    private const string AroundShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float2 p = float2((input.UV.x - 0.5) * 1.2, 0.0);
            float4 row = float4(0.0, 0.0, 0.3, 0.3);
            TextHit hit = TextDistance(GlyphMap, p, row, uint4(65u, 0u, 0u, 0u), 1.0, false, 0.0, float2(0.002, 0.0), float2(0.0, 0.002));
            bool spills = abs(p.x) > 0.151 && hit.Distance < 1.0;
            return float4(saturate(hit.Around), spills ? 1.0 : 0.0, hit.Index == 0.0 ? 1.0 : 0.0, 1.0);
        }
        """;

    [Fact]
    public void The_streak_levels_grow_by_the_same_ratio_as_read_by_the_ground_shader()
    {
        var sigmas = VilleMirrorReflections.StreakSigmas;
        Assert.Equal(4, sigmas.Length);
        for (var i = 1; i < sigmas.Length; i++)
        {
            Assert.Equal(sigmas[1] / sigmas[0], sigmas[i] / sigmas[i - 1], 4);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_lamp_head_is_reflected_once_as_a_downward_source(bool light)
    {
        var layout = VilleLayout.Create(light);
        var sources = VilleReflections.LampSources(layout, light);
        Assert.Equal(layout.Lamps.Count, sources.Length);
        foreach (var source in sources)
        {
            Assert.Equal(2f, source.Color.W);
            Assert.Equal(-1f, source.Direction.Y);
            Assert.True(source.Direction.W > 0f && source.PositionSize.W > source.Direction.W);
            Assert.True(source.PositionSize.Y > 5f && MathF.Abs(source.PositionSize.X) < layout.Lamps[0].Radius);
            Assert.True(source.Color.X > 0f && source.Color.X < 1000f);
        }
    }

    // La lueur d'une enseigne en plein cadre, avec sa vraie fonction de pixel.
    private const string HaloShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            HaloPixel pixel;
            pixel.Position = input.Position;
            pixel.Color = 0.5;
            pixel.Sign = 0u;
            return HaloPS(pixel);
        }
        """;

    // Une colonne par enseigne, une ligne par instant : la part de sa lueur que garde l'enseigne.
    private const string ShareShader = """

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            uint2 at = (uint2)input.Position.xy;
            HaloInfo h = (HaloInfo)0;
            h.AxisSoft = Bars[at.x];
            return float4(HaloShare(h, Centers[at.x].xyz - Eyes[at.y].xyz), 0.0, 0.0, 1.0);
        }
        """;

    [WarpFact]
    public void Water_fresnel_and_streak_lengths_follow_the_table_of_the_plan()
    {
        const int Size = 16;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_reflections_common.hlsli", 0) + TableShader, Size, Size);
        for (var x = 0; x < Size; x++)
        {
            Assert.True(pixels[x * 4] == 0 && pixels[(x * 4) + 3] == 255, $"cas {x}");
        }
    }

    [WarpFact]
    public void A_sign_close_by_leaves_a_soft_gleam_and_never_a_white_spot()
    {
        const int Size = 128;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_lights.hlsli", 0) + GlossShader, Size * 2, Size);
        var (peaks, sums) = (new float[2], new float[2]);
        for (var i = 0; i < Size * 2 * Size; i++)
        {
            var half = i % (Size * 2) / Size;
            var value = (pixels[i * 4] / 255f) + (pixels[(i * 4) + 1] / 65025f) + (pixels[(i * 4) + 2] / 16581375f);
            peaks[half] = MathF.Max(peaks[half], value);
            sums[half] += value;
        }

        // Même lumière, étalée : le pic tombe au tiers au plus.
        Assert.InRange(peaks[0], 0.05f, 0.99f);
        Assert.InRange(peaks[1] / peaks[0], 0.1f, 0.33f);
        Assert.InRange(sums[1] / sums[0], 0.75f, 1.1f);
    }

    [WarpFact]
    public void Only_a_pane_of_the_street_gives_up_the_gleam_that_the_rays_already_show()
    {
        const int Size = 16;
        var source = ShaderLibrary.Resolve("ville_lighting.hlsl", 0) + ShaderLibrary.Resolve("ville_materials.hlsli", 0) + GlassShader;
        var pixels = Warp.Draw(source, Size, Size);
        for (var x = 0; x < Size; x++)
        {
            Assert.True(pixels[x * 4] == 0 && pixels[(x * 4) + 3] == 255, $"cas {x}");
        }
    }

    [WarpFact]
    public void A_raindrop_on_a_pane_takes_no_more_gleam_than_the_pane()
    {
        // Une goutte de quelques pixels, prise pour une surface rugueuse, renvoie tout l'éclat du néon voisin : des carrés roses sur la vitrine.
        const int Size = 256;
        byte[] pixels = [];
        Warp.Run(() =>
        {
            var source = ShaderLibrary.Resolve("ville_lighting.hlsl", 0) + ShaderLibrary.Resolve("ville_materials.hlsli", 0) + DropShader;
            var (vs, ps) = (Warp.Compile(source, "FullscreenVS", "vs_5_0"), Warp.Compile(source, "CheckPS", "ps_5_0"));
            using var device = Warp.Device(GpuApi.Direct3D11, Size, Size);
            using var pipeline = device.CreatePipeline(PostProcess.Fullscreen("Essai", vs, ps, PixelFormat.Rgba8Unorm, BlendMode.Opaque));
            device.BeginFrame();
            var cmd = device.Commands;
            cmd.SetRenderTarget(device.BackBuffer);
            cmd.SetPipeline(pipeline);
            cmd.SetConstants(1, new VilleShared { Weather = new Vector4(1f, 1f, 0f, 0f) });
            cmd.Draw(3);
            pixels = device.ReadTexture(device.BackBuffer);
            device.Present();
            device.WaitIdle();
        });

        var (drops, dull) = (0, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            drops += pixels[i + 1] > 128 ? 1 : 0;
            dull += pixels[i] > 2 ? 1 : 0;
        }

        Assert.True(drops > 500, $"{drops} pixels de goutte seulement : cet essai ne prouve plus rien");
        Assert.Equal(0, dull);
    }

    [WarpFact]
    public void The_light_of_a_shop_or_a_door_stops_at_its_pillars()
    {
        const int Size = 16;
        var layout = VilleLayout.Create(light: false);
        var (lights, _) = VilleLightList.Create(layout, light: false);
        var open = layout.Shops.Where(s => s.Open && s.Normal.X < 0f).ToArray();
        var door = VilleLightList.Doors(layout).First(d => d.X > 0f && d.Y > 100f && open.Any(s => d.Y - s.Center.Z is > 0f and < 6f));
        var openings = lights.Where(l => l.Kind.X == VilleLightKind.Opening && l.Position.X > 0f).ToArray();
        var lamp = openings.Single(l => l.Position.Z == door.Y);
        var shop = openings.Where(l => l.Position.Z < door.Y).MaxBy(l => l.Position.Z);
        var source = ShaderLibrary.Resolve("ville_lights.hlsli", 0) + Light("Shop", shop) + Light("Door", lamp) + OpeningShader;
        var pixels = Warp.Draw(source, Size, Size);
        for (var x = 0; x < Size; x++)
        {
            Assert.True(pixels[x * 4] == 0 && pixels[(x * 4) + 3] == 255, $"cas {x}, vitrine de z = {shop.Position.Z:F1}, porte de z = {door.Y:F1}");
        }

        static string Light(string name, VilleLightData light) =>
            $"\nstatic const VilleLight {name} = {{ {Row(light.PositionRadius)}, {Row(light.Color)}, {Row(light.Direction)}, "
            + $"{Row(light.Shape)}, {Row(light.Kind)} }};\n";
    }

    [Fact]
    public void A_door_lamp_lights_its_door_its_sides_and_its_step()
    {
        var layout = VilleLayout.Create(light: false);
        var (lights, _) = VilleLightList.Create(layout, light: false);
        foreach (var door in VilleLightList.Doors(layout))
        {
            var lamp = lights.Single(l => l.Kind.X == VilleLightKind.Opening && l.Position.Z == door.Y && l.Position.X * door.X > 0f);

            // Mêmes places que VilleBuildings ; une source d'intérieur éclaire selon l'écart avec son sens (Emission).
            Assert.True(Sent(8.88f, 1.3f, 0f) > 0.6f, "la porte");
            Assert.True(Sent(8.6f, 1.3f, 0.66f) > 0.6f && Sent(8.1f, 1.3f, -0.72f) > 0.6f, "les joues");
            Assert.True(Sent(8.4f, 0.17f, 0f) > 0.8f, "le seuil");
            Assert.True(Sent(8.3f, 2.62f, 0f) < 0.2f, "le plafond");

            float Sent(float x, float y, float along)
            {
                var to = new Vector3(x * MathF.Sign(door.X), y, door.Y + along) - lamp.Position;
                return Vector3.Dot(Vector3.Normalize(to), new Vector3(lamp.Direction.X, lamp.Direction.Y, lamp.Direction.Z));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lit_door_lamp_gives_its_light_all_along_the_walk(bool light)
    {
        // Le plafonnier est dessiné allumé dans les deux modes : sa lumière est là, et sa zone du sol la garde parmi les plus fortes.
        var layout = VilleLayout.Create(light);
        var (lights, _) = VilleLightList.Create(layout, light);
        var grid = VilleLightGrid.Create(lights, light ? VilleLightGrid.LightPerCell : VilleLightGrid.FullPerCell);
        var doors = VilleLightList.Doors(layout).Where(door => door.Y is > -10f and < 140f).ToArray();
        Assert.True(doors.Length > 10);
        foreach (var door in doors)
        {
            var lamp = Array.FindIndex(lights, l => l.Kind.X == VilleLightKind.Opening && l.Position.Z == door.Y && l.Position.X * door.X > 0f);
            Assert.True(lamp >= 0, $"porte sans lumière à z = {door.Y:F1}");
            var cell = VilleLightGrid.CellOf(door.X * 1.06f, door.Y);
            var (start, count) = ((int)grid.Cells[cell * 2], (int)grid.Cells[(cell * 2) + 1]);
            Assert.Contains((uint)lamp, grid.Indices.Skip(start).Take(count));
        }
    }

    [WarpFact]
    public void The_glow_of_a_neon_letter_does_not_stop_at_its_box()
    {
        const int Width = 256;
        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_signs.hlsl", 0) + AroundShader, Width, 4);
        for (var x = 0; x < Width; x++)
        {
            // Dans sa case (0,15 m de chaque côté), zéro ; dehors, la distance à la case, sans marche, jusqu'à 0,35 m.
            var beyond = MathF.Abs(((x + 0.5f) / Width) - 0.5f) * 1.2f - 0.15f;
            if (beyond < 0.345f)
            {
                Assert.InRange(pixels[x * 4] / 255f, MathF.Max(beyond, 0f) - 0.003f, MathF.Max(beyond, 0f) + 0.003f);
                Assert.Equal(255, pixels[(x * 4) + 2]);
            }

            Assert.Equal(0, pixels[(x * 4) + 1]);
        }
    }

    [WarpTheory]
    [InlineData(5.0)]
    [InlineData(60.0)]
    [InlineData(90.0)]
    public void The_horizon_the_streak_direction_and_the_projection_hold_for_a_real_camera(double time)
    {
        const int Width = 192;
        const int Height = 108;
        var pose = VilleCamera.At(time);
        var view = pose.ViewMatrix();
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(pose.FovYDegrees * MathF.PI / 180f, (float)Width / Height, VilleCamera.NearPlane, VilleCamera.FarPlane);
        var viewProj = view * proj;
        Matrix4x4.Invert(viewProj, out var inverse);
        var constants = new FrameConstants
        {
            View = view,
            Proj = proj,
            ViewProj = viewProj,
            InvViewProj = inverse,
            ViewProjNoJitter = viewProj,
            PrevViewProjNoJitter = viewProj,
            CameraPos = pose.Position,
            Resolution = new Vector2(Width, Height),
            InvResolution = new Vector2(1f / Width, 1f / Height),
        };

        var pixels = Warp.Draw(ShaderLibrary.Resolve("ville_reflections_common.hlsli", 0) + CameraShader, Width, Height, constants);
        var wrong = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            wrong += pixels[i] != 0 || pixels[i + 1] != 255 ? 1 : 0;
        }

        Assert.Equal(0, wrong);
    }

    [WarpFact]
    public void The_glow_of_a_sign_is_the_same_before_a_wall_and_before_the_sky()
    {
        // La grande enseigne à plat en haut d'un immeuble, vue du trajet : son propre mur couvre la moitié de sa lueur, le ciel l'autre. Baissée
        // d'un seul côté, la lueur serait coupée net au bord du toit.
        const int Size = 64;
        var halo = Assert.Single(VilleSigns.Halos(VilleSignDesign.For(VilleLayout.Create(light: true))), IsOnRoof);
        var center = new Vector3(halo.CenterReach.X, halo.CenterReach.Y, halo.CenterReach.Z);
        var eye = VilleCamera.At(20.0).Position;
        var away = Vector3.Distance(center, eye);
        var view = Matrix4x4.CreateLookAt(eye, center, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(6f / away, 1f, VilleCamera.NearPlane, VilleCamera.FarPlane);
        Assert.True(Matrix4x4.Invert(view, out var inverseView));
        Assert.True(Matrix4x4.Invert(view * proj, out var inverse));
        var frame = new FrameConstants
        {
            View = view,
            Proj = proj,
            ViewProj = view * proj,
            InvViewProj = inverse,
            InvView = inverseView,
            CameraPos = eye,
            Resolution = new Vector2(Size, Size),
            InvResolution = new Vector2(1f / Size, 1f / Size),
        };

        var far = Vector4.Transform(new Vector4(0f, 0f, -away - 30f, 1f), proj);
        var (wall, sky) = (Draw(far.Z / far.W), Draw(1f));
        Assert.True(wall.Max() > 40, "aucune lueur : cet essai ne prouve plus rien");
        for (var i = 0; i < wall.Length; i++)
        {
            Assert.InRange(sky[i], (wall[i] * 0.95f) - 2f, (wall[i] * 1.05f) + 2f);
        }

        // Le rouge de la lueur devant une surface à cette profondeur ; 1 : le ciel.
        int[] Draw(float depth)
        {
            byte[] pixels = [];
            Warp.Run(() =>
            {
                var source = ShaderLibrary.Resolve("ville_signs.hlsl", 0) + HaloShader;
                var (vs, ps) = (Warp.Compile(source, "FullscreenVS", "vs_5_0"), Warp.Compile(source, "CheckPS", "ps_5_0"));
                using var device = Warp.Device(GpuApi.Direct3D11, Size, Size);
                using var pipeline = device.CreatePipeline(PostProcess.Fullscreen("Essai", vs, ps, PixelFormat.Rgba8Unorm, BlendMode.Opaque));
                using var table = device.CreateBuffer(
                    new BufferDesc(VilleSignHalo.Size, BufferUsage.Structured, VilleSignHalo.Size, "Lueur"),
                    MemoryMarshal.AsBytes<VilleSignHalo>(new[] { halo }));
                using var behind = device.CreateTexture(TextureDesc.Image(Size, Size, PixelFormat.R32Float, "Profondeur"));
                device.BeginFrame();
                device.UploadTexture(behind, 0, MemoryMarshal.AsBytes<float>(Enumerable.Repeat(depth, Size * Size).ToArray()), Size * 4);
                var cmd = device.Commands;
                cmd.SetRenderTarget(device.BackBuffer);
                cmd.SetPipeline(pipeline);
                cmd.SetConstants(0, frame);
                cmd.SetBuffer(0, table);
                cmd.SetTexture(8, behind);
                cmd.Draw(3);
                pixels = device.ReadTexture(device.BackBuffer);
                device.Present();
                device.WaitIdle();
            });
            return [.. pixels.Where((_, i) => i % 4 == 0).Select(value => (int)value)];
        }
    }

    [WarpTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_a_sign_flat_on_a_far_roof_gives_up_part_of_its_glow(bool light)
    {
        // Vue par la tranche, elle faisait une lune au bord d'un toit. Debout, proche, ou basse au bout de la rue : une enseigne garde tout.
        const int Steps = 32;
        var halos = VilleSigns.Halos(VilleSignDesign.For(VilleLayout.Create(light)));
        var eyes = Enumerable.Range(0, Steps).Select(step => VilleCamera.At(step * 3.0).Position).ToArray();
        var source = ShaderLibrary.Resolve("ville_signs.hlsl", 0)
            + Table("Centers", halos.Select(h => h.CenterReach))
            + Table("Bars", halos.Select(h => h.AxisSoft))
            + Table("Eyes", eyes.Select(e => new Vector4(e, 0f)))
            + ShareShader;
        var pixels = Warp.Draw(source, halos.Length, Steps);
        for (var step = 0; step < Steps; step++)
        {
            for (var i = 0; i < halos.Length; i++)
            {
                var to = new Vector3(halos[i].CenterReach.X, halos[i].CenterReach.Y, halos[i].CenterReach.Z) - eyes[step];
                var share = pixels[((step * halos.Length) + i) * 4] / 255f;
                if (halos[i].AxisSoft.Z == 0f || to.Length() < 60f || to.Y < 0.1f * to.Length())
                {
                    Assert.Equal(1f, share);
                }
                else if (IsOnRoof(halos[i]) && step * 3 <= 30)
                {
                    Assert.InRange(share, 0.04f, 0.06f);
                }
            }
        }

        static string Table(string name, IEnumerable<Vector4> rows)
        {
            var values = rows.Select(Row).ToArray();
            return $"\nstatic const float4 {name}[{values.Length}] = {{ {string.Join(", ", values)} }};\n";
        }
    }

    // Quatre nombres écrits dans un shader d'essai.
    private static string Row(Vector4 row) =>
        string.Create(CultureInfo.InvariantCulture, $"float4({row.X:F5}, {row.Y:F5}, {row.Z:F5}, {row.W:F5})");

    // La grande enseigne à plat en haut d'un immeuble, que le début de la marche voit de loin et par la tranche.
    private static bool IsOnRoof(VilleSignHalo halo) => halo.AxisSoft.Z != 0f && halo.CenterReach is { Y: > 30f, Z: > 100f and < 160f };
}
