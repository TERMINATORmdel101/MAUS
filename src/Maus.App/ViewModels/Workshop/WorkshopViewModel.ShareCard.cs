using System.IO;
using System.Windows.Input;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Core.Workshop.Benchmark;

namespace Maus.App.ViewModels.Workshop;

/// <summary>
/// « Créer une image à partager » (0.8.8), sur la fiche « Mon PC » et sous le résultat du benchmark : une image du PC et de son
/// dernier score, faite avec ce que MAUS a déjà lu. Aucune opération du moteur, aucun réseau ; l'aperçu s'ouvre avant tout
/// enregistrement.
/// </summary>
public sealed partial class WorkshopViewModel
{
    private ICommand? _createShareCard;

    /// <summary>Dernier score de santé gardé (donné par la fenêtre principale), ou <c>null</c>.</summary>
    public Func<ShareCardHealth?>? HealthForShareCard { get; init; }

    /// <summary>Ouvre l'aperçu de l'image ; remplacé dans les tests, qui n'ouvrent jamais de fenêtre.</summary>
    public Action<ShareCardSource>? ShowShareCard { get; init; }

    public ICommand CreateShareCardCommand => _createShareCard ??= new AsyncCommand(CreateShareCardAsync);

    /// <summary>La lecture de « Mon PC » est finie (ou n'a pas commencé) : l'image peut reprendre la mémoire qu'elle a lue.</summary>
    public bool IsNotReadingInventory => !IsReadingInventory;

    private async Task CreateShareCardAsync()
    {
        var source = await ShareCardSourceAsync();
        if (ShowShareCard is { } show)
        {
            show(source);
            return;
        }

        new Views.ShareCardWindow(source, Appearance.AppearanceManager.IsDark).ShowDialog();
    }

    /// <summary>
    /// Ce que MAUS a sous la main : la fiche « Mon PC » si elle a été lue, Windows (déjà lu par « Mon PC », sinon dans le registre,
    /// sans droits), les passes du benchmark gardées sur le PC et le dernier score de santé gardé.
    /// </summary>
    internal async Task<ShareCardSource> ShareCardSourceAsync()
    {
        var runs = _benchmarkHistory ?? await Task.Run(() => BenchmarkHistoryStore.CreateDefault().Load());
        return new ShareCardSource
        {
            Inventory = _shownInventory?.Inventory,
            Windows = _details?.System.Windows ?? ReadWindows(),
            Benchmarks = runs,
            Health = HealthForShareCard?.Invoke(),
        };
    }

    private static WindowsInfo? ReadWindows()
    {
        try
        {
            return WindowsInfo.Read(new WindowsRegistryReader());
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or IOException or UnauthorizedAccessException or DataSourceUnavailableException)
        {
            return null;
        }
    }
}
