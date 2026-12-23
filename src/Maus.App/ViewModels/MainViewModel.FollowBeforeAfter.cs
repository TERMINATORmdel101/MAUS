using System.Collections.ObjectModel;
using System.ComponentModel;
using Maus.Core.Diagnostics;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Follow;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Avant et après (page « Suivi ») : les démarrages du carnet de part et d'autre de chaque séance du journal. Rien n'est mesuré ici, aucune autorisation n'est demandée.</summary>
public sealed partial class MainViewModel
{
    private string _beforeAfterMessage = string.Empty;
    private string _beforeAfterNote = string.Empty;

    /// <summary>Une écriture était en cours à la dernière lecture : la carte attend sa fin.</summary>
    private bool _beforeAfterWaits;

    public ObservableCollection<BeforeAfterRow> BeforeAfterRows { get; } = [];

    /// <summary>Rien à comparer, ou lecture impossible : ce qu'il en est, et ce qu'il faut faire.</summary>
    public string BeforeAfterMessage
    {
        get => _beforeAfterMessage;
        private set
        {
            if (SetProperty(ref _beforeAfterMessage, value))
            {
                OnPropertyChanged(nameof(HasBeforeAfterMessage));
            }
        }
    }

    public bool HasBeforeAfterMessage => BeforeAfterMessage.Length > 0;

    /// <summary>Séances non lues ou non montrées.</summary>
    public string BeforeAfterNote
    {
        get => _beforeAfterNote;
        private set
        {
            if (SetProperty(ref _beforeAfterNote, value))
            {
                OnPropertyChanged(nameof(HasBeforeAfterNote));
            }
        }
    }

    public bool HasBeforeAfterNote => BeforeAfterNote.Length > 0;

    /// <summary>Relit le journal, si cela ne demande rien, et le carnet. Sans l'un ou l'autre, aucun chiffre : la carte dit pourquoi.</summary>
    public async Task RefreshBeforeAfterAsync()
    {
        if (_histories.HealthLog is not { } store)
        {
            return;
        }

        if (IsWriting)
        {
            // Le journal change en ce moment : les lignes déjà montrées restent, et la carte se relit à la fin.
            BeforeAfterMessage = T("Corrections ou annulation en cours : cette carte se relit toute seule à la fin.");
            if (!_beforeAfterWaits)
            {
                _beforeAfterWaits = true;
                PropertyChanged += OnWritingEnded;
            }

            return;
        }

        var (sessions, notice) = await ReadJournalWithoutAskingAsync();
        if (sessions is null)
        {
            ShowBeforeAfter([], notice ?? T("Le journal des corrections n'est pas lisible sans droits administrateur : rien n'est comparé. Cliquez sur « Toutes les fonctionnalités », en haut de la fenêtre : la carte se relit ensuite toute seule."), string.Empty);
            _healthLogSessions = _healthLogSessions is { Count: > 0 } known ? known : null;
            PlaceHealthLogMarks();
            return;
        }

        _healthLogSessions = sessions;
        PlaceHealthLogMarks();
        var (read, entries) = await Task.Run(() => (store.TryLoad(out var kept), kept));
        if (!read)
        {
            ShowBeforeAfter([], T("Le carnet de santé n'a pas pu être relu : rien n'est comparé plutôt qu'un chiffre faux."), notice ?? string.Empty);
            return;
        }

        var summary = BeforeAfter.Build(sessions, HealthLog.BootTimes(entries));
        var older = summary.Older > 0 ? Plural(summary.Older, T("{0} séance plus ancienne n'est pas affichée : elle reste dans l'Historique."), T("{0} séances plus anciennes ne sont pas affichées : elles restent dans l'Historique.")) : null;
        var unrelated = summary.Unrelated > 0 ? Plural(summary.Unrelated, T("{0} séance n'est pas montrée : MAUS ne compare pas le temps de démarrage pour ses corrections."), T("{0} séances ne sont pas montrées : MAUS ne compare pas le temps de démarrage pour leurs corrections.")) : null;

        // Une seule fois sur la carte, même si plusieurs séances manquent de démarrages.
        var howToFill = summary.Rows.Any(r => r.Verdict == BeforeAfterVerdict.NotEnough) ? T("Le carnet de santé note les démarrages à chaque audit avec « Toutes les fonctionnalités ».") : null;
        ShowBeforeAfter(
            summary.Rows,
            summary.Rows.Count > 0 ? string.Empty
                : summary.Unrelated > 0 ? T("Aucune séance à comparer pour l'instant : cette carte ne montre que les corrections qui peuvent toucher au temps de démarrage.")
                : T("Aucune correction appliquée pour l'instant : il n'y a rien à comparer. Après une séance de corrections, cette carte montre les démarrages d'avant et d'après."),
            string.Join(Environment.NewLine, new[] { howToFill, notice, older, unrelated }.OfType<string>()));
    }

    /// <summary>La fin de corrections comme celle d'une annulation rend « Appliquer la sélection » cliquable : c'est elle qui se remarque ici.</summary>
    private void OnWritingEnded(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CanApply) && !IsWriting)
        {
            PropertyChanged -= OnWritingEnded;
            _beforeAfterWaits = false;
            RefreshBeforeAfterAsync().Forget("avant et après : lecture");
        }
    }

    private void ShowBeforeAfter(IReadOnlyList<BeforeAfterRow> rows, string message, string note)
    {
        BeforeAfterRows.Clear();
        foreach (var row in rows)
        {
            BeforeAfterRows.Add(row);
        }

        BeforeAfterMessage = ShownText.WithSignsKept(message)!;
        BeforeAfterNote = ShownText.WithSignsKept(note)!;
    }

    /// <summary>
    /// Sans le moteur administrateur, le lire déclencherait l'invite de Windows : on s'en tient alors aux séances déjà lues depuis
    /// l'ouverture de MAUS. Rien de lu et rien de connu : pas de liste (<c>null</c>), jamais une liste vide qui ferait croire à un journal vide.
    /// </summary>
    private async Task<(IReadOnlyList<JournalSession>? Sessions, string? Notice)> ReadJournalWithoutAskingAsync()
    {
        try
        {
            if (await BrowseJournalIfRunningAsync() is { } listing)
            {
                return (listing.Sessions, listing.Notice);
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or JournalUnsafeException or EngineException)
        {
            return (null, T("Le journal des corrections n'a pas pu être lu : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        }

        return _journalRead && (Sessions.Count > 0 || _journalNotice is null)
            ? ([.. Sessions.Select(s => s.Session)], _journalNotice ?? _journalListing?.SetAsideNotice)
            : (null, null);
    }
}
