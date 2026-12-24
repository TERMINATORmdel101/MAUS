using System.Numerics;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Remplit les niveaux flous de l'image dans le sol, juste après la passe 3 : un filtre large, plafonné pour les néons. Appartient à la
/// route. Mode léger seulement : ailleurs, il n'y a pas d'image dans le sol.
/// </summary>
internal sealed class VilleMirrorChain : IDisposable
{
    private readonly IPipeline? _first;
    private readonly IPipeline? _down;

    public VilleMirrorChain(VilleLoad load)
    {
        if (!load.Light)
        {
            return;
        }

        _first = load.Device.CreatePipeline(load.Resolve("Ville : image du sol, première réduction", load.Shader("ville_mirror.hlsl", "FirstDownPS", "ps_5_0"), BlendMode.Opaque));
        _down = load.Device.CreatePipeline(load.Resolve("Ville : image du sol, réduction", load.Shader("ville_mirror.hlsl", "DownPS", "ps_5_0"), BlendMode.Opaque));
    }

    public void Build(VilleFrame frame)
    {
        var cmd = frame.Commands;
        var mirror = frame.Targets.Mirror!;
        for (var mip = 1; mip < mirror.Desc.MipLevels; mip++)
        {
            float width = mirror.Desc.MipWidth(mip - 1);
            float height = mirror.Desc.MipHeight(mip - 1);
            cmd.SetRenderTarget(mirror, null, mip);
            cmd.SetPipeline(mip == 1 ? _first! : _down!);
            cmd.SetTexture(0, mirror, mip - 1);
            frame.SetModuleConstants(new Vector4(width, height, 1f / width, 1f / height));
            cmd.Draw(3);
        }

        cmd.SetTexture(0, null);
    }

    public void Dispose()
    {
        _first?.Dispose();
        _down?.Dispose();
    }
}
