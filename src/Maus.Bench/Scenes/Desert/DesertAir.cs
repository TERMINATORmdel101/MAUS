using System.Numerics;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// L'air : poussière en suspension, mur de sable qui avance, voiles au sol (desert_air.hlsl). Marche de rayons aux trois quarts de la résolution, éclairée
/// par le soleil voilé, avec l'ombre des dunes dans l'air et l'ombre propre des volutes ; historique reprojeté ; pose en pleine résolution
/// avec l'extinction par couleur. Même organisation que la lumière volumique de la ville (VilleAtmosphere : marche, historique, pose).
/// Envoie aussi à la carte les voiles calculés par le processeur, à chaque image, résultat neuf ou non.
/// </summary>
internal sealed class DesertAir : IDesertModule
{
    /// <summary>Part de l'historique gardée à chaque image (une dizaine d'images fondues).</summary>
    private const float HistoryKeep = 0.9f;

    /// <summary>
    /// Taille de la marche devant celle de l'image : les trois quarts (la moitié en mode léger). Plus fine que la brume de la ville, parce
    /// que les voiles au sol sont des filets de quelques dizaines de centimètres et que le bord des volutes du mur se découpe sur le ciel.
    /// </summary>
    private const float MarchScale = 0.75f;

    private readonly ITexture[] _history = new ITexture[2];
    private ITexture? _march;
    private ITexture? _copy;
    private ITexture? _billows;
    private IBuffer? _veilCells;
    private IPipeline? _copyVeil;
    private IPipeline? _marchPipeline;
    private IPipeline? _settle;
    private IPipeline? _compose;
    private RenderSize _marchSize;
    private Vector4 _steps;
    private Vector4 _light;
    private int _current;
    private bool _historyValid;
    private bool _veilCleared;

    public string Name => "air";

    public void Load(DesertLoad load)
    {
        var device = load.Device;
        var size = load.Targets.Size;
        var scale = load.Light ? 0.5f : MarchScale;
        _marchSize = new RenderSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale)));
        _march = device.CreateTexture(TextureDesc.Target(_marchSize.Width, _marchSize.Height, PixelFormat.Rgba16Float, "Désert : marche dans l'air"));
        for (var i = 0; i < 2; i++)
        {
            _history[i] = device.CreateTexture(TextureDesc.Target(_marchSize.Width, _marchSize.Height, PixelFormat.Rgba16Float, "Désert : air, historique " + i));
        }

        _copy = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, "Désert : image avant l'air"));
        _billows = DesertBillows.CreateTexture(device);
        _veilCells = device.CreateBuffer(new BufferDesc(DesertCpuFrame.VeilCells * 4L, BufferUsage.Structured, 4, "Désert : voiles, envoi"));
        _copyVeil = device.CreatePipeline(load.Fullscreen("Désert : voiles du processeur", load.Shader("desert_air.hlsl", "CopyVeilPS", "ps_5_0"), PixelFormat.Rg16Float));
        _marchPipeline = device.CreatePipeline(load.Fullscreen("Désert : marche dans l'air", load.Shader("desert_air.hlsl", "MarchPS", "ps_5_0")));
        _settle = device.CreatePipeline(load.Fullscreen("Désert : air, historique", load.Shader("desert_air.hlsl", "SettlePS", "ps_5_0")));
        _compose = device.CreatePipeline(load.Fullscreen("Désert : air, pose", load.Shader("desert_air.hlsl", "ComposePS", "ps_5_0")));

        // Pas proches, du mur, des voiles, force des voiles ; pas de l'ombre des dunes, octaves de diffusion, grain lointain, panaches.
        _steps = load.Light ? new Vector4(20f, 24f, 6f, 1f) : new Vector4(44f, 72f, 16f, 1f);
        _light = load.Light ? new Vector4(3f, 1f, 0.5f, 1f) : new Vector4(6f, 3f, 0.5f, 1f);
    }

    /// <summary>Voiles du processeur vers leur texture : avant toute passe qui les lit.</summary>
    public void SendVeils(DesertFrame frame)
    {
        var cmd = frame.Commands;
        if (!_veilCleared)
        {
            cmd.Clear(frame.Targets.Veil, ColorF.Transparent);
            _veilCleared = true;
        }

        var cpu = frame.Cpu;
        if (!cpu.HasFields)
        {
            return;
        }

        cmd.UpdateBuffer<uint>(_veilCells!, cpu.Veil);
        cmd.SetRenderTarget(frame.Targets.Veil);
        cmd.SetScissor(0, 0, DesertCpuFrame.VeilWidth, DesertCpuFrame.VeilLength);
        cmd.SetPipeline(_copyVeil!);
        frame.SetModuleConstants();
        cmd.SetBuffer(0, _veilCells);
        cmd.Draw(3);
        cmd.SetBuffer(0, null);
    }

    public void Draw(DesertFrame frame)
    {
        var cmd = frame.Commands;
        var post = frame.Post;
        if (frame.Jumped)
        {
            _historyValid = false;
        }

        var size = new Vector4(_marchSize.Width, _marchSize.Height, 0f, 0f);
        var keep = _historyValid ? HistoryKeep : 0f;

        // Marche, aux trois quarts de la résolution, en bandes.
        cmd.SetRenderTarget(_march!);
        cmd.SetScissor(0, 0, _marchSize.Width, _marchSize.Height);
        cmd.SetPipeline(_marchPipeline!);
        frame.SetModuleConstants(_steps, _light, new Vector4(0f, 0f, keep, 0f), size);
        frame.BindCommon();
        cmd.SetTexture(8, post.Depth);
        cmd.SetTexture(14, _billows);
        const int Bands = 4;
        for (var i = 0; i < Bands; i++)
        {
            cmd.SetScissor(0, _marchSize.Height * i / Bands, _marchSize.Width, _marchSize.Height * (i + 1) / Bands);
            cmd.Draw(3);
            cmd.Flush();
        }

        // Historique.
        var previous = _history[_current];
        _current ^= 1;
        var settled = _history[_current];
        cmd.SetRenderTarget(settled);
        cmd.SetScissor(0, 0, _marchSize.Width, _marchSize.Height);
        cmd.SetPipeline(_settle!);
        cmd.SetTexture(3, _march);
        cmd.SetTexture(4, previous);
        cmd.Draw(3);
        _historyValid = true;

        // Pose sur l'image entière : copie de l'image, puis image vue à travers la poussière.
        cmd.SetTexture(3, null);
        cmd.SetTexture(4, null);
        cmd.SetTexture(14, null);
        cmd.CopyTexture(_copy!, post.HdrColor);
        cmd.SetRenderTarget(post.HdrColor);
        cmd.SetScissor(0, 0, frame.Targets.Size.Width, frame.Targets.Size.Height);
        cmd.SetPipeline(_compose!);
        cmd.SetTexture(4, settled);
        cmd.SetTexture(5, _copy);
        cmd.SetTexture(8, post.Depth);
        cmd.Draw(3);
        frame.ClearBindings();
        cmd.Flush();
    }

    public void Dispose()
    {
        foreach (var texture in _history)
        {
            texture?.Dispose();
        }

        _march?.Dispose();
        _copy?.Dispose();
        _billows?.Dispose();
        _veilCells?.Dispose();
        _copyVeil?.Dispose();
        _marchPipeline?.Dispose();
        _settle?.Dispose();
        _compose?.Dispose();
    }
}
