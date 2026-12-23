using System.Collections.ObjectModel;
using System.Windows.Input;
using Maus.App.ViewModels.Workshop;
using Maus.Core.Fixes;
using Maus.Core.Follow;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une note écrite par l'utilisateur, telle que le carnet la montre, avec son bouton « Supprimer ».</summary>
public sealed record HealthNoteRow(string Line, string DeleteName, ICommand Delete)
{
    public override string ToString() => Line;
}

/// <summary>Un jour que l'on peut donner à une note (0.8.8) : aujourd'hui, hier, ou l'un des 29 jours d'avant.</summary>
/// <param name="DaysAgo">0 pour aujourd'hui.</param>
public sealed record HealthNoteDayChoice(string Label, DateTime Day, int DaysAgo)
{
    /// <summary>Jours proposés : un mois en arrière. Plus ancien, cela s'écrit dans la note (« pâte thermique changée en août »).</summary>
    public const int Count = 31;

    public override string ToString() => Label;
}

/// <summary>Carnet de santé du PC (page « Suivi ») : une ligne à chaque audit, relue quand la carte s'affiche. Aucune lecture de Windows ici.</summary>
public sealed partial class MainViewModel
{
    private string _healthLogMessage = string.Empty;
    private string _healthLogLastLine = string.Empty;
    private string _healthNoteDraft = string.Empty;
    private string _healthNoteMessage = string.Empty;
    private bool _healthNotesUnread;
    private ICommand? _addHealthNote;
    private IReadOnlyList<HealthNoteDayChoice> _healthNoteDays = HealthNoteDaysFrom(DateTime.Today);
    private HealthNoteDayChoice? _healthNoteDay;
    private IReadOnlyList<HealthLogEvent> _healthNoteEvents = [];
    private ICommand? _openHealthLogSpace;

    /// <summary>
    /// Séances de corrections lues par la carte « Avant et après », pour les repères des courbes : aucune lecture de plus ici. <c>null</c> :
    /// cette carte n'a pas pu les lire, et l'absence de repère ne veut pas dire « aucune correction ».
    /// </summary>
    private IReadOnlyList<JournalSession>? _healthLogSessions = [];

    public ObservableCollection<HealthLogRow> HealthLogRows { get; } = [];

    /// <summary>La place libre a nettement baissé : un bouton ouvre l'analyse du disque, dans l'Atelier.</summary>
    public bool HasHealthLogLessSpace => HealthLogRows.Any(r => r.LessSpace);

    public ICommand OpenHealthLogSpaceCommand => _openHealthLogSpace ??= Open(WorkshopViewModel.SectionStorage);

    /// <summary>Ce qui reste vide dans le carnet, et pourquoi.</summary>
    public ObservableCollection<string> HealthLogNotes { get; } = [];

    /// <summary>
    /// Ce que disent les repères des courbes, du plus ancien au plus récent, une seule fois pour toutes : la bulle d'une courbe ne s'ouvre qu'à la
    /// souris, et un événement dont le jour n'est pas connu n'a pas de trait.
    /// </summary>
    public IReadOnlyList<string> HealthLogMarkLines { get; private set; } = [];

    public bool HasHealthLogMarkLines => HealthLogMarkLines.Count > 0;

    /// <summary>Carnet vide ou illisible : ce qu'il en est, et ce qu'il faut faire.</summary>
    public string HealthLogMessage
    {
        get => _healthLogMessage;
        private set
        {
            if (SetProperty(ref _healthLogMessage, value))
            {
                OnPropertyChanged(nameof(HasHealthLogMessage));
            }
        }
    }

    public bool HasHealthLogMessage => HealthLogMessage.Length > 0;

    public string HealthLogLastLine
    {
        get => _healthLogLastLine;
        private set => SetProperty(ref _healthLogLastLine, value);
    }

    /// <summary>Relit le carnet, hors du fil de la fenêtre. Un fichier abîmé est dit tel quel : rien n'est affiché à sa place.</summary>
    public async Task RefreshHealthLogAsync()
    {
        if (_histories.HealthLog is not { } store)
        {
            return;
        }

        var (read, entries) = await Task.Run(() => (store.TryLoad(out var kept), kept));

        // Sur un PC fixe, la « batterie » de Windows est un onduleur : le carnet n'en attend rien.
        var summary = HealthLogSummary.Build(entries, hasBattery: _lastContext?.Hardware is { } pc && (pc.IsLaptop || (pc.HasBattery && !BatteryIsProbablyUps)));
        HealthLogRows.Clear();
        HealthLogNotes.Clear();
        foreach (var row in summary.Rows)
        {
            HealthLogRows.Add(row);
        }

        foreach (var note in summary.Notes)
        {
            HealthLogNotes.Add(note);
        }

        OnPropertyChanged(nameof(HasHealthLogLessSpace));
        PlaceHealthLogMarks();
        HealthLogLastLine = summary.LastLine;
        HealthLogMessage = !read
            ? T("Le carnet n'a pas pu être relu : rien n'est affiché plutôt qu'un chiffre faux. Le prochain audit repart d'une nouvelle ligne, une copie du fichier abîmé reste à côté.")
            : entries.Count == 0
                ? T("Le carnet est vide. Il se remplit tout seul à chaque audit : lancez-en un depuis l'accueil. Sans les droits administrateur, MAUS y note peu de chose.")
                : string.Empty;
        await RefreshHealthNotesAsync();
    }

    /// <summary>
    /// Pose sur les courbes ce que MAUS sait déjà de daté : notes, corrections, pièces, versions de Windows. Appelée quand l'une de ces
    /// listes vient d'être lue ; une ligne dont les repères ne changent pas n'est pas redessinée.
    /// </summary>
    private void PlaceHealthLogMarks()
    {
        var unread = T("Vos corrections ne sont pas marquées sur ces courbes : leur journal n'a pas été lu. La carte « Avant et après, en vrai » dit pourquoi.");
        HealthLogNotes.Remove(unread);
        if (HealthLogRows.Count == 0)
        {
            ShowHealthLogMarkLines([]);
            return;
        }

        if (_healthLogSessions is null && HealthLogRows.Any(r => r.HasCurve))
        {
            HealthLogNotes.Add(unread);
        }

        List<HealthLogEvent> events =
        [
            .. _healthNoteEvents,
            .. HealthLogMarks.FromSessions(_healthLogSessions ?? []),
            .. HealthLogMarks.FromWindows(_snapshots),
            .. NewPartView.Events(_newPartCard),
        ];
        for (var i = 0; i < HealthLogRows.Count; i++)
        {
            var row = HealthLogMarks.Place(HealthLogRows[i], events);
            if (row.MarksText != HealthLogRows[i].MarksText)
            {
                HealthLogRows[i] = row;
            }
        }

        var onCurves = HealthLogRows.SelectMany(r => r.MarkTexts).ToHashSet(StringComparer.Ordinal);
        ShowHealthLogMarkLines([.. events.OrderBy(e => e.At).Select(e => e.Text).Where(onCurves.Contains).Distinct(StringComparer.Ordinal).Select(t => ShownText.WithSignsKept(t)!)]);
    }

    private void ShowHealthLogMarkLines(IReadOnlyList<string> lines)
    {
        if (!lines.SequenceEqual(HealthLogMarkLines, StringComparer.Ordinal))
        {
            HealthLogMarkLines = lines;
            OnPropertyChanged(nameof(HealthLogMarkLines));
            OnPropertyChanged(nameof(HasHealthLogMarkLines));
        }
    }

    // ----- Notes écrites par l'utilisateur (0.8.7.2) -----

    /// <summary>Les notes, de la plus ancienne à la plus récente, chacune à sa date et marquée « noté par vous ».</summary>
    public ObservableCollection<HealthNoteRow> HealthNotes { get; } = [];

    /// <summary>Texte de la note en cours d'écriture.</summary>
    public string HealthNoteDraft
    {
        get => _healthNoteDraft;
        set => SetProperty(ref _healthNoteDraft, value ?? string.Empty);
    }

    /// <summary>Note refusée (vide, carnet plein) ou fichier illisible : ce qu'il en est.</summary>
    public string HealthNoteMessage
    {
        get => _healthNoteMessage;
        private set
        {
            if (SetProperty(ref _healthNoteMessage, value))
            {
                OnPropertyChanged(nameof(HasHealthNoteMessage));
            }
        }
    }

    public bool HasHealthNoteMessage => HealthNoteMessage.Length > 0;

    public ICommand AddHealthNoteCommand => _addHealthNote ??= new AsyncCommand(AddHealthNoteAsync);

    /// <summary>Jours que l'on peut donner à une note : aujourd'hui (par défaut) et les 30 jours d'avant.</summary>
    public IReadOnlyList<HealthNoteDayChoice> HealthNoteDays => _healthNoteDays;

    /// <summary>Jour de la prochaine note ; aujourd'hui tant que l'utilisateur n'en choisit pas un autre, et de nouveau après chaque note.</summary>
    public HealthNoteDayChoice HealthNoteDay
    {
        get => _healthNoteDay ?? _healthNoteDays[0];
        set => SetProperty(ref _healthNoteDay, value);
    }

    /// <summary>Note le texte écrit, daté du jour choisi (aujourd'hui par défaut). MAUS ne vérifie rien de ce qu'il dit.</summary>
    internal async Task AddHealthNoteAsync()
    {
        if (_histories.HealthNotes is not { } store)
        {
            return;
        }

        var text = HealthNoteDraft;
        var at = HealthNoteMoment(HealthNoteDay, DateTimeOffset.Now);
        try
        {
            await Task.Run(() => store.Add(text, at));
            HealthNoteDraft = string.Empty;
            HealthNoteMessage = string.Empty;
            HealthNoteDay = _healthNoteDays[0];
        }
        catch (HealthNoteRefusedException refused)
        {
            HealthNoteMessage = refused.Message;
            return;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            HealthNoteMessage = T("La note n'a pas pu être enregistrée : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            return;
        }

        await RefreshHealthNotesAsync();
    }

    /// <summary>Supprime une note, après confirmation : elle ne se retrouve pas.</summary>
    internal async Task DeleteHealthNoteAsync(HealthNote note)
    {
        if (_histories.HealthNotes is not { } store)
        {
            return;
        }

        if (!Confirm(T("Supprimer cette note ?"), Maus.Core.Reporting.ConfirmationText.Build(T("La note du {0} sera retirée du carnet : « {1} ».", NoteDay(note), note.Text), undo: T("aucun ; une note supprimée ne se retrouve pas."))))
        {
            return;
        }

        try
        {
            await Task.Run(() => store.Remove(note.Id));
            HealthNoteMessage = string.Empty;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            HealthNoteMessage = T("La note n'a pas pu être supprimée : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }

        await RefreshHealthNotesAsync();
    }

    /// <summary>Relit les notes, hors du fil de la fenêtre. Un fichier illisible est dit tel quel, sans rien afficher à sa place.</summary>
    private async Task RefreshHealthNotesAsync()
    {
        if (_histories.HealthNotes is not { } store)
        {
            return;
        }

        if (_healthNoteDays[0].Day != DateTime.Today)
        {
            _healthNoteDays = HealthNoteDaysFrom(DateTime.Today);
            _healthNoteDay = null;
            OnPropertyChanged(nameof(HealthNoteDays));
            OnPropertyChanged(nameof(HealthNoteDay));
        }

        var (read, notes) = await Task.Run(() => (store.TryLoad(out var kept), kept));
        HealthNotes.Clear();
        foreach (var note in notes)
        {
            HealthNotes.Add(new HealthNoteRow(
                T("Le {0}, noté par vous : {1}", NoteDay(note), note.Text),
                T("Supprimer la note du {0}", NoteDay(note)),
                new AsyncCommand(() => DeleteHealthNoteAsync(note))));
        }

        _healthNoteEvents = [.. notes.Select(n => new HealthLogEvent(n.At, T("Le {0}, noté par vous : {1}", NoteDay(n), n.Text)))];
        PlaceHealthLogMarks();
        if (!read)
        {
            HealthNoteMessage = T("Les notes du carnet n'ont pas pu être relues pour l'instant : rien n'est affiché à leur place. Si le fichier est abîmé, la prochaine note repart d'un fichier neuf, et une copie de l'ancien reste à côté.");
        }
        else if (_healthNotesUnread)
        {
            // Relu depuis : le message d'échec de lecture n'a plus lieu d'être.
            HealthNoteMessage = string.Empty;
        }

        _healthNotesUnread = !read;
    }

    private static string NoteDay(HealthNote note) => note.At.LocalDateTime.ToString("d", Culture);

    /// <summary>Aujourd'hui et les 30 jours d'avant, avec leur nom (« jeudi 3 décembre 2026 ») dans la langue de MAUS.</summary>
    internal static IReadOnlyList<HealthNoteDayChoice> HealthNoteDaysFrom(DateTime today) =>
    [
        .. Enumerable.Range(0, HealthNoteDayChoice.Count).Select(ago =>
        {
            var day = today.Date.AddDays(-ago);
            var name = day.ToString("D", Culture);
            return new HealthNoteDayChoice(ago switch { 0 => T("Aujourd'hui, {0}", name), 1 => T("Hier, {0}", name), _ => name }, day, ago);
        }),
    ];

    /// <summary>
    /// Le moment gardé pour la note : maintenant pour aujourd'hui ; midi, heure locale, pour un jour passé (le carnet ne montre que le
    /// jour, et midi reste dans ce jour même au changement d'heure). La liste a pu être faite la veille : le jour compte, pas son rang.
    /// </summary>
    internal static DateTimeOffset HealthNoteMoment(HealthNoteDayChoice choice, DateTimeOffset now) =>
        choice.Day.Date >= now.LocalDateTime.Date ? now : new DateTimeOffset(DateTime.SpecifyKind(choice.Day.Date.AddHours(12), DateTimeKind.Local));

    /// <summary>Après un audit : note ce qu'il a pu lire. Un carnet non écrit ne gêne jamais l'audit.</summary>
    private async Task RecordHealthLogAsync(bool elevated, bool readOnly = false)
    {
        if (_histories.HealthLog is not { } store)
        {
            return;
        }

        if (readOnly)
        {
            await RefreshHealthLogAsync();
            return;
        }

        var results = _results;
        await Task.Run(() =>
        {
            try
            {
                store.AddAudit(results, DateTimeOffset.Now, weekly: false, elevated);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add("carnet de santé non écrit");
            }
        });
        await RefreshHealthLogAsync();
    }
}
