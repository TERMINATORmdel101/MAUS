using System.Runtime.InteropServices;

namespace Maus.Core.Platform;

/// <summary>
/// Protections de Windows que MAUS active sur ses propres processus (demande du porteur du 29/10/2026 : « une sécurité de
/// plus contre les pirates et les virus »), par <c>SetProcessMitigationPolicy</c> (Microsoft Learn, processthreadsapi.h,
/// Windows 8 et plus). Elles ne touchent que le processus de MAUS, jamais le reste du PC, et ne peuvent qu'interdire :
/// <list type="bullet">
/// <item>bibliothèques (DLL) : jamais chargées depuis un partage réseau, ni depuis un fichier marqué « intégrité basse »
/// (écrit par un programme bridé, un navigateur par exemple) ; celles de Windows sont cherchées d'abord dans System32
/// (<c>PROCESS_MITIGATION_IMAGE_LOAD_POLICY</c> : NoRemoteImages, NoLowMandatoryLabelImages, PreferSystem32Images) ;</item>
/// <item>moteur administrateur seulement : anciens points d'injection de DLL coupés (<c>PROCESS_MITIGATION_EXTENSION_POINT_DISABLE_POLICY</c>,
/// « legacy extension point DLLs ») et RedirectionGuard : le moteur ne suit pas une jonction de dossier créée par un compte
/// non administrateur (<c>PROCESS_MITIGATION_REDIRECTION_TRUST_POLICY</c>, EnforceRedirectionTrust), le piège classique
/// pour faire écrire un programme administrateur ailleurs que prévu.</item>
/// </list>
/// Appliquées au démarrage, avant toute demande ; elles ne protègent pas de ce qui a été chargé avant (Microsoft Learn :
/// « mitigation policies should be applied before or during process initialization »). Une protection que Windows refuse
/// n'est plus passée sous silence : le <see cref="HardeningReport"/> la nomme, avec le code d'erreur de Windows, et dit si
/// elle est indispensable au processus qui la demandait (après la 0.8.8). Sans une protection indispensable, le processus
/// moteur ne démarre pas (<see cref="RefusedExitCode"/>, décision du porteur du 20/12/2026) : MAUS reste en mode limité.
/// La même règle vaut pour un MAUS lancé lui-même avec les droits administrateur, fenêtre ou ligne de commande : il le dit
/// et s'arrête (décision du 21/12/2026). Un processus sans droits n'a aucune protection indispensable.
/// </summary>
public static partial class ProcessHardening
{
    /// <summary>
    /// Code de sortie d'un MAUS qui n'a pas travaillé avec les droits administrateur parce qu'une protection indispensable
    /// manquait : processus moteur, fenêtre lancée « en tant qu'administrateur », outil en ligne de commande. Différent de
    /// celui d'une ligne de commande refusée (2) et de l'arrêt par sécurité (10) : la fenêtre sait quoi dire à l'utilisateur.
    /// </summary>
    public const int RefusedExitCode = 11;

    /// <summary>
    /// Ce que MAUS dit quand, lancé avec les droits administrateur, il ne travaille pas parce qu'une protection indispensable
    /// manque. La fenêtre et la ligne de commande ajoutent chacune ce qu'elles font ensuite.
    /// </summary>
    public static string RefusedText =>
        Maus.Core.Localization.Texts.T("Windows n'a pas mis en place une protection dont MAUS a besoin pour travailler avec les droits administrateur.");

    /// <summary>Code d'erreur retenu quand cette version de Windows n'a pas la fonction.</summary>
    internal const int FunctionMissing = -1;

    // Rangs dans l'énumération PROCESS_MITIGATION_POLICY (winnt.h, Microsoft Learn).
    internal const int ExtensionPointDisablePolicy = 6;
    internal const int ImageLoadPolicy = 10;
    internal const int RedirectionTrustPolicy = 16;

    // Bits des structures (winnt.h, Microsoft Learn).
    internal const uint NoRemoteImages = 0x1;
    internal const uint NoLowMandatoryLabelImages = 0x2;
    internal const uint PreferSystem32Images = 0x4;
    internal const uint DisableExtensionPoints = 0x1;
    internal const uint EnforceRedirectionTrust = 0x1;

    /// <summary>Une protection à demander à Windows.</summary>
    /// <param name="Required">
    /// Indispensable à ce processus : avec les droits administrateur, les bibliothèques (« images ») et les liens
    /// (« redirection-guard ») sont les deux pièges classiques pour faire agir un programme administrateur à sa place.
    /// </param>
    internal readonly record struct Protection(int Policy, uint Flags, string Name, bool Required);

    internal static readonly Protection[] InterfaceProtections =
    [
        new(ImageLoadPolicy, NoRemoteImages | NoLowMandatoryLabelImages, "images", Required: false),
    ];

    internal static readonly Protection[] ElevatedWindowProtections =
    [
        new(ImageLoadPolicy, NoRemoteImages | NoLowMandatoryLabelImages | PreferSystem32Images, "images", Required: true),
        new(RedirectionTrustPolicy, EnforceRedirectionTrust, "redirection-guard", Required: true),
    ];

    internal static readonly Protection[] EngineProtections =
    [
        new(ImageLoadPolicy, NoRemoteImages | NoLowMandatoryLabelImages | PreferSystem32Images, "images", Required: true),
        new(ExtensionPointDisablePolicy, DisableExtensionPoints, "extension-points", Required: false),
        new(RedirectionTrustPolicy, EnforceRedirectionTrust, "redirection-guard", Required: true),
    ];

    /// <summary>Fenêtre de MAUS (sans droits) : bibliothèques venues du réseau ou d'intégrité basse refusées.</summary>
    public static HardeningReport HardenInterface() => Apply(InterfaceProtections);

    /// <summary>
    /// Fenêtre de MAUS lancée en administrateur : le moteur tourne alors dans ce processus. Liens refusés et bibliothèques de
    /// System32 d'abord, comme le moteur ; les points d'extension restent permis, une fenêtre en a besoin pour la saisie.
    /// </summary>
    public static HardeningReport HardenElevatedWindow() => Apply(ElevatedWindowProtections);

    /// <summary>
    /// Moteur administrateur (et audit planifié) : toutes les protections ci-dessus. La coupure des anciens points
    /// d'extension est un supplément : ils se règlent dans une partie du registre réservée aux administrateurs.
    /// </summary>
    public static HardeningReport HardenEngine() => Apply(EngineProtections);

    private static HardeningReport Apply(IReadOnlyList<Protection> protections) =>
        OperatingSystem.IsWindows() ? Apply(protections, Set, Read) : new HardeningReport([], []);

    /// <param name="set">Demande la protection : 0 si Windows l'a mise en place, sinon son code d'erreur.</param>
    /// <param name="read">Les bits actifs de cette protection dans ce processus ; <c>null</c> si Windows ne les donne pas.</param>
    internal static HardeningReport Apply(IReadOnlyList<Protection> protections, Func<int, uint, int> set, Func<int, uint?> read)
    {
        var applied = new List<string>();
        var refused = new List<RefusedProtection>();
        foreach (var protection in protections)
        {
            var error = set(protection.Policy, protection.Flags);

            // Windows peut refuser de régler de nouveau une protection déjà en place (réglage du PC) : ce qui compte est qu'elle y soit.
            if (error == 0 || (read(protection.Policy) is { } active && (active & protection.Flags) == protection.Flags))
            {
                applied.Add(protection.Name);
            }
            else
            {
                refused.Add(new RefusedProtection(protection.Name, error, protection.Required));
            }
        }

        return new HardeningReport(applied, refused);
    }

    private static int Set(int policy, uint flags)
    {
        try
        {
            var value = flags;
            if (SetProcessMitigationPolicy(policy, ref value, sizeof(uint)))
            {
                return 0;
            }

            // Un refus sans code reste un refus.
            var error = Marshal.GetLastPInvokeError();
            return error != 0 ? error : FunctionMissing;
        }
        catch (EntryPointNotFoundException)
        {
            return FunctionMissing;
        }
    }

    /// <summary>Les bits actifs d'une protection dans ce processus, lus à Windows ; <c>null</c> s'il ne les donne pas.</summary>
    internal static uint? Read(int policy)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return GetProcessMitigationPolicy(GetCurrentProcess(), policy, out var value, sizeof(uint)) ? value : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessMitigationPolicy(int policy, ref uint buffer, nuint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessMitigationPolicy(nint process, int policy, out uint buffer, nuint length);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();
}

/// <summary>Une protection que Windows n'a pas mise en place.</summary>
/// <param name="Name">Nom court de la protection.</param>
/// <param name="Error">Code d'erreur de Windows, ou <see cref="ProcessHardening.FunctionMissing"/> si la fonction manque.</param>
/// <param name="Required">Indispensable au processus qui la demandait.</param>
public sealed record RefusedProtection(string Name, int Error, bool Required);

/// <summary>Ce que Windows a répondu aux protections demandées : celles en place, et celles refusées.</summary>
public sealed record HardeningReport(IReadOnlyList<string> Applied, IReadOnlyList<RefusedProtection> Refused)
{
    /// <summary>Une protection indispensable manque.</summary>
    public bool RequiredMissing => Refused.Any(refused => refused.Required);

    /// <summary>Pour le journal de diagnostic : les protections en place, puis chaque refus avec son code d'erreur.</summary>
    public string Describe()
    {
        var applied = Applied.Count > 0 ? string.Join(", ", Applied) : "aucune";
        if (Refused.Count == 0)
        {
            return applied;
        }

        var refused = Refused.Select(r =>
            r.Name + " (" + (r.Required ? "indispensable, " : string.Empty)
            + (r.Error == ProcessHardening.FunctionMissing ? "fonction absente" : "erreur " + r.Error.ToString(System.Globalization.CultureInfo.InvariantCulture)) + ")");
        return applied + " ; refusées : " + string.Join(", ", refused);
    }
}
