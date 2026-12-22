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
        (Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", null, T("programmes lancés une seule fois, pour tout le PC (RunOnce)")),
        (Hklm, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", T("registre de la machine, programmes 32 bits (WOW6432Node\\Run)")),
        (Hklm, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", null, T("programmes 32 bits lancés une seule fois, pour tout le PC (WOW6432Node\\RunOnce)")),
        (Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", T("registre de l'utilisateur (Run)")),
        (Hkcu, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", null, T("programmes lancés une seule fois, pour ce compte (RunOnce)")),
        (Hklm, StartupAppsModule.PolicyRunPath, null, T("programmes imposés par une stratégie, pour tout le PC (Policies\\Explorer\\Run)")),
        (Hkcu, StartupAppsModule.PolicyRunPath, null, T("programmes imposés par une stratégie, pour ce compte (Policies\\Explorer\\Run)")),
    ];

    /// <summary>Dossiers Démarrage : les programmes que Windows lance directement, les fichiers de commandes et les scripts sont vérifiés, pas un document posé là.</summary>
    private static readonly string[] StartupFolderPrograms = [".exe", ".com", ".scr", ".bat", ".cmd", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta"];

    /// <summary>Programmes au sens strict : tout autre format de <see cref="StartupFolderPrograms"/> est un fichier de commandes ou un script.</summary>
    private static readonly string[] BinaryPrograms = [".exe", ".com", ".scr"];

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
                T("Regardez le programme indiqué après chaque flèche : Windows l'ouvre à la place de l'autre. Si vous ne le reconnaissez pas, lancez une analyse antivirus, puis retirez ce remplacement.")) with
            {
                Reason = T("Un autre programme s'ouvre à la place de celui que vous demandez : des logiciels malveillants s'en servent pour se relancer ou pour bloquer l'antivirus, quelques outils légitimes aussi."),
            };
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
                T("Chercher quel programme a été ajouté, lancer une analyse antivirus complète, puis remettre l'ouverture de session d'origine de Windows.")) with
            {
                Reason = T("Un programme ajouté à ceux que Windows lance à l'ouverture de session démarre avant tout le reste : c'est une technique classique des logiciels malveillants."),
            };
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

        // Démarrage sécurisé actif : Windows ne charge plus ces bibliothèques (« Starting in Windows 8, the AppInit_DLLs infrastructure is disabled
        // when secure boot is enabled », https://learn.microsoft.com/windows/win32/dlls/secure-boot-and-appinit-dlls). État éteint ou illisible : rien n'est supposé.
        if (active.Count > 0 && SecureBootIsOn())
        {
            return AppInitCheck.Deviation(
                T("liste présente mais inactive : {0}", Join([.. active, .. inactive])),
                expected,
                T("Le démarrage sécurisé est actif : Windows ne charge pas ces bibliothèques. Il les chargerait si ce démarrage était coupé. ") + explanation,
                advice,
                Severity.Low) with
            {
                FormerCurrent = T("chargées : {0}", Join(active)),
            };
        }

        if (active.Count > 0)
        {
            return AppInitCheck.Deviation(T("chargées : {0}", Join(active)), expected, explanation, advice) with
            {
                Reason = T("Un fichier se charge dans presque tous les programmes qui s'ouvrent : ce mécanisme ancien sert surtout aux logiciels malveillants et publicitaires."),
            };
        }

        return inactive.Count > 0
            ? AppInitCheck.Deviation(
                T("liste présente mais inactive : {0}", Join(inactive)),
                expected,
                T("Le chargement est coupé (LoadAppInit_DLLs = 0), mais la liste reste une trace à examiner. ") + explanation,
                advice,
                Severity.Low)
            : AppInitCheck.Compliant(T("liste vide"), expected, explanation);

        bool SecureBootIsOn()
        {
            try
            {
                return registry.GetDword(Hklm, SecureBootStateKey, "UEFISecureBootEnabled") == 1;
            }
            catch (MausAccessDeniedException)
            {
                return false;
            }
        }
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
    private sealed record StartupItem(StartupVerdict Verdict, string Text, bool Disabled, bool InProfile)
    {
        /// <summary>L'entrée telle que la garde une marque « voulu » : la même dans toutes les langues.</summary>
        public string Key { get; init; } = Text;

        /// <summary>La même entrée dans le texte des marques plus anciennes (<see cref="Finding.FormerCurrent"/>) ; <c>null</c> si elles ne la citent jamais (dossiers Démarrage).</summary>
        public StartupItem? Former { get; init; }

        /// <summary>Script présent dans un dossier Démarrage, dont Windows ne sait pas juger la signature : il se lance, une marque plus ancienne ne le connaît pas.</summary>
        public bool UnverifiedScript { get; init; }

        /// <summary>Programme imposé par une stratégie de Windows : il ne se désactive pas dans la liste de démarrage, et une marque plus ancienne ne le connaît pas.</summary>
        public bool ByPolicy { get; init; }
    }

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
                var executable = ResolveStartupExecutable(command, context.Files, out var pathUnrecognized, out var formerVerdict);
                if (executable is null)
                {
                    continue;
                }

                var hasArguments = StartupCommandParser.HasArguments(command);
                var item = Examine(name, command!.Trim(), executable, hasArguments, pathUnrecognized, IsDisabled(hive, approvedKey, name), hive == Hkcu);
                if (IsInterpreterWithContent(executable, hasArguments))
                {
                    formerVerdict = null;
                }
                else if (item.Verdict == StartupVerdict.Unverified && !context.Files.FileExists(executable))
                {
                    // Même entrée qu'une marque plus ancienne cite « sans programme » : le fichier n'a pas pu être cherché.
                    formerVerdict = StartupVerdict.Orphan;
                }

                if (path == StartupAppsModule.PolicyRunPath)
                {
                    // Ces entrées n'ont souvent qu'un numéro pour nom : le programme est toujours dit.
                    var text = item.Verdict == StartupVerdict.Orphan ? $"{name} ({executable})" : item.Text;
                    items.Add(item with { ByPolicy = true, Text = text, Key = item.Verdict == StartupVerdict.Orphan ? text : item.Key });
                    continue;
                }

                items.Add(item with
                {
                    Former = formerVerdict switch
                    {
                        StartupVerdict.Orphan => item with { Verdict = StartupVerdict.Orphan, Text = name },
                        StartupVerdict.Unrecognized => item with { Verdict = StartupVerdict.Unrecognized, Text = $"{name} ({command!.Trim()})" },
                        _ => item,
                    },
                });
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
                    var item = Examine(name, $"{target} {arguments}".Trim(), target, arguments.Length > 0, pathUnrecognized: false, IsDisabled(hive, "StartupFolder", name), hive == Hkcu);

                    // Le verdict d'abord : un chemin réseau est déjà « non signé », aucun fichier n'y est donc cherché.
                    items.Add(item with
                    {
                        UnverifiedScript = item.Verdict == StartupVerdict.Unverified
                            && !BinaryPrograms.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase)
                            && context.Files.IsFilePresent(target) == true,
                    });
                }
            }
        }

        // Même lecture que le Module 12 : un état absent ou illisible laisse l'entrée active.
        bool IsDisabled(RegistryHive hive, string? approvedKey, string name) =>
            approvedKey is not null && !StartupParsers.ParseApproval(StartupAppsModule.ReadApproval(context.Registry, hive, approvedKey, name)).Enabled;

        // Un interpréteur signé qui lance un contenu externe ne passe pas pour « signé » : la ligne entière est à examiner.
        static bool IsInterpreterWithContent(string executable, bool hasArguments) =>
            hasArguments && DefenderExclusionClassifier.IsBroadProcess(Path.GetFileName(executable));

        StartupItem Examine(string name, string command, string executable, bool hasArguments, bool pathUnrecognized, bool disabled, bool inProfile)
        {
            StartupItem Item(StartupVerdict verdict, string text) => new(verdict, text, disabled, inProfile);

            if (IsInterpreterWithContent(executable, hasArguments))
            {
                return Item(StartupVerdict.Unsigned, T("{0} (lancé par un interpréteur : {1})", name, command)) with { Key = $"{name} ({command})" };
            }

            // Programme lancé depuis un partage réseau : signalé sans y toucher, l'audit n'ouvre aucune connexion pour le vérifier.
            if (FinalPath.IsRemote(executable))
            {
                return Item(StartupVerdict.Unsigned, $"{name} ({executable})");
            }

            if (pathUnrecognized)
            {
                // Ni « programme qui n'existe plus » ni « sans danger » : MAUS ne sait pas ce que lance cette entrée.
                return Item(StartupVerdict.Unrecognized, $"{name} ({command})");
            }

            // Sans programme seulement si le fichier est lu absent sur un lecteur présent : lecture refusée ou disque débranché ne prouvent rien.
            var present = context.Files.IsFilePresent(executable);
            if (present == false && Path.GetPathRoot(executable) is { Length: > 0 } root && context.Files.DirectoryExists(root))
            {
                return Item(StartupVerdict.Orphan, name);
            }

            if (present != true)
            {
                return Item(StartupVerdict.Unverified, $"{name} ({executable})");
            }

            // Signature au résultat inconnu (certificat expiré, chaîne incomplète, fichier illisible…) : ni signé ni non signé.
            return Item(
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

            // Une marque « voulu » plus ancienne cite les entrées des clés Run, désactivées comprises : elle tient tant qu'aucun programme non signé
            // et aucun script à la signature inconnue qu'elle ne cite pas ne se lance, ni aucun programme non vérifié imposé par une stratégie.
            var newToReport = seen.Any(i => !i.Disabled && (i.UnverifiedScript
                || (i.ByPolicy && i.Verdict is StartupVerdict.Unverified or StartupVerdict.Unrecognized)
                || (i.Verdict == StartupVerdict.Unsigned && i.Former?.Verdict != StartupVerdict.Unsigned)));
            var former = JudgeStartup([.. seen.Select(i => i.Former).OfType<StartupItem>().Select(i => i with { Disabled = false })], [], null, context.IsElevated, context.Hardware.IsManaged);
            var toReport = seen.Where(i => i.Verdict != StartupVerdict.Signed).ToList();
            return JudgeStartup(seen, labels, cause, context.IsElevated, context.Hardware.IsManaged) with
            {
                // Une marque posée depuis garde les entrées citées et le nombre de celles qui se lancent : elle tient quand l'une d'elles est
                // désactivée, et tombe quand une autre s'ajoute ou quand plus d'entrées se lancent qu'au jour de la marque. Une entrée citée
                // qui se relance pendant qu'une autre est désactivée laisse le même nombre : la marque tient.
                State = new WantedState(
                    string.Join('|', toReport.Select(i => $"{i.Verdict}:{i.Key}").Order(StringComparer.Ordinal)),
                    toReport.Count(i => !i.Disabled)),
                FormerCurrent = newToReport ? null : former.FormerCurrent ?? former.Current,
            };
        }
    }

    /// <summary>
    /// Verdict des entrées examinées. Une entrée désactivée qui serait à signaler ne se lance plus : elle est citée, sans compter.
    /// Ce qui n'a pas pu être lu est dit, et rien n'est alors déclaré conforme.
    /// </summary>
    private static Finding JudgeStartup(List<StartupItem> items, List<string> unread, Exception? unreadFolder, bool isElevated, bool isManaged)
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
        static string Counted(List<string> entries, string one, string many, int shown = 5) => T("{0} : {1}", Plural(entries.Count, one, many), Join(entries, shown));
        static string Note(List<string> entries, string one, string many) => entries.Count > 0 ? ListSeparator + Counted(entries, one, many, 3) : string.Empty;
        var disabledNote = Note(disabled, T("{0} entrée désactivée, non comptée"), T("{0} entrées désactivées, non comptées"));
        var disabledExplanation = disabled.Count > 0
            ? " " + T("Les entrées désactivées ne se lancent plus à l'ouverture de session : MAUS les cite sans les compter. Vérifiez-les avant de les réactiver.")
            : string.Empty;
        var unreadExplanation = unread.Count > 0
            ? T("MAUS n'a pas pu lire tous les emplacements de démarrage : {0}. Des programmes lancés à l'ouverture de session peuvent donc manquer ici.", Join(unread, 8))
            : string.Empty;
        List<string> byPolicy = [.. items.Where(i => i.ByPolicy && i.Verdict != StartupVerdict.Signed).Select(i => i.Text)];
        var policyExplanation = byPolicy.Count == 0
            ? string.Empty
            : " " + T("Lancé par une stratégie de Windows : {0}.", Join(byPolicy)) + " " + (isManaged
                ? T("Sur un PC géré, c'est normalement un choix de l'organisation : voyez avec son service informatique.")
                : T("Un programme imposé ainsi ne se désactive pas dans la liste de démarrage de Windows : il faut retirer la stratégie."));

        // Un programme imposé par une stratégie ne se désactive ni dans la liste de démarrage ni dans le Module 12 : si toutes les entrées
        // que vise le conseil sont dans ce cas, il ne le demande pas. Dans tous les cas, il dit où se retire une stratégie.
        var policyAdvice = isManaged
            ? T("Programme imposé par une stratégie : voyez avec le service informatique de l'organisation avant d'y toucher.")
            : T("Programme imposé par une stratégie : si vous ne l'avez pas voulu, retirez cette stratégie avec l'outil qui l'a posée ou, sur Windows Pro et plus, dans l'Éditeur de stratégie de groupe (tapez « gpedit.msc » dans le menu Démarrer).");
        string AdviceFor(StartupVerdict verdict, string usual, string? allByPolicy) =>
            byPolicy.Count == 0 ? usual
            : items.Exists(i => !i.Disabled && !i.ByPolicy && i.Verdict == verdict) ? usual + " " + policyAdvice
            : allByPolicy is null ? policyAdvice
            : allByPolicy + " " + policyAdvice;
        var closing = policyExplanation + disabledExplanation + (unread.Count > 0 ? " " + unreadExplanation : string.Empty);

        var orphanNote = Note(orphans, T("{0} entrée sans programme"), T("{0} entrées sans programme"));
        var unverifiedExplanation = T("La signature de certains programmes n'a pas pu être vérifiée (certificat expiré, chaîne de certificats incomplète, " +
            "fichier illisible, disque débranché ou format inconnu) : MAUS ne peut dire ni qu'ils sont signés, ni qu'ils ne le sont pas.");

        // Noms seuls introuvables et chemins ambigus sans fichier correspondant : ni signés, ni non signés, ni « sans programme ».
        var unrecognizedNote = Note(unrecognized, T("{0} chemin non reconnu"), T("{0} chemins non reconnus"));
        var unrecognizedExplanation = T("MAUS n'a pas trouvé le fichier de certaines entrées (nom seul, sans dossier, ou chemin avec des espaces et sans guillemets) : " +
            "il ne sait pas quel programme elles lancent.");
        var uncertainNote = Note(unverified, T("{0} signature non vérifiée"), T("{0} signatures non vérifiées")) + unrecognizedNote;
        var uncertainExplanation = string.Join(" ", new[] { unverified.Count > 0 ? unverifiedExplanation : null, unrecognized.Count > 0 ? unrecognizedExplanation : null }.OfType<string>());
        var signed = Plural(signedCount, T("{0} signé"), T("{0} signés"));

        // Textes jusqu'à la 0.8.8.1, dans chaque verdict qui a pu être marqué « voulu » : ces marques valent toujours.
        var formerUnrecognizedNote = unrecognized.Count > 0 ? T(" ; {0} chemin(s) non reconnu(s) : {1}", unrecognized.Count, Join(unrecognized, 3)) : string.Empty;
        var formerUncertainNote = (unverified.Count > 0 ? T(" ; {0} signature(s) non vérifiée(s) : {1}", unverified.Count, Join(unverified, 3)) : string.Empty) + formerUnrecognizedNote;
        if (unsigned.Count > 0)
        {
            var formerOrphanNote = orphans.Count > 0 ? T(" ; {0} entrée(s) sans programme : {1}", orphans.Count, Join(orphans, 3)) : string.Empty;
            return StartupCheck.Deviation(
                Counted(unsigned, T("{0} programme non signé"), T("{0} programmes non signés"), 4) + orphanNote + uncertainNote + disabledNote,
                expected,
                (uncertainExplanation.Length > 0 ? explanation + " " + uncertainExplanation : explanation) + closing,
                AdviceFor(
                    StartupVerdict.Unsigned,
                    T("Vérifier que vous reconnaissez chaque programme listé ; sinon, le désactiver (voir Module 12) et lancer une analyse antivirus."),
                    T("Vérifier que vous reconnaissez chaque programme listé ; sinon, lancer une analyse antivirus."))) with
            {
                FormerCurrent = T("{0} programme(s) non signé(s) : {1}{2}", unsigned.Count, Join(unsigned, 4), formerOrphanNote) + formerUncertainNote,
            };
        }

        if (orphans.Count > 0)
        {
            return StartupCheck.Deviation(
                Counted(orphans, T("{0} entrée sans programme"), T("{0} entrées sans programme")) + uncertainNote + disabledNote,
                expected,
                T("Ces entrées lancent un programme qui n'existe plus : elles sont inutiles mais sans danger.") + (uncertainExplanation.Length > 0 ? " " + uncertainExplanation : string.Empty) + closing,
                AdviceFor(StartupVerdict.Orphan, T("Retirer ces entrées orphelines (voir Module 12)."), allByPolicy: null),
                Severity.Low) with
            {
                FormerCurrent = T("{0} entrée(s) sans programme : {1}", orphans.Count, Join(orphans)) + formerUncertainNote,
            };
        }

        // « Tous signés » seulement si chaque signature a été vérifiée.
        if (unverified.Count > 0)
        {
            return StartupCheck.Neutral(
                signed + ", " + Counted(unverified, T("{0} non vérifié"), T("{0} non vérifiés"), 4) + unrecognizedNote + disabledNote,
                expected,
                uncertainExplanation + " " + explanation + closing,
                T("Vérifier que vous reconnaissez ces programmes : clic droit sur le fichier, Propriétés, onglet « Signatures numériques ».")) with
            {
                FormerCurrent = T("{0} signé(s), {1} non vérifié(s) : {2}", signedCount, unverified.Count, Join(unverified, 4)) + formerUnrecognizedNote,
            };
        }

        if (unrecognized.Count > 0)
        {
            return StartupCheck.Neutral(
                signed + ", " + Counted(unrecognized, T("{0} chemin non reconnu"), T("{0} chemins non reconnus"), 4) + disabledNote,
                expected,
                unrecognizedExplanation + " " + explanation + closing,
                AdviceFor(
                    StartupVerdict.Unrecognized,
                    T("Vérifier que vous reconnaissez ces entrées (voir Module 12) ; sinon, les désactiver et lancer une analyse antivirus."),
                    T("Vérifier que vous reconnaissez ces entrées (voir Module 12) ; sinon, lancer une analyse antivirus."))) with
            {
                FormerCurrent = T("{0} signé(s), {1} chemin(s) non reconnu(s) : {2}", signedCount, unrecognized.Count, Join(unrecognized, 4)),
            };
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
            (signedCount == 0 ? T("aucun programme") : Plural(signedCount, T("{0} programme signé"), T("{0} programmes, tous signés"))) + disabledNote,
            expected,
            explanation + closing);
    }

    /// <summary>
    /// Chemin complet de l'exécutable d'une commande Run : variables développées, nom seul cherché dans System32 puis dans le dossier Windows,
    /// « .exe » ajouté comme le fait Windows (<see cref="WithExe"/>). Chemin ambigu (sans guillemets ni « .exe », avec des espaces) : le premier
    /// découpage qui désigne un fichier existant. Nom seul introuvable, ou aucun découpage : <paramref name="unrecognized"/> est vrai, car MAUS
    /// ne sait pas quel programme est lancé.
    /// </summary>
    /// <param name="former">Verdict de l'entrée dans une marque « voulu » plus ancienne, quand il est différent (fichier que MAUS n'y cherchait pas) ; <c>null</c> sinon.</param>
    private string? ResolveStartupExecutable(string? command, IFileSystemReader files, out bool unrecognized, out StartupVerdict? former)
    {
        unrecognized = false;
        former = null;
        var executable = StartupCommandParser.ExtractExecutable(command);
        if (string.IsNullOrWhiteSpace(executable))
        {
            return null;
        }

        var candidates = StartupCommandParser.UnquotedCandidates(command);
        var given = Environment.ExpandEnvironmentVariables(executable);
        if (FinalPath.IsRemote(given))
        {
            // Partage réseau : aucun fichier n'y est cherché. Chemin ambigu : le premier découpage qui finit par une extension
            // de programme ou de script (« \\nas\v1.2 outils » n'en est pas un), sinon par une extension quelconque.
            List<string> expanded = [.. candidates.Select(Environment.ExpandEnvironmentVariables)];
            return expanded.Find(path => StartupFolderPrograms.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                ?? expanded.Find(Path.HasExtension)
                ?? given;
        }

        if (candidates.Count == 0)
        {
            // Un nom seul peut être trouvé par le PATH : introuvable ici ne prouve pas que le programme n'existe plus.
            var resolved = ResolvePath(given, files);
            unrecognized = !Path.IsPathRooted(given) && !files.FileExists(resolved);
            former = unrecognized || resolved != FormerPath(given) ? StartupVerdict.Orphan : null;
            return resolved;
        }

        foreach (var candidate in candidates.Select(Environment.ExpandEnvironmentVariables))
        {
            // Une variable peut mener à un partage : la question se pose pour chaque découpage, avant toute lecture.
            if (FinalPath.IsRemote(candidate))
            {
                return candidate;
            }

            var resolved = ResolvePath(candidate, files);
            if (files.FileExists(resolved))
            {
                former = resolved != FormerPath(candidate) ? StartupVerdict.Unrecognized : null;
                return resolved;
            }
        }

        unrecognized = true;
        return ResolvePath(given, files);
    }

    /// <param name="executable">Chemin ou nom seul, variables développées, jamais un chemin réseau.</param>
    private string ResolvePath(string executable, IFileSystemReader files)
    {
        if (Path.IsPathRooted(executable))
        {
            return WithExe(executable, files);
        }

        var name = StartupFolderPrograms.Contains(Path.GetExtension(executable), StringComparer.OrdinalIgnoreCase) ? executable : executable + ".exe";
        var inSystem = Path.Combine(_windowsDirectory, "System32", name);
        var inWindows = Path.Combine(_windowsDirectory, name);
        return !files.FileExists(inSystem) && files.FileExists(inWindows) ? inWindows : inSystem;
    }

    /// <summary>Chemin complet sans extension : Windows lance <c>outil.exe</c> pour <c>"C:\Outil\outil" /tray</c>, comme le lit aussi le Module 12.</summary>
    private static string WithExe(string path, IFileSystemReader files) =>
        Path.IsPathFullyQualified(path) && Path.GetExtension(path).Length == 0 && !path.EndsWith('.') && files.FileExists(path + ".exe") ? path + ".exe" : path;

    /// <summary>Le seul fichier que cherchait la 0.8.8.1 : un nom seul dans System32, toujours avec « .exe » ; un chemin complet tel quel.</summary>
    private string FormerPath(string executable) =>
        Path.IsPathRooted(executable)
            ? executable
            : Path.Combine(_windowsDirectory, "System32", executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? executable : executable + ".exe");
}
