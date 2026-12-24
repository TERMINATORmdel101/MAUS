using System.Runtime.CompilerServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Textures communes des matériaux (ville_materials.hlsli), aux registres t2 à t7. Fabriquées une seule fois par chargement de la
/// scène, quel que soit le nombre de modules qui s'en servent : chaque module appelle <see cref="Acquire"/> dans son Load,
/// <see cref="Bind"/> avant de dessiner, et <see cref="Dispose"/> à sa libération. Mémoire vidéo : environ 1 Go, dont 715 Mo pour les photos
/// (<see cref="VilleScans"/>) ; 90 Mo en mode léger.
/// </summary>
internal sealed class VilleMaterialBank : IDisposable
{
    private const int FirstSlot = 2;
    private static readonly ConditionalWeakTable<VilleLayout, VilleMaterialBank> Banks = [];
    private readonly ITexture[] _textures;
    private int _users;

    private VilleMaterialBank(IGpuDevice device, bool light)
    {
        var fine = light ? 1024 : 2048;
        var coarse = light ? 512 : 1024;
        var streetWidth = light ? 512 : 1024;
        var streetLength = light ? 4096 : 16384;
        var (scanColor, scanShape) = VilleScans.Load(device, light);
        _textures =
        [
            Upload(device, VilleMaterialBake.Cracks(fine), fine, fine, "Ville : fissures"),
            Upload(device, VilleMaterialBake.Damage(VilleGroundShape.MapColumns(light), VilleGroundShape.MapRows(light)), VilleGroundShape.MapColumns(light), VilleGroundShape.MapRows(light), "Ville : dégâts du sol"),
            Upload(device, VilleMaterialBake.Concrete(coarse), coarse, coarse, "Ville : béton"),
            scanColor,
            scanShape,
            Upload(device, VilleMaterialBake.Street(streetWidth, streetLength), streetWidth, streetLength, "Ville : plan de la rue"),
        ];
    }

    /// <summary>La banque de ce chargement : fabriquée au premier appel, partagée ensuite.</summary>
    public static VilleMaterialBank Acquire(VilleLoad load)
    {
        var bank = Banks.GetValue(load.Layout, _ => new VilleMaterialBank(load.Device, load.Light));
        bank._users++;
        return bank;
    }

    /// <summary>À appeler dans chaque passe qui dessine avec les matériaux : la route vide les registres après chaque passe.</summary>
    public void Bind(ICommandList commands)
    {
        for (var i = 0; i < _textures.Length; i++)
        {
            commands.SetTexture(FirstSlot + i, _textures[i]);
        }
    }

    /// <summary>Le dernier module à partir libère les textures.</summary>
    public void Dispose()
    {
        _users--;
        if (_users == 0)
        {
            foreach (var texture in _textures)
            {
                texture.Dispose();
            }
        }
    }

    private static ITexture Upload(IGpuDevice device, byte[] pixels, int width, int height, string name)
    {
        var levels = ImageAssets.MipChain(pixels, width, height, ImageRole.Data);
        var texture = device.CreateTexture(TextureDesc.Image(width, height, PixelFormat.Rgba8Unorm, name, levels.Count));
        for (var i = 0; i < levels.Count; i++)
        {
            device.UploadTexture(texture, i, levels[i].Pixels, levels[i].Width * 4);
        }

        return texture;
    }
}
