using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.Core.Platform;

namespace Maus.Core.Tests.Security;

/// <summary>
/// Garde-fou de sécurité (directives du porteur, 27/10/2026 : moindre privilège, pas de gestion manuelle de la mémoire, pas de
/// <c>system()</c>, pas de fonctions C sans limites). Chaque pratique sensible n'est permise que dans les fichiers déjà relus
/// un par un. Un nouveau fichier qui en a besoin fait échouer ce test : le relire (tailles vérifiées, mémoire rendue dans un
/// <c>finally</c>, arguments construits par MAUS et filtrés), puis l'ajouter à la liste.
/// </summary>
public partial class SecurityGuardTests
{
    /// <summary>Lancement d'un programme : chemin de System32 (ou de MAUS), arguments séparés ou filtrés.</summary>
    private static readonly string[] ProcessLaunchers =
    [
        "Maus.App/EngineHost.cs", "Maus.App/ShellLauncher.cs", "Maus.Core/Engine/Broker/LocalMausEngine.Workshop.cs",
        "Maus.Core/Platform/ReadOnlyCommandRunner.cs", "Maus.Core/Platform/SchtasksTool.cs", "Maus.Core/Platform/SystemTool.cs",
        "Maus.Core/Platform/VisibleConsole.cs", "Maus.Core/Workshop/PresentMonCapture.cs",
    ];

    /// <summary>Mémoire réservée à la main (Marshal, NativeMemory), toujours rendue dans un <c>finally</c>.</summary>
    private static readonly string[] ManualAllocations =
    [
        "Maus.Bench/Platform/BenchWindow.cs", "Maus.Core/Modules/M01Audit/NativeReaders.cs", "Maus.Core/Platform/SettingChangeNotifier.cs",
        "Maus.Core/Workshop/DiskSpeedTest.cs", "Maus.Core/Workshop/EtwDriverLatencyTracer.cs", "Maus.Core/Workshop/MemoryTest.cs",
        "Maus.Core/Workshop/Pdh.cs",
    ];

    /// <summary>Copies de mémoire brute (équivalent de <c>memcpy</c>), avec la taille de la destination passée et vérifiée.</summary>
    private static readonly string[] RawCopies =
    [
        "Maus.Bench/Gpu/D3D11/D3D11CommandList.cs", "Maus.Bench/Gpu/D3D12/D3D12CommandList.cs", "Maus.Bench/Gpu/D3D12/D3D12GpuDevice.cs",
        "Maus.Core/Workshop/MemoryTest.cs",
    ];

    /// <summary>Code <c>unsafe</c> (pointeurs) : appels de Windows, de la carte graphique et des pilotes, relus un par un.</summary>
    private static readonly string[] UnsafeFiles =
    [
        "Maus.Bench/Gpu/D3D11/D3D11CommandList.cs", "Maus.Bench/Gpu/D3D11/D3D11GpuDevice.cs", "Maus.Bench/Gpu/D3D11/D3D11Resources.cs",
        "Maus.Bench/Gpu/D3D12/D3D12CommandList.cs", "Maus.Bench/Gpu/D3D12/D3D12GpuDevice.cs", "Maus.Bench/Gpu/D3D12/D3D12RayTracing.cs",
        "Maus.Bench/Gpu/D3D12/D3D12Upload.cs", "Maus.Bench/Platform/BenchWindow.cs", "Maus.Core/Modules/M01Audit/NativeReaders.cs",
        "Maus.Core/Modules/M05Power/Win32PowerPlatform.cs", "Maus.Core/Modules/M08Bios/FirmwareVariableReader.cs",
        "Maus.Core/Modules/M14Display/RefreshRateTrial.cs", "Maus.Core/Platform/D3dkmtAdapters.cs",
        "Maus.Core/Modules/M14Display/Win32DisplayConfigReader.cs", "Maus.Core/Modules/M18Network/WifiSource.cs",
        "Maus.Core/Workshop/D3D11GpuMemory.cs", "Maus.Core/Workshop/DiskSpeedTest.cs",
        "Maus.Core/Workshop/EtwDriverLatencyTracer.cs", "Maus.Core/Workshop/GpuPerformance.cs", "Maus.Core/Workshop/Memory/PawnIo/PawnIoModule.cs",
        "Maus.Core/Workshop/MemoryTest.cs", "Maus.Core/Workshop/Nvml.cs", "Maus.Core/Workshop/Pdh.cs", "Maus.Core/Workshop/WindowsCoreTopology.cs",
    ];

    /// <summary>Modèles de texte à trous : seulement des textes écrits dans le code (traduits), jamais une saisie.</summary>
    private static readonly string[] FormatCallers =
    [
        "Maus.App/ViewModels/MainViewModel.Home.cs", "Maus.App/ViewModels/ModuleViewModel.cs", "Maus.Core/Localization/Texts.cs",
    ];

    /// <summary>Le dossier de la personne ne se demande qu'à <see cref="UserData"/> ; M19 y cherche l'Historique des fichiers de Windows.</summary>
    private static readonly string[] ProfileReaders = ["Maus.Core/Modules/M19Backup/BackupModule.cs", "Maus.Core/Platform/UserData.cs"];

    /// <summary>Ouverture du registre : le lecteur et l'écrivain communs, plus trois lectures d'une seule valeur, faites sans <c>AuditContext</c>.</summary>
    private static readonly string[] RegistryOpeners =
    [
        "Maus.App/Appearance/AppearanceManager.cs", // thème clair ou sombre de Windows
        "Maus.Bench/BenchmarkRunner.cs", // nom du processeur, pour la fiche du résultat
        "Maus.Core/Platform/IRegistryWriter.cs", "Maus.Core/Platform/SystemPaths.cs", "Maus.Core/Platform/WindowsRegistryReader.cs",
    ];

    /// <summary>Méthodes de WMI, qui peuvent agir sur Windows : seulement celles-ci, relues une par une.</summary>
    private static readonly string[] WmiMethodCallers =
    [
        "Maus.Core/Fixes/WmiSystemRestore.cs", // point de restauration : l'activer, le créer
        "Maus.Core/Modules/M08Bios/BitLockerState.cs", // état de BitLocker, en lecture seule
        "Maus.Core/Modules/M09Gpu/GpuDriverModule.cs", // propriétés d'un appareil (GetDeviceProperties), en lecture seule
        "Maus.Core/Platform/ICimReader.cs", "Maus.Core/Platform/WmiCimReader.cs", // le passage commun aux deux précédents
    ];

    [Theory]
    [InlineData("/k title MAUS", "/d /k title MAUS")]
    [InlineData("/s /k \"title MAUS\"", "/d /s /k \"title MAUS\"")]
    public void Command_windows_never_run_autorun(string arguments, string expected) =>
        Assert.Equal(expected, VisibleConsole.CommandLine(arguments));

    [Theory]
    [InlineData(@"\\serveur\partage\a.exe", true)]
    [InlineData("//serveur/partage/a.exe", true)]
    [InlineData(@"\/serveur\a.exe", true)]
    [InlineData(@"\\?\C:\a.exe", true)]
    [InlineData(@"C:\Programmes\a.exe", false)]
    [InlineData("a.exe", false)]
    [InlineData("", false)]
    public void Network_paths_are_recognized_in_every_spelling(string path, bool remote) =>
        Assert.Equal(remote, FinalPath.IsRemote(path));

    [Fact]
    public void Only_the_interface_without_rights_opens_a_command_window() =>
        Assert.Equal(["Maus.Core/Modules/M20Software/SoftwareConsole.cs"], Sources().Where(s => s.Value.Contains("VisibleConsole.Run", StringComparison.Ordinal)).Select(s => s.Key));

    [Theory]
    [InlineData("DOTNET_")]
    [InlineData("COMPlus_")]
    [InlineData("CORECLR_")]
    [InlineData("COREHOST_")]
    public void The_native_host_removes_the_variables_read_by_dotnet(string prefix) =>
        Assert.Contains("L\"" + prefix + "\"", File.ReadAllText(Path.Combine(SourceFolder(), "Maus.App", "Host", "MausHost.cpp")), StringComparison.Ordinal);

    /// <summary>Z1-01 : dans un processus élevé, le lanceur ferme le canal de diagnostic de .NET, et refuse de démarrer sinon.</summary>
    [Fact]
    public void The_native_host_closes_the_dotnet_diagnostic_channel_of_elevated_processes()
    {
        var host = File.ReadAllText(Path.Combine(SourceFolder(), "Maus.App", "Host", "MausHost.cpp"));

        Assert.Contains("SetEnvironmentVariableW(L\"DOTNET_EnableDiagnostics\", L\"0\")", host, StringComparison.Ordinal);
        Assert.Contains("(IsElevated() && (!ResetSystemVariables() || !DisableDiagnostics()))", host, StringComparison.Ordinal);
    }

    [Fact]
    public void A_published_maus_uses_the_native_host()
    {
        var project = File.ReadAllText(Path.Combine(SourceFolder(), "Maus.App", "Maus.App.csproj"));

        Assert.Contains("<AppHostSourcePath Condition=\"'$(SelfContained)' == 'true'\">", project, StringComparison.Ordinal);
        Assert.Contains("Host\\MausHost.cpp", project, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Maus.App", "Maus.App.csproj")]
    [InlineData("Maus.Cli", "Maus.Cli.csproj")]
    public void Startup_hooks_are_off_in_the_programs(string folder, string project) =>
        Assert.Contains("<StartupHookSupport>false</StartupHookSupport>", File.ReadAllText(Path.Combine(SourceFolder(), folder, project)), StringComparison.Ordinal);

    private static string SourceFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src"));

    private static Dictionary<string, string> Sources()
    {
        var root = SourceFolder();
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);
    }

    private static List<string> FilesMatching(Regex pattern) =>
        [.. Sources().Where(s => pattern.IsMatch(s.Value)).Select(s => s.Key).Order(StringComparer.Ordinal)];

    /// <summary>MAUS ne lit jamais une clé BitLocker et n'agit jamais sur BitLocker : ces méthodes WMI n'apparaissent nulle part dans le code.</summary>
    [Fact]
    public void Bitlocker_methods_that_read_a_key_or_change_protection_are_never_named_in_the_code()
    {
        var forbidden = new Regex(
            "GetKeyProtectorNumericalPassword|GetKeyProtectorExternalKey|GetKeyProtectorCertificate|GetKeyPackage|GetExternalKeyFromFile|" +
            "DisableKeyProtectors|EnableKeyProtectors|ProtectKeyWith|DeleteKeyProtector|\"Decrypt\"|\"Encrypt\"",
            RegexOptions.CultureInvariant);

        Assert.Empty(FilesMatching(forbidden));
    }

    private static void OnlyIn(
        Regex pattern, string[] allowed, string what, string todo = "Passer par un des fichiers déjà permis, ou demander à l'auteur avant d'en ajouter un à la liste de ce test.")
    {
        var found = FilesMatching(pattern);
        Assert.True(found.Count > 0, $"{what} : aucun fichier trouvé, le motif de recherche est sans doute faux");
        var unexpected = found.Except(allowed, StringComparer.Ordinal).ToList();
        Assert.True(unexpected.Count == 0, $"{what} hors des fichiers relus : {string.Join(", ", unexpected)}. {todo}");
    }

    [Fact]
    public void Sources_are_found() => Assert.True(Sources().Count > 300);

    [Fact]
    public void Programs_are_started_only_from_reviewed_files() =>
        OnlyIn(ProcessStart(), ProcessLaunchers, "Lancement de programme");

    /// <summary>
    /// Dossier de travail (0.8.6) : chaque programme lancé par MAUS, avec ou sans droits, a System32 pour dossier courant, jamais
    /// celui du processus qui le lance. Chaque <c>new ProcessStartInfo</c> d'un fichier relu pose son <c>WorkingDirectory</c>.
    /// </summary>
    [Fact]
    public void Every_program_started_by_maus_works_in_system32()
    {
        var sources = Sources();
        foreach (var file in ProcessLaunchers)
        {
            var starts = NewStartInfo().Count(sources[file]);
            var folders = System32WorkingDirectory().Count(sources[file]);
            Assert.True(starts > 0 && starts == folders, $"{file} : {starts} lancement(s) préparé(s), {folders} dossier(s) de travail System32");
        }
    }

    [Fact]
    public void Shell_execution_and_command_interpreter_stay_where_they_were_reviewed()
    {
        OnlyIn(ShellExecute(), ["Maus.App/EngineHost.cs"], "UseShellExecute = true");

        // « cmd.exe » n'est lancé que par VisibleConsole ; le classement des exclusions Defender ne fait que citer son nom.
        OnlyIn(CommandInterpreter(), ["Maus.Core/Platform/VisibleConsole.cs", "Maus.Core/Modules/M01Audit/DefenderExclusionClassifier.cs"], "cmd.exe");
    }

    [Fact]
    public void Manual_memory_is_reserved_only_in_reviewed_files_and_always_given_back_in_finally()
    {
        OnlyIn(ManualAllocation(), ManualAllocations, "Mémoire réservée à la main");
        var sources = Sources();
        foreach (var file in FilesMatching(ManualAllocation()))
        {
            var source = sources[file];
            var freedInFinally = false;
            for (var at = source.IndexOf("finally", StringComparison.Ordinal); at >= 0 && !freedInFinally; at = source.IndexOf("finally", at + 1, StringComparison.Ordinal))
            {
                freedInFinally = FreeCall().IsMatch(source.AsSpan(at, Math.Min(800, source.Length - at)));
            }

            Assert.True(freedInFinally,
                $"{file} réserve de la mémoire sans la rendre dans un bloc finally");
        }
    }

    [Fact]
    public void Raw_memory_copies_and_unsafe_code_stay_in_reviewed_files()
    {
        OnlyIn(RawCopy(), RawCopies, "Copie de mémoire brute");
        OnlyIn(UnsafeKeyword(), UnsafeFiles, "Code unsafe");
    }

    [Fact]
    public void C_runtime_functions_without_bounds_are_never_imported() =>
        Assert.Empty(FilesMatching(CRuntimeImport()));

    [Fact]
    public void Format_templates_are_only_formatted_where_they_are_written_in_the_code() =>
        OnlyIn(FormatCall(), FormatCallers, "string.Format");

    /// <summary>« Rien n'est modifié sans confirmation » : seul le moteur de corrections écrit, et il passe par <see cref="IRegistryWriter"/>.</summary>
    [Fact]
    public void Only_the_shared_writer_can_change_the_registry()
    {
        OnlyIn(RegistryOpening(), RegistryOpeners, "Ouverture du registre",
            "Pour lire, employer context.Registry ; pour écrire, décrire une correction (SettingWrite). Sinon, demander à l'auteur.");
        OnlyIn(RegistryWriting(), ["Maus.Core/Platform/IRegistryWriter.cs"], "Écriture dans le registre",
            "Décrire une correction (SettingWrite) : le moteur la confirme, la journalise et sait l'annuler. Ne pas ajouter de fichier à la liste.");
        OnlyIn(SharedRegistryWriter(), ["Maus.Core/Fixes/FixContext.cs", "Maus.Core/Fixes/SettingsAccessor.cs", "Maus.Core/Platform/IRegistryWriter.cs"],
            "Emploi de l'écrivain du registre",
            "Il est réservé au moteur de corrections. Décrire une correction (SettingWrite) : le moteur la confirme, la journalise et sait l'annuler. Ne pas ajouter de fichier à la liste.");
    }

    [Fact]
    public void Windows_management_methods_are_called_only_from_reviewed_files() =>
        OnlyIn(WmiMethodCall(), WmiMethodCallers, "Méthode de WMI",
            "Une telle méthode peut modifier Windows : pour lire, employer une requête de context.Cim. Sinon, demander à l'auteur.");

    /// <summary>
    /// MAUS n'ouvre lui-même aucune connexion, sauf le ping du test de connexion et la recherche de Windows Update, tous deux
    /// annoncés dans PRIVACY. winget, DISM et les pages ouvertes dans le navigateur sont des programmes lancés : voir
    /// <see cref="Programs_are_started_only_from_reviewed_files"/>.
    /// </summary>
    [Fact]
    public void Maus_opens_no_other_network_connection_than_those_told_in_privacy()
    {
        const string AskFirst = "Nouvel accès réseau : demander à l'auteur, puis l'écrire dans PRIVACY avant de l'ajouter.";

        OnlyIn(NetworkPing(), ["Maus.Core/Workshop/ConnectionTest.cs"], "Ping", AskFirst);
        OnlyIn(OnlineUpdateSearch(), ["Maus.Core/Modules/M03Updates/ComWindowsUpdateAgent.cs"], "Recherche de Windows Update en ligne", AskFirst);
        var found = FilesMatching(NetworkConnection());
        Assert.True(found.Count == 0, $"Connexion à Internet dans {string.Join(", ", found)}. {AskFirst}");
    }

    /// <summary>Les motifs ci-dessus reconnaissent bien ce qu'ils surveillent, et laissent passer les lectures ordinaires.</summary>
    [Fact]
    public void Registry_management_and_network_patterns_see_a_forbidden_line()
    {
        (Regex Pattern, string[] Seen, string[] Ignored)[] cases =
        [
            (RegistryOpening(),
                ["using var root = RegistryKey.OpenBaseKey(hive, view);", "Registry.CurrentUser.OpenSubKey(chemin)", "Microsoft.Win32.Registry.LocalMachine.OpenSubKey(chemin)", "Registry.GetValue(cle, nom, null)", "Registry.SetValue(cle, nom, 1)"],
                ["context.Registry.GetValue(hive, cle, nom)", "context.Registry.GetValueNames(hive, cle)", "RegistryHive.CurrentUser"]),
            (RegistryWriting(),
                ["root.CreateSubKey(chemin)", "root.DeleteSubKeyTree(chemin)", "root.OpenSubKey(chemin, writable: true)", "root.OpenSubKey(chemin, true)", "RegistryKeyPermissionCheck.ReadWriteSubTree", "Registry.SetValue(cle, nom, 1)", "RegSetValueEx(cle, nom)", "RegCreateKeyEx(cle)"],
                ["root.OpenSubKey(chemin, writable: false)", "root.OpenSubKey(chemin)", "element.SetValue(propriete, valeur)"]),
            (SharedRegistryWriter(),
                ["new WindowsRegistryWriter().SetValue(hive, cle, nom, 1, RegistryValueKind.DWord)", "WindowsRegistryWriter ecrivain = new();", "IRegistryWriter ecrivain"],
                ["new WindowsRegistryReader()", "IRegistryReader lecteur"]),
            (WmiMethodCall(), ["objet.InvokeMethod(\"Nom\", null)"], ["cim.Query(requete)", "commande.Invoke()"]),
            (NetworkPing(), ["using var ping = new Ping();", "Ping ping = new();", "ping.SendPingAsync(adresse, delai)"], ["new PingStats(nom, adresse)", "PingAsync(adresse)"]),
            (OnlineUpdateSearch(), ["searcher.Online = true;", "searcher.Online=en_ligne;"], ["if (searcher.Online == true)", "searcher.Online"]),
            (NetworkConnection(),
                ["using var client = new HttpClient();", "HttpClient client = new();", "new TcpClient(nom, 80)", "new UdpClient()", "new Socket(famille, type, protocole)", "new ClientWebSocket()", "new SmtpClient()", "new HttpRequestMessage()", "WebRequest.Create(adresse)", "new WebClient()", "Dns.GetHostEntry(nom)", "WinHttpOpen(agent)", "InternetOpenUrl(session)", "URLDownloadToFile(adresse)"],
                ["ex is System.Net.Http.HttpRequestException or System.Net.Sockets.SocketException or System.Net.WebException", "new WinHttpProxyReader()", "WinHttpGetDefaultProxyConfiguration(ref info)", "string? Socket,", "IPAddress.TryParse(texte, out var adresse)"]),
        ];

        foreach (var (pattern, seen, ignored) in cases)
        {
            Assert.All(seen, line => Assert.True(pattern.IsMatch(line), $"Ligne non reconnue : {line} (motif {pattern})"));
            Assert.All(ignored, line => Assert.False(pattern.IsMatch(line), $"Ligne permise signalée à tort : {line} (motif {pattern})"));
        }
    }

    /// <summary>Une adresse écrite ailleurs échapperait aux tests, qui écriraient de nouveau dans le suivi du PC qui les lance.</summary>
    [Fact]
    public void Only_one_place_says_where_the_data_of_the_person_are() =>
        OnlyIn(LocalProfile(), ProfileReaders, "Dossier de la personne");

    [Fact]
    public void Tests_never_use_the_data_of_the_person()
    {
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MAUS"), UserData.DefaultFolder);
        Assert.NotEqual(UserData.DefaultFolder, UserData.Folder);
    }

    /// <summary>
    /// Apparence (0.8.4) : aucun XAML, thème ou « skin » lu depuis le disque ou téléchargé (XamlReader peut exécuter du code
    /// d'un fichier), aucune image ni ressource prise sur Internet ou à côté de l'exécutable (pack://siteoforigin).
    /// </summary>
    [Fact]
    public void Interface_never_loads_xaml_or_images_from_outside_maus()
    {
        Assert.Empty(FilesMatching(XamlLoader()));
        var root = SourceFolder();
        var xaml = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(xaml);
        var outside = xaml.Where(f => RemoteResource().IsMatch(File.ReadAllText(f))).Select(f => Path.GetRelativePath(root, f)).ToList();
        Assert.True(outside.Count == 0, "Ressource venue de l'extérieur : " + string.Join(", ", outside));
    }

    [Fact]
    public void Every_settings_page_written_in_maus_is_accepted_by_the_launcher()
    {
        var root = SourceFolder();
        var texts = Sources().Values.Concat(Directory.EnumerateFiles(Path.Combine(root, "Maus.Core", "Catalog"), "*.json").Select(File.ReadAllText));
        var pages = texts.SelectMany(t => SettingsPageLiteral().Matches(t).Select(m => m.Groups[1].Value)).Distinct(StringComparer.Ordinal).ToList();

        Assert.True(pages.Count > 20);
        Assert.All(pages, page => Assert.True(SettingsPages.IsValid(page), page));
    }

    [Theory]
    [InlineData("ms-settings:display", true)]
    [InlineData("ms-settings:windowsupdate-optionalupdates", true)]
    [InlineData("ms-settings:", true)]
    [InlineData("ms-settings:display \"C:\\autre.exe\"", false)]
    [InlineData("ms-settings:display /select,C:\\", false)]
    [InlineData("ms-settings:Display", false)]
    [InlineData("https://example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Settings_pages_with_spaces_quotes_or_other_characters_are_refused(string? page, bool valid) =>
        Assert.Equal(valid, SettingsPages.IsValid(page));

    [GeneratedRegex(@"Process\.Start\(|new ProcessStartInfo|new Process\b|CreateProcess\w*\(|ShellExecute\w*\(")]
    private static partial Regex ProcessStart();

    [GeneratedRegex(@"new ProcessStartInfo\b")]
    private static partial Regex NewStartInfo();

    [GeneratedRegex(@"WorkingDirectory\s*=\s*((?:[\w.]+\.)?SystemTool\.WorkingFolder|WorkingFolder|system)\s*[,}]")]
    private static partial Regex System32WorkingDirectory();

    [GeneratedRegex(@"UseShellExecute\s*=\s*true")]
    private static partial Regex ShellExecute();

    [GeneratedRegex("\"cmd\\.exe\"", RegexOptions.IgnoreCase)]
    private static partial Regex CommandInterpreter();

    [GeneratedRegex(@"Marshal\.(AllocHGlobal|AllocCoTaskMem|StringToHGlobal\w*|StringToCoTaskMem\w*)\(|NativeMemory\.(Alloc|AlignedAlloc|AllocZeroed)\(")]
    private static partial Regex ManualAllocation();

    [GeneratedRegex(@"Marshal\.(FreeHGlobal|FreeCoTaskMem)\(|NativeMemory\.(Free|AlignedFree)\(")]
    private static partial Regex FreeCall();

    [GeneratedRegex(@"Buffer\.MemoryCopy\(|Unsafe\.(CopyBlock|CopyBlockUnaligned|InitBlock|InitBlockUnaligned)\(|NativeMemory\.(Copy|Fill|Clear)\(")]
    private static partial Regex RawCopy();

    [GeneratedRegex(@"\bunsafe\b")]
    private static partial Regex UnsafeKeyword();

    /// <summary>Bibliothèque C (msvcrt, ucrtbase) ou fonctions de chaînes sans limite de kernel32 (lstrcpy, lstrcat, wsprintf).</summary>
    [GeneratedRegex(@"(DllImport|LibraryImport)\(\s*""(msvcrt|ucrtbase|api-ms-win-crt)[^""]*""|EntryPoint\s*=\s*""(lstrcpy|lstrcat|wsprintf|strcpy|strcat|sprintf|gets|system)\w*""", RegexOptions.IgnoreCase)]
    private static partial Regex CRuntimeImport();

    [GeneratedRegex(@"\b[Ss]tring\.Format\(")]
    private static partial Regex FormatCall();

    [GeneratedRegex(@"RegistryKey\.Open(Base|RemoteBase)Key\(|(?<!context\.)\bRegistry\.((CurrentUser|LocalMachine|Users|ClassesRoot|CurrentConfig)\b|(Get|Set)Value\()")]
    private static partial Regex RegistryOpening();

    [GeneratedRegex(@"CreateSubKey|DeleteSubKey|writable: true|OpenSubKey\([^;]*,\s*true\s*\)|ReadWriteSubTree|(?<!context\.)\bRegistry\.SetValue\(|RegSetValue|RegSetKeyValue|RegCreateKey|RegDelete(Key|Value|Tree)")]
    private static partial Regex RegistryWriting();

    /// <summary>La classe qui écrit dans le registre, ou son interface : la nommer suffit pour s'en servir.</summary>
    [GeneratedRegex(@"\b(I|Windows)RegistryWriter\b")]
    private static partial Regex SharedRegistryWriter();

    [GeneratedRegex(@"\bInvokeMethod(Async)?\(")]
    private static partial Regex WmiMethodCall();

    [GeneratedRegex(@"\bnew Ping\(|\bPing \w+ = new\(|\bSendPing(Async)?\(")]
    private static partial Regex NetworkPing();

    /// <summary>Le réglage de l'agent Windows Update qui permet de demander la liste à Microsoft, et non au PC seul.</summary>
    [GeneratedRegex(@"\.Online\s*=(?![=>])")]
    private static partial Regex OnlineUpdateSearch();

    /// <summary>Classes de .NET et fonctions de Windows qui ouvrent une connexion ; le nom d'une erreur ou la lecture du proxy n'en font pas partie.</summary>
    [GeneratedRegex(@"\b(HttpClient|HttpClientHandler|SocketsHttpHandler|HttpRequestMessage|HttpListener|TcpClient|TcpListener|UdpClient|ClientWebSocket|SmtpClient|WebClient)\b|\bnew Socket\(|\bSocket \w+ = new\(|HttpClientFactory|WebRequest\.Create|\bDns\.(Get|Begin)|WinHttp(Open|Connect|SendRequest)|InternetOpen|URLDownloadTo")]
    private static partial Regex NetworkConnection();

    [GeneratedRegex(@"SpecialFolder\.(LocalApplicationData|ApplicationData)\b")]
    private static partial Regex LocalProfile();

    [GeneratedRegex(@"XamlReader\.(Load|Parse)|XamlServices\.(Load|Parse)")]
    private static partial Regex XamlLoader();

    [GeneratedRegex(@"(Source|ImageSource|UriSource)\s*=\s*""(https?:|file:|pack://siteoforigin)", RegexOptions.IgnoreCase)]
    private static partial Regex RemoteResource();

    [GeneratedRegex("\"(ms-settings:[^\"]*)\"")]
    private static partial Regex SettingsPageLiteral();
}
