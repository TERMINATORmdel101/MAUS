using System.Runtime.InteropServices;

namespace Maus.Core.Engine.Broker;

/// <summary>
/// Confirmation affichée par le moteur administrateur lui-même (0.8.4, rapport de sécurité du 29/10/2026, point 5) pour les
/// actions les plus sensibles : fermer un programme, toucher au pilote graphique, marquer un constat « voulu », remettre une
/// valeur sensible, toucher à un logiciel de sécurité au démarrage. L'interface tourne sans droits : un programme malveillant du même compte pourrait s'y introduire et
/// envoyer des demandes signées. Il ne peut pas, en revanche, cliquer dans une fenêtre d'un processus administrateur :
/// Windows l'en empêche (isolation des privilèges de l'interface, UIPI, Microsoft Learn « Windows Integrity Mechanism Design »).
/// Depuis la 0.8.6, la question s'affiche dans une fenêtre propre au moteur (<c>Maus.App</c>), dont les boutons ne répondent
/// qu'après un délai (<see cref="EngineConfirmationGate"/>) : une frappe ou un clic destiné à une autre fenêtre ne répond pas.
/// </summary>
public interface IEngineConfirmation
{
    /// <summary>Vrai seulement si l'utilisateur répond « Oui » (« Non » est le choix par défaut).</summary>
    bool Confirm(string title, string message);
}

/// <summary>Aucune fenêtre ne peut poser la question (pas d'application WPF dans ce processus) : la réponse est toujours « Non ».</summary>
public sealed class RefusingEngineConfirmation : IEngineConfirmation
{
    public bool Confirm(string title, string message) => false;
}

/// <summary>
/// Ce que la fenêtre de confirmation du moteur accepte à chaque instant, sans la fenêtre elle-même (0.8.6) : les tests le
/// pilotent avec leur propre horloge. Les deux boutons ne répondent qu'après <see cref="ArmingDelay"/> au premier plan, délai
/// compté de nouveau à chaque retour au premier plan. Au clavier, « Oui » demande en plus que la dernière touche date d'au
/// moins <see cref="ArmingDelay"/> : une frappe en cours ne peut pas y répondre. Sans réponse au bout de
/// <see cref="AnswerLimit"/>, ou à la fermeture de la fenêtre, la réponse est « Non ».
/// </summary>
public sealed class EngineConfirmationGate
{
    /// <summary>Temps au premier plan avant que les boutons répondent.</summary>
    public static TimeSpan ArmingDelay { get; } = TimeSpan.FromSeconds(2);

    /// <summary>Au-delà, la question se ferme d'elle-même sur « Non ».</summary>
    public static TimeSpan AnswerLimit { get; } = TimeSpan.FromMinutes(2);

    private readonly Func<TimeSpan> _clock;
    private readonly TimeSpan _shownAt;

    /// <summary>Retour au premier plan ; <c>null</c> tant que la fenêtre n'y est pas.</summary>
    private TimeSpan? _foregroundSince;
    private TimeSpan _lastKeyAt;

    /// <param name="clock">Temps écoulé, toujours croissant (un chronomètre).</param>
    public EngineConfirmationGate(Func<TimeSpan> clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
        _shownAt = clock();
        _lastKeyAt = _shownAt;
    }

    /// <summary><c>true</c> pour « Oui », <c>false</c> pour « Non », <c>null</c> tant que personne n'a répondu.</summary>
    public bool? Answer { get; private set; }

    /// <summary>La fenêtre est au premier plan (son délai est en cours ou passé).</summary>
    public bool IsForeground => _foregroundSince is not null;

    /// <summary>Les boutons répondent : la fenêtre est au premier plan depuis au moins <see cref="ArmingDelay"/>.</summary>
    public bool ButtonsEnabled => Answer is null && _foregroundSince is { } since && _clock() - since >= ArmingDelay;

    /// <summary>Secondes avant que les boutons répondent (0 : ils répondent) ; <c>null</c> : fenêtre au second plan.</summary>
    public int? SecondsBeforeButtons => _foregroundSince is { } since ? SecondsLeft(since) : null;

    /// <summary>Secondes avant que « Oui » réponde au clavier (Espace ou Entrée) ; <c>null</c> : fenêtre au second plan.</summary>
    public int? SecondsBeforeKeyboardYes => SecondsBeforeButtons is { } buttons ? Math.Max(buttons, SecondsLeft(_lastKeyAt)) : null;

    /// <summary>« Oui » accepte Espace ou Entrée : boutons actifs, et aucune touche depuis <see cref="ArmingDelay"/>.</summary>
    public bool AcceptsKeyboardYes => ButtonsEnabled && _clock() - _lastKeyAt >= ArmingDelay;

    /// <summary>La fenêtre revient au premier plan : le délai repart de zéro.</summary>
    public void Activated() => _foregroundSince = _clock();

    /// <summary>La fenêtre passe au second plan : les boutons ne répondent plus.</summary>
    public void Deactivated() => _foregroundSince = null;

    /// <summary>Une touche a été pressée dans la fenêtre : « Oui » au clavier attend de nouveau <see cref="ArmingDelay"/>.</summary>
    public void KeyPressed() => _lastKeyAt = _clock();

    /// <summary>« Oui » choisi (clic, ou touche acceptée par <see cref="AcceptsKeyboardYes"/>).</summary>
    /// <returns>Vrai si la réponse est bien « Oui » ; faux si les boutons ne répondaient pas encore.</returns>
    public bool Yes()
    {
        if (ButtonsEnabled)
        {
            Answer = true;
        }

        return Answer == true;
    }

    /// <summary>« Non », Échap ou fermeture de la fenêtre ; sans effet après une réponse.</summary>
    public void No() => Answer ??= false;

    /// <summary>À appeler régulièrement : passé <see cref="AnswerLimit"/> sans réponse, la réponse devient « Non ».</summary>
    /// <returns>La réponse, s'il y en a une.</returns>
    public bool? Tick()
    {
        if (Answer is null && _clock() - _shownAt >= AnswerLimit)
        {
            Answer = false;
        }

        return Answer;
    }

    private int SecondsLeft(TimeSpan from) =>
        (int)Math.Ceiling(Math.Max(0, (from + ArmingDelay - _clock()).TotalSeconds));
}

/// <summary>
/// Pause des questions du moteur, toutes confondues : après <see cref="MaxRefusals"/> « Non » en <see cref="Period"/> (absence de
/// réponse comprise), plus aucune question pendant <see cref="Period"/>, et ce qu'elles protègent reste refusé. Personne ne finit par
/// répondre « Oui » pour faire cesser une question qui revient. Un « Oui » remet le compte à zéro.
/// </summary>
public sealed class EngineQuestionPause
{
    /// <summary>« Non » qui déclenchent la pause.</summary>
    public const int MaxRefusals = 3;

    private readonly Func<TimeSpan> _clock;
    private readonly List<TimeSpan> _refusals = [];
    private TimeSpan? _since;

    /// <param name="clock">Temps écoulé, toujours croissant (un chronomètre).</param>
    public EngineQuestionPause(Func<TimeSpan> clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    /// <summary>Temps pendant lequel les « Non » se comptent ensemble, et durée de la pause.</summary>
    public static TimeSpan Period { get; } = TimeSpan.FromMinutes(10);

    /// <summary>Aucune question ne se pose : la réponse est « Non » d'avance.</summary>
    public bool IsActive => Remaining is not null;

    /// <summary>Temps qui reste avant la fin de la pause ; <c>null</c> : pas de pause.</summary>
    public TimeSpan? Remaining => _since is { } since && Period - (_clock() - since) is var left && left > TimeSpan.Zero ? left : null;

    /// <summary>Note la réponse à une question qui vient d'être posée.</summary>
    public void Answered(bool yes)
    {
        if (yes)
        {
            _refusals.Clear();
            return;
        }

        var now = _clock();
        _refusals.RemoveAll(at => now - at >= Period);
        _refusals.Add(now);
        if (_refusals.Count >= MaxRefusals)
        {
            _refusals.Clear();
            _since = now;
        }
    }
}

/// <summary>Côté interface : autorise le moteur à passer au premier plan pour afficher sa confirmation.</summary>
public static partial class EngineForeground
{
    /// <summary><c>AllowSetForegroundWindow</c> (Microsoft Learn) : sans effet si l'interface n'est pas elle-même au premier plan.</summary>
    public static void Allow(int processId)
    {
        try
        {
            _ = AllowSetForegroundWindow((uint)processId);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Hors de Windows : rien à faire.
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}

/// <summary>Une fenêtre placée au-dessus de la question du moteur, telle que Windows la décrit (bords en pixels de l'écran).</summary>
/// <param name="Hidden">Cachée, réduite, masquée par Windows (« cloaked ») ou entièrement transparente : elle ne peut rien montrer.</param>
public readonly record struct WindowAbove(int ProcessId, bool Hidden, int Left, int Top, int Right, int Bottom);

/// <summary>
/// Fenêtre posée sur la question du moteur (0.8.8). Un programme sans droits ne peut pas cliquer dans une fenêtre du moteur
/// (UIPI), mais il peut poser par-dessus sa propre fenêtre « toujours au-dessus », qui laisse passer les clics et montre un leurre
/// à l'endroit de « Oui » : le vrai clic de l'utilisateur arriverait alors à « Oui ». Au clic sur « Oui », la fenêtre de la
/// question vérifie donc qu'aucune fenêtre visible d'un autre processus n'est au-dessus d'elle en la chevauchant. Ce n'est pas
/// une protection absolue (seul un bureau séparé, comme celui de l'invite de Windows, le serait), mais un tel leurre ne passe plus
/// sans que l'utilisateur voie la vraie question devant lui.
/// </summary>
public static partial class EngineConfirmationCover
{
    /// <summary>Au plus ce nombre de fenêtres lues au-dessus de la question (l'ordre peut changer pendant la lecture).</summary>
    private const int MaxWindows = 1000;

    private const uint GwHwndPrev = 3;
    private const int GwlExStyle = -20;
    private const long WsExLayered = 0x80000;
    private const uint LwaAlpha = 0x2;
    private const int DwmwaExtendedFrameBounds = 9;
    private const int DwmwaCloaked = 14;
    private const uint SwpNoSize = 0x1;
    private const uint SwpNoMove = 0x2;
    private const uint SwpNoActivate = 0x10;
    private static readonly nint HwndTopmost = -1;

    /// <summary>
    /// Processus de la première fenêtre qui recouvre en partie la question, parmi celles qui sont au-dessus d'elle (de la plus
    /// proche à la plus haute) ; <c>null</c> si aucune. Les fenêtres du processus du moteur et celles qui ne montrent rien ne comptent pas.
    /// </summary>
    public static int? CoveringProcess(IEnumerable<WindowAbove> above, int ownProcessId, WindowAbove question)
    {
        ArgumentNullException.ThrowIfNull(above);

        foreach (var window in above)
        {
            if (window.ProcessId != ownProcessId && !window.Hidden
                && window.Left < question.Right && question.Left < window.Right && window.Top < question.Bottom && question.Top < window.Bottom)
            {
                return window.ProcessId;
            }
        }

        return null;
    }

    /// <summary>
    /// Lit, dans l'ordre d'affichage de Windows, les fenêtres au-dessus de <paramref name="question"/> et rend le processus de la
    /// première qui la recouvre ; <c>null</c> si aucune, ou si Windows ne répond pas (la vérification ne doit jamais rendre la
    /// question impossible à accepter).
    /// </summary>
    public static int? CoveringProcess(nint question)
    {
        try
        {
            if (Read(question) is not { } own)
            {
                return null;
            }

            var above = new List<WindowAbove>();
            var current = question;
            for (var i = 0; i < MaxWindows && (current = GetWindow(current, GwHwndPrev)) != 0; i++)
            {
                if (Read(current) is { } window)
                {
                    above.Add(window);
                }
            }

            return CoveringProcess(above, Environment.ProcessId, own);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Remet la question tout en haut des fenêtres « toujours au-dessus », sans changer le premier plan.</summary>
    public static void BringToTop(nint question)
    {
        try
        {
            _ = SetWindowPos(question, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Hors de Windows : rien à faire.
        }
    }

    /// <summary>
    /// Bords visibles de la fenêtre (sans les bords invisibles de redimensionnement, pour qu'une fenêtre voisine ne compte pas),
    /// et si elle peut montrer quelque chose.
    /// </summary>
    private static WindowAbove? Read(nint window)
    {
        if (GetWindowThreadProcessId(window, out var processId) == 0)
        {
            return null;
        }

        if (DwmGetWindowBounds(window, DwmwaExtendedFrameBounds, out var bounds, Marshal.SizeOf<NativeRect>()) != 0
            && !GetWindowRect(window, out bounds))
        {
            return null;
        }

        var hidden = !IsWindowVisible(window) || IsIconic(window)
            || (DwmGetWindowCloaked(window, DwmwaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
            || (((long)GetWindowLongPtrW(window, GwlExStyle) & WsExLayered) != 0
                && GetLayeredWindowAttributes(window, out _, out var alpha, out var flags) && (flags & LwaAlpha) != 0 && alpha == 0);
        return new WindowAbove((int)processId, hidden, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint command);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out NativeRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowLongPtrW(nint window, int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLayeredWindowAttributes(nint window, out uint colorKey, out byte alpha, out uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static partial int DwmGetWindowBounds(nint window, int attribute, out NativeRect value, int size);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static partial int DwmGetWindowCloaked(nint window, int attribute, out int value, int size);
}
