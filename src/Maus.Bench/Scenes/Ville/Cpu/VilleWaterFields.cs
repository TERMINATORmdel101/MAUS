using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Passe 1 : envoie à la carte les champs d'eau du dernier résultat du processeur, à chaque image, résultat neuf ou non : le coût pour
/// la carte ne doit pas dépendre de la vitesse du processeur. Les pose en t14 et t15 pour toutes les passes. Tant qu'aucun résultat
/// n'existe, les textures restent à zéro et CpuInfo.z à 0 : ville_water.hlsli passe alors au repli procédural.
/// </summary>
internal sealed class VilleWaterFields : IDisposable
{
    public const int WaterSlot = 14;
    public const int RippleSlot = 15;
    private const int RippleMips = 5;
    private readonly IBuffer _waterBuffer;
    private readonly IBuffer _rippleBuffer;
    private readonly ITexture _water;
    private readonly ITexture _ripples;
    private readonly IPipeline _copy;
    private readonly IPipeline _down;
    private bool _cleared;

    public VilleWaterFields(VilleLoad load)
    {
        var device = load.Device;
        _waterBuffer = device.CreateBuffer(new BufferDesc(VilleWaterSpec.WaterCells * 4L, BufferUsage.Structured, 4, "Ville : grille d'eau, envoi"));
        _rippleBuffer = device.CreateBuffer(new BufferDesc(VilleWaterSpec.RippleCells * 4L, BufferUsage.Structured, 4, "Ville : ondulations, envoi"));
        _water = device.CreateTexture(TextureDesc.Target(VilleWaterSpec.WaterWidth, VilleWaterSpec.WaterLength, PixelFormat.Rg16Float, "Ville : grille d'eau"));
        _ripples = device.CreateTexture(TextureDesc.Target(VilleWaterSpec.RippleSize, VilleWaterSpec.RippleSize, PixelFormat.Rg16Float, "Ville : ondulations", RippleMips));
        var vs = load.Shader("common.hlsli", "FullscreenVS", "vs_5_0");
        _copy = device.CreatePipeline(PostProcess.Fullscreen("Ville : recopie des champs d'eau", vs, load.Shader("ville_water.hlsl", "CopyPS", "ps_5_0"), PixelFormat.Rg16Float, BlendMode.Opaque));
        _down = device.CreatePipeline(PostProcess.Fullscreen("Ville : réduction des ondulations", vs, load.Shader("ville_water.hlsl", "DownPS", "ps_5_0"), PixelFormat.Rg16Float, BlendMode.Opaque));
    }

    public void Update(VilleFrame frame)
    {
        var cmd = frame.Commands;
        Unbind(cmd);
        if (!_cleared)
        {
            cmd.Clear(_water, ColorF.Transparent);
            for (var mip = 0; mip < RippleMips; mip++)
            {
                cmd.Clear(_ripples, ColorF.Transparent, mip);
            }

            _cleared = true;
        }

        var cpu = frame.Cpu;
        if (!cpu.HasFields)
        {
            return;
        }

        cmd.UpdateBuffer<VilleField2>(_waterBuffer, cpu.Water);
        cmd.UpdateBuffer<VilleField2>(_rippleBuffer, cpu.Ripples);
        cmd.SetPipeline(_copy);
        Copy(frame, _water, _waterBuffer, new Vector4(VilleWaterSpec.WaterWidth, VilleWaterSpec.WaterUnit, VilleWaterSpec.FlowUnit, 0f));
        Copy(frame, _ripples, _rippleBuffer, new Vector4(VilleWaterSpec.RippleSize, VilleWaterSpec.SlopeUnit, VilleWaterSpec.SlopeUnit, 0f));
        cmd.SetBuffer(0, null);

        cmd.SetPipeline(_down);
        frame.SetModuleConstants();
        for (var mip = 1; mip < RippleMips; mip++)
        {
            cmd.SetRenderTarget(_ripples, null, mip);
            cmd.SetTexture(1, _ripples, mip - 1);
            cmd.Draw(3);
        }

        cmd.SetTexture(1, null);
    }

    /// <summary>Pose les deux champs : la route le refait après avoir vidé les registres des modules.</summary>
    public void Bind(ICommandList cmd)
    {
        cmd.SetTexture(WaterSlot, _water);
        cmd.SetTexture(RippleSlot, _ripples);
    }

    public static void Unbind(ICommandList cmd)
    {
        cmd.SetTexture(WaterSlot, null);
        cmd.SetTexture(RippleSlot, null);
    }

    public void Dispose()
    {
        _waterBuffer.Dispose();
        _rippleBuffer.Dispose();
        _water.Dispose();
        _ripples.Dispose();
        _copy.Dispose();
        _down.Dispose();
    }

    private static void Copy(VilleFrame frame, ITexture target, IBuffer source, Vector4 constants)
    {
        var cmd = frame.Commands;
        cmd.SetRenderTarget(target);
        cmd.SetBuffer(0, source);
        frame.SetModuleConstants(constants);
        cmd.Draw(3);
    }
}
