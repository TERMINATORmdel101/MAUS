using System.Text.Json.Nodes;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Maus.Core.Tests.Published;
using Microsoft.Win32;

namespace Maus.Core.Tests.Fixes;

public sealed class JournalStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "maus-tests-" + Guid.NewGuid().ToString("N"));

    private sealed class Protector(bool trusted = true) : IDirectoryProtector
    {
        public int Calls { get; private set; }

        public void EnsureProtected(string directory)
        {
            Calls++;
            Directory.CreateDirectory(directory);
        }

        public bool IsTrusted(string file) => trusted;

        public void ProtectFile(string file)
        {
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static JournalSession Sample(string id) => new()
    {
        Id = id,
        CreatedAt = new DateTimeOffset(2026, 9, 25, 10, 0, 0, TimeSpan.Zero),
        WindowsBuild = 26200,
        RestorePoint = new RestorePointInfo(42, "MAUS", null),
        Entries =
        {
            new JournalEntry
            {
                ChangeId = "M06.taskview",
                ModuleId = "M06",
                ChangeTitle = "Vue des tâches",
                Key = SettingKey.Registry("HKCU", @"Software\X", "ShowTaskViewButton"),
                Before = null,
                ContainerExisted = false,
                After = SettingValue.Dword(0),
                State = EntryState.Applied,
            },
            new JournalEntry
            {
                ChangeId = "M06.multi",
                ModuleId = "M06",
                ChangeTitle = "Multi",
                Key = SettingKey.Registry("HKLM", @"Software\X", "Liste"),
                Before = new SettingValue(RegistryValueKind.MultiString, "a\0b"),
                After = SettingValue.Text("c"),
            },
        },
    };

    [Fact]
    public void Round_trips_a_session_through_a_protected_directory()
    {
        var protector = new Protector();
        var store = new FileJournalStore(_directory, protector);

        store.Save(Sample("20260925-100000-abcdef"));
        var loaded = store.Load("20260925-100000-abcdef")!;

        Assert.Equal(2, protector.Calls);
        Assert.Equal(42, loaded.RestorePoint!.SequenceNumber);
        Assert.Null(loaded.Entries[0].Before);
        Assert.False(loaded.Entries[0].ContainerExisted);
        Assert.Equal(EntryState.Applied, loaded.Entries[0].State);
        Assert.Equal(SettingKind.Registry, loaded.Entries[0].Key.Kind);
        Assert.Equal(["a", "b"], (string[])loaded.Entries[1].Before!.ToRegistryObject());
        Assert.Single(store.List());
    }

    /// <summary>Fichier écrit par la 0.8.5, recopié tel quel : ce qui est sur le disque des utilisateurs doit rester lisible et annulable.</summary>
    private const string Session085 = """
        {
          "id": "20261030-100000-abcdef",
          "createdAt": "2026-10-30T10:00:00+00:00",
          "mausVersion": "0.8.5",
          "windowsBuild": 26200,
          "restorePointNote": "Point de restauration non demandé par l'utilisateur.",
          "entries": [
            {
              "changeId": "M06.taskview",
              "moduleId": "M06",
              "changeTitle": "Vue des tâches",
              "key": { "kind": "Registry", "hive": "HKCU", "path": "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "name": "ShowTaskViewButton", "spiGet": 0, "spiSet": 0, "spiUseUiParam": false },
              "before": { "kind": "DWord", "data": "1" },
              "containerExisted": true,
              "after": { "kind": "DWord", "data": "0" },
              "state": "Applied",
              "appliedAt": "2026-10-30T10:00:01+00:00"
            },
            {
              "changeId": "M06.widgets",
              "moduleId": "M06",
              "changeTitle": "Widgets",
              "key": { "kind": "Registry", "hive": "HKLM", "path": "SOFTWARE\\Policies\\Microsoft\\Dsh", "name": "AllowNewsAndInterests", "spiGet": 0, "spiSet": 0, "spiUseUiParam": false },
              "containerExisted": false,
              "after": { "kind": "DWord", "data": "0" },
              "state": "Applied",
              "appliedAt": "2026-10-30T10:00:02+00:00"
            }
          ]
        }
        """;

    [Fact]
    public void A_session_written_by_0_8_5_is_read_and_undone()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "20261030-100000-abcdef.json"), Session085);
        var store = new FileJournalStore(_directory, new Protector());
        const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string Dsh = @"SOFTWARE\Policies\Microsoft\Dsh";
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", 0)
            .Set(RegistryHive.LocalMachine, Dsh, "AllowNewsAndInterests", 0);

        var session = store.Load("20261030-100000-abcdef")!;

        Assert.True(session.CanRevert);
        Assert.Null(session.UserSid);
        Assert.Equal("1", session.Entries[0].Before!.Data);
        Assert.Null(session.Entries[1].Before);
        Assert.False(session.Entries[1].ContainerExisted);

        // Séance sans compte noté : elle s'annule comme avant, quel que soit le compte actuel.
        var audit = TestContext.Create(registry, hardware: new Maus.Core.Hardware.HardwareProfile { FormFactor = Maus.Core.Hardware.FormFactor.Desktop });
        var reverted = new FixEngine(TestFixContext.Create(audit, registry, journal: store, userSid: "S-1-5-21-1-1002")).Revert(session.Id);

        Assert.True(reverted.Completed, string.Join(" ; ", reverted.Entries.Select(e => e.Message)));
        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton"));
        Assert.False(registry.KeyExists(RegistryHive.LocalMachine, Dsh));
        Assert.False(store.Load(session.Id)!.CanRevert);
    }

    /// <summary>
    /// Journaux écrits par le code de la 0.8.8.1 sur un PC simulé, puis recopiés tels quels : une correction par sorte de réglage et
    /// par type de valeur ; et une séance où MAUS s'est arrêté pendant une écriture, puis où une correction a été annulée. C'est ce qui
    /// est sur le disque des utilisateurs : ces fichiers ne se modifient jamais, c'est le code qui doit continuer à les lire.
    /// </summary>
    private const string Session0881 = "journal-0.8.8.1.json";

    private const string Interrupted0881 = "journal-0.8.8.1-interrompu.json";
    private const string Account0881 = "S-1-5-21-1-1001";

    private const string AdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ThemesKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string GameBarKey = @"Software\Microsoft\GameBar";
    private const string UpdateKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string UpdateServiceKey = @"SYSTEM\CurrentControlSet\Services\wuauserv";
    private const string FastStartupKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";

    /// <summary>Range un journal publié dans le dossier du test, sous le nom que MAUS lui avait donné.</summary>
    private (FileJournalStore Store, JournalSession Session) OpenPublished(string file)
    {
        var text = PublishedList.ReadText(file);
        var id = JsonNode.Parse(text)!["id"]!.GetValue<string>();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, id + ".json"), text);
        var store = new FileJournalStore(_directory, new Protector());
        var session = store.Load(id);
        Assert.True(session is not null, $"{file} n'est plus lisible : les corrections déjà faites chez les utilisateurs ne pourraient plus être annulées.");
        return (store, session!);
    }

    /// <summary>Ce que le journal publié contient et que la relecture a perdu ou changé. Un champ en plus n'est pas une perte.</summary>
    private static IEnumerable<string> Lost(JsonNode? published, JsonNode? now, string at) => (published, now) switch
    {
        (JsonObject before, JsonObject after) => before.SelectMany(field => Lost(field.Value, after[field.Key], $"{at}.{field.Key}")),
        (JsonArray before, JsonArray after) when before.Count == after.Count => before.SelectMany((item, i) => Lost(item, after[i], $"{at}[{i}]")),
        _ => JsonNode.DeepEquals(published, now) ? [] : [at],
    };

    [Theory]
    [InlineData(Session0881)]
    [InlineData(Interrupted0881)]
    public void Everything_written_by_0_8_8_1_is_read_and_kept(string file)
    {
        var (store, session) = OpenPublished(file);

        store.Save(session);

        var kept = File.ReadAllText(Path.Combine(_directory, session.Id + ".json"));
        var lost = Lost(JsonNode.Parse(PublishedList.ReadText(file)), JsonNode.Parse(kept), "séance").ToList();
        Assert.True(lost.Count == 0, "Un champ du journal publié n'est plus relu. Garder son nom et son sens ; ne pas modifier le fichier publié.\n" + string.Join("\n", lost));
    }

    /// <summary>Le PC simulé de <see cref="Session0881"/>, avant ou après les corrections de cette séance.</summary>
    private sealed class PcOfSession0881 : IPowerSchemeAccessor
    {
        private static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
        private static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        private static readonly string[] UpdateServers = ["http://wsus.example", "http://wsus2.example"];
        private Guid _scheme;

        public PcOfSession0881(bool corrected)
        {
            byte[] startup = [corrected ? (byte)3 : (byte)2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
            Registry
                .Set(RegistryHive.CurrentUser, AdvancedKey, "ShowTaskViewButton", corrected ? 0 : 1)
                .Set(RegistryHive.CurrentUser, StartupKey, "Exemple", startup)
                .Set(RegistryHive.LocalMachine, UpdateServiceKey, "Start", corrected ? 3 : 4)
                .EnsureKey(RegistryHive.LocalMachine, UpdateKey);
            if (corrected)
            {
                Registry
                    .Set(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0)
                    .Set(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "LimitDiagnosticLogCollection", 1)
                    .Set(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "LimitDumpCollection", 1);
            }
            else
            {
                Registry
                    .SetTyped(RegistryHive.LocalMachine, UpdateKey, "WUServer", UpdateServers, RegistryValueKind.MultiString)
                    .SetTyped(RegistryHive.LocalMachine, UpdateKey, "WUStatusServer", new byte[] { 0x01, 0xAB }, RegistryValueKind.None)
                    .SetTyped(RegistryHive.LocalMachine, UpdateKey, "TargetReleaseVersion", 1L, RegistryValueKind.QWord)
                    .SetTyped(RegistryHive.LocalMachine, UpdateKey, "TargetReleaseVersionInfo", "%VERSION%", RegistryValueKind.ExpandString)
                    .Set(RegistryHive.LocalMachine, UpdateKey, "ProductVersion", "Windows 11");
            }

            Parameters.Values[SpiGet.DragFullWindows] = corrected;
            Parameters.Values[SpiGet.MenuAnimation] = !corrected;
            Parameters.MinimizeAnimation = !corrected;
            _scheme = corrected ? HighPerformance : Balanced;
            Tasks = new FakeScheduledTasks(new Dictionary<string, object?> { ["TaskPath"] = @"\Exemple\", ["TaskName"] = "Mise à jour", ["State"] = corrected ? 1L : 3L });
        }

        public FakeRegistry Registry { get; } = new();

        public FakeSystemParameters Parameters { get; } = new();

        public FakeScheduledTasks Tasks { get; }

        public Guid? GetActiveScheme() => _scheme;

        public bool SetActiveScheme(Guid scheme)
        {
            _scheme = scheme;
            return true;
        }

        public FixEngine EngineFor(IJournalStore journal, string? account) => new(TestFixContext.Create(
            TestContext.Create(Registry, parameters: Parameters), Registry, Parameters, journal, power: this, tasks: Tasks, userSid: account));

        /// <summary>Réglages du profil de la personne.</summary>
        public IReadOnlyList<string> Profile() =>
        [
            .. Registry.Snapshot().Where(line => line.StartsWith("HKCU", StringComparison.Ordinal)),
            $"fenêtres {Parameters.GetBool(SpiGet.DragFullWindows)}, menus {Parameters.GetBool(SpiGet.MenuAnimation)}, réduction {Parameters.MinimizeAnimation}",
        ];

        /// <summary>Réglages communs à tout le PC.</summary>
        public IReadOnlyList<string> Machine() =>
        [
            .. Registry.Snapshot().Where(line => line.StartsWith("HKLM", StringComparison.Ordinal)),
            $"alimentation {_scheme}, tâche {Tasks.IsEnabled(@"\Exemple\", "Mise à jour")}",
        ];
    }

    [Fact]
    public void A_session_written_by_0_8_8_1_is_undone_for_every_kind_of_setting()
    {
        var (store, session) = OpenPublished(Session0881);
        var pc = new PcOfSession0881(corrected: true);
        var original = new PcOfSession0881(corrected: false);

        var reverted = pc.EngineFor(store, Account0881).Revert(session.Id);

        Assert.True(reverted.Completed, string.Join(" ; ", reverted.Entries.Select(e => e.Message)));
        Assert.Equal(16, reverted.Entries.Count);
        Assert.All(reverted.Entries, entry => Assert.True(entry.Status == RevertStatus.Reverted, $"{entry.Setting} : {entry.Message}"));
        Assert.Equal(original.Profile(), pc.Profile());
        Assert.Equal(original.Machine(), pc.Machine());
        Assert.False(store.Load(session.Id)!.CanRevert);
    }

    [Fact]
    public void Another_account_undoes_only_the_settings_of_the_whole_pc_in_a_session_written_by_0_8_8_1()
    {
        var (store, session) = OpenPublished(Session0881);
        var pc = new PcOfSession0881(corrected: true);
        var corrected = new PcOfSession0881(corrected: true);
        var original = new PcOfSession0881(corrected: false);

        var byAnother = pc.EngineFor(store, "S-1-5-21-1-1002").Revert(session.Id);

        // Le profil de la personne qui a fait la séance n'est pas touché, et reste annulable depuis son compte seulement.
        Assert.Equal(11, byAnother.Entries.Count(entry => entry.Status == RevertStatus.Reverted));
        Assert.Equal(5, byAnother.Entries.Count(entry => entry.Status == RevertStatus.WrongAccount));
        Assert.Equal(corrected.Profile(), pc.Profile());
        Assert.Equal(original.Machine(), pc.Machine());
        var left = store.Load(session.Id)!;
        Assert.False(left.CanRevertAs("S-1-5-21-1-1002"));
        Assert.True(left.CanRevertAs(Account0881));

        var byOwner = pc.EngineFor(store, Account0881).Revert(session.Id);

        Assert.All(byOwner.Entries, entry => Assert.Equal(RevertStatus.Reverted, entry.Status));
        Assert.Equal(original.Profile(), pc.Profile());
        Assert.Equal(original.Machine(), pc.Machine());
        Assert.False(store.Load(session.Id)!.CanRevert);
    }

    [Fact]
    public void An_interrupted_session_written_by_0_8_8_1_is_finished_by_undo()
    {
        var (store, session) = OpenPublished(Interrupted0881);
        Assert.Equal(
            [EntryState.Reverted, EntryState.RevertSkipped, EntryState.Failed, EntryState.RollbackFailed, EntryState.Failed, EntryState.Applied, EntryState.Pending],
            session.Entries.Select(e => e.State));
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, AdvancedKey, "ShowTaskViewButton", 1)
            .Set(RegistryHive.CurrentUser, ThemesKey, "EnableTransparency", 2)
            .Set(RegistryHive.CurrentUser, GameBarKey, "UseNexusForGameBarEnabled", 1)
            .EnsureKey(RegistryHive.LocalMachine, UpdateKey)
            .Set(RegistryHive.LocalMachine, UpdateKey + @"\AU", "UseWUServer", 1)
            .Set(RegistryHive.LocalMachine, FastStartupKey, "HiberbootEnabled", 0)
            .Set(RegistryHive.LocalMachine, UpdateServiceKey, "Start", 3);

        var reverted = new FixEngine(TestFixContext.Create(TestContext.Create(registry), registry, journal: store, userSid: Account0881)).Revert(session.Id);

        // Du dernier au premier : l'écriture interrompue, la correction en place et le retour arrière raté sont remis ; la valeur changée depuis reste.
        Assert.Equal(
            [("Start", RevertStatus.Reverted), ("HiberbootEnabled", RevertStatus.Reverted), ("WUServer", RevertStatus.Reverted), ("EnableTransparency", RevertStatus.ChangedSince)],
            reverted.Entries.Select(e => (e.Setting.Split('\\')[^1], e.Status)));
        Assert.Equal(4, registry.GetDword(RegistryHive.LocalMachine, UpdateServiceKey, "Start"));
        Assert.Equal(1, registry.GetDword(RegistryHive.LocalMachine, FastStartupKey, "HiberbootEnabled"));
        Assert.Equal("http://wsus.example", registry.GetString(RegistryHive.LocalMachine, UpdateKey, "WUServer"));
        Assert.Equal(2, registry.GetDword(RegistryHive.CurrentUser, ThemesKey, "EnableTransparency"));
        Assert.True(store.Load(session.Id)!.IsOnlyChangedSince);
    }

    [Fact]
    public void The_account_of_a_session_survives_the_file()
    {
        var store = new FileJournalStore(_directory, new Protector());
        store.Save(new JournalSession { Id = "20261102-100000-abcdef", CreatedAt = DateTimeOffset.UnixEpoch, UserSid = "S-1-5-21-1-1001" });

        Assert.Contains("\"userSid\": \"S-1-5-21-1-1001\"", File.ReadAllText(Path.Combine(_directory, "20261102-100000-abcdef.json")), StringComparison.Ordinal);
        Assert.Equal("S-1-5-21-1-1001", new FileJournalStore(_directory, new Protector()).Load("20261102-100000-abcdef")!.UserSid);
    }

    [Fact]
    public void Untrusted_files_are_ignored()
    {
        new FileJournalStore(_directory, new Protector()).Save(Sample("20260925-100000-abcdef"));
        var store = new FileJournalStore(_directory, new Protector(trusted: false));

        Assert.Null(store.Load("20260925-100000-abcdef"));
        Assert.Empty(store.List());

        // Pas lus, mais comptés et dits.
        var listing = store.Browse();
        Assert.Empty(listing.Sessions);
        Assert.Equal((0, 1), (listing.Unreadable, listing.Untrusted));
        Assert.Null(listing.UnreadableNotice);
        Assert.Contains("1 séance laissée de côté", listing.Notice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_folder_set_aside_is_told_from_the_note_in_the_new_protected_folder(bool journalExists)
    {
        var parent = Path.Combine(_directory, "MAUS");
        var journal = Path.Combine(parent, "journal");
        Directory.CreateDirectory(journalExists ? journal : parent);
        Assert.Null(new FileJournalStore(journal, new Protector()).Browse().Notice);
        var at = new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(1));

        SetAsideNote.Write(parent, at, _ => { });

        var listing = new FileJournalStore(journal, new Protector()).Browse();
        Assert.Equal(at, listing.FolderSetAsideAt);
        Assert.Contains("mis de côté", listing.Notice, StringComparison.Ordinal);
        Assert.Null(listing.UnreadableNotice);
        Assert.Equal(journalExists, Directory.Exists(journal));

        // Une note que MAUS n'a pas écrite, ou un dossier au nom ressemblant, ne fait rien dire.
        Assert.Null(new FileJournalStore(journal, new Protector(trusted: false)).Browse().FolderSetAsideAt);
        File.Delete(Path.Combine(parent, SetAsideNote.FileName));
        Directory.CreateDirectory(parent + ".douteux-0123");
        Assert.Null(new FileJournalStore(journal, new Protector()).Browse().Notice);
    }

    [Fact]
    public void The_latest_note_counts_and_an_impossible_one_does_not()
    {
        var parent = Path.Combine(_directory, "MAUS");
        var journal = Path.Combine(parent, "journal");
        Directory.CreateDirectory(journal);
        var at = new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);
        SetAsideNote.Write(parent, at, _ => { });
        SetAsideNote.Write(journal, at.AddDays(2), _ => { });
        Assert.Equal(at.AddDays(2), new FileJournalStore(journal, new Protector()).Browse().FolderSetAsideAt);

        File.WriteAllText(Path.Combine(journal, SetAsideNote.FileName), "autre chose");
        Assert.Equal(at, new FileJournalStore(journal, new Protector()).Browse().FolderSetAsideAt);
    }

    [Fact]
    public void The_effect_of_a_fix_is_kept_and_a_field_this_version_does_not_know_is_ignored()
    {
        var store = new FileJournalStore(_directory, new Protector());
        store.Save(new JournalSession
        {
            Id = "20261222-100000-abcdef",
            CreatedAt = DateTimeOffset.UnixEpoch,
            Entries =
            {
                new JournalEntry { ChangeId = "M09.hags", ModuleId = "M09", ChangeTitle = "Essai", Key = SettingKey.Registry("HKLM", @"SOFTWARE\X", "Y"), Effect = ChangeEffect.Restart },
            },
        });
        var path = Path.Combine(_directory, "20261222-100000-abcdef.json");
        var text = File.ReadAllText(path);
        Assert.Contains("\"effect\": \"Restart\"", text, StringComparison.Ordinal);
        Assert.Equal(ChangeEffect.Restart, store.Load("20261222-100000-abcdef")!.Entries.Single().Effect);

        // Une version plus ancienne lit de la même façon ce champ qu'elle ne connaît pas.
        File.WriteAllText(path, text.Replace("\"effect\"", "\"champFutur\"", StringComparison.Ordinal));
        Assert.Null(store.Load("20261222-100000-abcdef")!.Entries.Single().Effect);
    }

    [Theory]
    [InlineData(@"..\..\Windows\evil")]
    [InlineData("a/b")]
    [InlineData("")]
    public void Path_like_identifiers_are_rejected(string id)
    {
        Assert.Null(new FileJournalStore(_directory, new Protector()).Load(id));
    }

    private sealed class UnsafeFolder : IDirectoryProtector
    {
        public void EnsureProtected(string directory) => throw new JournalUnsafeException("dossier non sûr");

        public bool IsTrusted(string file) => throw new InvalidOperationException("rien ne doit être lu");

        public void ProtectFile(string file)
        {
        }
    }

    [Fact]
    public void Nothing_is_read_from_a_folder_that_cannot_be_protected()
    {
        new FileJournalStore(_directory, new Protector()).Save(Sample("20260925-100000-abcdef"));
        var store = new FileJournalStore(_directory, new UnsafeFolder());

        Assert.Throws<JournalUnsafeException>(() => store.Load("20260925-100000-abcdef"));
        Assert.Throws<JournalUnsafeException>(() => store.Browse());
    }

    [Fact]
    public void Reading_does_not_create_an_absent_folder()
    {
        var store = new FileJournalStore(_directory, new Protector());

        Assert.Null(store.Load("20260925-100000-abcdef"));
        Assert.Empty(store.List());
        Assert.False(Directory.Exists(_directory));
    }

    /// <summary>Protecteur qui juge le fichier sur les droits qu'une version précédente lui a laissés.</summary>
    private sealed class RightsOfAnEarlierVersion : IDirectoryProtector
    {
        public void EnsureProtected(string directory)
        {
        }

        public bool IsTrusted(string file)
        {
            var security = new System.Security.AccessControl.FileSecurity();
            security.SetSecurityDescriptorSddlForm("O:BAD:AI(A;ID;FA;;;SY)(A;ID;FA;;;BA)");
            return WindowsDirectoryProtector.IsTrustedFile(security, AtomicFile.LinkCount(file));
        }

        public void ProtectFile(string file)
        {
        }
    }

    [Fact]
    public void A_session_written_by_an_earlier_version_with_correct_rights_stays_readable()
    {
        new FileJournalStore(_directory, new Protector()).Save(Sample("20261030-100000-abcdef"));
        var store = new FileJournalStore(_directory, new RightsOfAnEarlierVersion());

        var loaded = store.Load("20261030-100000-abcdef");

        Assert.Equal("20261030-100000-abcdef", loaded!.Id);
        Assert.Single(store.Browse().Sessions);
    }

    [Fact]
    public void Corrupted_file_is_ignored()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "bad.json"), "{ pas du json");

        Assert.Empty(new FileJournalStore(_directory, new Protector()).List());
    }
}
