using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;
using Vortice.D3DCompiler;

namespace Maus.Core.Tests.Workshop;

/// <summary>Module des lumières : sources tirées du plan, tri par zones, ombres fixes, feux des voitures lointaines.</summary>
public class VilleLumieresTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_lights_and_their_zones_are_the_same_at_every_load(bool light)
    {
        var first = VilleLightList.Create(VilleLayout.Create(light), light);
        var second = VilleLightList.Create(VilleLayout.Create(light), light);
        Assert.Equal(first.Lights, second.Lights);
        var gridA = VilleLightGrid.Create(first.Lights, VilleLightGrid.FullPerCell);
        var gridB = VilleLightGrid.Create(second.Lights, VilleLightGrid.FullPerCell);
        Assert.Equal(gridA.Cells, gridB.Cells);
        Assert.Equal(gridA.Indices, gridB.Indices);
    }

    [Fact]
    public void Every_light_follows_the_scale_of_the_plan_and_every_lamp_has_its_shadow()
    {
        var layout = VilleLayout.Create(light: false);
        var (lights, eyes) = VilleLightList.Create(layout, light: false);
        var lampEyes = eyes.Count(e => e.Large);
        Assert.Equal(layout.Lamps.Count, lampEyes);
        Assert.InRange(lampEyes, 1, VilleShadowView.MaxViews);
        Assert.Equal(Math.Min(layout.Shops.Count(s => s.Open), VilleShadowView.SmallSlots(lampEyes, false)), eyes.Length - lampEyes);
        foreach (var l in lights)
        {
            Assert.True(float.IsFinite(l.Strength) && l.Strength >= 0f && l.Radius > 0f, $"source vide en {l.Position}");
            Assert.InRange(l.Radius, 4f, VilleLightList.LampRadius);
            Assert.True(l.Position.Y > 0f, $"source sous le sol en {l.Position}");
            if (l.Kind.X == VilleLightKind.Lamp)
            {
                Assert.InRange((int)l.Kind.Y, 0, lampEyes - 1);
                Assert.Equal(VilleLightList.LampShadowSize, l.Kind.W);
            }
            else if (l.Kind.Y >= 0f)
            {
                // Seule une vitrine a une ombre en plus des lampadaires, dans une petite case, avec la taille de sa source.
                Assert.Equal(VilleLightKind.Opening, l.Kind.X);
                Assert.InRange((int)l.Kind.Y, lampEyes, eyes.Length - 1);
                Assert.False(eyes[(int)l.Kind.Y].Large);
                Assert.InRange(l.Kind.W, 0.4f, 1.2f);
            }
            else
            {
                Assert.Equal(-1f, l.Kind.Y);
            }

            // Une lumière d'intérieur reste derrière sa vitre, du côté de sa façade.
            if (l.Kind.X == VilleLightKind.Opening)
            {
                Assert.True(MathF.Abs(l.Position.X) > MathF.Abs(l.Shape.X), $"lumière devant sa vitre en {l.Position}");
                Assert.Equal(MathF.Sign(l.Position.X), MathF.Sign(l.Shape.X));
                Assert.True(l.Shape.W > l.Shape.Z && l.Shape.Y > 0f);
            }
        }

        // Toutes les vitrines ouvertes, un plafonnier par porte, les enseignes allumées seules (une source de plus pour le mur d'une
        // enseigne murale), tous les objets allumés.
        var litSigns = VilleSignDesign.For(layout).Count(d => d.LightScale > 0f);
        var wallSigns = VilleLightList.LitSigns(layout).Count(entry => !entry.Sign.Across);
        Assert.InRange(litSigns, 1, layout.Signs.Count - 1);
        Assert.Equal(layout.Shops.Count(s => s.Open) + VilleLightList.Doors(layout).Count(), lights.Count(l => l.Kind.X == VilleLightKind.Opening));
        Assert.Equal(litSigns + wallSigns + layout.Fixtures.Count + layout.Lanterns().Count(), lights.Count(l => l.Kind.X == VilleLightKind.Panel));
        Assert.Equal(litSigns + wallSigns, lights.Count(l => l.Color.W >= 0f));

        // La source d'une enseigne est sous elle, celle qui éclaire son mur au-dessus de son bord haut : jamais sur sa face.
        foreach (var l in lights.Where(l => l.Color.W >= 0f))
        {
            Assert.Contains(layout.Signs, s => s.Seed == (int)l.Color.W && (l.Position.Y < s.Center.Y - (s.Size.Y / 2f) || l.Position.Y > s.Center.Y + (s.Size.Y / 2f)));
        }
    }

    [Fact]
    public void Each_door_is_in_its_lot_beside_the_shops()
    {
        var layout = VilleLayout.Create(light: false);
        var doors = VilleLightList.Doors(layout).ToArray();
        Assert.NotEmpty(doors);
        foreach (var door in doors)
        {
            Assert.Contains(layout.Lots, lot => lot.Side == MathF.Sign(door.X) && door.Y > lot.ZMin && door.Y < lot.ZMax);
            Assert.DoesNotContain(layout.Shops, shop => MathF.Sign(-shop.Normal.X) == MathF.Sign(door.X) && MathF.Abs(shop.Center.Z - door.Y) < shop.Size.X / 2f);
        }
    }

    [Fact]
    public void Each_zone_keeps_the_strongest_lights_that_reach_it()
    {
        var (lights, _) = VilleLightList.Create(VilleLayout.Create(light: false), light: false);
        var grid = VilleLightGrid.Create(lights, VilleLightGrid.FullPerCell);
        Assert.Equal(VilleLightGrid.Columns * VilleLightGrid.Rows * 2, grid.Cells.Length);
        for (var cell = 0; cell < VilleLightGrid.Columns * VilleLightGrid.Rows; cell++)
        {
            var start = (int)grid.Cells[cell * 2];
            var count = (int)grid.Cells[(cell * 2) + 1];
            Assert.InRange(count, 0, VilleLightGrid.FullPerCell);
            var center = new Vector2(
                VilleLightGrid.X0 + (((cell % VilleLightGrid.Columns) + 0.5f) * VilleLightGrid.Cell),
                VilleLightGrid.Z0 + (((cell / VilleLightGrid.Columns) + 0.5f) * VilleLightGrid.Cell));
            Assert.Equal(cell, VilleLightGrid.CellOf(center.X, center.Y));
            var kept = grid.Indices.Skip(start).Take(count).ToHashSet();
            Assert.Equal(count, kept.Count);

            // Une source qui couvre le centre de la case n'en manque que si la case est pleine.
            if (count < VilleLightGrid.FullPerCell)
            {
                for (var i = 0; i < lights.Length; i++)
                {
                    if (Vector2.Distance(center, new Vector2(lights[i].Position.X, lights[i].Position.Z)) < lights[i].Radius)
                    {
                        Assert.Contains((uint)i, kept);
                    }
                }
            }
        }

        // Rue et trottoirs : chaque case du trajet voit au moins un lampadaire.
        for (var z = -50f; z < 260f; z += 2f)
        {
            foreach (var x in new[] { -7f, 0f, 7f })
            {
                var cell = VilleLightGrid.CellOf(x, z);
                var start = (int)grid.Cells[cell * 2];
                var count = (int)grid.Cells[(cell * 2) + 1];
                Assert.Contains(grid.Indices.Skip(start).Take(count), i => lights[i].Kind.X == VilleLightKind.Lamp);
            }
        }
    }

    [Fact]
    public void A_shadow_view_sees_the_foot_of_its_lamp_or_the_sidewalk_of_its_shop_in_its_own_tile()
    {
        foreach (var light in new[] { false, true })
        {
            var layout = VilleLayout.Create(light);
            var (lights, eyes) = VilleLightList.Create(layout, light);
            var atlas = VilleShadowView.AtlasSize(light);
            var views = VilleShadowView.Create(eyes, atlas);
            var rows = new Vector4[VilleShadowView.RowsPerView];
            var tiles = new List<(Vector2 Min, float Size)>();
            foreach (var source in lights.Where(l => l.Kind.Y >= 0f))
            {
                var i = (int)source.Kind.Y;
                views[i].WriteRows(rows, atlas);

                // Sous la lampe ; devant la vitrine, sur le trottoir à 1,5 m du verre.
                var seen = eyes[i].Large ? source.Position with { Y = 0.2f } : new Vector3(source.Shape.X - (MathF.Sign(source.Shape.X) * 1.5f), 0.2f, source.Position.Z);
                var c = (seen.X * rows[0]) + (seen.Y * rows[1]) + (seen.Z * rows[2]) + rows[3];
                var uv = new Vector2(c.X, c.Y) / c.W;
                var min = new Vector2(rows[4].X, rows[4].Y);
                Assert.Equal(eyes[i].Large ? 1f / VilleShadowView.PerRow : 0.5f / VilleShadowView.PerRow, rows[4].Z, 5);
                Assert.InRange(uv.X, min.X, min.X + rows[4].Z);
                Assert.InRange(uv.Y, min.Y, min.Y + rows[4].Z);
                Assert.InRange(c.Z / c.W, 0f, 1f);
                Assert.True(c.W > rows[4].W && c.W < rows[5].X, "point hors des plans proche et lointain");

                // La façade de la vitrine est devant le plan proche : son mur et son verre ne font pas d'ombre.
                if (!eyes[i].Large)
                {
                    var wall = new Vector3(source.Shape.X - (MathF.Sign(source.Shape.X) * VilleLightList.ShopGlassDepth), 1.5f, source.Position.Z);
                    var w = (wall.X * rows[0]) + (wall.Y * rows[1]) + (wall.Z * rows[2]) + rows[3];
                    Assert.True(w.W < rows[4].W, "façade dans la vue d'ombre de sa vitrine");
                }

                tiles.Add((min, rows[4].Z));
            }

            // Aucune case n'en recouvre une autre.
            for (var a = 0; a < tiles.Count; a++)
            {
                for (var b = a + 1; b < tiles.Count; b++)
                {
                    var apart = tiles[a].Min.X + tiles[a].Size <= tiles[b].Min.X + 1e-6f || tiles[b].Min.X + tiles[b].Size <= tiles[a].Min.X + 1e-6f
                        || tiles[a].Min.Y + tiles[a].Size <= tiles[b].Min.Y + 1e-6f || tiles[b].Min.Y + tiles[b].Size <= tiles[a].Min.Y + 1e-6f;
                    Assert.True(apart, $"cases {a} et {b} l'une sur l'autre");
                }
            }
        }
    }

    [Fact]
    public void Car_lights_stay_far_from_the_camera_path_and_depend_only_on_time()
    {
        var lamps = new VilleCarLamp[VilleTraffic.MaxLamps];
        var beams = new VilleCarLamp[VilleTraffic.MaxBeams];
        var again = new VilleCarLamp[VilleTraffic.MaxLamps];
        var beamsAgain = new VilleCarLamp[VilleTraffic.MaxBeams];
        var seen = 0;
        for (var t = 0f; t <= 96f; t += 0.25f)
        {
            var count = VilleTraffic.Fill(t, lamps, beams, out var beamCount);
            var countAgain = VilleTraffic.Fill(t, again, beamsAgain, out var beamCountAgain);
            Assert.Equal(count, countAgain);
            Assert.Equal(beamCount, beamCountAgain);
            Assert.Equal(lamps.AsSpan(0, count).ToArray(), again.AsSpan(0, count).ToArray());
            Assert.Equal(beams.AsSpan(0, beamCount).ToArray(), beamsAgain.AsSpan(0, beamCount).ToArray());
            Assert.InRange(count, 1, VilleTraffic.MaxLamps - 4);
            Assert.InRange(beamCount, 1, VilleTraffic.MaxBeams - 1);
            seen = Math.Max(seen, count);
            foreach (var lamp in lamps.AsSpan(0, count).ToArray().Concat(beams.AsSpan(0, beamCount).ToArray()))
            {
                var p = new Vector3(lamp.PositionSize.X, lamp.PositionSize.Y, lamp.PositionSize.Z);
                Assert.True(p.Z >= VilleTraffic.NearestZ, $"feu trop proche du trajet en {p} à t = {t}");
                Assert.InRange(p.Y, 0.5f, 1f);
                Assert.True(lamp.Color.X >= 0f && lamp.Color.Y >= 0f && lamp.Color.Z >= 0f);

                Assert.True(VilleCamera.At(t).Position.Z < p.Z - 30f, $"feu à moins de 30 m de la caméra en {p} à t = {t}");
            }
        }

        Assert.True(seen > 8, "presque aucune voiture");
    }

    [Fact]
    public void Cars_drive_on_the_left_turn_smoothly_and_stop_behind_the_queue()
    {
        // Un quart de tour à gauche : continu, au bon rayon, et la sortie dans le sens attendu.
        var route = new VilleCarRoute(new Vector2(75f, 170f), new Vector2(-1f, 0f), 67.5f, 5.5f, 1f);
        Assert.Equal(new Vector2(0f, 1f), route.Exit);
        Assert.True(Vector2.Distance(new Vector2(2f, 175.5f), route.TurnEnd) < 1e-4f);
        var previous = route.At(0f).Position;
        for (var s = 0.25f; s < 120f; s += 0.25f)
        {
            var (position, heading) = route.At(s);
            Assert.InRange(Vector2.Distance(position, previous), 0.2f, 0.2501f);
            Assert.InRange(heading.Length(), 0.999f, 1.001f);
            previous = position;
        }

        Assert.True(Vector2.Distance(route.At(route.DistanceTo(new Vector2(2f, 330.5f))).Position, new Vector2(2f, 330.5f)) < 1e-3f);

        // Freinage : jamais plus loin que l'arrêt, jamais en arrière.
        var last = 0f;
        for (var t = 0f; t < 60f; t += 0.1f)
        {
            var (distance, _) = VilleTraffic.Travel(t, 9f, 200f);
            Assert.True(distance >= last - 1e-4f && distance <= 200f + 1e-4f);
            last = distance;
        }

        Assert.Equal(200f, last, 3);

        // On roule à gauche : dans la rue, une voiture qui s'éloigne (z croissants) est du côté des x positifs.
        var lamps = new VilleCarLamp[VilleTraffic.MaxLamps];
        var beams = new VilleCarLamp[VilleTraffic.MaxBeams];
        for (var t = 0f; t <= 96f; t += 1f)
        {
            var count = VilleTraffic.Fill(t, lamps, beams, out var beamCount);
            foreach (var beam in beams.AsSpan(0, beamCount))
            {
                if (MathF.Abs(beam.PositionSize.X) < VilleLayout.RoadHalfWidth && MathF.Abs(beam.Direction.Z) > 0.99f)
                {
                    Assert.Equal(MathF.Sign(beam.Direction.Z), MathF.Sign(beam.PositionSize.X));
                }
            }
        }
    }

    [Fact]
    public void The_zones_in_the_shader_match_the_csharp_grid_and_the_lighting_shaders_compile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var lights = ShaderLibrary.Resolve("ville_lights.hlsli", 0);
        float Constant(string name) => float.Parse(Regex.Match(lights, @"static const (?:float|int) " + name + @" = (-?[\d.]+);").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.Equal(VilleLightGrid.X0, Constant("LightGridX0"));
        Assert.Equal(VilleLightGrid.Z0, Constant("LightGridZ0"));
        Assert.Equal(VilleLightGrid.Cell, Constant("LightGridCell"));
        Assert.Equal(VilleLightGrid.Columns, Constant("LightGridColumns"));
        Assert.Equal(VilleLightGrid.Rows, Constant("LightGridRows"));
        Assert.Equal(VilleLayout.FacadeX, Constant("LightFacadeX"));
        Assert.Equal(VilleLayout.CrossStreetWidth / 2f, Constant("LightCrossHalf"));
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"float2 LightCrossStreets = float2({VilleLayout.CrossStreets[0]:0.0}, {VilleLayout.CrossStreets[1]:0.0});"), lights);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"float2 LightAlley = float2({VilleAlley.ZMin}, {VilleAlley.ZMax});"), lights);

        var flags = ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor;
        foreach (var define in new[] { string.Empty, "#define MAUS_LIGHT" + Environment.NewLine })
        {
            var resolve = define + ShaderLibrary.Resolve("ville_lighting.hlsl", 0);
            Assert.NotEmpty(Compiler.Compile(resolve, "ResolvePS", "test", "ps_5_0", flags).ToArray());
            var cars = define + ShaderLibrary.Resolve("ville_lumieres_feux.hlsl", 0);
            foreach (var (entry, profile) in new[] { ("LampVS", "vs_5_0"), ("LampPS", "ps_5_0") })
            {
                Assert.NotEmpty(Compiler.Compile(cars, entry, "test", profile, flags).ToArray());
            }

            var beams = define + ShaderLibrary.Resolve("ville_lumieres_phares.hlsl", 0);
            foreach (var (entry, profile) in new[] { ("BeamVS", "vs_5_0"), ("BeamPS", "ps_5_0") })
            {
                Assert.NotEmpty(Compiler.Compile(beams, entry, "test", profile, flags).ToArray());
            }

            var air = define + ShaderLibrary.Resolve("ville_lumieres_ruelle.hlsl", 0);
            Assert.NotEmpty(Compiler.Compile(air, "AirPS", "test", "ps_5_0", flags).ToArray());
            var alley = define + ShaderLibrary.Resolve("ville_alley.hlsl", 0);
            Assert.NotEmpty(Compiler.Compile(alley, "MirrorPS", "test", "ps_5_0", flags).ToArray());
        }
    }

    [Fact]
    public void The_alley_lights_end_the_buffer_with_their_shadows_and_the_shaders_know_where_they_reach()
    {
        // Ordre et nombre : le shader prend les AlleyLightCount dernières sources du tampon.
        var alley = VilleAlleyLighting.Create();
        Assert.Equal(VilleAlley.Lights.Count, alley.Length);
        var lights = ShaderLibrary.Resolve("ville_lights.hlsli", 0);
        float Constant(string source, string name) => float.Parse(Regex.Match(source, @"static const (?:float|int|uint) " + name + @" = (-?[\d.]+);").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.Equal(alley.Length, (int)Constant(lights, "AlleyLightCount"));

        // Toute la portée de chaque lumière tient dans la boîte où le shader les lit.
        var reach = Regex.Match(lights, @"float2 AlleyReachZ = float2\((-?[\d.]+), (-?[\d.]+)\);");
        var zMin = float.Parse(reach.Groups[1].Value, CultureInfo.InvariantCulture);
        var zMax = float.Parse(reach.Groups[2].Value, CultureInfo.InvariantCulture);
        foreach (var (source, _) in alley)
        {
            Assert.True(source.Position.X - source.Radius >= Constant(lights, "AlleyReachX"), $"lumière de la ruelle hors de la boîte en {source.Position}");
            Assert.InRange(source.Position.Z - source.Radius, zMin, zMax);
            Assert.InRange(source.Position.Z + source.Radius, zMin, zMax);
            Assert.Equal(1f, source.Shape.Z);
        }

        // Boîte de l'air, mêmes valeurs en C# et dans le shader de la pluie de la ruelle.
        var air = ShaderLibrary.Resolve("ville_lumieres_ruelle.hlsl", 0);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"AlleyAirMin = float3({VilleAlleyLighting.AirMin.X:0.0#}, {VilleAlleyLighting.AirMin.Y:0.0#}, {VilleAlleyLighting.AirMin.Z:0.0#});"), air);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"AlleyAirMax = float3({VilleAlleyLighting.AirMax.X:0.0#}, {VilleAlleyLighting.AirMax.Y:0.0#}, {VilleAlleyLighting.AirMax.Z:0.0#});"), air);

        // Une grande case par lampe murale, des petites pour le reste ; les vitrines laissent ces cases, et tout tient dans l'atlas.
        var layout = VilleLayout.Create(light: false);
        var large = alley.Count(a => a.Eye is { Large: true });
        var small = alley.Count(a => a.Eye is { Large: false });
        Assert.Equal(VilleAlley.Lights.Count(l => l.Lamp), large);
        Assert.InRange(small, 1, 8);
        var (_, eyes) = VilleLightList.Create(layout, light: false, large, small);
        var all = eyes.Concat(alley.Where(a => a.Eye is not null).Select(a => a.Eye!.Value)).ToArray();
        Assert.InRange(all.Count(e => e.Large) + ((all.Count(e => !e.Large) + 3) / 4), 1, VilleShadowView.MaxViews);
        var atlas = VilleShadowView.AtlasSize(false);
        var views = VilleShadowView.Create(all, atlas);
        var tiles = views.Select(v => v.Tile).ToArray();
        for (var i = 0; i < tiles.Length; i++)
        {
            for (var j = i + 1; j < tiles.Length; j++)
            {
                var overlap = tiles[i].X < tiles[j].X + tiles[j].Z && tiles[j].X < tiles[i].X + tiles[i].Z && tiles[i].Y < tiles[j].Y + tiles[j].Z && tiles[j].Y < tiles[i].Y + tiles[i].Z;
                Assert.False(overlap, $"cases {i} et {j} de l'atlas l'une sur l'autre");
            }
        }

        // Chaque lampe murale voit le sol sous elle, loin du mur, dans sa case.
        var rows = new Vector4[VilleShadowView.RowsPerView];
        for (var k = 0; k < alley.Length; k++)
        {
            if (alley[k].Eye is not { Large: true })
            {
                continue;
            }

            var view = eyes.Length + alley.Take(k).Count(a => a.Eye is not null);
            views[view].WriteRows(rows, atlas);
            var p = alley[k].Light.Position;
            var middle = (VilleAlley.ZMin + VilleAlley.ZMax) / 2f;
            var seen = new Vector3(p.X, 0.05f, middle);
            var c = (seen.X * rows[0]) + (seen.Y * rows[1]) + (seen.Z * rows[2]) + rows[3];
            var uv = new Vector2(c.X, c.Y) / c.W;
            Assert.InRange(uv.X, rows[4].X, rows[4].X + rows[4].Z);
            Assert.InRange(uv.Y, rows[4].Y, rows[4].Y + rows[4].Z);
            Assert.True(c.W > rows[4].W && c.W < rows[5].X, "sol de la ruelle hors des plans de sa lampe");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unlit_sign_lights_neither_the_street_nor_the_mist_nor_the_rain(bool light)
    {
        // Lumières de la rue, grille de la brume et grille de la pluie lisent la même liste : une enseigne éteinte n'y est pas.
        var layout = VilleLayout.Create(light);
        var designs = VilleSignDesign.For(layout);
        var lit = VilleLightList.LitSigns(layout).ToList();
        Assert.Contains(designs, design => design.LightScale <= 0f);
        Assert.Equal(designs.Count(design => design.LightScale > 0f), lit.Count);
        var unlit = layout.Signs.Where((sign, i) => designs[i].LightScale <= 0f).ToHashSet();
        Assert.DoesNotContain(lit, entry => unlit.Contains(entry.Sign));
        Assert.All(lit, entry => Assert.InRange(entry.Scale, 1e-3f, 1f));

        // Un néon prend la teinte de ses tubes, pas celle de son emplacement.
        var neon = Enumerable.Range(0, designs.Length).First(i => designs[i].Kind == VilleSignKind.Neon && designs[i].LightScale > 0f);
        var color = lit.First(entry => entry.Sign == layout.Signs[neon]).Color;
        Assert.True(Vector3.Distance(Vector3.Normalize(color), Vector3.Normalize(designs[neon].Ink)) < 1e-4f);
    }
}
