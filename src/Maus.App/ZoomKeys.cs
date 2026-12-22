using System.Windows.Input;

namespace Maus.App;

/// <summary>
/// Les touches qui changent la taille de l'affichage de la fenêtre principale, comme dans un navigateur : Ctrl avec « + » ou « - ».
/// Fonction pure, pour être essayée sans fenêtre.
/// </summary>
internal static class ZoomKeys
{
    /// <summary>Un cran de taille : celui de Ctrl + molette.</summary>
    internal const double Step = 0.05;

    /// <summary>
    /// Le cran que la touche demande : plus grand, plus petit, ou 0 quand elle ne règle pas la taille. Ctrl seul, ou avec Maj (sur
    /// beaucoup de claviers « + » demande Maj). Sur un clavier français, le « - » de la rangée du haut est la touche 6 (Ctrl + 6 ouvre
    /// le Benchmark) : <see cref="Key.D6"/> ne règle jamais la taille ; Ctrl avec le « - » du pavé numérique la règle.
    /// </summary>
    internal static double StepFor(Key key, ModifierKeys modifiers)
    {
        if (modifiers is not (ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)))
        {
            return 0;
        }

        return key switch
        {
            Key.OemPlus or Key.Add => Step,
            Key.OemMinus or Key.Subtract => -Step,
            _ => 0,
        };
    }
}
