using System.Numerics;
using Maus.Bench;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Desert;
using Maus.Bench.Scenes.Ville;
using Xunit.Abstractions;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Rayons de la caméra du désert : la voie du shader (ViewRayDirection, rotation de la vue seule, en float) doit suivre le calcul en
/// double au centième de pixel. L'ancienne voie (RayDirection, par InvViewProj avec un plan proche à 5 cm et lointain à 30 km)
/// sautait d'une image à l'autre : c'était le tremblement.
/// </summary>
public class DesertRayTests(ITestOutputHelper output)
{
    [Fact]
    public void The_desert_rays_follow_the_camera_to_a_hundredth_of_a_pixel()
    {
        var (steady, formerJump) = Measure(DesertCamera.At, DesertCamera.NearPlane, DesertCamera.FarPlane);
        var (_, villeJump) = Measure(VilleCamera.At, VilleCamera.NearPlane, VilleCamera.FarPlane);
        output.WriteLine($"désert : voie du shader {steady:F4} px ; ancienne voie, saut au pire {formerJump:F3} px ; ville (ancienne voie) {villeJump:F3} px");
        Assert.True(steady < 0.01, $"rayons à {steady:F4} pixel du calcul en double");
    }

    private static (double Steady, double FormerJump) Measure(Func<double, CameraPose> pose, float near, float far)
    {
        double steady = 0, jump = 0;
        foreach (var start in new[] { 5.0, 30.0, 60.0, 90.0 })
        {
            Vector3[]? previous = null;
            for (var k = 0; k < 60; k++)
            {
                var (now, errors) = Errors(pose(start + (k / 60.0)), near, far);
                steady = Math.Max(steady, now);
                if (previous is not null)
                {
                    for (var i = 0; i < errors.Length; i++)
                    {
                        jump = Math.Max(jump, (errors[i] - previous[i]).Length() / Pixel(pose(start)));
                    }
                }

                previous = errors;
            }
        }

        return (steady, jump);
    }

    private static double Pixel(CameraPose pose) => 2 * Math.Tan(pose.FovYDegrees * Math.PI / 360) / 1440;

    /// <summary>Écart de la voie du shader au calcul en double (pixels), et écart de l'ancienne voie à la voie du shader, par point.</summary>
    private static (double Steady, Vector3[] Former) Errors(CameraPose pose, float near, float far)
    {
        var view = pose.ViewMatrix();
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(pose.FovYDegrees * MathF.PI / 180f, 2560f / 1440f, near, far);
        Matrix4x4.Invert(view * proj, out var inverseViewProj);
        Matrix4x4.Invert(view, out var inverseView);
        Invert(Convert(view), out var exactInverseView);
        var pixel = Pixel(pose);

        double steady = 0;
        var points = new[] { (0f, 0f), (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) };
        var former = new Vector3[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var (x, y) = points[i];
            var local = new Vector3((x + proj.M31) / proj.M11, (y + proj.M32) / proj.M22, -1f);
            var shader = Vector3.Normalize(Vector3.TransformNormal(local, inverseView));
            var exact = ExactDirection(local, exactInverseView);
            steady = Math.Max(steady, Distance(shader, exact) / pixel);
            var farPoint = Vector4.Transform(new Vector4(x, y, 1f, 1f), inverseViewProj);
            var old = Vector3.Normalize((new Vector3(farPoint.X, farPoint.Y, farPoint.Z) / farPoint.W) - pose.Position);
            former[i] = old - shader;
        }

        return (steady, former);
    }

    // Vue en double : la rotation de la matrice float est déjà orthonormée au float près ; on l'inverse en double.
    private static double[,] Convert(Matrix4x4 m) => new double[,]
    {
        { m.M11, m.M12, m.M13 }, { m.M21, m.M22, m.M23 }, { m.M31, m.M32, m.M33 },
    };

    private static void Invert(double[,] m, out double[,] inverse)
    {
        // Rotation : l'inverse est la transposée.
        inverse = new double[3, 3];
        for (var r = 0; r < 3; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                inverse[r, c] = m[c, r];
            }
        }
    }

    private static double[] ExactDirection(Vector3 local, double[,] inverse)
    {
        var d = new double[3];
        for (var c = 0; c < 3; c++)
        {
            d[c] = (local.X * inverse[0, c]) + (local.Y * inverse[1, c]) + (local.Z * inverse[2, c]);
        }

        var n = Math.Sqrt((d[0] * d[0]) + (d[1] * d[1]) + (d[2] * d[2]));
        return [d[0] / n, d[1] / n, d[2] / n];
    }

    private static double Distance(Vector3 v, double[] e) =>
        Math.Sqrt(Math.Pow(v.X - e[0], 2) + Math.Pow(v.Y - e[1], 2) + Math.Pow(v.Z - e[2], 2));
}
