using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes;
using Maus.Bench.Scenes.Ville;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// L'objectif de la ville devant un objet proche et flou : son bord fond dans le décor des deux côtés du contour, comme la moyenne d'un disque,
/// et le suit sans trembler. Sans objet proche, l'image est celle de la chaîne commune, que le désert garde.
/// </summary>
[Collection(WarpAlone.Name)]
public class VilleObjectifTests
{
    private const int Width = 256;
    private const int Height = 96;

    // L'objectif de la ville vers la 57e seconde, à 1440 lignes : focale en pixels, mise au point, flou à l'infini en pixels de la demi-image.
    private const float Focal = 2431f;
    private const float Focus = 11.6f;
    private const float AtInfinity = 1.28f;
    private const float Near = 0.08f;
    private const float Far = 1500f;

    // Un poteau clair à 1,6 m, devant un mur sombre au point.
    private const float PostAt = 1.6f;
    private const float PostWidth = 70f;
    private const float PostLight = 0.8f;
    private const float WallLight = 0.1f;

    // La lumière sur 16 bits : le rouge, puis ce qui reste dans le vert.
    private const string Show = """
        Texture2D<float4> Shown : register(t0);

        float4 CheckPS(FullscreenOut input) : SV_Target
        {
            float v = saturate(Shown.Load(int3(input.Position.xy, 0)).r) * 255.0;
            return float4(floor(v) / 255.0, frac(v), 0.0, 1.0);
        }
        """;

    [WarpTheory]
    [InlineData(GpuApi.Direct3D11, false, 0f)]
    [InlineData(GpuApi.Direct3D11, false, 14f)]
    [InlineData(GpuApi.Direct3D11, true, 7f)]
    [InlineData(GpuApi.Direct3D12, false, 14f)]
    public void A_near_blurred_post_melts_into_the_street_on_both_sides_of_its_outline(GpuApi api, bool light, float smear)
    {
        // Le poteau avance, chaque fois avec un autre décalage de l'anticrénelage : la profondeur le porte, l'image non.
        foreach (var (left, jitter) in new[] { (90f, Vector2.Zero), (93.35f, new Vector2(0.45f, -0.4f)), (97.7f, new Vector2(-0.45f, 0.3f)) })
        {
            var image = new float[Width * Height];
            var depth = new float[Width * Height];
            for (var i = 0; i < image.Length; i++)
            {
                var from = (i % Width) - left;
                var covered = Math.Clamp(from + 1f, 0f, 1f) - Math.Clamp(from + 1f - PostWidth, 0f, 1f);
                image[i] = WallLight + ((PostLight - WallLight) * covered);
                depth[i] = Depth(from + 0.5f - jitter.X is >= 0f and < PostWidth ? PostAt : Focus);
            }

            var pixels = Draw(api, light, smear, jitter, image, depth, common: false);
            var blur = AtInfinity * (Focus - PostAt) / PostAt * (light ? 1f : 2f);
            for (var x = 24; x < Width - 24; x++)
            {
                // Vrai flou : la part que le poteau couvre du disque, lui-même déplacé pendant la pose.
                var truth = 0f;
                for (var step = 0; step < 32; step++)
                {
                    var from = x + 0.5f + (smear * (((step + 0.5f) / 32f) - 0.5f)) - left;
                    truth += (Side(from / blur) - Side((from - PostWidth) / blur)) / 32f;
                }

                var expected = WallLight + ((PostLight - WallLight) * truth);
                var mean = 0f;
                for (var y = 32; y < 64; y++)
                {
                    var value = pixels[(y * Width) + x];
                    mean += value / 32f;
                    Assert.True(MathF.Abs(value - expected) < 0.04f, $"poteau à {left}, pixel ({x}, {y}) : {value:F3} au lieu de {expected:F3}");
                }

                Assert.True(MathF.Abs(mean - expected) < 0.02f, $"poteau à {left}, colonne {x} : {mean:F3} au lieu de {expected:F3}");
            }
        }
    }

    [WarpTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_a_near_blurred_object_the_image_is_the_one_of_the_shared_lens(bool light)
    {
        // Des murs de 5 à 200 m, avec des briques et des lampes ; la caméra glisse de côté.
        var image = new float[Width * Height];
        var depth = new float[Width * Height];
        for (var i = 0; i < image.Length; i++)
        {
            var (x, y) = (i % Width, i / Width);
            var joint = (x + (y / 12 % 2 * 9)) % 18 == 0 || y % 12 == 0;
            image[i] = x % 41 < 4 && y % 29 < 3 ? 12f : joint ? 0.03f : 0.25f;
            depth[i] = Depth((5f * MathF.Pow(40f, x / 32 / 7f)) + (y * 0.01f));
        }

        var shared = Draw(GpuApi.Direct3D11, light, 9f, new Vector2(0.3f, -0.2f), image, depth, common: true);
        Assert.Equal(shared, Draw(GpuApi.Direct3D11, light, 9f, new Vector2(0.3f, -0.2f), image, depth, common: false));
    }

    // Part d'un disque de rayon 1 située du côté de l'objet, le centre du disque étant à « at » de son bord droit.
    private static float Side(float at)
    {
        var t = Math.Clamp(at, -1f, 1f);
        return 0.5f + ((MathF.Asin(t) + (t * MathF.Sqrt(1f - (t * t)))) / MathF.PI);
    }

    private static float Depth(float z) => Far * (1f - (Near / z)) / (Far - Near);

    /// <summary>L'image vue à travers l'objectif : par le module de la ville, ou par les passes communes avec le désert.</summary>
    /// <param name="smear">Trajet du poteau pendant la pose, en pixels.</param>
    private static float[] Draw(GpuApi api, bool light, float smear, Vector2 jitter, float[] image, float[] depth, bool common)
    {
        byte[] pixels = [];
        Warp.Run(() =>
        {
            using var device = Warp.Device(api, Width, Height);
            using var targets = new VilleTargets(device, new RenderSize(Width, Height), light);
            var load = new VilleLoad(new SceneContext(device, new ShaderLibrary(), null!) { Light = light }, null!, targets);
            var passes = new List<IPipeline>();
            IPipeline Shared(string entry)
            {
                passes.Add(device.CreatePipeline(load.Resolve("Essai", load.Shader("ville_lens_blur.hlsl", entry, "ps_5_0"), BlendMode.Opaque)));
                return passes[^1];
            }

            using var lens = new VilleLensBlur();
            lens.Load(load);
            var source = ShaderLibrary.Resolve("common.hlsli", 0) + Show;
            var (vs, ps) = (Warp.Compile(source, "FullscreenVS", "vs_5_0"), Warp.Compile(source, "CheckPS", "ps_5_0"));
            using var show = device.CreatePipeline(PostProcess.Fullscreen("Essai", vs, ps, PixelFormat.Rgba8Unorm, BlendMode.Opaque));
            using var scene = device.CreateTexture(TextureDesc.Image(Width, Height, PixelFormat.Rgba16Float, "Image de l'essai"));
            using var far = device.CreateTexture(TextureDesc.Image(Width, Height, PixelFormat.R32Float, "Profondeur de l'essai"));
            using var sharp = device.CreateTexture(TextureDesc.Target(Width, Height, PixelFormat.Rgba16Float, "Image nette"));
            using var target = device.CreateTexture(TextureDesc.Target(Width, Height, PixelFormat.Rgba16Float, "Image finale"));
            using var smoothed = device.CreateTexture(TextureDesc.Target(Width / 2, Height / 2, PixelFormat.Rgba16Float, "Flou adouci"));
            var colors = image.SelectMany(v => new[] { (Half)v, (Half)v, (Half)v, Half.One }).ToArray();
            var constants = Constants(light, smear);

            device.BeginFrame();
            var cmd = device.Commands;
            device.UploadTexture(scene, 0, MemoryMarshal.AsBytes(colors.AsSpan()), Width * 8);
            device.UploadTexture(far, 0, MemoryMarshal.AsBytes(depth.AsSpan()), Width * 4);
            cmd.SetConstants(0, Frame(jitter));
            cmd.CopyTexture(target, scene);
            if (common)
            {
                void Pass(string entry, ITexture to, ITexture from)
                {
                    cmd.SetRenderTarget(to);
                    cmd.SetPipeline(Shared(entry));
                    cmd.SetTexture(0, from);
                    cmd.Draw(3);
                }

                cmd.CopyTexture(sharp, target);
                cmd.SetConstants(1, constants);
                cmd.SetTexture(8, far);
                Pass("PrefilterPS", targets.HalfA, sharp);
                Pass("GatherPS", targets.HalfB, targets.HalfA);
                cmd.SetTexture(2, targets.HalfA);
                Pass("SmoothPS", smoothed, targets.HalfB);
                cmd.SetTexture(1, smoothed);
                Pass("ComposePS", target, sharp);
            }
            else
            {
                lens.Render(cmd, target, far, targets, constants);
            }

            cmd.SetRenderTarget(device.BackBuffer);
            cmd.SetPipeline(show);
            cmd.SetTexture(0, target);
            cmd.Draw(3);
            pixels = device.ReadTexture(device.BackBuffer);
            device.Present();
            device.WaitIdle();
            passes.ForEach(pass => pass.Dispose());
        });
        var result = new float[Width * Height];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = (pixels[i * 4] + (pixels[(i * 4) + 1] / 255f)) / 255f;
        }

        return result;
    }

    private static VilleLensBlur.LensConstants Constants(bool light, float smear)
    {
        var step = smear * PostAt / Focal;
        var most = light ? 4.5f : 9f;
        return new VilleLensBlur.LensConstants(
            View(-step / 2f) * Projection(default),
            View(step / 2f) * Projection(default),
            new Vector4(Focus, light ? AtInfinity / 2f : AtInfinity, Near, Far),
            new Vector4(most, most * most / (light ? 32f : 64f), 2f / Width, 2f / Height),
            new Vector4(light ? 1.6f : 3.2f, 18f, 1f / 90f, 0f));
    }

    private static FrameConstants Frame(Vector2 jitter)
    {
        var projection = Projection(jitter);
        Assert.True(Matrix4x4.Invert(View(0f) * projection, out var inverse));
        return new FrameConstants
        {
            View = View(0f),
            Proj = projection,
            ViewProj = View(0f) * projection,
            InvViewProj = inverse,
            Resolution = new Vector2(Width, Height),
            InvResolution = new Vector2(1f / Width, 1f / Height),
            Jitter = jitter,
        };
    }

    private static Matrix4x4 View(float x) => Matrix4x4.CreateLookAt(new Vector3(x, 0f, 0f), new Vector3(x, 0f, -10f), Vector3.UnitY);

    // Décalée comme dans FrameBuilder.
    private static Matrix4x4 Projection(Vector2 jitter)
    {
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(2f * MathF.Atan(Height / 2f / Focal), (float)Width / Height, Near, Far);
        projection.M31 -= jitter.X * 2f / Width;
        projection.M32 += jitter.Y * 2f / Height;
        return projection;
    }
}
