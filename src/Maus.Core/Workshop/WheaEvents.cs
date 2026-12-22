using System.Diagnostics.Eventing.Reader;
using Maus.Core.Modules.M02Repair;
using Maus.Core.Platform;

namespace Maus.Core.Workshop;

/// <summary>Erreurs WHEA depuis un instant donné, celles de la liaison PCI Express comptées à part.</summary>
/// <param name="Processor">Toutes les autres erreurs : processeur, mémoire vive ou composant non nommé.</param>
/// <param name="PciExpress">Liaison avec les cartes et les SSD : une carte, un SSD ou un câble peut être en cause.</param>
public sealed record WheaCount(int Processor, int PciExpress);

/// <summary>Erreurs matérielles signalées par le processeur (WHEA) depuis un instant donné : un signe d'instabilité même sans plantage.</summary>
public static class WheaEvents
{
    /// <summary>Nombre d'erreurs WHEA (corrigées ou non) hors liaison PCI Express ; <c>null</c> si le journal est illisible.</summary>
    public static int? CountSince(IEventLogReader logs, DateTimeOffset since) => ReadSince(logs, since)?.Processor;

    /// <summary>Erreurs WHEA (corrigées ou non) dans le journal Système ; <c>null</c> si le journal est illisible.</summary>
    public static WheaCount? ReadSince(IEventLogReader logs, DateTimeOffset since)
    {
        ArgumentNullException.ThrowIfNull(logs);

        try
        {
            var events = WindowsHealthModule.QueryWhea(logs, since.LocalDateTime, 500);
            var pciExpress = events.Count(ErrorWatch.IsPciExpress);
            return new WheaCount(events.Count - pciExpress, pciExpress);
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException or EventLogException or InvalidOperationException)
        {
            return null;
        }
    }
}
