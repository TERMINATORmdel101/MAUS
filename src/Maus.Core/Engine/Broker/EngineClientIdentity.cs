using System.Runtime.InteropServices;
using Maus.Core.Platform;
using Microsoft.Win32.SafeHandles;

namespace Maus.Core.Engine.Broker;

/// <summary>Ce que le moteur sait du processus qu'on lui a désigné comme interface.</summary>
public enum ClientIdentity
{
    /// <summary>Le programme dont le moteur fait partie : le même fichier MAUS.exe.</summary>
    SameProgram,

    /// <summary>Un autre programme.</summary>
    OtherProgram,

    /// <summary>Processus absent, ou que Windows ne laisse pas lire.</summary>
    Unreadable,
}

/// <summary>
/// Résultat de <see cref="EngineClientIdentity.Check"/>. Tant qu'il n'est pas libéré, Windows ne donne pas le numéro de ce
/// processus à un autre : l'interface vérifiée reste celle que les connexions désignent.
/// </summary>
public sealed class ClientCheck(ClientIdentity identity, SafeHandle? process = null) : IDisposable
{
    public ClientIdentity Identity { get; } = identity;

    public void Dispose() => process?.Dispose();
}

/// <summary>
/// Le moteur ne sert que le programme dont il fait partie (après la 0.8.8). Le numéro de processus et l'empreinte de clé
/// arrivent sur sa ligne de commande : ils disent quel processus servir, pas ce qu'il est. Avant d'ouvrir son canal, le
/// moteur lit donc, par Windows, le fichier dont ce processus est l'image, et le compare au sien
/// (<c>QueryFullProcessImageNameW</c>, Microsoft Learn ; puis le chemin réel des deux, pour un même fichier atteint par deux
/// écritures du chemin). Autre programme, ou processus illisible : aucun canal n'est ouvert, le moteur s'arrête.
/// </summary>
/// <remarks>
/// Ce contrôle ne dit rien du code qui tourne dans ce processus : il s'ajoute au canal réservé, à la clé et aux numéros de
/// séquence, il ne les remplace pas.
/// </remarks>
public static partial class EngineClientIdentity
{
    private const uint QueryLimitedInformation = 0x1000;
    private const int AccessDenied = 5;
    private const int MaxPath = 32768;

    public static ClientCheck Check(int processId)
    {
        if (!OperatingSystem.IsWindows() || processId <= 0 || Open(processId) is not { } client)
        {
            return new ClientCheck(ClientIdentity.Unreadable);
        }

        using var self = System.Diagnostics.Process.GetCurrentProcess();
        if (ImagePath(client) is not { } theirs || ImagePath(self.SafeHandle) is not { } ours)
        {
            client.Dispose();
            return new ClientCheck(ClientIdentity.Unreadable);
        }

        if (IsSameFile(theirs, ours))
        {
            return new ClientCheck(ClientIdentity.SameProgram, client);
        }

        client.Dispose();
        return new ClientCheck(ClientIdentity.OtherProgram);
    }

    /// <summary>Même écriture du chemin, ou même fichier une fois les deux chemins résolus (nom court, lecteur substitué, lien).</summary>
    internal static bool IsSameFile(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase)
        || (FinalPath.Of(first) is { } a && FinalPath.Of(second) is { } b && string.Equals(a, b, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Ouvre le processus pour lire son image, rien de plus. Refus de Windows : l'interface est celle d'un autre compte
    /// (autorisation validée avec le mot de passe d'un administrateur), ou le processus s'est fermé à la lecture. Le moteur
    /// administrateur réessaie alors avec le privilège de débogage, activé le temps de cette ouverture seulement ; sans
    /// droits administrateur rien n'est activé, et le processus reste illisible.
    /// </summary>
    private static SafeProcessHandle? Open(int processId)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, (uint)processId);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        if (error != AccessDenied)
        {
            return null;
        }

        using var debug = TokenPrivileges.Enable(TokenPrivileges.Debug);
        if (debug.Enabled.Count == 0)
        {
            return null;
        }

        handle = OpenProcess(QueryLimitedInformation, false, (uint)processId);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        handle.Dispose();
        return null;
    }

    private static string? ImagePath(SafeProcessHandle process)
    {
        var buffer = new char[MaxPath];
        var length = (uint)buffer.Length;
        return QueryFullProcessImageNameW(process, 0, buffer, ref length) && length > 0 && length < buffer.Length
            ? new string(buffer, 0, (int)length)
            : null;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, [Out] char[] name, ref uint size);
}
