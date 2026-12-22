using Maus.Core.Fixes;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Platform;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M01Audit;

/// <summary>Catégorie « Persistance » : IFEO, Winlogon, AppInit_DLLs, programmes non signés au démarrage.</summary>
public sealed partial class RiskyChangesAuditModule
{
    private static string PersistenceCategory => T("Persistance");
    private const string WinlogonKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";

    private static readonly string[] IfeoKeys =
    [
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Image File Execution Options",
    ];

    private static readonly string[] AppInitKeys =
    [
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Windows",
    ];

    /// <summary>Clés de démarrage, sous-clé <c>StartupApproved</c> qui dit si l'entrée est désactivée (comme le Module 12 ; RunOnce n'en a pas) et nom affiché.</summary>
    private static (RegistryHive Hive, string Path, string? ApprovedKey, string Label)[] RunKeys =>
    [
        (Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run", T("registre de la machine (Run)")),
        (Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", null, T("exécution unique de la machine (RunOnce)")),
        (Hklm, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", T("registre de la machine, programmes 32 bits (WOW6432Node\\Run)")),
        (Hklm, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", null, T("exécution unique de la machine, programmes 32 bits (WOW6432Node\\RunOnce)")),
        (Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", T("registre de l'utilisateur (Run)")),
        (Hkcu, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", null, T("exécution unique de l'utilisateur (RunOnce)")),
    ];

    /// <summary>Dossiers Démarrage : seuls les programmes que Windows lance directement et les fichiers de commandes sont vérifiés, pas un document posé là.</summary>
    private static readonly string[] StartupFolderPrograms = [".exe", ".com", ".scr", ".bat", ".cmd"];

    private static Check IfeoCheck => new("M01.ifeo-debugger", T("Programmes détournés par un « débogueur » (IFEO)"), PersistenceCategory, Severity.High, Fixable: true);

    private static Check WinlogonCheck => new("M01.winlogon", T("Programmes lancés à l'ouverture de session (Winlogon)"), PersistenceCategory, Severity.Critical, Fixable: true);

    private static Check AppInitCheck => new("M01.appinit", T("Bibliothèques injectées dans tous les programmes (AppInit_DLLs)"), PersistenceCategory, Severity.Critical, Fixable: true);

    private static Check StartupCheck => new("M01.unsigned-startup", T("Programmes non signés au démarrage"), PersistenceCategory, Severity.Medium);

    private static Finding DetectIfeoDebuggers(IRegistryReader registry)
    {
        var explanation = T("La clé « Image File Execution Options » permet de lancer un autre programme à la place de celui demandé. Des logiciels malveillants s'en servent " +
            "pour se relancer ou pour bloquer l'antivirus ; quelques outils légitimes aussi (Process Explorer qui remplace le Gestionnaire des tâches).");
        var expected = T("aucun débogueur");
        var found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var protectedKeys = 0;
        foreach (var root in IfeoKeys)
        {
            foreach (var program in registry.GetSubKeyNames(Hklm, root))
            {
                try
                {
                    var debugger = registry.GetString(Hklm, $@"{root}\{program}", "Debugger");
                    if (IsSet(debugger))
                    {
                        found.Add($"{program} → {debugger}");
                    }
                }
                catch (MausAccessDeniedException)
                {
                    // Quelques clés (celles de Defender notamment) sont protégées : on les ignore sans conclure.
                    protectedKeys++;
                }
            }
        }

        if (found.Count > 0)
        {
            return IfeoCheck.Deviation(
                T("à examiner : {0}", Join(found)),
                expected,
                explanation + AdviceTexts.InRegistry("Debugger"),
                T("Regardez le programme indiqué après chaque flèche : Windows l'ouvre à la place de l'autre. Si vous ne le reconnaissez pas, lancez une analyse antivirus, puis retirez ce remplacement."));
        }

        var current = protectedKeys > 0 ? T("aucun ({0} clé(s) protégée(s) non lue(s))", protectedKeys) : T("aucun");
        return IfeoCheck.Compliant(current, expected, explanation);
    }

    private Finding DetectWinlogon(IRegistryReader registry)
    {
        var shell = registry.GetString(Hklm, WinlogonKey, "Shell");
        var userinit = registry.GetString(Hklm, WinlogonKey, "Userinit");
        return WithProfilePart(
            DescribeWinlogon(shell, userinit, registry.GetString(Hkcu, WinlogonKey, "Shell")),
            DescribeWinlogon(shell, userinit, null));
    }

    /// <summary>
    /// Un constat qui lit à la fois tout le PC et le profil du compte. Un écart qui vaut pour tout le PC reste signalé, quel que soit le
    /// profil lu ; sinon, le constat ne vaut que pour ce profil.
    /// </summary>
    private static Finding WithProfilePart(Finding whole, Finding forWholePc) => whole with
    {
        ReadInProfile = true,
        WithoutProfile = forWholePc.Status is FindingStatus.Ok or FindingStatus.Unknown ? null : forWholePc,
    };

    /// <param name="userShell">Valeur Shell du profil ; <c>null</c> si elle n'existe pas ou n'est pas à dire.</param>
    private Finding DescribeWinlogon(string? shell, string? userinit, string? userShell)
    {
        var explanation = T("À l'ouverture de session, Windows lance les programmes indiqués dans les valeurs Shell (le Bureau, explorer.exe) et Userinit. " +
            "Un programme ajouté à ces valeurs démarre avant tout le reste : c'est une technique classique des logiciels malveillants.");
        var expected = T("Shell = explorer.exe ; Userinit = userinit.exe seul");
        var issues = new List<string>();
        if (IsSet(shell) && !IsDefaultWinlogonEntry(shell, "explorer.exe", _windowsDirectory, _windowsDirectory))
        {
            issues.Add($"Shell = {shell}");
        }

        if (IsSet(userShell) && !IsDefaultWinlogonEntry(userShell, "explorer.exe", _windowsDirectory, _windowsDirectory))
        {
            issues.Add(T("Shell de l'utilisateur = {0}", userShell));
        }

        if (IsSet(userinit) && !IsDefaultWinlogonEntry(userinit, "userinit.exe", _windowsDirectory + @"\System32", _windowsDirectory))
        {
            issues.Add($"Userinit = {userinit}");
        }

        return issues.Count == 0
            ? WinlogonCheck.Compliant($"Shell = {shell ?? "explorer.exe"} ; Userinit = {userinit ?? "userinit.exe"}", expected, explanation)
            : WinlogonCheck.Deviation(
                Join(issues),
                expected,
                explanation,
                T("Chercher quel programme a été ajouté, lancer une analyse antivirus complète, puis remettre l'ouverture de session d'origine de Windows."));
    }

    /// <summary>
    /// Vrai si chaque élément de la liste (séparée par des virgules) est l'exécutable attendu, sans chemin
    /// ou dans son dossier d'origine (écrit en clair ou avec %SystemRoot% / %windir%).
    /// </summary>
    internal static bool IsDefaultWinlogonEntry(string value, string fileName, string expectedFolder, string windowsDirectory)
    {
        var items = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return items.Length > 0 && items.All(item =>
        {
            // Découpage explicite sur « \ » : chemins Windows, quel que soit le système qui exécute les tests.
            var path = item.Trim('"');
            var separator = path.LastIndexOf('\\');
            if (!string.Equals(path[(separator + 1)..], fileName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // « \explorer.exe » a bien un dossier, vide : ce n'est pas le cas « sans chemin ».
            if (separator < 0)
            {
                return true;
            }

            var folder = path[..separator];

            var expanded = folder
                .Replace("%SystemRoot%", windowsDirectory, StringComparison.OrdinalIgnoreCase)
                .Replace("%windir%", windowsDirectory, StringComparison.OrdinalIgnoreCase);
            return string.Equals(expanded.TrimEnd('\\'), expectedFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        });
    }

    private static Finding DetectAppInit(IRegistryReader registry)
    {
        var explanation = T("Les bibliothèques listées dans AppInit_DLLs sont chargées dans presque tous les programmes qui s'ouvrent. " +
            "Ce mécanisme ancien sert surtout aux logiciels malveillants et publicitaires.");
        var expected = T("liste vide ; LoadAppInit_DLLs = 0");
        var advice = T("Lancer une analyse antivirus complète, puis vider cette liste.");
        var active = new List<string>();
        var inactive = new List<string>();
        foreach (var key in AppInitKeys)
        {
            var dlls = registry.GetString(Hklm, key, "AppInit_DLLs");
            if (!IsSet(dlls))
            {
                continue;
            }

            (registry.GetDword(Hklm, key, "LoadAppInit_DLLs") == 1 ? active : inactive).Add(dlls.Trim());
        }

        if (active.Count > 0)
        {
            return AppInitCheck.Deviation(T("chargées : {0}", Join(active)), expected, explanation, advice);
        }

        return inactive.Count > 0
            ? AppInitCheck.Deviation(
                T("liste présente mais inactive : {0}", Join(inactive)),
                expected,
                T("Le chargement est coupé (LoadAppInit_DLLs = 0), mais la liste reste une trace à examiner. ") + explanation,
                advice,
                Severity.Low)
            : AppInitCheck.Compliant(T("liste vide"), expected, explanation);
    }

    private enum StartupVerdict
    {
        Signed,
        Unsigned,
        Unverified,
        Orphan,
        Unrecognized,
    }

    /// <summary>Une entrée de démarrage examinée : ce que MAUS en sait, son texte affiché, si la personne l'a désactivée, et si ce compte est seul à la lancer.</summary>
    private sealed record StartupItem(StartupVerdict Verdict, string Text, bool Disabled, bool InProfile);

    private Finding DetectUnsignedStartup(AuditContext context)
    {
        var items = new List<StartupItem>();
        var unread = new List<(string Label, bool InProfile, Exception? Cause)>();
        var readable = false;
        foreach (var (hive, path, approvedKey, label) in RunKeys)
        {
            IReadOnlyList<string> names;
            try
            {
                names = context.Registry.GetValueNames(hive, path);
                readable = true;
            }
            catch (MausAccessDeniedException)
            {
                unread.Add((label, hive == Hkcu, null));
                continue;
            }

            foreach (var name in names.Where(n => n.Length > 0))
            {
                var command = context.Registry.GetString(hive, path, name);
                var executable = ResolveStartupExecutable(command, context.Files, out var pathUnrecognized);
                if (executable is null)
                {
                    continue;
                }

                Examine(name, command!.Trim(), executable, StartupCommandParser.HasArguments(command), pathUnrecognized, IsDisabled(hive, approvedKey, name), hive == Hkcu);
            }
        }

        foreach (var (folder, hive, label) in new[]
        {
            (_startup.UserStartupFolder, Hkcu, T("dossier Démarrage de l'utilisateur")),
            (_startup.CommonStartupFolder, Hklm, T("dossier Démarrage commun")),
        })
        {
            if (folder is null)
            {
                continue;
            }

            // Dossier redirigé sur un partage réseau : jamais parcouru ici, et dit « non vérifié ».
            if (FinalPath.IsRemote(folder))
            {
                items.Add(new StartupItem(StartupVerdict.Unverified, folder, Disabled: false, InProfile: hive == Hkcu));
                continue;
            }

            IReadOnlyList<string> files;
            try
            {
                files = context.Files.EnumerateFiles(folder);
            }
            catch (Exception ex) when (ex is MausAccessDeniedException or IOException)
            {
                unread.Add((label, hive == Hkcu, ex));
                continue;
            }

            foreach (var file in files)
            {
                var name = StartupParsers.FileNameOf(file);
                var isShortcut = name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
                var shortcut = isShortcut ? _startup.ResolveShortcut(file) : null;
                var target = isShortcut ? shortcut?.Target : file;
                if (target is null || !Path.IsPathFullyQualified(target))
                {
                    items.Add(new StartupItem(StartupVerdict.Unverified, name, IsDisabled(hive, "StartupFolder", name), hive == Hkcu));
                }
                else if (StartupFolderPrograms.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase))
                {
                    var arguments = shortcut?.Arguments ?? string.Empty;
                    Examine(name, $"{target} {arguments}".Trim(), target, arguments.Length > 0, pathUnrecognized: false, IsDisabled(hive, "StartupFolder", name), hive == Hkcu);
                }
            }
        }

        // Même lecture que le Module 12 : un état absent ou illisible laisse l'entrée active.
        bool IsDisabled(RegistryHive hive, string? approvedKey, string name) =>
            approvedKey is not null && !StartupParsers.ParseApproval(StartupAppsModule.ReadApproval(context.Registry, hive, approvedKey, name)).Enabled;

        void Examine(string name, string command, string executable, bool hasArguments, bool pathUnrecognized, bool disabled, bool inProfile)
        {
            void Add(StartupVerdict verdict, string text) => items.Add(new StartupItem(verdict, text, disabled, inProfile));

            // Un interpréteur signé qui lance un contenu externe ne passe pas pour « signé » : la ligne entière est à examiner.
            if (hasArguments && DefenderExclusionClassifier.IsBroadProcess(Path.GetFileName(executable)))
            {
                Add(StartupVerdict.Unsigned, T("{0} (lancé par un interpréteur : {1})", name, command));
                return;
            }

            // Programme lancé depuis un partage réseau : signalé sans y toucher, l'audit n'ouvre aucune connexion pour le vérifier.
            if (FinalPath.IsRemote(executable))
            {
                Add(StartupVerdict.Unsigned, $"{name} ({executable})");
                return;
            }

            if (pathUnrecognized)
            {
                // Ni « programme qui n'existe plus » ni « sans danger » : MAUS ne sait pas ce que lance cette entrée.
                Add(StartupVerdict.Unrecognized, $"{name} ({command})");
                return;
            }

            // Sans programme seulement si le fichier est lu absent sur un lecteur présent : lecture refusée ou disque débranché ne prouvent rien.
            var present = context.Files.IsFilePresent(executable);
            if (present == false && Path.GetPathRoot(executable) is { Length: > 0 } root && context.Files.DirectoryExists(root))
            {
                Add(StartupVerdict.Orphan, name);
                return;
            }

            if (present != true)
            {
                Add(StartupVerdict.Unverified, $"{name} ({executable})");
                return;
            }

            // Signature au résultat inconnu (certificat expiré, chaîne incomplète, fichier illisible…) : ni signé ni non signé.
            Add(
                _signatures.Verify(executable) switch
                {
                    SignatureStatus.Signed => StartupVerdict.Signed,
                    SignatureStatus.Unknown => StartupVerdict.Unverified,
                    _ => StartupVerdict.Unsigned,
                },
                $"{name} ({executable})");
        }

        if (!readable)
        {
            return StartupCheck.AdminRequired();
        }

        return WithProfilePart(Judge(withProfile: true), Judge(withProfile: false));

        // Avec les programmes que ce compte lance seul (ses clés Run et son dossier Démarrage), ou seulement ceux de tout le PC.
        Finding Judge(bool withProfile)
        {
            List<StartupItem> seen = [.. items.Where(i => withProfile || !i.InProfile)];
            var missing = unread.Where(u => withProfile || !u.InProfile).ToList();
            List<string> labels = [.. missing.Select(u => u.Label)];
            var cause = missing.Select(u => u.Cause).FirstOrDefault(c => c is not null);
            var finding = JudgeStartup(seen, labels, cause, context.IsElevated);

            // Une entrée désactivée comptait autrefois comme les autres : une marque « voulu » posée sur ce texte tient toujours.
            return seen.Any(i => i.Disabled)
                ? finding with { FormerCurrent = JudgeStartup([.. seen.Select(i => i with { Disabled = false })], labels, cause, context.IsElevated).Current }
                : finding;
        }
    }

    /// <summary>
    /// Verdict des entrées examinées. Une entrée désactivée qui serait à signaler ne se lance plus : elle est citée, sans compter.
    /// Ce qui n'a pas pu être lu est dit, et rien n'est alors déclaré conforme.
    /// </summary>
    private static Finding JudgeStartup(List<StartupItem> items, List<string> unread, Exception? unreadFolder, bool isElevated)
    {
        var explanation = T("Une signature numérique garantit l'éditeur d'un programme et qu'il n'a pas été modifié. Un programme non signé lancé à chaque démarrage " +
            "n'est pas forcément dangereux (petits logiciels gratuits), mais c'est aussi l'emplacement préféré des logiciels malveillants.");
        var expected = T("programmes signés par leur éditeur");
        List<string> Of(StartupVerdict verdict) => [.. items.Where(i => !i.Disabled && i.Verdict == verdict).Select(i => i.Text)];
        var unsigned = Of(StartupVerdict.Unsigned);
        var unverified = Of(StartupVerdict.Unverified);
        var orphans = Of(StartupVerdict.Orphan);
        var unrecognized = Of(StartupVerdict.Unrecognized);
        var signedCount = items.Count(i => i.Verdict == StartupVerdict.Signed);
        var disabled = items.Where(i => i.Disabled && i.Verdict != StartupVerdict.Signed).Select(i => i.Text).ToList();
        var disabledNote = disabled.Count > 0 ? T(" ; {0} entrée(s) désactivée(s), non comptée(s) : {1}", disabled.Count, Join(disabled, 3)) : string.Empty;
        var disabledExplanation = disabled.Count > 0
            ? " " + T("Les entrées désactivées ne se lancent plus à l'ouverture de session : MAUS les cite sans les compter. Vérifiez-les avant de les réactiver.")
            : string.Empty;
        var unreadExplanation = unread.Count > 0
            ? T("MAUS n'a pas pu lire tous les emplacements de démarrage : {0}. Des programmes lancés à l'ouverture de session peuvent donc manquer ici.", Join(unread, 8))
            : string.Empty;
        var closing = disabledExplanation + (unread.Count > 0 ? " " + unreadExplanation : string.Empty);

        var orphanNote = orphans.Count > 0 ? T(" ; {0} entrée(s) sans programme : {1}", orphans.Count, Join(orphans, 3)) : string.Empty;
        var unverifiedNote = unverified.Count > 0 ? T(" ; {0} signature(s) non vérifiée(s) : {1}", unverified.Count, Join(unverified, 3)) : string.Empty;
        var unverifiedExplanation = T("La signature de certains programmes n'a pas pu être vérifiée (certificat expiré, chaîne de certificats incomplète, " +
            "fichier illisible, disque débranché ou format inconnu) : MAUS ne peut dire ni qu'ils sont signés, ni qu'ils ne le sont pas.");

        // Chemins ambigus sans fichier correspondant : ni signés, ni non signés, ni « sans programme ».
        var unrecognizedNote = unrecognized.Count > 0 ? T(" ; {0} chemin(s) non reconnu(s) : {1}", unrecognized.Count, Join(unrecognized, 3)) : string.Empty;
        var unrecognizedExplanation = T("Le chemin de certaines entrées n'a ni guillemets ni « .exe » et contient des espaces : aucun fichier ne correspond, " +
            "et MAUS ne sait pas quel programme elles lancent.");
        var uncertainNote = unverifiedNote + unrecognizedNote;
        var uncertainExplanation = string.Join(" ", new[] { unverified.Count > 0 ? unverifiedExplanation : null, unrecognized.Count > 0 ? unrecognizedExplanation : null }.OfType<string>());
        if (unsigned.Count > 0)
        {
            return StartupCheck.Deviation(
                T("{0} programme(s) non signé(s) : {1}{2}", unsigned.Count, Join(unsigned, 4), orphanNote) + uncertainNote + disabledNote,
                expected,
                (uncertainExplanation.Length > 0 ? explanation + " " + uncertainExplanation : explanation) + closing,
                T("Vérifier que vous reconnaissez chaque programme listé ; sinon, le désactiver (voir Module 12) et lancer une analyse antivirus."));
        }

        if (orphans.Count > 0)
        {
            return StartupCheck.Deviation(
                T("{0} entrée(s) sans programme : {1}", orphans.Count, Join(orphans)) + uncertainNote + disabledNote,
                expected,
                T("Ces entrées lancent un programme qui n'existe plus : elles sont inutiles mais sans danger.") + (uncertainExplanation.Length > 0 ? " " + uncertainExplanation : string.Empty) + closing,
                T("Retirer ces entrées orphelines (voir Module 12)."),
                Severity.Low);
        }

        // « Tous signés » seulement si chaque signature a été vérifiée.
        if (unverified.Count > 0)
        {
            return StartupCheck.Neutral(
                T("{0} signé(s), {1} non vérifié(s) : {2}", signedCount, unverified.Count, Join(unverified, 4)) + unrecognizedNote + disabledNote,
                expected,
                uncertainExplanation + " " + explanation + closing,
                T("Vérifier que vous reconnaissez ces programmes : clic droit sur le fichier, Propriétés, onglet « Signatures numériques »."));
        }

        if (unrecognized.Count > 0)
        {
            return StartupCheck.Neutral(
                T("{0} signé(s), {1} chemin(s) non reconnu(s) : {2}", signedCount, unrecognized.Count, Join(unrecognized, 4)) + disabledNote,
                expected,
                unrecognizedExplanation + " " + explanation + closing,
                T("Vérifier que vous reconnaissez ces entrées (voir Module 12) ; sinon, les désactiver et lancer une analyse antivirus."));
        }

        // Rien à signaler, mais une clé ou un dossier n'a pas pu être lu : indéterminé, pas « tous signés ».
        if (unread.Count > 0)
        {
            var cause = unreadFolder is IOException
                ? " " + T("Lecture impossible : {0}", unreadFolder.Message)
                : isElevated ? string.Empty : " " + StartupCheck.AdminRequired().Explanation;
            return StartupCheck.Unknown(unreadExplanation + cause);
        }

        return StartupCheck.Compliant(
            (signedCount == 0 ? T("aucun programme") : T("{0} programme(s), tous signés", signedCount)) + disabledNote,
            expected,
            explanation + closing);
    }

    /// <summary>
    /// Chemin complet de l'exécutable d'une commande Run : variables développées, nom seul cherché dans System32. Chemin ambigu
    /// (sans guillemets ni « .exe », avec des espaces) : le premier découpage qui désigne un fichier existant ; s'il n'y en a aucun,
    /// <paramref name="unrecognized"/> est vrai, car MAUS ne sait pas quel programme est lancé.
    /// </summary>
    private string? ResolveStartupExecutable(string? command, IFileSystemReader files, out bool unrecognized)
    {
        unrecognized = false;
        var executable = StartupCommandParser.ExtractExecutable(command);
        if (string.IsNullOrWhiteSpace(executable))
        {
            return null;
        }

        executable = ResolvePath(executable);
        var candidates = StartupCommandParser.UnquotedCandidates(command);
        if (candidates.Count == 0 || files.FileExists(executable))
        {
            return executable;
        }

        foreach (var candidate in candidates.Select(ResolvePath))
        {
            if (Path.IsPathRooted(candidate) && files.FileExists(candidate))
            {
                return candidate;
            }
        }

        unrecognized = true;
        return executable;
    }

    private string ResolvePath(string executable)
    {
        executable = Environment.ExpandEnvironmentVariables(executable);
        return Path.IsPathRooted(executable)
            ? executable
            : Path.Combine(_windowsDirectory, "System32", executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? executable : executable + ".exe");
    }
}
