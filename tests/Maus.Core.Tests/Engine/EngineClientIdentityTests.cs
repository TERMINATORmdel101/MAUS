using System.Diagnostics;
using Maus.Core.Engine.Broker;

namespace Maus.Core.Tests.Engine;

public class EngineClientIdentityTests
{
    [Fact]
    public void This_process_is_the_same_program_as_itself()
    {
        using var check = EngineClientIdentity.Check(Environment.ProcessId);

        Assert.Equal(ClientIdentity.SameProgram, check.Identity);
    }

    [Fact]
    public void Another_program_is_recognised_as_another_program()
    {
        using var other = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            using var check = EngineClientIdentity.Check(other.Id);

            Assert.Equal(ClientIdentity.OtherProgram, check.Identity);
        }
        finally
        {
            other.Kill();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0x7FFFFFFC)]
    public void A_process_that_does_not_exist_is_unreadable(int processId)
    {
        using var check = EngineClientIdentity.Check(processId);

        Assert.Equal(ClientIdentity.Unreadable, check.Identity);
    }

    [Fact]
    public void A_process_that_has_ended_is_never_the_same_program()
    {
        int id;
        using (var ended = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!)
        {
            id = ended.Id;
            ended.Kill();
            ended.WaitForExit();
        }

        using var check = EngineClientIdentity.Check(id);

        Assert.NotEqual(ClientIdentity.SameProgram, check.Identity);
    }

    [Fact]
    public void The_same_file_reached_by_two_spellings_is_the_same_file()
    {
        var path = Environment.ProcessPath!;
        var dotted = Path.Combine(Path.GetDirectoryName(path)!, ".", Path.GetFileName(path));

        Assert.True(EngineClientIdentity.IsSameFile(path, path.ToUpperInvariant()));
        Assert.True(EngineClientIdentity.IsSameFile(path, dotted));
    }

    [Fact]
    public void Two_different_files_are_not_the_same_file()
    {
        var system = Environment.SystemDirectory;

        Assert.False(EngineClientIdentity.IsSameFile(Path.Combine(system, "ping.exe"), Path.Combine(system, "where.exe")));
        Assert.False(EngineClientIdentity.IsSameFile(Environment.ProcessPath!, Path.Combine(system, "ping.exe")));
        Assert.False(EngineClientIdentity.IsSameFile(Path.Combine(system, "absent-" + Guid.NewGuid().ToString("N") + ".exe"), Path.Combine(system, "ping.exe")));
    }
}
