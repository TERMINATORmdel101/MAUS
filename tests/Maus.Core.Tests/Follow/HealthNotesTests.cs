using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.Core.Follow;

namespace Maus.Core.Tests.Follow;

/// <summary>Notes du carnet (0.8.7.2) : écrites par l'utilisateur, bornées, gardées comme les autres historiques, jamais ailleurs.</summary>
public sealed partial class HealthNotesTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 11, 20, 18, 30, 0, TimeSpan.Zero);

    private readonly string _folder = Directory.CreateTempSubdirectory("maus-notes-").FullName;

    private string NotesPath => Path.Combine(_folder, "health-notes.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_note_is_kept_on_one_line_with_its_date()
    {
        var store = new HealthNoteStore(NotesPath);

        var note = store.Add("  dépoussiéré,\r\n\tpâte   thermique changée ", Day);

        var kept = Assert.Single(new HealthNoteStore(NotesPath).Load());
        Assert.Equal(note, kept);
        Assert.Equal("dépoussiéré, pâte thermique changée", kept.Text);
        Assert.Equal(Day, kept.At);
        Assert.False(string.IsNullOrWhiteSpace(kept.Id));
    }

    [Fact]
    public void A_long_note_is_cut_to_its_bound()
    {
        var note = new HealthNoteStore(NotesPath).Add(new string('a', HealthNoteStore.LongestNote + 50), Day);

        Assert.Equal(HealthNoteStore.LongestNote, note.Text.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    [InlineData("‮​")]
    public void An_empty_note_is_refused_and_nothing_is_written(string text)
    {
        Assert.Throws<HealthNoteRefusedException>(() => new HealthNoteStore(NotesPath).Add(text, Day));

        Assert.False(File.Exists(NotesPath));
    }

    [Fact]
    public void A_full_notebook_refuses_a_new_note_rather_than_erasing_an_old_one()
    {
        var store = new HealthNoteStore(NotesPath);
        for (var i = 0; i < HealthNoteStore.MostNotes; i++)
        {
            store.Add("note " + i, Day.AddMinutes(i));
        }

        var refused = Assert.Throws<HealthNoteRefusedException>(() => store.Add("une de trop", Day.AddDays(1)));

        Assert.Contains("supprimez-en une", refused.Message, StringComparison.Ordinal);
        Assert.Equal(HealthNoteStore.MostNotes, store.Load().Count);
        Assert.Equal("note 0", store.Load()[0].Text);
    }

    [Fact]
    public void Removing_a_note_leaves_the_others()
    {
        var store = new HealthNoteStore(NotesPath);
        var first = store.Add("pâte thermique changée", Day);
        var second = store.Add("dépoussiéré", Day.AddDays(1));

        Assert.True(store.Remove(first.Id));
        Assert.False(store.Remove(first.Id));
        Assert.False(store.Remove("inconnue"));

        Assert.Equal([second], new HealthNoteStore(NotesPath).Load());
    }

    [Fact]
    public void Removing_from_an_absent_notebook_creates_nothing()
    {
        Assert.False(new HealthNoteStore(NotesPath).Remove("inconnue"));

        Assert.False(File.Exists(NotesPath));
    }

    [Fact]
    public void A_damaged_file_is_never_rewritten_by_a_removal_and_a_new_note_keeps_a_copy()
    {
        File.WriteAllText(NotesPath, "{ abîmé");
        var store = new HealthNoteStore(NotesPath);

        Assert.False(store.TryLoad(out var notes));
        Assert.Empty(notes);
        Assert.Throws<IOException>(() => store.Remove("x"));
        Assert.Equal("{ abîmé", File.ReadAllText(NotesPath));

        // Comme les autres historiques : une copie du fichier abîmé reste à côté, et les notes repartent de celle-ci.
        store.Add("dépoussiéré", Day);
        Assert.Single(store.Load());
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }

    [Fact]
    public void Retouched_notes_that_cannot_be_shown_are_not_read()
    {
        File.WriteAllText(NotesPath, """
            [
              {"Id":"a","At":"2026-11-20T18:30:00+00:00","Text":"vraie note"},
              {"Id":"b","At":"2199-01-01T00:00:00+00:00","Text":"date à venir"},
              {"Id":"c","At":"2026-11-21T18:30:00+00:00","Text":"   "},
              {"Id":null,"At":"2026-11-22T18:30:00+00:00","Text":"sans identifiant"},
              {"Id":"d","At":"2026-11-23T18:30:00+00:00","Text":"cach‮ée\nsur deux lignes"}
            ]
            """);

        var notes = new HealthNoteStore(NotesPath).Load();

        Assert.Equal(["vraie note", "cachée sur deux lignes"], notes.Select(n => n.Text));
    }

    [Fact]
    public void Two_writers_at_the_same_moment_do_not_erase_each_other()
    {
        Parallel.For(0, 24, i => new HealthNoteStore(NotesPath).Add("note " + i, Day.AddMinutes(i)));

        Assert.Equal(24, new HealthNoteStore(NotesPath).Load().Count);
    }

    /// <summary>
    /// Une note peut contenir des données personnelles : seuls son fichier, le carnet de la page Suivi et sa fenêtre la lisent. Si un
    /// rapport, le dossier du PC ou « Demander de l'aide » doit un jour la reprendre, elle passe d'abord par <c>PrivacyFilter</c> et la
    /// personne la relit avant de copier : ce test oblige à y penser.
    /// </summary>
    [Fact]
    public void Notes_are_read_only_by_the_health_log_card()
    {
        var readers = Directory.EnumerateFiles(Source(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => NoteType().IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(["HealthNotes.cs", "MainViewModel.FollowHealthLog.cs", "MainViewModel.cs"], readers);
    }

    private static string Source([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src"));

    /// <summary>Une note ou son fichier ; pas les textes fixes de la carte (<c>Ui.HealthNotesTitle</c>…).</summary>
    [GeneratedRegex(@"\bHealthNote(Store)?\b")]
    private static partial Regex NoteType();
}
