using System.Globalization;
using System.Text.RegularExpressions;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Actions manuelles sur le pilote d'une carte graphique, lancées seulement par l'utilisateur, après confirmation.</summary>
public enum GraphicsDriverAction
{
    /// <summary>Redémarrer le pilote (<c>pnputil /restart-device</c>) : écran noir quelques secondes.</summary>
    Restart,

    /// <summary>Retirer la carte puis la faire redétecter (<c>/remove-device</c> puis <c>/scan-devices</c>).</summary>
    Reinstall,

    /// <summary>Sauvegarder le paquet du pilote (<c>/export-driver</c>) dans le dossier des sauvegardes de MAUS.</summary>
    Backup,

    /// <summary>Sauvegarder puis supprimer le pilote (<c>/export-driver</c> puis <c>/delete-driver /uninstall</c>).</summary>
    Remove,
}

/// <summary>
/// Commandes <c>pnputil</c> (outil de Microsoft livré avec Windows) pour la carte graphique, lancées directement, sans cmd.exe, et
/// leur résultat affiché par MAUS. Syntaxe et versions : Microsoft Learn, « PnPUtil Command Syntax » (<c>/restart-device</c>,
/// <c>/remove-device</c> et <c>/scan-devices</c> depuis Windows 10 2004 ; <c>/export-driver</c>, <c>/delete-driver</c> et
/// <c>/add-driver</c> depuis Windows 10 1607). MAUS ne vise que Windows 11, où toutes sont disponibles.
/// Rien n'est fait en arrière-plan ni automatiquement.
/// </summary>
public static partial class GraphicsDriverActions
{
    /// <summary>Dossier des sauvegardes de pilotes (protégé comme le journal, sous <c>%ProgramData%\MAUS</c>).</summary>
    public static string BackupRoot => Path.Combine(SystemPaths.MausData, "pilotes");

    /// <summary>
    /// Identifiant d'instance acceptable : lettres, chiffres et <c>\ &amp; _ . - # { }</c>
    /// seulement (forme des identifiants PCI et USB). Tout autre caractère (guillemet, %, !, espace…) est refusé.
    /// </summary>
    public static bool IsSafeInstanceId(string? instanceId) =>
        instanceId is { Length: > 0 and < 400 } && SafeInstanceId().IsMatch(instanceId);

    /// <summary>Seuls les paquets ajoutés au magasin (<c>oem#.inf</c>) se sauvegardent et se suppriment ; jamais un pilote de Windows.</summary>
    public static bool CanBackupOrRemove(DriverEntry driver)
    {
        ArgumentNullException.ThrowIfNull(driver);
        return driver.IsThirdPartyPackage;
    }

    /// <summary>Sous-dossier daté pour une sauvegarde, par exemple <c>20260929-101500-oem12</c>.</summary>
    public static string BackupFolder(string infName, DateTimeOffset now) =>
        Path.Combine(BackupRoot, now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Path.GetFileNameWithoutExtension(infName).ToLowerInvariant());

    /// <summary>
    /// Action possible pour ce pilote : non pour un identifiant douteux, un pilote de Windows à sauvegarder ou supprimer, une carte
    /// qui n'est pas une carte graphique, ou un adaptateur virtuel à retirer.
    /// </summary>
    public static bool CanRun(GraphicsDriverAction action, DriverEntry gpu, string backupFolder)
    {
        ArgumentNullException.ThrowIfNull(backupFolder);
        ArgumentNullException.ThrowIfNull(gpu);

        return Enum.IsDefined(action) && gpu.Group == DriverGroup.Graphics && IsSafeInstanceId(gpu.InstanceId) && SafePath(backupFolder)
            && (action is not (GraphicsDriverAction.Backup or GraphicsDriverAction.Remove) || CanBackupOrRemove(gpu))
            && (action != GraphicsDriverAction.Reinstall || CanReinstall(gpu));
    }

    /// <param name="pnputil">Lance pnputil avec ces arguments ; reçoit ses lignes une à une et rend son code de sortie.</param>
    /// <param name="line">Reçoit le texte à afficher.</param>
    /// <returns>Le résultat à afficher ; en cas d'échec, avec le message de pnputil : il se lit seul, hors de la fenêtre de suivi.</returns>
    public static async Task<string> RunAsync(GraphicsDriverAction action, DriverEntry gpu, string backupFolder, Func<IReadOnlyList<string>, Action<string>, Task<int>> pnputil, Action<string> line)
    {
        ArgumentNullException.ThrowIfNull(gpu);
        ArgumentNullException.ThrowIfNull(pnputil);
        ArgumentNullException.ThrowIfNull(line);

        line(Intro(action, gpu));
        var words = new LastWords(line);
        var inf = gpu.InfName?.ToLowerInvariant() ?? string.Empty;
        switch (action)
        {
            case GraphicsDriverAction.Restart:
                return Outcome(await pnputil(["/restart-device", gpu.InstanceId], words.Add).ConfigureAwait(false), T("Pilote redémarré."), T("pnputil demande un redémarrage du PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour terminer."), null,
                    Failed(T("Le redémarrage du pilote a échoué."), words));
            case GraphicsDriverAction.Reinstall:
                int removed;
                int scanned;
                var scanWords = new LastWords(line);
                try
                {
                    removed = await pnputil(["/remove-device", gpu.InstanceId], words.Add).ConfigureAwait(false);
                }
                finally
                {
                    // Dans tous les cas, même après un échec : c'est cette étape qui ramène la carte.
                    scanned = await pnputil(["/scan-devices"], scanWords.Add).ConfigureAwait(false);
                }

                return Outcome(removed,
                    scanned is 0 or 3010 ? Done(action, backupFolder) : Failed(T("La carte a été retirée, mais sa redétection a échoué : redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour la retrouver."), scanWords),
                    T("pnputil demande un redémarrage du PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour terminer."), null,
                    Failed(T("Le retrait de la carte a échoué. MAUS a quand même demandé à Windows de redétecter les périphériques."), words));
            case GraphicsDriverAction.Backup:
                return await pnputil(["/export-driver", inf, backupFolder], words.Add).ConfigureAwait(false) == 0
                    ? Done(action, backupFolder)
                    : Failed(T("Sauvegarde impossible."), words);
            case GraphicsDriverAction.Remove:
                // Suppression seulement si la sauvegarde a réussi.
                if (await pnputil(["/export-driver", inf, backupFolder], words.Add).ConfigureAwait(false) != 0)
                {
                    return Failed(T("Sauvegarde impossible. Le pilote n'a pas été supprimé."), words);
                }

                // Les mots de la sauvegarde, réussie, n'expliqueraient pas l'échec de la suppression.
                words = new LastWords(line);
                return Outcome(await pnputil(["/delete-driver", inf, "/uninstall"], words.Add).ConfigureAwait(false), T("Pilote sauvegardé puis supprimé."), T("Pilote sauvegardé puis supprimé : redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour terminer."), null,
                        Failed(T("La sauvegarde a réussi mais la suppression a échoué. Le pilote est toujours installé."), words))
                    + Environment.NewLine + Done(action, backupFolder);
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    /// <summary>Le dossier d'une sauvegarde est acceptable.</summary>
    public static bool CanRestore(string backupFolder)
    {
        ArgumentNullException.ThrowIfNull(backupFolder);
        return SafePath(backupFolder);
    }

    /// <summary>Réinstallation d'une sauvegarde : tous les .inf du dossier, installés sur les cartes correspondantes.</summary>
    public static async Task<string> RestoreAsync(string backupFolder, Func<IReadOnlyList<string>, Action<string>, Task<int>> pnputil, Action<string> line)
    {
        ArgumentNullException.ThrowIfNull(pnputil);
        ArgumentNullException.ThrowIfNull(line);

        line(T("Réinstallation du pilote sauvegardé par MAUS (pnputil /add-driver). L'écran peut devenir noir quelques secondes."));
        var words = new LastWords(line);
        return Outcome(await pnputil(["/add-driver", Path.Combine(backupFolder, "*.inf"), "/subdirs", "/install"], words.Add).ConfigureAwait(false), T("Pilote réinstallé."), T("Pilote réinstallé : redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour terminer."),
            T("Rien n'a été remplacé : la carte utilise déjà un pilote plus récent ou équivalent, ou aucune carte ne correspond à cette sauvegarde. pnputil n'installe jamais un pilote plus ancien par-dessus un plus récent."),
            Failed(T("La réinstallation a échoué."), words));
    }

    /// <summary>L'échec, puis ce que pnputil a écrit : la fenêtre de suivi peut avoir été fermée avant la fin.</summary>
    private static string Failed(string sentence, LastWords words) =>
        sentence + " " + (words.Text is { Length: > 0 } text ? T("Message de pnputil : « {0} ».", text) : T("{0} n'a écrit aucun message à la fin.", "pnputil"));

    private static string Intro(GraphicsDriverAction action, DriverEntry gpu) => action switch
    {
        GraphicsDriverAction.Restart => T("Redémarrage du pilote de « {0} » (pnputil /restart-device). L'écran peut devenir noir quelques secondes.", gpu.Device),
        GraphicsDriverAction.Reinstall => T("Retrait puis redétection de « {0} » (pnputil /remove-device puis /scan-devices). L'écran peut devenir noir quelques secondes.", gpu.Device),
        GraphicsDriverAction.Backup => T("Sauvegarde du pilote de « {0} » (pnputil /export-driver {1}).", gpu.Device, gpu.InfName ?? "?"),
        GraphicsDriverAction.Remove => T("Sauvegarde puis suppression du pilote de « {0} » (pnputil /export-driver puis /delete-driver {1} /uninstall). L'écran peut devenir noir quelques secondes.", gpu.Device, gpu.InfName ?? "?"),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    private static string Done(GraphicsDriverAction action, string backupFolder) => action switch
    {
        GraphicsDriverAction.Restart or GraphicsDriverAction.Reinstall => T("Terminé. Si Windows demande un redémarrage, redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »)."),
        GraphicsDriverAction.Backup => T("Sauvegarde dans {0}.", backupFolder),
        GraphicsDriverAction.Remove => T("Après une suppression réussie, Windows affiche l'image avec son pilote graphique de base, et Windows Update peut réinstaller un pilote de lui-même. La sauvegarde ({0}) se réinstalle par Atelier > Pilotes > « Réinstaller une sauvegarde », tant qu'aucun pilote plus récent n'a été installé : Windows refuse de remplacer un pilote récent par un plus ancien.", backupFolder),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>
    /// Retirer puis redétecter n'a de sens que pour une carte du bus PCI : un adaptateur virtuel (ROOT, SWD : Parsec,
    /// écran virtuel…) retiré par <c>/remove-device</c> n'est pas recréé par <c>/scan-devices</c>.
    /// </summary>
    public static bool CanReinstall(DriverEntry driver)
    {
        ArgumentNullException.ThrowIfNull(driver);
        return driver.InstanceId.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Message selon le code de sortie de pnputil. Codes documentés (Microsoft Learn, « PnPUtil Return Values ») : 0 réussi, 3010
    /// réussi avec redémarrage nécessaire, 259 aucun périphérique mis à jour (pilote plus récent ou équivalent déjà en place, ou
    /// aucun ne correspond) ; tout le reste, y compris un code négatif, est un échec.
    /// </summary>
    internal static string Outcome(int code, string success, string restart, string? unchanged, string failure) => code switch
    {
        0 => success,
        3010 => restart,
        259 when unchanged is not null => unchanged,
        _ => failure,
    };

    /// <summary>Chemin sans caractère douteux (guillemet, %, !, &amp;, |, &lt;, &gt;, ^) : MAUS construit ce chemin, il n'en a jamais besoin.</summary>
    private static bool SafePath(string path) =>
        path.Length is > 0 and < 250 && path.IndexOfAny(['"', '%', '!', '&', '|', '<', '>', '^', '\r', '\n']) < 0;

    [GeneratedRegex(@"\A[A-Za-z0-9_\\&.\-#{}]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex SafeInstanceId();
}
