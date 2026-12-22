using System.Numerics;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>Ce que la pluie prépare au chargement : mêmes données à chaque lancement, et l'eau ne goutte que sous ce qui la porte.</summary>
public class VilleRainTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_drip_sources_are_the_same_at_every_load(bool light)
    {
        var first = VilleRainAssets.CreateDripSources(VilleLayout.Create(light), light);
        var second = VilleRainAssets.CreateDripSources(VilleLayout.Create(light), light);
        Assert.NotEmpty(first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Water_drips_only_under_a_sign_or_a_lamp()
    {
        var layout = VilleLayout.Create(light: false);
        var sources = VilleRainAssets.CreateDripSources(layout, light: false);
        Assert.Contains(layout.Signs, sign => sign.Across);
        foreach (var source in sources)
        {
            Assert.True(float.IsFinite(source.X) && float.IsFinite(source.Y) && float.IsFinite(source.Z) && float.IsFinite(source.W));
            Assert.InRange(source.W, 0.4f, 2f);
            Assert.True(source.Y > VilleLayout.SidewalkHeight + 0.5f, $"goutte trop basse en {source}");
            var underSign = layout.Signs.Any(sign => Under(sign, source));
            var underLamp = layout.Lamps.Any(lamp => Vector2.Distance(new Vector2(lamp.Head.X, lamp.Head.Z), new Vector2(source.X, source.Z)) < 0.6f);
            Assert.True(underSign || underLamp, $"goutte sans rien au-dessus en {source}");
        }
    }

    [Fact]
    public void The_alley_lights_read_by_the_rain_stay_in_the_alley_and_in_its_air_grid()
    {
        // Grille de la lumière dans l'air, côté x positif : mêmes valeurs que VilleRainAssets et ville_rain_common.hlsli.
        const float AirXMax = -12f + (58 * 0.75f);
        var lights = VilleAlley.Lights;
        Assert.NotEmpty(lights);
        Assert.Contains(lights, light => light.Inside);
        foreach (var light in lights)
        {
            Assert.True(light.Intensity > 0f && light.Radius > 0f, $"lumière vide en {light.Position}");
            Assert.InRange(light.Position.X, VilleLayout.FacadeX - 0.5f, VilleAlley.XEnd);
            Assert.InRange(light.Position.Z, VilleAlley.ZMin, VilleAlley.ZMax);
            Assert.True(light.Position.X <= AirXMax, $"lumière hors de la grille en {light.Position}");
        }
    }

    [Fact]
    public void Water_falls_from_the_street_side_edge_of_what_sticks_out_of_a_facade()
    {
        var layout = VilleLayout.Create(light: false);
        var edges = VilleRainAssets.CreateEdges(layout, light: false);
        Assert.NotEmpty(edges);
        Assert.Equal(edges, VilleRainAssets.CreateEdges(VilleLayout.Create(light: false), light: false));
        foreach (var edge in edges)
        {
            // Au-dessus de 2 m, entre le trottoir et la façade, le long de la rue ; la chute s'arrête plus bas que le bord.
            Assert.True(edge.Start.Y >= 2f && edge.End.Y == edge.Start.Y, $"bord trop bas en {edge}");
            Assert.InRange(MathF.Abs(edge.Start.X), VilleLayout.RoadHalfWidth, VilleLayout.FacadeX - 0.2f);
            Assert.Equal(edge.Start.X, edge.End.X);
            Assert.True(edge.End.Z > edge.Start.Z, $"bord vide en {edge}");
            Assert.InRange(edge.Bottom, VilleLayout.SidewalkHeight, edge.Start.Y - 0.05f);
            Assert.InRange(edge.Flow, 0f, 1f);
        }

        var curtains = VilleRainAssets.CreateCurtains(edges);
        Assert.NotEmpty(curtains);
        Assert.Equal(0, curtains.Length % 3);
        var drips = VilleRainAssets.CreateEdgeDrips(edges, light: false);
        Assert.NotEmpty(drips);
        Assert.All(drips, drip => Assert.Contains(edges, edge => MathF.Abs(edge.Start.X - drip.X) < 1e-4f && drip.Z >= edge.Start.Z - 1e-4f && drip.Z <= edge.End.Z + 1e-4f));
    }

    [Fact]
    public void It_does_not_rain_under_what_sticks_out_of_a_facade()
    {
        var overhangs = VilleRainAssets.CreateOverhangs(VilleLayout.Create(light: false), light: false);
        var heights = VilleRainAssets.CreateShelterHeights(overhangs);
        var edges = VilleRainAssets.CreateEdges(overhangs);
        Assert.Contains(heights, h => h > 0f);

        // À 30 cm derrière chaque bord qui avance d'au moins 60 cm (store, balcon), côté façade, une goutte plus basse que lui est à
        // l'abri ; la chaussée reste à découvert. Une corniche plus étroite peut tomber entre deux cases de 25 cm.
        foreach (var edge in edges.Where(e => VilleLayout.FacadeX - MathF.Abs(e.Start.X) >= 0.6f))
        {
            var x = edge.Start.X + (MathF.Sign(edge.Start.X) * 0.3f);
            var z = (edge.Start.Z + edge.End.Z) / 2f;
            Assert.True(Shelter(heights, x, z) >= edge.Start.Y - 0.01f, $"pas d'abri sous le bord {edge}");
        }

        for (var z = -50f; z < 500f; z += 7.3f)
        {
            Assert.Equal(0f, Shelter(heights, 0f, z));
        }
    }

    [Fact]
    public void The_alley_lights_reach_the_rain_with_their_kind()
    {
        var lights = VilleRainAssets.CreateAlleyLights();
        Assert.Equal(VilleAlley.Lights.Count * 2, lights.Length);
        for (var i = 0; i < VilleAlley.Lights.Count; i++)
        {
            var light = VilleAlley.Lights[i];
            Assert.Equal((light.Inside ? 1f : 0f) + (light.Lamp ? 2f : 0f), lights[(i * 2) + 1].W);
        }
    }

    // Même lecture que ShelterHeight dans ville_rain_common.hlsli : cases de 25 cm, de x = -8,5 et z = -62, 68 cases en x.
    private static float Shelter(float[] heights, float x, float z)
    {
        var cx = (int)MathF.Floor((x + 8.5f) / 0.25f);
        var cz = (int)MathF.Floor((z + 62f) / 0.25f);
        return cx < 0 || cx >= 68 || cz < 0 || cz * 68 >= heights.Length ? 0f : heights[(cz * 68) + cx];
    }

    // Sous l'enseigne, à 20 cm près : une enseigne en drapeau s'étend en travers de la rue, les autres le long de la façade.
    private static bool Under(VilleSignSlot sign, Vector4 source)
    {
        var half = sign.HalfExtents(0.24f);
        return MathF.Abs(source.X - sign.Center.X) <= half.X + 0.2f
            && MathF.Abs(source.Z - sign.Center.Z) <= half.Z + 0.2f
            && MathF.Abs(source.Y - (sign.Center.Y - half.Y)) < 0.01f;
    }
}
