using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

public sealed class MissedAlertNoteTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("maus-alerte-").FullName;

    private string FilePath => Path.Combine(_folder, "sous-dossier", "note.txt");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void The_note_is_told_once()
    {
        var at = new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.FromHours(1));
        var note = new MissedAlertNote(FilePath);

        note.Write(at, 3);

        Assert.Equal((at, 3), note.Take());
        Assert.Null(note.Take());
    }

    [Fact]
    public void An_answered_alert_leaves_nothing()
    {
        var note = new MissedAlertNote(FilePath);
        note.Write(DateTimeOffset.Now, 1);

        note.Clear();

        Assert.Null(note.Take());
    }

    /// <summary>L'audit de la semaine sait qu'un MAUS ouvert pendant qu'il attendait a déjà dit l'alerte.</summary>
    [Fact]
    public void The_audit_knows_that_an_opened_maus_told_its_note()
    {
        var note = new MissedAlertNote(FilePath);
        note.Write(DateTimeOffset.Now, 2);
        Assert.False(note.TakenByAnother);

        Assert.NotNull(new MissedAlertNote(FilePath).Take());

        Assert.True(note.TakenByAnother);
    }

    /// <summary>Une note qui n'a pas pu s'écrire n'a été dite par personne : l'alerte reste à afficher.</summary>
    [Fact]
    public void A_note_never_written_was_told_by_nobody()
    {
        // Un fichier à la place du dossier : l'écriture échoue.
        File.WriteAllText(Path.GetDirectoryName(FilePath)!, string.Empty);
        var note = new MissedAlertNote(FilePath);
        Assert.False(note.TakenByAnother);

        note.Write(DateTimeOffset.Now, 2);

        Assert.False(File.Exists(FilePath));
        Assert.False(note.TakenByAnother);
    }

    [Fact]
    public void No_note_is_not_an_error() =>
        Assert.Null(new MissedAlertNote(FilePath).Take());

    [Theory]
    [InlineData("")]
    [InlineData("abîmé")]
    [InlineData("2026-11-02T12:00:00+01:00;zéro")]
    [InlineData("2026-11-02T12:00:00+01:00;0")]
    [InlineData("2026-11-02T12:00:00+01:00;-1")]
    [InlineData("hier;3")]
    public void A_damaged_note_says_nothing_and_is_removed(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);

        Assert.Null(new MissedAlertNote(FilePath).Take());
        Assert.False(File.Exists(FilePath));
    }

    // ----- « Ouvrir MAUS » de l'alerte -----

    [Fact]
    public void A_request_for_the_home_is_answered_once()
    {
        var request = new OpenHomeRequest(FilePath);
        var now = DateTimeOffset.Now;
        Assert.False(request.Take(now));

        request.Write(now);
        Assert.True(request.Take(now.AddSeconds(5)));
        Assert.False(File.Exists(FilePath));
        Assert.False(request.Take(now.AddSeconds(5)));

        request.Write(now);
        Assert.True(request.Clear());
        Assert.False(request.Take(now));
    }

    /// <summary>Restée là, abîmée ou datée du futur : elle est retirée et ne change aucune page.</summary>
    [Theory]
    [InlineData("2026-11-02T11:00:00+01:00")]
    [InlineData("2026-11-02T12:00:01+01:00")]
    [InlineData("abîmé")]
    [InlineData("")]
    public void A_request_that_was_not_just_made_changes_nothing(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);

        Assert.False(new OpenHomeRequest(FilePath).Take(new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.FromHours(1))));
        Assert.False(File.Exists(FilePath));
    }

    /// <summary>Impossible à retirer : elle ne vaut rien, sans quoi elle ramènerait à l'accueil à chaque retour de la fenêtre.</summary>
    [Fact]
    public void A_request_that_cannot_be_removed_changes_nothing()
    {
        var request = new OpenHomeRequest(FilePath);
        var now = DateTimeOffset.Now;
        request.Write(now);
        using var held = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        Assert.False(request.Take(now));
    }
}
