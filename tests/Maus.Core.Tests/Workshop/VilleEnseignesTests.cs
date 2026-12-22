using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>Enseignes : textes dessinables, mêmes enseignes à chaque lancement, tout tient dans son emplacement.</summary>
public class VilleEnseignesTests
{
    [Fact]
    public void Every_sign_is_the_same_at_every_load_and_every_text_can_be_drawn()
    {
        foreach (var light in new[] { false, true })
        {
            var first = VilleSignDesign.For(VilleLayout.Create(light));
            var second = VilleSignDesign.For(VilleLayout.Create(light));
            Assert.Equal(first.Length, VilleLayout.Create(light).Signs.Count);
            for (var i = 0; i < first.Length; i++)
            {
                Assert.Equal(first[i].ToGpu(), second[i].ToGpu());
            }

            foreach (var design in first)
            {
                Assert.InRange(design.Main.Text.Length, 1, 16);
                Assert.InRange(design.Sub.Text.Length, 0, 16);
                Assert.All(design.Main.Text + design.Sub.Text, c => Assert.True(VilleSignFont.Has(c), $"signe sans tracé : {c}"));
            }
        }
    }

    [Fact]
    public void The_text_stays_on_the_face()
    {
        foreach (var design in VilleSignDesign.For(VilleLayout.Create(light: false)))
        {
            foreach (var (line, slant) in new[] { (design.Main, design.Slant), (design.Sub, 0f) })
            {
                for (var i = 0; i < line.Text.Length; i++)
                {
                    var center = line.CellCenter(i);
                    foreach (var stroke in VilleSignFont.Strokes(VilleSignFont.Code(line.Text[i], line.Vertical)))
                    {
                        foreach (var p in stroke)
                        {
                            var local = (p - new Vector2(0.5f)) * line.Cell;
                            var face = center + new Vector2(local.X + (local.Y * slant), local.Y);
                            Assert.InRange(face.X, 0f, design.FaceSize.X);
                            Assert.InRange(face.Y, 0f, design.FaceSize.Y);
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void The_street_keeps_its_place_warm_white_and_mostly_lit()
    {
        var designs = VilleSignDesign.For(VilleLayout.Create(light: false));
        var lightboxes = designs.Count(d => d.Kind == VilleSignKind.Lightbox) / (double)designs.Length;
        var neon = designs.Count(d => d.Kind == VilleSignKind.Neon) / (double)designs.Length;
        var dark = designs.Count(d => !d.Lit) / (double)designs.Length;
        Assert.InRange(lightboxes, 0.5, 0.8);
        Assert.InRange(neon, 0.2, 0.5);
        Assert.InRange(dark, 0.02, 0.15);

        // Les éteintes ne versent aucune lumière, ni halo.
        Assert.All(designs.Where(d => !d.Lit), d => Assert.Equal(0f, d.LightScale));
        Assert.All(designs.Where(d => d.Lit), d => Assert.InRange(d.LightScale, 0.3f, 1f));
        Assert.Equal(designs.Count(d => d.Lit), VilleSigns.Halos(designs).Length);

        // Aucun texte n'est repris plus de trois fois dans toute la rue.
        var texts = designs.GroupBy(d => d.Main.Text).Max(g => g.Count());
        Assert.True(texts <= 3, $"texte répété {texts} fois");
    }

    [Fact]
    public void Every_sign_says_one_coherent_thing()
    {
        foreach (var light in new[] { false, true })
        {
            var designs = VilleSignDesign.For(VilleLayout.Create(light));
            Assert.True(designs.Count(d => VilleSignDesign.TradeNamed(d.Trade).French) <= 2, "trop d'enseignes françaises");
            foreach (var design in designs)
            {
                // Le texte est le nom du commerce, dans une seule écriture, avec au plus le nom du patron.
                var trade = VilleSignDesign.TradeNamed(design.Trade);
                var text = new string([.. design.Main.Text.Where(c => c is not (' ' or '☕' or '◒' or '★'))]);
                var latin = text == trade.Latin.Replace(" ", string.Empty, StringComparison.Ordinal) || text == trade.Upright;
                var japanese = trade.Kana.Length > 0 && text.Contains(trade.Kana, StringComparison.Ordinal)
                    && text.Replace(trade.Kana, string.Empty, StringComparison.Ordinal) is var rest
                    && (rest.Length == 0 || VilleSignDesign.OwnerNames.Contains(rest));
                Assert.True(latin || japanese, $"texte sans rapport avec son commerce : {design.Main.Text} ({design.Trade})");

                // La petite ligne va avec ce commerce, et reste plus petite que le texte.
                Assert.True(design.Sub.Text.Length == 0 || trade.Subs.Contains(design.Sub.Text), $"petite ligne étrangère : {design.Main.Text} / {design.Sub.Text}");
                Assert.True(design.Sub.Text.Length == 0 || design.Sub.Cell <= (0.55f * design.Main.Cell) + 1e-4f, $"petite ligne trop grande : {design.Main.Text} / {design.Sub.Text}");
            }
        }
    }

    [Fact]
    public void The_shader_reads_the_glyph_map_with_the_same_grid_as_the_font()
    {
        var source = ShaderLibrary.Resolve("ville_enseignes_texte.hlsli", 0);
        Assert.Contains($"GlyphGrid = float2({VilleSignFont.Columns}.0, {VilleSignFont.Rows}.0)", source, StringComparison.Ordinal);
        Assert.Contains($"GlyphFine = {VilleSignFont.FineRange.ToString(System.Globalization.CultureInfo.InvariantCulture)}", source, StringComparison.Ordinal);
        Assert.Contains($"GlyphBroad = {VilleSignFont.BroadRange.ToString(System.Globalization.CultureInfo.InvariantCulture)}", source, StringComparison.Ordinal);
    }

    [Fact]
    public void A_packed_text_reads_back_sign_by_sign()
    {
        var words = VilleSignFont.Pack("居酒屋 小川", vertical: false);
        var text = "居酒屋 小川";
        for (var i = 0; i < text.Length; i++)
        {
            Assert.Equal((uint)VilleSignFont.Code(text[i], false), (words[i / 4] >> (8 * (i % 4))) & 255u);
        }

        Assert.Throws<ArgumentException>(() => VilleSignFont.Pack(new string('A', 17), false));
    }

    [Fact]
    public void A_neon_tube_is_never_dimmer_than_the_light_scale_allows()
    {
        foreach (var design in VilleSignDesign.For(VilleLayout.Create(light: false)).Where(d => d.Kind == VilleSignKind.Neon))
        {
            foreach (var (color, power) in new[] { (design.Ink, design.InkPower), (design.Accent, design.AccentPower) })
            {
                var gas = new Vector3(MathF.Pow(color.X, 1.3f), MathF.Pow(color.Y, 1.3f), MathF.Pow(color.Z, 1.3f));
                Assert.True(Vector3.Dot(gas, new Vector3(0.2126f, 0.7152f, 0.0722f)) * power * 0.75f >= 1.4f, $"tube trop faible : {color} × {power}");
            }
        }
    }

    [Fact]
    public void The_geometry_stays_in_the_place_of_the_sign_or_between_it_and_the_wall()
    {
        var layout = VilleLayout.Create(light: false);
        var designs = VilleSignDesign.For(layout);
        var kit = VilleSigns.Build(designs, light: false);
        var boxes = layout.Signs.Select(s => (Min: s.Center - s.HalfExtents(0.3f) - new Vector3(0.05f), Max: s.Center + s.HalfExtents(0.3f) + new Vector3(0.05f))).ToArray();
        var kinds = kit.Pending().Select(p => p.Kind).Distinct().ToArray();
        Assert.NotEmpty(kinds);
        foreach (var kind in kinds)
        {
            for (var level = 0; level < 3; level++)
            {
                foreach (var p in kit.Positions(kind, level))
                {
                    var inside = boxes.Any(b => Vector3.Clamp(p, b.Min, b.Max) == p);

                    // Équerres et gaines : entre la façade et l'enseigne, dans sa hauteur ; une gaine entre de 2 cm au plus dans le mur.
                    var bracket = layout.Signs.Any(s => s.Across
                        && MathF.Abs(p.Z - s.Center.Z) < 0.1f
                        && MathF.Abs(p.Y - s.Center.Y) < s.Size.Y / 2f
                        && MathF.Abs(p.X) <= VilleLayout.FacadeX + 0.02f
                        && MathF.Abs(p.X) >= MathF.Abs(s.Center.X) - 0.1f);
                    Assert.True(inside || bracket, $"sommet hors de toute enseigne : {p}");
                }
            }
        }
    }

    [Fact]
    public void The_material_number_stays_exact_in_a_float()
    {
        var designs = VilleSignDesign.For(VilleLayout.Create(light: false));
        var highest = VilleSigns.Material(VilleSigns.PartIron, VilleSigns.SourceBorder, designs.Length - 1);
        Assert.True(highest < (1 << 24), $"matière trop grande : {highest}");
        Assert.True(VilleSigns.SourceBorder < 64 && VilleSigns.PartIron < 8);
    }

    [Fact]
    public void The_glyph_map_holds_every_glyph_and_reads_zero_on_a_stroke()
    {
        Assert.True(VilleSignFont.GlyphCount <= VilleSignFont.Columns * VilleSignFont.Rows);
        var pixels = VilleSignFont.Bake();
        var width = VilleSignFont.Columns * VilleSignFont.CellPixels;
        Assert.Equal(width * VilleSignFont.Rows * VilleSignFont.CellPixels * 4, pixels.Length);
        for (var code = 1; code < VilleSignFont.GlyphCount; code++)
        {
            var strokes = VilleSignFont.Strokes(code);
            Assert.NotEmpty(strokes);
            var p = strokes[0][0];
            Assert.InRange(p.X, 0.02f, 0.98f);
            Assert.InRange(p.Y, 0.02f, 0.98f);
            var x = (code % VilleSignFont.Columns * VilleSignFont.CellPixels) + (int)(p.X * VilleSignFont.CellPixels);
            var y = (code / VilleSignFont.Columns * VilleSignFont.CellPixels) + (int)((1f - p.Y) * VilleSignFont.CellPixels);
            Assert.True(pixels[((y * width) + x) * 4] < 40, $"signe {code} : distance {pixels[((y * width) + x) * 4]} sur son tracé");
        }
    }
}
