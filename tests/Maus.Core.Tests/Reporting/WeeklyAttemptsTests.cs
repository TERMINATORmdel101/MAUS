using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

public sealed class WeeklyAttemptsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("maus-passages-").FullName;

    private string FilePath => Path.Combine(_folder, "sous-dossier", "weekly-attempts.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly DateTimeOffset At = new(2026, 11, 2, 12, 0, 0, 123, TimeSpan.FromHours(1));

    [Fact]
    public void A_complete_audit_leaves_no_trace()
    {
        var attempts = new WeeklyAttempts(FilePath);

        attempts.Start(At);
        attempts.Finish(At, At.AddMinutes(4), []);

        Assert.Empty(attempts.Load());
    }

    [Fact]
    public void An_interrupted_audit_and_an_incomplete_one_stay_apart()
    {
        var attempts = new WeeklyAttempts(FilePath);

        attempts.Start(At);
        attempts.Start(At.AddDays(7));
        attempts.Finish(At.AddDays(7), At.AddDays(7).AddMinutes(4), ["Réparation", "Mises à jour"]);

        var kept = new WeeklyAttempts(FilePath).Load();
        Assert.Equal([At, At.AddDays(7)], kept.Select(a => a.At));
        Assert.Null(kept[0].Unchecked);
        Assert.Null(kept[0].EndedAt);
        Assert.Equal(At.AddDays(7).AddMinutes(4), kept[1].EndedAt);
        Assert.Equal(["Réparation", "Mises à jour"], kept[1].Unchecked);
    }

    [Fact]
    public void An_end_before_the_start_is_not_kept()
    {
        var attempts = new WeeklyAttempts(FilePath);

        attempts.Finish(At, At.AddDays(-1), ["Réparation"]);

        Assert.Null(Assert.Single(attempts.Load()).EndedAt);
    }

    [Theory]
    [InlineData("abîmé")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{"At":"2190-01-01T00:00:00+00:00","Unchecked":[]}]""")]
    public void A_damaged_file_says_nothing_and_never_stops_the_audit(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);
        var attempts = new WeeklyAttempts(FilePath, _ => { });

        Assert.Empty(attempts.Load());

        attempts.Finish(At, At.AddMinutes(4), []);
        attempts.Start(At);
        Assert.Single(attempts.Load());
    }
}
