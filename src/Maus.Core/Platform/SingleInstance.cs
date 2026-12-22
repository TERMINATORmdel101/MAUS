using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Maus.Core.Platform;

/// <summary>Ce qu'est devenue la fenêtre du MAUS déjà ouvert.</summary>
public enum ExistingWindow
{
    /// <summary>L'autre MAUS n'a aucune fenêtre (bloqué, ou il démarre ou se termine).</summary>
    None,

    Shown,

    /// <summary>Elle est restée réduite : seule la personne peut la rouvrir, depuis la barre des tâches.</summary>
    StillMinimized,
}

/// <summary>Ramène au premier plan la fenêtre de MAUS déjà ouverte, quand on relance MAUS.</summary>
public static partial class SingleInstance
{
    private const int RestoreCommand = 9;

    /// <summary><c>GW_OWNER</c> (Microsoft Learn, « GetWindow »).</summary>
    private const uint OwnerWindow = 4;

    private const int LongestTitle = 256;

    /// <summary>Existe tant qu'un MAUS sans fenêtre finit ce qu'il avait commencé (voir <see cref="AnnounceFinishing"/>).</summary>
    private const string FinishingSignal = @"Local\MAUS.FinEnCours";

    /// <summary>
    /// MAUS n'a plus de fenêtre mais finit une correction, une annulation, un point de restauration ou la redétection d'une carte
    /// graphique : le MAUS suivant le sait, l'attend et ne propose pas de le fermer. À libérer à la fin ; <c>null</c> si Windows refuse le signal.
    /// </summary>
    public static IDisposable? AnnounceFinishing(string name = FinishingSignal)
    {
        try
        {
            return new EventWaitHandle(false, EventResetMode.ManualReset, name);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // La fermeture ne doit pas dépendre de ce signal.
            return null;
        }
    }

    /// <summary>Un autre MAUS finit ce qu'il avait commencé avant sa fermeture : il ne faut ni le fermer ni le dire bloqué.</summary>
    public static bool IsAnotherFinishing(string name = FinishingSignal)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var signal))
            {
                return false;
            }

            signal.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // Le signal existe, tenu par un MAUS lancé en administrateur.
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Ramène devant la fenêtre de l'autre MAUS, la principale s'il en a plusieurs. Aucune n'est jamais fermée ni réduite. La réponse de
    /// <c>SetForegroundWindow</c> ne compte pas : une fenêtre visible, même pas au premier plan, se retrouve.
    /// </summary>
    public static ExistingWindow BringExistingToFront()
    {
        if (Choose(OpenWindows()) is not { } window)
        {
            return ExistingWindow.None;
        }

        if (IsIconic(window.Handle))
        {
            ShowWindow(window.Handle, RestoreCommand);
        }

        SetForegroundWindow(window.Handle);
        return IsIconic(window.Handle) ? ExistingWindow.StillMinimized : ExistingWindow.Shown;
    }

    /// <summary>Une fenêtre visible, sans propriétaire, d'un autre MAUS.</summary>
    internal readonly record struct OpenWindow(nint Handle, string Title);

    /// <summary>La fenêtre principale ; à défaut la première autre (l'écran d'ouverture, par exemple) ; <c>null</c> s'il n'y en a aucune.</summary>
    internal static OpenWindow? Choose(IReadOnlyList<OpenWindow> windows)
    {
        foreach (var window in windows)
        {
            if (IsMainTitle(window.Title))
            {
                return window;
            }
        }

        return windows.Count > 0 ? windows[0] : null;
    }

    /// <summary>
    /// « MAUS 0.8.8 — … » : seul le titre de la fenêtre principale commence par le nom et le numéro de version, dans toutes les langues. La
    /// surveillance, l'alerte de la semaine et le benchmark ont d'autres titres.
    /// </summary>
    internal static bool IsMainTitle(string title) =>
        title.StartsWith("MAUS ", StringComparison.Ordinal) && title.Length > 5 && char.IsAsciiDigit(title[5]);

    /// <summary>Les fenêtres visibles et sans propriétaire des autres MAUS, celle du dessus d'abord.</summary>
    private static List<OpenWindow> OpenWindows()
    {
        var others = new HashSet<uint>();
        foreach (var process in OtherInterfaces())
        {
            using (process)
            {
                others.Add((uint)process.Id);
            }
        }

        var windows = new List<OpenWindow>();
        if (others.Count == 0)
        {
            return windows;
        }

        _ = EnumWindows(
            (window, _) =>
            {
                if (GetWindowThreadProcessId(window, out var process) != 0 && others.Contains(process) && IsWindowVisible(window) && GetWindow(window, OwnerWindow) == 0)
                {
                    windows.Add(new OpenWindow(window, TitleOf(window)));
                }

                return 1;
            },
            0);
        return windows;
    }

    private static string TitleOf(nint window)
    {
        var title = new char[LongestTitle];
        var length = GetWindowText(window, title, title.Length);
        return new string(title, 0, Math.Clamp(length, 0, title.Length));
    }

    /// <summary>
    /// Ferme les autres MAUS restés sans fenêtre (à la demande de l'utilisateur) et attend leur fin, 10 secondes au plus.
    /// Un MAUS qui a une fenêtre n'est jamais fermé ici, ni l'outil en ligne de commande « maus » (une correction ou une
    /// annulation peut y être en cours, dans une console qui n'appartient pas à son processus).
    /// </summary>
    /// <returns>Le nombre de MAUS fermés.</returns>
    public static int CloseWindowlessOthers()
    {
        if (IsAnotherFinishing())
        {
            return 0;
        }

        var closed = 0;
        foreach (var process in OtherInterfaces())
        {
            using (process)
            {
                // Jamais le MAUS d'une autre session : il n'est pas bloqué, il appartient à quelqu'un d'autre.
                if (MainWindowOf(process) != 0 || process.SessionId != System.Diagnostics.Process.GetCurrentProcess().SessionId)
                {
                    continue;
                }

                try
                {
                    process.Kill();
                    process.WaitForExit(TimeSpan.FromSeconds(10));
                    closed++;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // Déjà terminé, ou refusé : l'utilisateur le fermera depuis le Gestionnaire des tâches.
                }
            }
        }

        return closed;
    }

    /// <summary>
    /// Vrai si le processus <paramref name="id"/> / <paramref name="name"/> est un autre MAUS avec interface. Windows ne
    /// distingue pas les majuscules dans les noms de programmes : chercher « MAUS » renvoie aussi « maus », l'outil en ligne
    /// de commande, que seule une comparaison exacte écarte.
    /// </summary>
    internal static bool IsOtherInterface(int id, string name, int currentId, string currentName) =>
        id != currentId && string.Equals(name, currentName, StringComparison.Ordinal);

    /// <summary>Les autres MAUS avec interface ; à libérer par l'appelant.</summary>
    private static List<Process> OtherInterfaces()
    {
        using var current = Process.GetCurrentProcess();
        var others = new List<Process>();
        foreach (var process in Process.GetProcessesByName(current.ProcessName))
        {
            if (IsOtherInterface(process.Id, process.ProcessName, current.Id, current.ProcessName))
            {
                others.Add(process);
            }
            else
            {
                process.Dispose();
            }
        }

        return others;
    }

    /// <summary>Fenêtre principale du processus, ou 0 s'il n'en a pas (ou s'il vient de se terminer).</summary>
    private static nint MainWindowOf(Process process)
    {
        try
        {
            return process.MainWindowHandle;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    /// <summary>Non nul : continuer.</summary>
    private delegate int WindowFound(nint window, nint parameter);

    [LibraryImport("user32.dll")]
    private static partial int EnumWindows(WindowFound found, nint parameter);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint command);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowText(nint window, [Out] char[] title, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);
}
