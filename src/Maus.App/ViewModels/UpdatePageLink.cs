using System.Windows.Input;
using Maus.Core.Modules.M03Updates;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Bouton « Lire la page de Microsoft » d'une mise à jour : la page s'ouvre dans le navigateur, MAUS ne la lit pas.</summary>
public sealed class UpdatePageLink(UpdatePage page)
{
    public override string ToString() => Label;

    /// <summary>Avec le numéro : pour un constat qui nomme plusieurs mises à jour, et pour un lecteur d'écran.</summary>
    public string Label => T("Lire la page de Microsoft ({0})", page.Number);

    public Uri Address => page.Address;

    public ICommand OpenCommand => new AsyncCommand(() => ShellLauncher.OpenUrl(page.Address));

    /// <summary>Un bouton par mise à jour nommée dans le constat ; aucun pour un constat qui ne parle pas des mises à jour.</summary>
    internal static IReadOnlyList<UpdatePageLink> For(Maus.Core.Finding? finding) => [.. UpdatePages.For(finding).Select(p => new UpdatePageLink(p))];
}
