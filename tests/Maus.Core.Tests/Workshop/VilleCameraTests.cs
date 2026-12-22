using System.Numerics;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>Trajet de la caméra de la ville : jamais centré aux plans qui comptent, jamais contre un mur, sans panoramique brusque.</summary>
public class VilleCameraTests
{
    [Fact]
    public void The_start_and_the_alley_keep_the_vanishing_point_off_center()
    {
        // Le début (t = 0 à 24) et le plan de t = 90 ne sont plus centrés.
        for (var time = 0.0; time <= 24.0; time += 0.5)
        {
            Assert.InRange(Vanishing(time, along: Vector3.UnitZ), 0.3f, 0.6f);
        }

        Assert.InRange(Vanishing(90, along: Vector3.UnitX), 0.15f, 0.5f);
        Assert.InRange(Vanishing(96, along: Vector3.UnitX), 0.15f, 0.5f);
    }

    [Fact]
    public void The_lens_is_never_wide_and_changes_only_slowly()
    {
        for (var time = 0.0; time <= 96.0; time += 0.25)
        {
            var fov = VilleCamera.At(time).FovYDegrees;
            Assert.InRange(fov, 32f, 40f);
            Assert.True(MathF.Abs(VilleCamera.At(time + 0.25).FovYDegrees - fov) < 0.25f, $"changement de focale trop rapide à t = {time}");
        }
    }

    [Fact]
    public void The_camera_never_brushes_a_wall_a_post_or_a_sign()
    {
        var layout = VilleLayout.Create(light: false);
        for (var time = 0.0; time <= 96.0; time += 0.1)
        {
            var p = VilleCamera.At(time).Position;
            // Devant l'ouverture de la ruelle et dedans : à plus d'un mètre de ses deux murs et de leurs coins ; ailleurs, loin des façades.
            var facingAlley = p.Z - VilleAlley.ZMin > 1.0f && VilleAlley.ZMax - p.Z > 1.0f;
            if (facingAlley)
            {
                Assert.True(p.X < VilleAlley.XEnd - 1f, $"caméra contre le fond de la ruelle à t = {time}");
            }
            else
            {
                Assert.True(VilleLayout.FacadeX - MathF.Abs(p.X) > 1.2f, $"caméra contre une façade ou un coin à t = {time}");
            }

            foreach (var lamp in layout.Lamps)
            {
                var flat = new Vector2(p.X - lamp.Foot.X, p.Z - lamp.Foot.Z);
                Assert.True(flat.Length() > 0.7f, $"caméra contre un lampadaire à t = {time}");
            }

            Assert.True(p.Y > 1.4f && p.Y < 1.8f, $"caméra hors de la hauteur d'épaule à t = {time}");
        }
    }

    [Fact]
    public void The_pans_stay_slow()
    {
        // Douze degrés par seconde au plus : au-delà, le flou de pose d'un obturateur à 180 degrés brouille tout le cadre.
        for (var time = 0.0; time < 96.0; time += 0.1)
        {
            var a = Forward(time);
            var b = Forward(time + 0.1);
            var degrees = MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f)) * 180f / MathF.PI;
            Assert.True(degrees / 0.1f < 12f, $"panoramique de {degrees / 0.1f:0.0} degrés par seconde à t = {time}");
        }
    }

    [Fact]
    public void The_focus_and_the_exposure_move_smoothly()
    {
        for (var time = 0.0; time < 96.0; time += 0.1)
        {
            Assert.True(MathF.Abs(VilleCamera.FocusAt(time + 0.1) - VilleCamera.FocusAt(time)) < 0.25f, $"mise au point qui saute à t = {time}");
            Assert.True(MathF.Abs(VilleLook.ExposureAt(time + 0.1) - VilleLook.ExposureAt(time)) < 0.01f, $"exposition qui saute à t = {time}");
        }
    }

    private static Vector3 Forward(double time)
    {
        var pose = VilleCamera.At(time);
        return Vector3.Normalize(pose.Target - pose.Position);
    }

    /// <summary>Écart du point de fuite de la direction donnée au centre de l'image, en part de la demi-largeur.</summary>
    private static float Vanishing(double time, Vector3 along)
    {
        var pose = VilleCamera.At(time);
        var forward = Forward(time);
        var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward));
        var halfWidth = MathF.Tan(pose.FovYDegrees * MathF.PI / 360f) * 16f / 9f;
        return MathF.Abs(Vector3.Dot(along, side) / Vector3.Dot(along, forward)) / halfWidth;
    }
}
