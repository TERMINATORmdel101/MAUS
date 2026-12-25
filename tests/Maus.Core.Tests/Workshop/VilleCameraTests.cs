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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_camera_never_brushes_a_wall_a_post_or_a_sign(bool light)
    {
        var layout = VilleLayout.Create(light);
        var path = new List<Vector3>();
        for (var time = 0.0; time <= 96.0; time += 0.1)
        {
            var p = VilleCamera.At(time).Position;
            path.Add(p);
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

        // Le mobilier, poteaux des panneaux compris : à moins d'un demi-mètre, un poteau flou boucherait une partie de l'image.
        foreach (var (a, b, c) in Furniture(VilleProps.Build(layout, light).Shape(), path))
        {
            var (low, high) = (Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)));
            for (var i = 0; i < path.Count; i++)
            {
                if (Vector3.Distance(path[i], Vector3.Clamp(path[i], low, high)) < 0.5f)
                {
                    var distance = Distance(path[i], a, b, c);
                    Assert.True(distance > 0.5f, $"caméra à {distance * 100f:0} cm du mobilier à t = {i * 0.1:0.0}, vers {a}");
                }
            }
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

    /// <summary>Les faces, vues de près, des pièces qui passent à moins d'un demi-mètre du trajet.</summary>
    private static IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> Furniture(VilleKitShape shape, List<Vector3> path)
    {
        foreach (var piece in shape.Pieces)
        {
            var (first, count) = shape.Meshes[shape.Kinds[piece.Kind].Near];
            var corners = shape.Indices.AsSpan(first, count).ToArray().Select(v => World(piece.Instance, (int)v * 9)).ToArray();
            var (low, high) = (corners.Aggregate(Vector3.Min), corners.Aggregate(Vector3.Max));
            if (path.Exists(eye => Vector3.Distance(eye, Vector3.Clamp(eye, low, high)) < 0.5f))
            {
                for (var i = 0; i < corners.Length; i += 3)
                {
                    yield return (corners[i], corners[i + 1], corners[i + 2]);
                }
            }
        }

        Vector3 World(in VilleInstance i, int v)
        {
            var p = (shape.Vertices[v] * i.AxisX) + (shape.Vertices[v + 1] * i.AxisY) + (shape.Vertices[v + 2] * i.AxisZ);
            return new Vector3(p.X + i.AxisX.W, p.Y + i.AxisY.W, p.Z + i.AxisZ.W);
        }
    }

    /// <summary>Distance d'un point à une face : à son plan s'il est en face d'elle, sinon au plus proche de ses côtés.</summary>
    private static float Distance(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = Vector3.Cross(b - a, c - a);
        var sides = new[] { (From: a, To: b), (From: b, To: c), (From: c, To: a) };
        return normal != Vector3.Zero && sides.All(s => Vector3.Dot(Vector3.Cross(s.To - s.From, p - s.From), normal) >= 0f)
            ? MathF.Abs(Vector3.Dot(p - a, Vector3.Normalize(normal)))
            : sides.Min(s => Vector3.Distance(p, Vector3.Lerp(s.From, s.To, Along(p, s.From, s.To))));

        static float Along(Vector3 p, Vector3 from, Vector3 to) =>
            Math.Clamp(Vector3.Dot(p - from, to - from) / MathF.Max((to - from).LengthSquared(), 1e-12f), 0f, 1f);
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
