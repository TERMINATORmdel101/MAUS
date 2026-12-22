using Maus.Core.Workshop;

namespace Maus.Core.Tests.Modules.M08Bios;

/// <summary>Mode de démarrage simulé : 1 = BIOS hérité, 2 = UEFI, <c>null</c> = illisible.</summary>
internal sealed class FakeStartupMode(int? mode) : IFirmwareTypeSource
{
    public static FakeStartupMode Uefi { get; } = new(2);

    public int? Read() => mode;
}
