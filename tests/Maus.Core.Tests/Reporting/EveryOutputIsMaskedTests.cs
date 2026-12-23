using System.Globalization;
using System.Reflection;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

/// <summary>
/// Chaque sortie d'un audit, relue avec un nom de compte écrit dans tous les textes d'un constat. Un champ de texte ajouté à
/// <see cref="Finding"/> entre dans cet essai tout seul.
/// </summary>
public class EveryOutputIsMaskedTests
{
    private const string Account = "zzcompte";
    private const string ScreenOnly = "zzecran";

    /// <summary>Constats dont le résumé d'aide reprend la valeur dans sa configuration.</summary>
    private static readonly string[] ReadByTheSummary = ["M08.board", "M08.bios-age", "M10.capacity", "M10.xmp", "M11.system-disk", "M11.free-space", "M02.recent-events"];

    /// <summary>Un constat dont chaque texte contient le nom du compte.</summary>
    private static Finding Filled(FindingStatus status, string? id = null)
    {
        var finding = new Finding
        {
            Id = string.Empty,
            Title = string.Empty,
            Status = status,
            Explanation = string.Empty,
            Followed = [new FollowedItem($"Tâche {Account} suivie")],
            State = new WantedState($"cas {Account} gardé"),
        };
        foreach (var property in typeof(Finding).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType == typeof(string) && p.CanWrite))
        {
            property.SetValue(finding, $"{property.Name} {(property.Name == nameof(Finding.ScreenOnlyNote) ? ScreenOnly : Account)} fin");
        }

        return id is null ? finding : finding with { Id = id };
    }

    private static AuditReport Report() => new(
        new DateTimeOffset(2026, 9, 25, 14, 0, 0, TimeSpan.FromHours(2)),
        "0.2.0",
        new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 1000),
        new HardwareProfile
        {
            FormFactor = FormFactor.Desktop,
            Cpu = new CpuInfo($"Processeur {Account} fin", HardwareVendor.Amd, 8, 16),
            Gpus = [new GpuInfo($"Carte {Account} fin", HardwareVendor.Nvidia, "1.0", null, "PCI", false)],
        },
        true,
        [
            new ModuleResult("M06", $"Module {Account} fin",
            [
                .. Enum.GetValues<FindingStatus>().Select(status => Filled(status)),
                Filled(FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Problem },
                .. ReadByTheSummary.Select(id => Filled(FindingStatus.Info, id)),
            ], TimeSpan.FromSeconds(1)),
            new ModuleResult("M03", $"Panne {Account} fin", [], TimeSpan.Zero, $"Erreur {Account} fin"),
        ])
    {
        Notice = $"Avis {Account} fin",
    };

    private static Dictionary<string, string> Outputs(PrivacyFilter privacy)
    {
        var report = Report();
        var text = new StringWriter();
        TextReport.Write(report, text, useColor: false, privacy);
        JournalSession Session(string id) => new()
        {
            Id = id,
            CreatedAt = report.CreatedAt,
            RestorePointNote = $"Note {Account} fin",
            Entries =
            {
                new JournalEntry
                {
                    ChangeId = "a",
                    ModuleId = "M06",
                    ChangeTitle = $"Correction {Account} fin",
                    Key = SettingKey.Registry("HKCU", $@"Software\X {Account} fin", $"valeur {Account} fin"),
                    Before = SettingValue.Text($"avant {Account} fin"),
                    After = SettingValue.Text($"après {Account} fin"),
                    State = EntryState.Applied,
                },
            },
        };
        VerifiedOutcome[] outcomes =
        [
            new(new("a", $"Correction {Account} fin", ChangeStatus.Applied, "fait"), EffectCheck.Confirmed, $"Relue {Account} fin"),
            new(new("b", $"Refusée {Account} fin", ChangeStatus.Skipped, "non"), EffectCheck.NotChecked, $"Raison {Account} fin"),
        ];
        var html = HtmlReport.Build(new HtmlReportInput
        {
            Privacy = privacy,
            Before = report with { Modules = [new ModuleResult("M06", "Interface", [Filled(FindingStatus.Problem, "M06.parti")], TimeSpan.Zero)] },
            After = report,
            EarlierSessions = [new(Session("s1"), outcomes)],
            Session = Session("s2"),
            Outcomes = outcomes,
            VisitActions = [new(report.CreatedAt, $"Action {Account} fin", $"DISM : {Account} fin\nSFC : {Account} fin")],
            TestLines = [$"Processeur : {Account} fin"],
            TestsAt = report.CreatedAt,
            FromCommandLine = true,
        });
        return new()
        {
            ["HTML"] = html,
            ["JSON"] = report.ToJson(privacy),
            ["CSV"] = FindingsCsv.Build(report, privacy, CultureInfo.InvariantCulture),
            ["texte"] = text.ToString(),
            ["résumé d'aide"] = HelpSummary.Build(report, privacy),
        };
    }

    [Fact]
    public void No_output_lets_the_account_name_through_whatever_the_field()
    {
        foreach (var (name, written) in Outputs(new PrivacyFilter(Account, null, null)))
        {
            Assert.False(written.Contains(Account, StringComparison.OrdinalIgnoreCase), $"{name} : {Around(written, Account)}");
            Assert.False(written.Contains(ScreenOnly, StringComparison.OrdinalIgnoreCase), $"{name} : {Around(written, ScreenOnly)}");
        }
    }

    /// <summary>Contre-épreuve : ces champs sortent bien, l'essai ci-dessus ne relit pas des sorties vides.</summary>
    [Fact]
    public void The_same_outputs_do_contain_these_fields()
    {
        foreach (var (name, written) in Outputs(new PrivacyFilter(null, null, null)))
        {
            Assert.True(written.Contains($"Title {Account} fin", StringComparison.Ordinal), name);
            Assert.True(written.Contains($"Current {Account} fin", StringComparison.Ordinal), name);
            Assert.False(written.Contains(ScreenOnly, StringComparison.OrdinalIgnoreCase), $"{name} : {Around(written, ScreenOnly)}");
        }
    }

    private static string Around(string text, string word) =>
        text.IndexOf(word, StringComparison.OrdinalIgnoreCase) is >= 0 and var at ? text[Math.Max(0, at - 80)..Math.Min(text.Length, at + 40)] : string.Empty;
}
