using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Desert;

/// <summary>Constantes communes du désert (registre b1), même ordre que le cbuffer DesertShared de desert_common.hlsli.</summary>
[StructLayout(LayoutKind.Sequential)]
internal record struct DesertShared(
    Vector4 VeilWindow,
    Vector4 VeilSize,
    Vector4 Module0,
    Vector4 Module1,
    Vector4 Module2,
    Vector4 Module3);

/// <summary>Une partie de la scène : ses ressources, ses shaders. Les passes sont appelées dans l'ordre par <see cref="DesertScene"/>.</summary>
internal interface IDesertModule : IDisposable
{
    /// <summary>Nom court et stable (MAUS_DESERT_SANS=air,grains enlève ces modules, pour en mesurer le coût).</summary>
    string Name { get; }

    void Load(DesertLoad load);
}

/// <summary>Ce qu'un module reçoit au chargement.</summary>
internal sealed class DesertLoad(SceneContext context, DesertTargets targets)
{
    public IGpuDevice Device => context.Device;

    public bool Light => context.Light;

    public DesertTargets Targets { get; } = targets;

    /// <summary>Shader embarqué (Scenes/Desert/Shaders, ou un autre shader du benchmark), avec MAUS_LIGHT en mode léger.</summary>
    public ShaderCode Shader(string file, string entry, string profile) => context.Shaders.Get(file, entry, profile, context.Defines);

    /// <summary>Plein écran dans l'image HDR.</summary>
    public GraphicsPipelineDesc Fullscreen(string name, ShaderCode ps, PixelFormat format = PixelFormat.Rgba16Float, BlendMode blend = BlendMode.Opaque) =>
        PostProcess.Fullscreen(name, Shader("common.hlsli", "FullscreenVS", "vs_5_0"), ps, format, blend);
}

/// <summary>Tout ce qu'un module reçoit pour dessiner une image ; un seul objet, réutilisé.</summary>
internal sealed class DesertFrame(SceneContext context, DesertTargets targets)
{
    public SceneContext Context { get; } = context;

    public ICommandList Commands => Context.Commands;

    public PostProcess Post => Context.Post;

    public DesertTargets Targets { get; } = targets;

    public bool Light => Context.Light;

    public FrameConstants Constants => Context.Frame;

    public DesertShared Shared { get; set; }

    public DesertCpuFrame Cpu { get; set; } = DesertCpuFrame.Empty;

    /// <summary>Vrai à la première image après un saut du temps : les historiques des modules repartent de zéro.</summary>
    public bool Jumped { get; set; }

    public void SetModuleConstants(Vector4 module0 = default, Vector4 module1 = default, Vector4 module2 = default, Vector4 module3 = default) =>
        Commands.SetConstants(1, Shared with { Module0 = module0, Module1 = module1, Module2 = module2, Module3 = module3 });

    /// <summary>Pose les textures communes (t10 à t13) : champs du sol, bruit, voiles du processeur.</summary>
    public void BindCommon()
    {
        var cmd = Commands;
        cmd.SetTexture(10, Targets.FieldsNear);
        cmd.SetTexture(11, Targets.FieldsFar);
        cmd.SetTexture(12, Targets.Noise);
        cmd.SetTexture(13, Targets.Veil);
    }

    /// <summary>Vide les registres t0 à t15 et le tampon écrit.</summary>
    public void ClearBindings()
    {
        var cmd = Commands;
        for (var slot = 0; slot < 16; slot++)
        {
            cmd.SetTexture(slot, null);
        }
    }
}

/// <summary>Cibles et textures de la scène ; l'image HDR, le mouvement et la profondeur restent ceux de <see cref="PostProcess"/>.</summary>
internal sealed class DesertTargets : IDisposable
{
    public DesertTargets(IGpuDevice device, RenderSize size)
    {
        Size = size;
        HalfSize = new RenderSize(Math.Max(1, size.Width / 2), Math.Max(1, size.Height / 2));
        HalfA = device.CreateTexture(TextureDesc.Target(HalfSize.Width, HalfSize.Height, PixelFormat.Rgba16Float, "Désert : demi-image A"));
        HalfB = device.CreateTexture(TextureDesc.Target(HalfSize.Width, HalfSize.Height, PixelFormat.Rgba16Float, "Désert : demi-image B"));
        FieldsNear = DesertTerrain.CreateTexture(device, far: false);
        FieldsFar = DesertTerrain.CreateTexture(device, far: true);
        Noise = device.CreateTexture(TextureDesc.Image(256, 256, PixelFormat.Rgba8Unorm, "Désert : bruit"));

        // La tuile de bruit de la ville, reprise telle quelle (VilleAtmosphere.NoiseTile).
        device.UploadTexture(Noise, 0, Ville.VilleAtmosphere.NoiseTile(), 256 * 4);
        Veil = device.CreateTexture(TextureDesc.Target(DesertCpuFrame.VeilWidth, DesertCpuFrame.VeilLength, PixelFormat.Rg16Float, "Désert : voiles du processeur"));
    }

    public RenderSize Size { get; }

    public RenderSize HalfSize { get; }

    /// <summary>Demi-image libre, pour la passe qui s'en sert : son contenu ne survit pas à la passe.</summary>
    public ITexture HalfA { get; }

    public ITexture HalfB { get; }

    public ITexture FieldsNear { get; }

    public ITexture FieldsFar { get; }

    public ITexture Noise { get; }

    /// <summary>Voiles au sol venus du processeur (part de grains en saltation, part de grains fins en suspension), écrits par <see cref="DesertAir"/>.</summary>
    public ITexture Veil { get; }

    public void Dispose()
    {
        HalfA.Dispose();
        HalfB.Dispose();
        FieldsNear.Dispose();
        FieldsFar.Dispose();
        Noise.Dispose();
        Veil.Dispose();
    }
}
