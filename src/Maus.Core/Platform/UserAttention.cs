using System.Runtime.InteropServices;

namespace Maus.Core.Platform;

/// <summary>Que faire d'une alerte prête à s'afficher.</summary>
public enum AlertMoment
{
    Show,

    /// <summary>La personne joue, regarde un film, présente ou n'est pas là : redemander un peu plus tard.</summary>
    Wait,

    /// <summary>Le moment n'est jamais venu : ne rien afficher.</summary>
    GiveUp,
}

/// <summary>
/// Est-ce le moment de poser une alerte à l'écran ? Windows le dit par <c>SHQueryUserNotificationState</c>, que Microsoft demande d'interroger
/// avant ce genre d'avis ; rien ne prévient de la fin d'un plein écran, il faut donc redemander
/// (https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shqueryusernotificationstate). Valeurs :
/// https://learn.microsoft.com/en-us/windows/win32/api/shellapi/ne-shellapi-query_user_notification_state
/// </summary>
public static partial class UserAttention
{
    /// <summary><c>QUNS_NOT_PRESENT</c> : session verrouillée, écran de veille, ou une autre session est à l'écran.</summary>
    private const int NotPresent = 1;

    /// <summary><c>QUNS_BUSY</c> : un logiciel occupe tout l'écran, ou le mode présentation est actif.</summary>
    private const int Busy = 2;

    /// <summary><c>QUNS_RUNNING_D3D_FULL_SCREEN</c> : un jeu en plein écran exclusif.</summary>
    private const int FullScreenGame = 3;

    /// <summary><c>QUNS_PRESENTATION_MODE</c>.</summary>
    private const int Presentation = 4;

    /// <summary>Choisi par MAUS.</summary>
    public static TimeSpan RetryInterval { get; } = TimeSpan.FromSeconds(30);

    /// <summary>Choisi par MAUS : Windows arrête la tâche de la semaine au bout de 30 minutes (<c>ExecutionTimeLimit</c>), audit compris.</summary>
    public static TimeSpan GiveUpAfter { get; } = TimeSpan.FromMinutes(25);

    /// <param name="state">État donné par Windows ; <c>null</c> s'il n'a pas pu être lu : une erreur de Windows ne fait jamais taire une alerte.</param>
    /// <param name="elapsed">Temps passé depuis le début de la tâche.</param>
    public static AlertMoment Decide(int? state, TimeSpan elapsed) =>
        state is not (NotPresent or Busy or FullScreenGame or Presentation) ? AlertMoment.Show
        : elapsed < GiveUpAfter ? AlertMoment.Wait
        : AlertMoment.GiveUp;

    /// <summary>Attend le bon moment, sans bloquer le fil qui appelle.</summary>
    /// <param name="saidMeanwhile">Vrai si l'alerte a été dite autrement pendant l'attente ; demandé seulement après avoir attendu.</param>
    /// <returns><c>false</c> : le moment n'est pas venu, ou l'alerte a déjà été dite ; elle n'est pas à afficher.</returns>
    public static async Task<bool> WaitForGoodMomentAsync(Func<int?> readState, Func<TimeSpan> elapsed, Func<TimeSpan, Task> wait, Func<bool> saidMeanwhile)
    {
        ArgumentNullException.ThrowIfNull(readState);
        ArgumentNullException.ThrowIfNull(elapsed);
        ArgumentNullException.ThrowIfNull(wait);
        ArgumentNullException.ThrowIfNull(saidMeanwhile);

        while (true)
        {
            var moment = Decide(readState(), elapsed());
            if (moment != AlertMoment.Wait)
            {
                return moment == AlertMoment.Show;
            }

            await wait(RetryInterval);
            if (saidMeanwhile())
            {
                return false;
            }
        }
    }

    /// <summary>L'état donné par Windows, en lecture seule ; <c>null</c> s'il ne répond pas.</summary>
    public static int? ReadState()
    {
        try
        {
            return SHQueryUserNotificationState(out var state) >= 0 ? state : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);
}
