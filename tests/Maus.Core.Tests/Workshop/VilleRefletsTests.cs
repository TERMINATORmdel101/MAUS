using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Gpu.D3D11;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;
using Vortice.D3DCompiler;

namespace Maus.Core.Tests.Workshop;

/// <summary>Les reflets de la ville : le vrai HLSL du module, exécuté par la carte, hors écran (aucune fenêtre).</summary>
public class VilleRefletsTests
{
    /// <summary>Un cas par colonne de pixels : rouge si le cas échoue. Table des reflets et Fresnel de l'eau (PLAN.md, « Le sol mouillé »).</summary>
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

    [Fact]
    public void The_streak_levels_grow_by_the_same_ratio_as_read_by_the_ground_shader()
    {
        var sigmas = VilleReflections.StreakSigmas;
        Assert.Equal(4, sigmas.Length);
        for (var i = 1; i < sigmas.Length; i++)
        {
            Assert.Equal(sigmas[1] / sigmas[0], sigmas[i] / sigmas[i - 1], 4);
        }
    }

    [Fact]
    public void The_guarded_mirror_camera_puts_the_frame_on_its_window_at_the_same_pixel_density()
    {
        var frame = new RenderSize(2560, 1440);
        var (side, bottom) = VilleReflections.MirrorGuard(frame);
        Assert.True(side > 0 && bottom > side);
        var window = VilleTargets.WindowOf(frame, side, bottom);
        var mirror = new Vector2(frame.Width + (2 * side), frame.Height + bottom);
        var guard = VilleTargets.GuardMatrix(window);

        var view = Matrix4x4.CreateLookAt(new Vector3(3f, -1.6f, 0f), new Vector3(1f, -0.5f, 30f), Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(33f * MathF.PI / 180f, 16f / 9f, 0.1f, 1000f);
        var viewProj = view * proj;
        var guarded = viewProj * guard;
        var random = new Random(7);
        for (var i = 0; i < 64; i++)
        {
            var world = new Vector3((random.NextSingle() * 40f) - 20f, random.NextSingle() * 20f, 5f + (random.NextSingle() * 200f));
            var screen = UV(Vector4.Transform(new Vector4(world, 1f), viewProj));
            var inMirror = UV(Vector4.Transform(new Vector4(world, 1f), guarded));

            // Même point : uv × a + b ; même pixel décalé du bord de gauche, à la même densité ; profondeur inchangée.
            Assert.Equal((screen.X * window.X) + window.Z, inMirror.X, 4);
            Assert.Equal((screen.Y * window.Y) + window.W, inMirror.Y, 4);
            Assert.Equal((screen.X * frame.Width) + side, inMirror.X * mirror.X, 1);
            Assert.Equal(screen.Y * frame.Height, inMirror.Y * mirror.Y, 1);
            var a = Vector4.Transform(new Vector4(world, 1f), viewProj);
            var b = Vector4.Transform(new Vector4(world, 1f), guarded);
            Assert.Equal(a.Z / a.W, b.Z / b.W, 5);
        }

        Assert.Equal(new Vector4(1f, 1f, 0f, 0f), VilleTargets.WindowOf(frame, 0, 0));

        static Vector2 UV(Vector4 clip) => new((clip.X / clip.W * 0.5f) + 0.5f, 0.5f - (clip.Y / clip.W * 0.5f));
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

    [Fact]
    public void Water_fresnel_and_streak_lengths_follow_the_table_of_the_plan()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        const int Size = 16;
        var pixels = Run(TableShader, Size, default);
        for (var x = 0; x < Size; x++)
        {
            Assert.True(pixels[x * 4] == 0 && pixels[(x * 4) + 3] == 255, $"cas {x}");
        }
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(60.0)]
    [InlineData(90.0)]
    public void The_horizon_the_streak_direction_and_the_projection_hold_for_a_real_camera(double time)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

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

        var pixels = Run(CameraShader, Width, constants, Height);
        var wrong = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            wrong += pixels[i] != 0 || pixels[i + 1] != 255 ? 1 : 0;
        }

        Assert.Equal(0, wrong);
    }

    private static byte[] Run(string check, int width, FrameConstants constants, int height = 0)
    {
        height = height == 0 ? width : height;
        var source = ShaderLibrary.Resolve("ville_reflections_common.hlsli", 0) + check;
        var flags = ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor;
        var vs = new ShaderCode("vs", Compiler.Compile(source, "FullscreenVS", "test", "vs_5_0", flags).ToArray());
        var ps = new ShaderCode("ps", Compiler.Compile(source, "CheckPS", "test", "ps_5_0", flags).ToArray());

        using var device = new D3D11GpuDevice(0, width, height);
        using var pipeline = device.CreatePipeline(PostProcess.Fullscreen("Reflets", vs, ps, PixelFormat.Rgba8Unorm, BlendMode.Opaque));
        device.BeginFrame();
        var cmd = device.Commands;
        cmd.SetRenderTarget(device.BackBuffer);
        cmd.SetPipeline(pipeline);
        cmd.SetConstants(0, constants);
        cmd.Draw(3);
        var pixels = device.ReadTexture(device.BackBuffer);
        device.Present();
        device.WaitIdle();
        Assert.Equal(width * height * 4, pixels.Length);
        return pixels;
    }
}
