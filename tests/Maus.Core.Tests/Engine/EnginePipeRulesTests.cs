using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Maus.Core.Engine.Broker;

namespace Maus.Core.Tests.Engine;

public class EnginePipeRulesTests
{
    private static readonly SecurityIdentifier Engine = new("S-1-5-21-1-2-3-500");

    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    private static List<PipeAccessRule> Rules(string? session, bool administratorsCreateInstances = false) =>
        EngineServer.PipeRules(Engine, session, administratorsCreateInstances).GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();

    /// <summary>
    /// Z1-03 : moteur lancé par l'autorisation de Windows. Le compte du moteur est aussi celui des programmes sans droits de
    /// l'utilisateur : il lit et écrit, mais seul le groupe Administrateurs, actif dans le moteur et seulement là, crée une instance.
    /// </summary>
    [Fact]
    public void An_elevated_engine_leaves_new_instances_to_the_administrators_group_only()
    {
        var rules = Rules(null, administratorsCreateInstances: true);

        Assert.Equal(3, rules.Count);
        var engine = rules.Single(r => r.IdentityReference.Value == Engine.Value);
        Assert.Equal(PipeAccessRights.ReadWrite, engine.PipeAccessRights & ~PipeAccessRights.Synchronize);
        Assert.Equal(0, (int)(engine.PipeAccessRights & PipeAccessRights.CreateNewInstance));
        var administrators = rules.Single(r => r.IdentityReference.Value == Administrators.Value);
        Assert.Equal(AccessControlType.Allow, administrators.AccessControlType);
        Assert.Equal(PipeAccessRights.CreateNewInstance, administrators.PipeAccessRights & ~PipeAccessRights.Synchronize);
        Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Value == "S-1-5-2");
    }

    /// <summary>
    /// Sur un vrai canal : avec la règle d'un moteur élevé, un client qui ne fait que lire et écrire (l'interface sans droits) se
    /// connecte et échange toujours ; un programme sans droits ne peut plus créer d'instance du canal, le moteur élevé si. Le test
    /// passe dans les deux cas : sur ce PC sans droits, et sur GitHub Actions, où les tests tournent en administrateur.
    /// </summary>
    [Fact]
    public async Task On_a_real_pipe_the_interface_still_connects_and_only_an_administrator_adds_an_instance()
    {
        using var self = WindowsIdentity.GetCurrent();
        var administratorsActive = new WindowsPrincipal(self).IsInRole(Administrators);
        var rules = EngineServer.PipeRules(self.User!, null, administratorsCreateInstances: true);
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        NamedPipeServerStream Instance(PipeOptions first) => NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | first, 0, 0, rules);

        await using var server = Instance(PipeOptions.FirstPipeInstance);
        var connected = server.WaitForConnectionAsync(CancellationToken.None);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        await connected.WaitAsync(TimeSpan.FromSeconds(10));
        var buffer = new byte[1];
        var read = server.ReadAsync(buffer, CancellationToken.None).AsTask();
        await client.WriteAsync(new byte[] { 42 }, CancellationToken.None);
        await read.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(42, buffer[0]);

        if (administratorsActive)
        {
            await using var second = Instance(PipeOptions.None);
        }
        else
        {
            Assert.Throws<UnauthorizedAccessException>(() => Instance(PipeOptions.None).Dispose());
        }
    }

    [Fact]
    public void The_person_at_the_screen_of_an_elevated_engine_still_only_reads_and_writes()
    {
        const string person = "S-1-5-21-1-2-3-1001";

        var rule = Rules(person, administratorsCreateInstances: true).Single(r => r.IdentityReference.Value == person);

        Assert.Equal(PipeAccessRights.ReadWrite, rule.PipeAccessRights & ~PipeAccessRights.Synchronize);
    }

    [Fact]
    public void Same_account_gets_no_extra_rule()
    {
        Assert.Equal(2, Rules(Engine.Value).Count);
        Assert.Equal(2, Rules(null).Count);
        Assert.Contains(Rules(null), r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Value == "S-1-5-2");
    }

    [Fact]
    public void The_person_at_the_screen_only_reads_and_writes()
    {
        const string person = "S-1-5-21-1-2-3-1001";

        var rule = Rules(person).Single(r => r.IdentityReference.Value == person);

        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.Equal(PipeAccessRights.ReadWrite, rule.PipeAccessRights & ~PipeAccessRights.Synchronize);
        Assert.Equal(0, (int)(rule.PipeAccessRights & PipeAccessRights.CreateNewInstance));
    }
}
