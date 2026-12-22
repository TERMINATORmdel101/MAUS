using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Maus.Core.Platform;

/// <summary>
/// Détecte une élévation avec un autre compte administrateur : MAUS écrirait alors les réglages HKCU et SPI
/// dans le profil de ce compte, pas dans celui de la personne assise devant l'écran.
/// </summary>
public static partial class SessionUser
{
    private const int UserName = 5;
    private const int DomainName = 7;
    private const int SessionInfo = 24;

    /// <summary>
    /// Place de <c>LogonTime</c> dans <c>WTSINFOW</c> (wtsapi32.h) : huit nombres de 4 octets, trois textes de 32, 17 et 21 caractères
    /// de 2 octets, 4 octets d'alignement, puis trois dates de 8 octets.
    /// </summary>
    private const int LogonTimeOffset = 200;
    private const uint CurrentSession = uint.MaxValue;

    /// <summary>Vrai si le compte du processus diffère de l'utilisateur de la session ; faux si c'est le même ou si c'est illisible.</summary>
    public static bool IsElevatedAsAnotherUser()
    {
        var sessionUser = Query(UserName);
        var sessionDomain = Query(DomainName);
        if (string.IsNullOrEmpty(sessionUser))
        {
            return false;
        }

        return !string.Equals(sessionUser, Environment.UserName, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(sessionDomain) && !string.Equals(sessionDomain, Environment.UserDomainName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>SID de la personne assise devant l'écran ; à défaut, celui du compte du processus.</summary>
    public static string? Sid()
    {
        var sessionUser = Query(UserName);
        if (!string.IsNullOrEmpty(sessionUser))
        {
            try
            {
                var domain = Query(DomainName);
                var account = string.IsNullOrEmpty(domain) ? new NTAccount(sessionUser) : new NTAccount(domain, sessionUser);
                return account.Translate(typeof(SecurityIdentifier)).Value;
            }
            catch (SystemException ex) when (ex is IdentityNotMappedException or not OutOfMemoryException)
            {
                Diagnostics.Breadcrumbs.Add("compte de la session illisible (" + ex.GetType().Name + ")");
            }
        }

        using var self = WindowsIdentity.GetCurrent();
        return self.User?.Value;
    }

    /// <summary>
    /// Ouverture de la session Windows en cours, ou <c>null</c> si elle est illisible. Microsoft Learn, WTSINFOW : « The time that the user
    /// logged on to the session » (https://learn.microsoft.com/windows/win32/api/wtsapi32/ns-wtsapi32-wtsinfow).
    /// </summary>
    public static DateTimeOffset? OpenedAt()
    {
        if (!WTSQuerySessionInformationW(0, CurrentSession, SessionInfo, out var buffer, out var bytes) || buffer == 0)
        {
            return null;
        }

        try
        {
            var time = bytes >= LogonTimeOffset + sizeof(long) ? Marshal.ReadInt64(buffer, LogonTimeOffset) : 0;
            return time > 0 && time <= DateTimeOffset.Now.ToFileTime() ? DateTimeOffset.FromFileTime(time) : null;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    /// <summary>
    /// Dernier démarrage de Windows, calculé depuis l'heure actuelle : il se déplace avec l'horloge du PC, si on la remet à l'heure.
    /// </summary>
    public static DateTimeOffset LastBoot() => DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>
    /// La plus ancienne date possible du dernier redémarrage. Un redémarrage ouvre aussi une nouvelle session, dont l'heure ne bouge plus.
    /// Une session plus ancienne que le démarrage calculé montre que l'horloge a changé, sans dire quand : les deux dates restent possibles,
    /// et qui s'en sert choisit la plus prudente. Heure de session inconnue : le démarrage calculé, seul.
    /// </summary>
    /// <param name="opened">Ce que <see cref="OpenedAt"/> a répondu.</param>
    /// <param name="lastBoot">Ce que <see cref="LastBoot"/> a calculé.</param>
    public static DateTimeOffset LastRestart(DateTimeOffset? opened, DateTimeOffset lastBoot) =>
        opened is { } session && session < lastBoot ? session : lastBoot;

    private static string? Query(int infoClass)
    {
        if (!WTSQuerySessionInformationW(0, CurrentSession, infoClass, out var buffer, out _) || buffer == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformationW(nint server, uint sessionId, int infoClass, out nint buffer, out uint bytes);

    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(nint memory);
}
