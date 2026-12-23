using Maus.Core.Follow;
using Maus.Core.Modules.M02Repair;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Follow;

/// <summary>Dernières réparations de Windows : les messages des outils, bornés et masqués, relus même après une retouche du fichier.</summary>
public sealed class RepairRunsTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 11, 20, 18, 30, 0, TimeSpan.Zero);

    private static readonly PrivacyFilter NoNames = new(null, null, null);

    private readonly string _folder = Directory.CreateTempSubdirectory("maus-reparations-").FullName;

    private string RunsPath => Path.Combine(_folder, "windows-repairs.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static RepairRun Run(string message, int day = 0) => RepairRunStore.From(message, Day.AddDays(day), NoNames)!;

    [Fact]
    public async Task What_the_tools_wrote_is_kept_without_the_words_that_only_hold_at_that_moment()
    {
        var message = await RepairConsole.RunAsync(
            (tool, _, _, line) =>
            {
                line(tool == "Dism.exe" ? "L'opération a réussi." : "Des fichiers endommagés n'ont pas pu être réparés.");
                return Task.FromResult(0);
            },
            _ => { });

        new RepairRunStore(RunsPath).Add(Run(message));

        var kept = Assert.Single(new RepairRunStore(RunsPath).Load());
        Assert.Equal(Day, kept.At);
        Assert.Equal("DISM : L'opération a réussi.\nSFC : Des fichiers endommagés n'ont pas pu être réparés.", kept.Text);
    }

    [Fact]
    public void Names_are_masked_before_anything_is_written()
    {
        var run = RepairRunStore.From(@"SFC : voir C:\Users\zzcompte\journal.log sur ZZ-ORDI", Day, new PrivacyFilter("zzcompte", "ZZ-ORDI", @"C:\Users\zzcompte"))!;
        new RepairRunStore(RunsPath).Add(run);

        var written = File.ReadAllText(RunsPath);
        Assert.DoesNotContain("zzcompte", written, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ZZ-ORDI", written, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("journal.log", written, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_last_runs_are_kept_and_each_is_bounded()
    {
        var store = new RepairRunStore(RunsPath);
        for (var i = 0; i < RepairRunStore.MostRuns + 2; i++)
        {
            store.Add(Run("SFC : passage " + i, i));
        }

        Assert.Equal(["SFC : passage 2", "SFC : passage 3", "SFC : passage 4"], new RepairRunStore(RunsPath).Load().Select(r => r.Text));

        var lines = Run(string.Join('\n', Enumerable.Repeat(new string('a', RepairRunStore.LongestLine + 50), RepairRunStore.MostLines + 3))).Text.Split('\n');
        Assert.Equal(RepairRunStore.MostLines, lines.Length);
        Assert.All(lines, l => Assert.Equal(RepairRunStore.LongestLine, l.Length));
        Assert.Null(RepairRunStore.From(" \r\n ", Day, NoNames));
    }

    [Fact]
    public void A_damaged_file_is_said_unread_and_the_next_run_keeps_a_copy()
    {
        File.WriteAllText(RunsPath, "{ abîmé");
        var store = new RepairRunStore(RunsPath);

        Assert.False(store.TryLoad(out var runs));
        Assert.Empty(runs);
        Assert.Equal("{ abîmé", File.ReadAllText(RunsPath));

        store.Add(Run("SFC : fini"));
        Assert.Single(store.Load());
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }

    /// <summary>Fichier retouché, ou écrit par une version plus récente : ce qui se lit est montré, le reste ne l'est pas.</summary>
    [Fact]
    public void A_retouched_or_newer_file_shows_only_what_can_be_true()
    {
        File.WriteAllText(RunsPath, """
            [
              {"At":"2026-11-23T18:30:00+00:00","Text":"SFC : la vraie","Nouveau":{"a":1}},
              {"At":"2199-01-01T00:00:00+00:00","Text":"date à venir"},
              {"At":"2199-01-02T00:00:00+00:00","Text":"date à venir"},
              {"At":"2199-01-03T00:00:00+00:00","Text":"date à venir"},
              {"Text":"sans date"},
              {"At":"2026-11-22T18:30:00+00:00","Text":null},
              null,
              {"At":"2026-11-21T18:30:00+00:00","Text":"DISM : cach\u202eé\r\n\r\n  SFC : lue "}
            ]
            """);
        var store = new RepairRunStore(RunsPath);

        Assert.Equal(["DISM : caché\nSFC : lue", "SFC : la vraie"], store.Load().Select(r => r.Text));

        // Des dates à venir ne prennent pas la place d'une réparation de plus.
        Assert.Equal("SFC : la suivante", store.Add(Run("SFC : la suivante", 10))[^1].Text);
        Assert.Equal("SFC : la suivante", new RepairRunStore(RunsPath).Load()[^1].Text);
    }
}
