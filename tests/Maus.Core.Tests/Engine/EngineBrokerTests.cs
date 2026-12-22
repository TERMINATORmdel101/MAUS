using System.IO.Pipes;
using System.Text.Json;
using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M14Display;
using Maus.Core.Modules.M19Backup;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Microsoft.Win32;

namespace Maus.Core.Tests.Engine;

/// <summary>
/// Canal privé entre l'interface et le moteur (0.8.0) : vrai serveur, vrai client, vrai canal nommé, moteur local branché
/// sur un registre simulé et le module M06 (effets visuels, corrigeable).
/// </summary>
public sealed class EngineBrokerTests
{
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private static (LocalMausEngine Engine, FakeRegistry Registry, InMemoryJournalStore Journal) Local()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", 1);
        var parameters = new FakeSystemParameters { MinimizeAnimation = true };
        parameters.Values[SpiGet.MenuAnimation] = true;
        var journal = new InMemoryJournalStore();
        var audit = TestContext.Create(registry, parameters: parameters, elevated: true);
        var engine = new LocalMausEngine(
            new AuditEngine([new VisualEffectsModule()]),
            () => audit,
            context => TestFixContext.Create(context, registry, parameters, journal, new FakeSystemRestore(), new FakeNotifier(), false),
            new MemoryPreferences(),
            journal);
        return (engine, registry, journal);
    }

    private static async Task<T> WithServer<T>(IMausEngine engine, Func<RemoteMausEngine, Task<T>> use, int? clientProcessId = null, EngineKey? clientKey = null)
    {
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        var key = EngineKey.Create();
        using var stop = new CancellationTokenSource();
        var server = new EngineServer(engine, name, clientProcessId ?? Environment.ProcessId, key.Fingerprint())
        {
            // Un autre processus désigné exprès : l'essai porte alors sur la connexion, pas sur l'identité du programme.
            IdentifyClient = clientProcessId is null ? EngineClientIdentity.Check : _ => new ClientCheck(ClientIdentity.SameProgram),
        }.RunAsync(stop.Token);
        try
        {
            return await use(new RemoteMausEngine(name, Environment.ProcessId, clientKey ?? key));
        }
        finally
        {
            await stop.CancelAsync();
            await server;
        }
    }

    [Fact]
    public async Task Audit_plan_apply_and_revert_go_through_the_channel()
    {
        var (local, registry, _) = Local();
        using var _ = local;
        var progressed = new List<string>();

        await WithServer(local, async remote =>
        {
            var ping = await remote.PingAsync(CancellationToken.None);
            Assert.Equal(Environment.ProcessId, ping.ProcessId);

            var run = await remote.RunAuditAsync(new SyncProgress<ModuleResult>(r => progressed.Add(r.ModuleId)), CancellationToken.None);
            Assert.Equal(["M06"], progressed);
            Assert.Contains(run.Results.Single().Findings, f => f.Id == "M06.taskview" && f.Status == FindingStatus.Improvable);

            var plan = await remote.PlanAsync(CancellationToken.None);
            Assert.Contains(plan, c => c.Id == "M06.taskview");

            var applied = await remote.ApplyAsync(["M06.taskview"], new ApplyOptions { CreateRestorePoint = false }, CancellationToken.None);
            Assert.Equal(ChangeStatus.Applied, applied.Changes.Single().Status);
            Assert.Equal(0, registry.GetDword(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton"));

            var listing = await remote.BrowseJournalAsync(CancellationToken.None);
            var reverted = await remote.RevertAsync(listing.Sessions.Single().Id, null, false, CancellationToken.None);
            Assert.Contains(reverted.Entries, e => e.Status == RevertStatus.Reverted);
            Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton"));
            return true;
        });
    }

    /// <summary>
    /// Moteur sous un autre compte administrateur (compte standard élevé avec le mot de passe d'un autre) : les constats lus dans
    /// le profil de ce compte sont gris, jamais présentés comme ceux de l'utilisateur, dès leur arrivée ; aucune correction de
    /// profil n'est proposée ; une correction commune au PC (stratégie des Widgets) reste proposée et s'applique.
    /// </summary>
    [Fact]
    public async Task Under_another_account_profile_findings_are_set_aside_and_machine_fixes_stay()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", 1);
        var parameters = new FakeSystemParameters { MinimizeAnimation = true };
        var journal = new InMemoryJournalStore();
        var audit = TestContext.Create(registry, parameters: parameters, elevated: true, packages: new FakePackages().Add("MicrosoftWindows.Client.WebExperience"));
        using var engine = new LocalMausEngine(
            new AuditEngine([new VisualEffectsModule()]),
            () => audit,
            context => TestFixContext.Create(context, registry, parameters, journal, new FakeSystemRestore(), new FakeNotifier(), elevatedAsAnotherUser: true),
            new MemoryPreferences(),
            journal);
        var progressed = new List<ModuleResult>();

        var run = await engine.RunAuditAsync(new SyncProgress<ModuleResult>(progressed.Add), CancellationToken.None);

        Assert.True(run.Snapshot.ElevatedAsAnotherUser);
        foreach (var findings in new[] { run.Results.Single().Findings, progressed.Single().Findings })
        {
            var taskView = findings.Single(f => f.Id == "M06.taskview");
            Assert.Equal(FindingStatus.Unknown, taskView.Status);
            Assert.False(taskView.Fixable);
            Assert.Null(taskView.Current);
            Assert.Contains("pas dans le vôtre", taskView.Explanation, StringComparison.Ordinal);
            Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M06.minimize-animation").Status);
            Assert.Equal(FindingStatus.Improvable, findings.Single(f => f.Id == "M06.widgets").Status);
        }

        var plan = await engine.PlanAsync(CancellationToken.None);
        Assert.DoesNotContain(plan, c => c.IsUserScoped);
        Assert.Contains(plan, c => c.Id == "M06.widgets");

        var applied = await engine.ApplyAsync(["M06.widgets"], new ApplyOptions { CreateRestorePoint = false }, CancellationToken.None);
        Assert.Equal(ChangeStatus.Applied, applied.Changes.Single().Status);
        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton"));
    }

    /// <summary>
    /// Même cas, pour les constats de profil que MAUS ne corrige pas : sauvegarde des fichiers, proxy, options graphiques. Un réglage déjà
    /// correct dans cet autre profil n'est pas compté comme conforme non plus. Le proxy système vaut pour tout le PC : il reste signalé.
    /// </summary>
    [Theory]
    [InlineData(false, false, FindingStatus.Unknown)]
    [InlineData(true, false, FindingStatus.Unknown)]
    [InlineData(false, true, FindingStatus.Problem)]
    [InlineData(true, true, FindingStatus.Problem)]
    public async Task Under_another_account_profile_findings_without_a_fix_are_set_aside_too(bool profileProxy, bool systemProxy, FindingStatus expected)
    {
        var pc = new Modules.M01Audit.M01Pc();
        pc.Registry.Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.InternetSettings, "ProxyServer", "127.0.0.1:8080")
            .Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.InternetSettings, "ProxyEnable", profileProxy ? 1 : 0)
            .Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", 0);
        pc.Proxy.Value = systemProxy ? new WinHttpProxy(WinHttpProxyKind.Proxy, "10.0.0.1:3128") : new WinHttpProxy(WinHttpProxyKind.Direct);
        var audit = pc.CreateContext();
        var journal = new InMemoryJournalStore();

        async Task<IReadOnlyList<Finding>> RunAsync(bool another)
        {
            using var engine = new LocalMausEngine(
                new AuditEngine([pc.Module, new VisualEffectsModule(), new DisplayModule(), new BackupModule()]),
                () => audit,
                context => TestFixContext.Create(context, pc.Registry, journal: journal, elevatedAsAnotherUser: another),
                new MemoryPreferences(),
                journal);
            var run = await engine.RunAuditAsync(null, CancellationToken.None);
            return [.. run.Results.SelectMany(r => r.Findings)];
        }

        var own = await RunAsync(another: false);
        Assert.Equal(FindingStatus.Warning, own.Single(f => f.Id == "M19.personal-files").Status);
        Assert.Equal(profileProxy || systemProxy ? FindingStatus.Problem : FindingStatus.Ok, own.Single(f => f.Id == "M01.proxy").Status);
        Assert.Equal(FindingStatus.Ok, own.Single(f => f.Id == "M06.taskview").Status);

        var other = await RunAsync(another: true);
        foreach (var id in new[] { "M19.personal-files", "M14.windows-graphics-settings", "M06.taskview", "M01.winlogon", "M01.unsigned-startup" })
        {
            var finding = other.Single(f => f.Id == id);
            Assert.Equal(FindingStatus.Unknown, finding.Status);
            Assert.Null(finding.Current);
            Assert.Contains("pas dans le vôtre", finding.Explanation, StringComparison.Ordinal);
        }

        // Ce que le PC entier a de réglé reste jugé, sans rien reprendre de l'autre profil.
        Assert.Equal(own.Single(f => f.Id == "M19.restore-points").Status, other.Single(f => f.Id == "M19.restore-points").Status);
        var proxy = other.Single(f => f.Id == "M01.proxy");
        Assert.Equal(expected, proxy.Status);
        Assert.DoesNotContain("127.0.0.1", proxy.Current ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(systemProxy, proxy.Current?.Contains("10.0.0.1:3128", StringComparison.Ordinal) == true);
    }

    /// <summary>Ce qui se lance pour tout le PC et le logiciel de sauvegarde installé pour tous restent dits, sans rien prendre du profil.</summary>
    [Fact]
    public async Task Under_another_account_what_the_whole_pc_starts_is_still_reported()
    {
        const string backup = Maus.Core.Platform.InstalledPrograms.UninstallPath + @"\{logiciel}";
        var pc = new Modules.M01Audit.M01Pc();
        pc.Registry.Set(RegistryHive.LocalMachine, Modules.M01Audit.M01Pc.Winlogon, "Shell", "explorer.exe, commun.exe")
            .Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.Winlogon, "Shell", "profil.exe")
            .Set(RegistryHive.LocalMachine, Modules.M01Audit.M01Pc.HklmRun, "Commun", @"C:\Outils\commun.exe")
            .Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.HkcuRun, "Profil", @"C:\Outils\profil.exe")
            .Set(RegistryHive.LocalMachine, backup, "DisplayName", "Macrium Reflect Free Edition");
        pc.Files.AddFile(@"C:\Outils\commun.exe").AddFile(@"C:\Outils\profil.exe");
        pc.Signatures.Statuses[@"C:\Outils\commun.exe"] = Maus.Core.Modules.M01Audit.SignatureStatus.Unsigned;
        pc.Signatures.Statuses[@"C:\Outils\profil.exe"] = Maus.Core.Modules.M01Audit.SignatureStatus.Unsigned;
        var audit = pc.CreateContext();
        var journal = new InMemoryJournalStore();

        async Task<Dictionary<string, Finding>> RunAsync(bool another)
        {
            using var engine = new LocalMausEngine(
                new AuditEngine([pc.Module, new BackupModule()]),
                () => audit,
                context => TestFixContext.Create(context, pc.Registry, journal: journal, elevatedAsAnotherUser: another),
                new MemoryPreferences(),
                journal);
            var run = await engine.RunAuditAsync(null, CancellationToken.None);
            return run.Results.SelectMany(r => r.Findings).ToDictionary(f => f.Id, StringComparer.Ordinal);
        }

        var own = await RunAsync(another: false);
        Assert.Contains("profil.exe", own["M01.winlogon"].Current, StringComparison.Ordinal);
        Assert.StartsWith("2 programme(s) non signé(s)", own["M01.unsigned-startup"].Current, StringComparison.Ordinal);

        var other = await RunAsync(another: true);
        Assert.Equal(FindingStatus.Problem, other["M01.winlogon"].Status);
        Assert.Equal("Shell = explorer.exe, commun.exe", other["M01.winlogon"].Current);
        Assert.StartsWith("1 programme(s) non signé(s) : Commun", other["M01.unsigned-startup"].Current, StringComparison.Ordinal);
        Assert.DoesNotContain("Profil", other["M01.unsigned-startup"].Current, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Info, other["M19.personal-files"].Status);
        Assert.Contains("Macrium Reflect", other["M19.personal-files"].Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_changes_are_ignored_and_bad_identifiers_or_operations_are_refused()
    {
        var (local, registry, _) = Local();
        using var _ = local;

        await WithServer(local, async remote =>
        {
            await remote.RunAuditAsync(null, CancellationToken.None);

            // Le moteur reprend les corrections dans son propre plan : un identifiant qu'il ne propose pas n'écrit rien.
            var applied = await remote.ApplyAsync(["M06.inventee"], new ApplyOptions { CreateRestorePoint = false }, CancellationToken.None);
            Assert.Empty(applied.Changes);
            Assert.Contains("ne propose plus celles que vous avez choisies", applied.BlockedReason, StringComparison.Ordinal);
            Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton"));

            await Assert.ThrowsAsync<EngineException>(() => remote.LoadSessionAsync(@"..\..\Windows\win.ini", CancellationToken.None));
            return true;
        });
    }

    [Fact]
    public async Task Preferences_are_read_and_saved_by_the_engine()
    {
        var (local, _, _) = Local();
        using var _ = local;

        await WithServer(local, async remote =>
        {
            var store = new EnginePreferencesStore(remote);
            store.Update(p => p with { GameBarProfile = 2 });
            Assert.Equal(2, store.Load().GameBarProfile);
            return true;
        });
    }

    [Fact]
    public async Task A_connection_from_another_process_is_refused()
    {
        var (local, _, _) = Local();
        using var _ = local;

        // Le moteur attend un autre processus que celui des tests : il ferme la connexion sans répondre.
        await WithServer(local, async remote =>
        {
            await Assert.ThrowsAsync<EngineException>(() => remote.PingAsync(CancellationToken.None));
            return true;
        }, clientProcessId: 4);
    }

    [Fact]
    public async Task The_client_refuses_a_channel_held_by_another_process()
    {
        var (local, _, _) = Local();
        using var _ = local;
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        var key = EngineKey.Create();
        var server = new EngineServer(local, name, Environment.ProcessId, key.Fingerprint()).RunAsync(stop.Token);

        // L'interface attend le moteur qu'elle a lancé (autre identifiant) : elle ne se sert pas de ce canal.
        var remote = new RemoteMausEngine(name, serverProcessId: 4, key);
        await Assert.ThrowsAsync<EngineException>(() => remote.PingAsync(CancellationToken.None));

        await stop.CancelAsync();
        await server;
    }

    [Fact]
    public async Task A_client_without_the_engine_key_is_refused()
    {
        var (local, _, _) = Local();
        using var _ = local;

        // Bon processus, mauvaise clé : son empreinte n'est pas celle que le moteur a reçue à son lancement.
        await WithServer(local, async remote =>
        {
            await Assert.ThrowsAsync<EngineException>(() => remote.PingAsync(CancellationToken.None));
            return true;
        }, clientKey: EngineKey.Create());
    }

    [Fact]
    public async Task The_engine_accepts_only_the_key_whose_fingerprint_it_received_at_launch()
    {
        var (local, _, _) = Local();
        using var _ = local;
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        var key = EngineKey.Create();
        using var stop = new CancellationTokenSource();
        var server = new EngineServer(local, name, Environment.ProcessId, key.Fingerprint()).RunAsync(stop.Token);
        try
        {
            var ping = key.SignRequest(JsonSerializer.SerializeToUtf8Bytes(new EngineRequest("ping", "fr", Sequence: 1), EngineProtocol.Json));

            // Avant la présentation de la clé, même une demande bien signée est refusée.
            Assert.Null(await RawCallAsync(name, ping));

            // Une autre clé que celle de l'empreinte reçue au lancement est refusée ; la bonne est acceptée.
            Assert.Null(await RawCallAsync(name, EngineKey.Create().Introduction()));
            var welcome = await RawCallAsync(name, key.Introduction());
            Assert.NotNull(welcome);
            Assert.True(key.VerifyResponse(0, welcome));
            Assert.NotNull(await RawCallAsync(name, ping));
        }
        finally
        {
            await stop.CancelAsync();
            await server;
        }
    }

    [Fact]
    public async Task A_replayed_or_modified_request_is_refused_and_answers_are_bound_to_their_request()
    {
        var (local, _, _) = Local();
        using var _ = local;
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        var key = EngineKey.Create();
        using var stop = new CancellationTokenSource();
        var server = new EngineServer(local, name, Environment.ProcessId, key.Fingerprint()).RunAsync(stop.Token);
        try
        {
            Assert.NotNull(await RawCallAsync(name, key.Introduction()));
            var ping = key.SignRequest(JsonSerializer.SerializeToUtf8Bytes(new EngineRequest("ping", "fr", Sequence: 1), EngineProtocol.Json));

            // Première fois : servie, et la réponse est signée pour la demande n° 1 seulement.
            var answer = await RawCallAsync(name, ping);
            Assert.NotNull(answer);
            Assert.True(key.VerifyResponse(1, answer));
            Assert.False(key.VerifyResponse(2, answer));

            // Même message renvoyé tel quel : refusé sans réponse.
            Assert.Null(await RawCallAsync(name, ping));

            // Texte modifié après la signature (autre numéro) : refusé sans réponse.
            var modified = ping with { Body = JsonSerializer.SerializeToUtf8Bytes(new EngineRequest("ping", "fr", Sequence: 2), EngineProtocol.Json) };
            Assert.NotEqual(ping.Body, modified.Body);
            Assert.Null(await RawCallAsync(name, modified));

            // Nouveau numéro, bien signé : servi (deux refus seulement, sous le seuil d'arrêt par sécurité).
            var next = key.SignRequest(JsonSerializer.SerializeToUtf8Bytes(new EngineRequest("ping", "fr", Sequence: 2), EngineProtocol.Json));
            Assert.NotNull(await RawCallAsync(name, next));
        }
        finally
        {
            await stop.CancelAsync();
            await server;
        }
    }

    [Fact]
    public async Task After_three_refused_connections_the_engine_stops_by_itself_and_says_why()
    {
        var (local, _, _) = Local();
        using var _ = local;
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        var key = EngineKey.Create();

        // Le moteur attend un autre processus que celui des tests : chaque connexion est refusée. L'identité du programme
        // désigné est tenue pour bonne, pour que l'essai porte sur les connexions.
        var engine = new EngineServer(local, name, clientProcessId: 4, key.Fingerprint()) { IdentifyClient = _ => new ClientCheck(ClientIdentity.SameProgram) };
        var server = engine.RunAsync(CancellationToken.None);
        for (var attempt = 1; attempt <= EngineServer.MaxRefusals; attempt++)
        {
            Assert.False(engine.StoppedForSecurity);
            Assert.Null(await RawCallAsync(name, key.Introduction()));
        }

        var stopped = await Task.WhenAny(server, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(server, stopped);
        Assert.True(engine.StoppedForSecurity);
    }

    /// <summary>Envoie un message brut au moteur et lit sa première réponse, ou <c>null</c> s'il ferme sans répondre.</summary>
    private static async Task<SignedMessage?> RawCallAsync(string name, SignedMessage message)
    {
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        try
        {
            await EngineProtocol.WriteAsync(pipe, message, CancellationToken.None);
            return await EngineProtocol.ReadAsync(pipe, CancellationToken.None);
        }
        catch (IOException)
        {
            // Le moteur a déjà fermé la connexion (refus avant même de lire) : aucune réponse.
            return null;
        }
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class MemoryPreferences : IPreferencesStore
    {
        private UserPreferences _value = UserPreferences.Default;

        public UserPreferences Load() => _value;

        public void Save(UserPreferences preferences) => _value = preferences;
    }
}
