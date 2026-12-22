using System.Runtime.InteropServices;

namespace Maus.Core.Platform;

/// <summary>
/// Boutons de la barre de titre d'une fenêtre de MAUS. Valeurs : Microsoft Learn, « Window Styles »
/// (https://learn.microsoft.com/en-us/windows/win32/winmsg/window-styles) et « GetWindowLongW ».
/// </summary>
public static partial class WindowButtons
{
    /// <summary><c>GWL_STYLE</c>.</summary>
    private const int StyleIndex = -16;

    /// <summary><c>WS_MINIMIZEBOX</c>.</summary>
    private const int MinimizeBox = 0x00020000;

    /// <summary>Retire « Réduire » ; agrandir, redimensionner et fermer restent.</summary>
    public static void RemoveMinimize(nint window)
    {
        var style = GetWindowLong(window, StyleIndex);
        if (WithoutMinimize(style) is var kept && kept != style)
        {
            _ = SetWindowLong(window, StyleIndex, kept);
        }
    }

    internal static int WithoutMinimize(int style) => style & ~MinimizeBox;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLong(nint window, int index, int value);
}
