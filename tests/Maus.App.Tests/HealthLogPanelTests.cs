using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Follow;
using Maus.Core.Workshop;

namespace Maus.App.Tests;

/// <summary>
/// Carte « Carnet de santé » de la page « Suivi ». Le panneau lui-même n'est pas rendu : ses styles viennent des ressources de
/// l'application, absentes des tests (jamais de <c>new App()</c>). Ses liaisons sont vérifiées contre les types à la place.
/// </summary>
public sealed partial class HealthLogPanelTests
{
    private static ModuleResult Disk(double wear) => new("M11", "M11",
    [
        new Finding
        {
            Id = "M11.disk-0-nvme", Title = "x", Status = FindingStatus.Ok, Explanation = "x", MeasuredItem = "SSD A",
            Measures = new Dictionary<string, double> { [MeasureHistory.Wear] = wear, [MeasureHistory.Errors] = 0 },
        },
    ], TimeSpan.Zero);

    [Fact]
    public void Each_audit_writes_a_line_and_the_card_shows_it() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(Disk(3));

        await bench.ViewModel.RunAuditAsync();
        bench.Results[0] = Disk(4);
        await bench.ViewModel.RunAuditAsync();

        Assert.Equal(2, new HealthLogStore(bench.HealthLogPath).Load().Count);
        Assert.False(bench.ViewModel.HasHealthLogMessage);
        Assert.Contains(bench.ViewModel.HealthLogRows, r => r.Label.Contains("SSD A", StringComparison.Ordinal) && r.HasCurve);
        Assert.NotEmpty(bench.ViewModel.HealthLogLastLine);
    });

    [Fact]
    public void A_language_change_adds_no_line_and_the_card_stays_filled() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(Disk(3));

        await bench.ViewModel.RunAuditAsync();
        bench.Results[0] = Disk(4);
        await bench.ViewModel.RunAuditAsync(forLanguage: true);

        Assert.Single(new HealthLogStore(bench.HealthLogPath).Load());
        Assert.Contains(bench.ViewModel.HealthLogRows, r => r.Label.Contains("SSD A", StringComparison.Ordinal));
    });

    [Fact]
    public void An_empty_log_explains_how_to_fill_it() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();

        await bench.ViewModel.RefreshHealthLogAsync();

        Assert.Contains("audit", bench.ViewModel.HealthLogMessage, StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.HealthLogRows);
    });

    [Fact]
    public void A_damaged_log_is_said_and_shows_no_figure() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        Directory.CreateDirectory(Path.GetDirectoryName(bench.HealthLogPath)!);
        await File.WriteAllTextAsync(bench.HealthLogPath, "{ abîmé");

        await bench.ViewModel.RefreshHealthLogAsync();

        Assert.Contains("n'a pas pu être relu", bench.ViewModel.HealthLogMessage, StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.HealthLogRows);
    });

    [Fact]
    public void An_audit_without_any_measure_adds_no_line() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();

        await bench.ViewModel.RunAuditAsync();

        Assert.False(File.Exists(bench.HealthLogPath));
    });

    /// <summary>Une note entre deux mesures se voit sur la courbe et se lit dans la bulle ; supprimée, son repère part avec elle.</summary>
    [Fact]
    public void A_note_between_two_audits_marks_the_curve_until_it_is_deleted() => UiThread.Run(async () =>
    {
        using var bench = new TestBench { Answer = (_, _) => true };
        var store = new HealthLogStore(bench.HealthLogPath);
        store.AddAudit([Disk(3)], DateTimeOffset.Now.AddDays(-9), weekly: false, elevated: true);
        store.AddAudit([Disk(4)], DateTimeOffset.Now.AddDays(-1), weekly: false, elevated: true);
        var note = new HealthNoteStore(bench.HealthNotesPath).Add("dépoussiéré", DateTimeOffset.Now.AddDays(-5));

        await bench.ViewModel.RefreshHealthLogAsync();

        Assert.All(bench.ViewModel.HealthLogRows.Where(r => r.HasCurve), r =>
        {
            Assert.Equal([1], r.Marks);
            Assert.EndsWith("noté par vous : dépoussiéré", r.MarksText, StringComparison.Ordinal);
        });

        await bench.ViewModel.DeleteHealthNoteAsync(note);

        Assert.All(bench.ViewModel.HealthLogRows, r => Assert.Null(r.MarksText));
        Assert.All(bench.ViewModel.HealthLogRows, r => Assert.Empty(r.Marks));
    });

    [Fact]
    public void Less_free_space_offers_to_open_the_disk_analysis() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var store = new HealthLogStore(bench.HealthLogPath);
        const long gigabyte = 1024L * 1024 * 1024;
        void Read(int daysAgo, long free) => store.AddAudit(
            [new ModuleResult("M11", "M11", [new Finding { Id = "M11.free-space", Title = "x", Status = FindingStatus.Ok, Explanation = "x", Measures = HealthLog.SpaceMeasures('C', free * gigabyte, 500 * gigabyte) }], TimeSpan.Zero)],
            DateTimeOffset.Now.AddDays(-daysAgo), weekly: false, elevated: false);
        Read(30, 200);
        Read(20, 180);

        await bench.ViewModel.RefreshHealthLogAsync();
        Assert.False(bench.ViewModel.HasHealthLogLessSpace);

        Read(1, 150);
        await bench.ViewModel.RefreshHealthLogAsync();
        Assert.True(bench.ViewModel.HasHealthLogLessSpace);

        bench.ViewModel.OpenHealthLogSpaceCommand.Execute(null);
        Assert.Equal(MainViewModel.TabWorkshop, bench.ViewModel.SelectedTab);
        Assert.Equal(Maus.App.ViewModels.Workshop.WorkshopViewModel.SectionStorage, bench.ViewModel.Workshop.Section);
    });

    // ----- Notes écrites par l'utilisateur (0.8.7.2) -----

    [Fact]
    public void A_note_is_dated_marked_as_yours_and_kept_next_to_the_log() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;

        model.HealthNoteDraft = "  dépoussiéré,\npâte thermique changée  ";
        await model.AddHealthNoteAsync();

        var row = Assert.Single(model.HealthNotes);
        Assert.Contains(DateTime.Now.ToString("d", Maus.Core.Localization.Texts.Culture), row.Line, StringComparison.Ordinal);
        Assert.Contains("noté par vous : dépoussiéré, pâte thermique changée", row.Line, StringComparison.Ordinal);
        Assert.Empty(model.HealthNoteDraft);
        Assert.False(model.HasHealthNoteMessage);
        Assert.Equal(Path.GetDirectoryName(bench.HealthLogPath), Path.GetDirectoryName(bench.HealthNotesPath));
        Assert.Single(new HealthNoteStore(bench.HealthNotesPath).Load());

        // Relue à l'affichage de la carte, même sans aucun audit.
        await bench.ViewModel.RefreshHealthLogAsync();
        Assert.Single(model.HealthNotes);
    });

    [Fact]
    public void A_note_can_be_dated_from_an_earlier_day_and_takes_its_place_in_time() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        Assert.Equal(HealthNoteDayChoice.Count, model.HealthNoteDays.Count);
        Assert.Equal(DateTime.Today, model.HealthNoteDay.Day);
        Assert.StartsWith("Aujourd'hui, ", model.HealthNoteDays[0].Label, StringComparison.Ordinal);
        Assert.StartsWith("Hier, ", model.HealthNoteDays[1].Label, StringComparison.Ordinal);
        Assert.Equal(DateTime.Today.AddDays(-30), model.HealthNoteDays[^1].Day);

        model.HealthNoteDraft = "dépoussiéré";
        await model.AddHealthNoteAsync();
        model.HealthNoteDay = model.HealthNoteDays[6];
        model.HealthNoteDraft = "pâte thermique changée";
        await model.AddHealthNoteAsync();

        // La note du jour choisi passe avant celle d'aujourd'hui ; le choix revient à aujourd'hui.
        var sixDaysAgo = DateTime.Today.AddDays(-6).ToString("d", Maus.Core.Localization.Texts.Culture);
        Assert.Equal([$"Le {sixDaysAgo}, noté par vous : pâte thermique changée", $"Le {DateTime.Today.ToString("d", Maus.Core.Localization.Texts.Culture)}, noté par vous : dépoussiéré"],
            model.HealthNotes.Select(r => r.Line));
        Assert.Equal(DateTime.Today, model.HealthNoteDay.Day);
    });

    [Fact]
    public void A_past_day_is_kept_at_noon_and_today_at_the_moment_of_writing()
    {
        var now = new DateTimeOffset(DateTime.SpecifyKind(new DateTime(2026, 12, 3, 9, 15, 0), DateTimeKind.Local));
        var days = MainViewModel.HealthNoteDaysFrom(now.LocalDateTime.Date);

        Assert.Equal(now, MainViewModel.HealthNoteMoment(days[0], now));
        Assert.Equal(new DateTime(2026, 12, 2, 12, 0, 0), MainViewModel.HealthNoteMoment(days[1], now).LocalDateTime);

        // Liste faite la veille, note écrite après minuit : « aujourd'hui » de la liste est devenu hier, il reste ce jour-là.
        var yesterdayList = MainViewModel.HealthNoteDaysFrom(new DateTime(2026, 12, 2));
        Assert.Equal(new DateTime(2026, 12, 2, 12, 0, 0), MainViewModel.HealthNoteMoment(yesterdayList[0], now).LocalDateTime);
    }

    [Fact]
    public void An_empty_note_is_refused_and_nothing_is_written() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();

        bench.ViewModel.HealthNoteDraft = " \n ";
        await bench.ViewModel.AddHealthNoteAsync();

        Assert.Contains("vide", bench.ViewModel.HealthNoteMessage, StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.HealthNotes);
        Assert.False(File.Exists(bench.HealthNotesPath));
    });

    [Fact]
    public void A_note_is_deleted_only_after_a_confirmation() => UiThread.Run(async () =>
    {
        using var bench = new TestBench { Answer = (_, _) => false };
        var model = bench.ViewModel;
        model.HealthNoteDraft = "pâte thermique changée";
        await model.AddHealthNoteAsync();
        model.HealthNoteDraft = "dépoussiéré";
        await model.AddHealthNoteAsync();
        var note = new HealthNoteStore(bench.HealthNotesPath).Load().Single(n => n.Text == "dépoussiéré");

        await model.DeleteHealthNoteAsync(note);

        Assert.Equal(2, model.HealthNotes.Count);
        var (title, message) = Assert.Single(bench.Questions);
        Assert.Equal("Supprimer cette note ?", title);
        Assert.Contains("« dépoussiéré »", message, StringComparison.Ordinal);

        bench.Answer = (_, _) => true;
        await model.DeleteHealthNoteAsync(note);

        var left = Assert.Single(model.HealthNotes);
        Assert.Contains("pâte thermique changée", left.Line, StringComparison.Ordinal);
        Assert.Single(new HealthNoteStore(bench.HealthNotesPath).Load());
    });

    [Fact]
    public void Damaged_notes_are_said_and_nothing_is_shown_in_their_place() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        Directory.CreateDirectory(Path.GetDirectoryName(bench.HealthNotesPath)!);
        await File.WriteAllTextAsync(bench.HealthNotesPath, "{ abîmé");

        await bench.ViewModel.RefreshHealthLogAsync();

        Assert.Empty(bench.ViewModel.HealthNotes);
        Assert.Contains("n'ont pas pu être relues", bench.ViewModel.HealthNoteMessage, StringComparison.Ordinal);

        // Relu correctement ensuite : le message s'en va.
        File.Delete(bench.HealthNotesPath);
        await bench.ViewModel.RefreshHealthLogAsync();
        Assert.False(bench.ViewModel.HasHealthNoteMessage);
    });

    [Fact]
    public void A_note_stays_out_of_the_measured_log() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(Disk(3));
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        model.HealthNoteDraft = "note-privee-7Q4";
        await model.AddHealthNoteAsync();
        await model.RunAuditAsync();

        Assert.DoesNotContain("note-privee-7Q4", File.ReadAllText(bench.HealthLogPath), StringComparison.Ordinal);
        Assert.Single(model.HealthNotes);
        Assert.Equal(2, new HealthLogStore(bench.HealthLogPath).Load().Count);
    });

    [Fact]
    public void Every_binding_of_the_panel_exists()
    {
        var names = typeof(MainViewModel).GetProperties().Select(p => p.Name)
            .Concat(typeof(HealthLogRow).GetProperties().Select(p => p.Name))
            .Concat(typeof(HealthNoteRow).GetProperties().Select(p => p.Name))
            .ToHashSet(StringComparer.Ordinal);

        var bindings = Binding().Matches(File.ReadAllText(PanelFile())).Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(bindings);
        Assert.All(bindings, name => Assert.Contains(name, names));
    }

    private static string PanelFile([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Maus.App", "Views", "Follow", "HealthLogPanel.xaml"));

    [GeneratedRegex(@"\{Binding\s+(\w+)")]
    private static partial Regex Binding();
}
