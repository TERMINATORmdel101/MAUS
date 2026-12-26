using System.Windows.Input;
using Maus.Core.Fixes;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une idée reçue sur l'optimisation, avec un bouton vers sa source.</summary>
public sealed class MythViewModel(Maus.Core.Reporting.OptimizationMyth myth)
{
    public override string ToString() => Claim;

    public string Claim => myth.Claim;

    public string Truth => myth.Truth;

    public string Source => myth.Source.Host;

    /// <summary>Le nom du bouton pour un lecteur d'écran : sans l'idée reçue, il se répète à l'identique sous chacune.</summary>
    public string SeeSourceName => T("{0} : {1}", Ui.SeeSource, Claim);

    public ICommand OpenSourceCommand { get; } = new AsyncCommand(() =>
    {
        ShellLauncher.OpenUrl(myth.Source);
    });
}

/// <summary>Une correction proposée, avec sa case à cocher.</summary>
/// <param name="group">Titre du groupe dans la liste (le module : « M04 · Confidentialité et télémétrie »).</param>
public sealed class ChangeViewModel(PlannedChange change, string? group = null) : ObservableObject
{
    public override string ToString() => Title;

    private bool _isSelected = change.Recommended && !change.Advanced;

    public PlannedChange Change { get; } = change;

    public string Group { get; } = group ?? change.ModuleId;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Correction choisie depuis un constat (bouton « Corriger ») : entourée pour qu'on la retrouve.</summary>
    public bool IsHighlighted
    {
        get => _isHighlighted;
        set => SetProperty(ref _isHighlighted, value);
    }

    private bool _isHighlighted;

    public string Title => ShownText.WithSignsKept(Change.Title)!;

    public string Description => ShownText.For(Change.Description)!;

    /// <summary>Date de la dernière fois que cette correction a été écrite, si le journal la dit encore en place.</summary>
    public DateTimeOffset? AppliedOn
    {
        get => _appliedOn;
        set
        {
            if (SetProperty(ref _appliedOn, value))
            {
                OnPropertyChanged(nameof(HasComeBack));
                OnPropertyChanged(nameof(ComeBackNote));
                OnPropertyChanged(nameof(Help));
            }
        }
    }

    private DateTimeOffset? _appliedOn;

    /// <summary>Déjà faite, et pourtant proposée de nouveau : le réglage est revenu, ou l'écriture n'a pas pris.</summary>
    public bool HasComeBack => AppliedOn is not null;

    public string ComeBackNote => AppliedOn is { } date
        ? ShownText.WithSignsKept(T("Déjà appliquée le {0}, mais elle n'est plus en place : l'ancien réglage est revenu (Windows, une mise à jour, un autre programme), ou la correction n'a pas eu d'effet.", date.ToLocalTime().ToString("d", Culture)))!
        : string.Empty;

    public string? Gain => Change.Gain is null ? null : T("Gain : {0}", ShownText.For(Change.Gain));

    public bool HasGain => Change.Gain is not null;

    public string? Risk => Change.Risk is null ? null : T("À savoir : {0}", ShownText.For(Change.Risk));

    public bool HasRisk => Change.Risk is not null;

    public string? Warning => Change.Warning is null ? null : T("Attention : {0}", ShownText.For(Change.Warning));

    public bool HasWarning => Change.Warning is not null;

    /// <summary>Ce que la carte dit sous son titre, pour un lecteur d'écran posé sur la case : ce que fait la correction, ce qu'il faut savoir, l'avertissement, le retour de l'ancien réglage.</summary>
    public string Help => string.Join(" ", new[] { Description, Risk, Warning, ComeBackNote }.Where(part => !string.IsNullOrWhiteSpace(part)));

    /// <summary>Teinte de la carte : rose si avertissement, sable si avancée, vert d'eau si recommandée, bleu sinon.</summary>
    public Maus.App.Appearance.Tone Tone => Change.Warning is not null
        ? Maus.App.Appearance.Tone.Rose
        : Change.Advanced
            ? Maus.App.Appearance.Tone.Sand
            : Change.Recommended ? Maus.App.Appearance.Tone.Mint : Maus.App.Appearance.Tone.Blue;

    /// <summary>
    /// Moment de l'effet, tel qu'il se dit avant d'appliquer (carte, feuille de l'accueil simple, fenêtre de confirmation). Fermer la
    /// session redémarre aussi l'Explorateur : on le dit ainsi, et le bouton qui le redémarre tout de suite est proposé après l'application.
    /// </summary>
    internal static ChangeEffect ShownEffect(ChangeEffect effect) => effect == ChangeEffect.ExplorerRestart ? ChangeEffect.SignOut : effect;

    /// <summary>
    /// Choix conseillé, effet, puis le module qui a vu le problème, annoncé comme tel (son nom, sans son code) : placé devant, « modifications
    /// risquées · Recommandé » se lirait comme un avis sur la correction.
    /// </summary>
    public string Badges => string.Join("  ·  ", new[]
    {
        Change.Advanced ? T("Avancé") : Change.Recommended ? T("Recommandé") : T("Au choix"),
        Change.Effect == ChangeEffect.Immediate ? null : Labels.Of(ShownEffect(Change.Effect)),
        ShownText.WithSignsKept(T("signalé par : {0}", ModuleNames.Plain(Change.ModuleId))),
    }.Where(b => b is not null));

    /// <summary>Le nom de « Plus de détails » pour un lecteur d'écran : il y en a un par correction.</summary>
    public string DetailsName => T("{0} : {1}", Ui.MoreDetails, Title);

    /// <summary>Aperçu technique : chaque valeur écrite, pour les curieux et les vérifications.</summary>
    public string Technical => string.Join(Environment.NewLine, Change.Writes.Select(w =>
        $"{w.Key.Describe()}  →  {(w.Value is null ? T("supprimée") : SettingValue.Display(w.Value))}"));
}

/// <summary>Une séance du journal, avec son bouton « Annuler » et une ligne par correction.</summary>
public sealed class SessionViewModel
{
    public override string ToString() => Header;

    private readonly string? _accountSid;
    private readonly HashSet<string> _notInPlace;
    private readonly HashSet<string> _notChecked;

    /// <param name="session">Séance du journal.</param>
    /// <param name="revert">Annulation de la séance, ou d'une correction.</param>
    /// <param name="accountSid">Compte de cette session Windows : le journal est commun à tout le PC.</param>
    /// <param name="comeBack">Corrections que le dernier plan propose de nouveau, ou que le dernier audit gardé ne voit plus : elles ne sont plus « en place ».</param>
    /// <param name="lastBoot">Dernier vrai démarrage de Windows ; <c>null</c> s'il est inconnu.</param>
    /// <param name="sessionOpened">Ouverture de la session Windows en cours ; <c>null</c> si elle est inconnue.</param>
    /// <param name="notChecked">Corrections que le dernier audit gardé n'a pas contrôlées : « en place » ne serait pas vérifié.</param>
    /// <param name="isConform">Dit si le dernier audit trouve conforme le constat de ce nom : une note « sans effet » ne vaut alors plus. <c>null</c> : aucun audit à consulter.</param>
    public SessionViewModel(JournalSession session, Func<SessionViewModel, string?, Task> revert, string? accountSid = null, IReadOnlySet<string>? comeBack = null, DateTimeOffset? lastBoot = null, DateTimeOffset? sessionOpened = null, IReadOnlySet<string>? notChecked = null, Func<string, bool>? isConform = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        Session = session;
        _accountSid = accountSid;

        // Un réglage du profil d'un autre compte n'a pas été lu par l'audit de celui-ci : rien ne dit qu'il est en place, ni qu'il n'y est plus.
        var applied = session.Entries
            .GroupBy(e => e.ChangeId, StringComparer.Ordinal)
            .Where(g => g.Any(e => e.State is EntryState.Applied))
            .ToLookup(g => g.Any(e => session.IsInAnotherProfile(e, accountSid)), g => g.Key);
        _notInPlace = applied[false].Where(id => comeBack?.Contains(id) == true).ToHashSet(StringComparer.Ordinal);
        _notChecked = [.. applied[true], .. applied[false].Where(id => notChecked?.Contains(id) == true && !_notInPlace.Contains(id))];
        RevertCommand = new AsyncCommand(() => revert(this, null));
        Changes = session.Entries
            .GroupBy(e => e.ChangeId)
            .Select(g => new SessionChangeViewModel(g.ToList(), () => revert(this, g.Key), session, accountSid, _notInPlace.Contains(g.Key), lastBoot, sessionOpened, _notChecked.Contains(g.Key), isConform))
            .ToList();
    }

    public JournalSession Session { get; }

    /// <summary>Le titre d'une correction, gardé par le journal dans la langue du jour où elle a été faite, dans celle d'aujourd'hui.</summary>
    internal static string TitleOf(JournalSession session, JournalEntry entry) => TodaysTitle(session, entry.ChangeTitle);

    internal static string TodaysTitle(JournalSession session, string title) =>
        Maus.Core.Localization.KeptTitles.InTodaysLanguage(title, [.. session.Entries.Select(e => e.ChangeTitle).Distinct(StringComparer.Ordinal)]);

    public ICommand RevertCommand { get; }

    /// <summary>Le nom du bouton « Annuler cette séance » pour un lecteur d'écran : avec la date de la séance, car il y en a une par séance.</summary>
    public string RevertName => T("{0} : {1}", Ui.RevertSession, When);

    /// <summary>Le nom de « Corrections de cette séance » pour un lecteur d'écran, avec la date de la séance.</summary>
    public string ChangesName => T("{0} : {1}", Ui.SessionChanges, When);

    public IReadOnlyList<SessionChangeViewModel> Changes { get; }

    /// <summary>Faite par un autre compte du PC : « Tout annuler » la laisse de côté, et l'écran le dit.</summary>
    public bool IsFromAnotherAccount => Session.IsFromAnotherAccount(_accountSid);

    /// <summary>Il reste quelque chose que ce compte peut remettre (les réglages du profil d'un autre compte n'en font pas partie).</summary>
    public bool CanRevert => Session.CanRevertAs(_accountSid);

    /// <summary>D'après le dernier audit, plus aucune correction de la séance n'est en place : « annulable » contredirait la ligne du dessous.</summary>
    private bool NothingLeftInPlace => _notInPlace.Count > 0
        && Session.Entries.Where(e => e.State.IsOutstanding()).All(e => e.State is EntryState.RevertSkipped || (e.State is EntryState.Applied && _notInPlace.Contains(e.ChangeId)));

    /// <summary>Date de la séance, seule : dans une phrase, l'état de <see cref="Header"/> dirait autre chose qu'elle.</summary>
    public string When => Session.CreatedAt.ToLocalTime().ToString("f", Culture);

    public string Header => string.Join("  ·  ", new[]
    {
        When,
        NothingLeftInPlace ? T("n'est plus en place") : Session.StateFor(_accountSid),
        IsFromAnotherAccount ? T("faite par un autre compte") : null,
    }.OfType<string>());

    public string Summary
    {
        get
        {
            // L'audit dit qu'une correction n'est plus en place, pas combien de ses valeurs sont revenues : elle se compte entière, à part.
            var written = Session.Entries.Count(e => e.State is EntryState.Applied && _notChecked.Contains(e.ChangeId));
            var applied = Session.Entries.Count(e => e.State is EntryState.Applied && !_notInPlace.Contains(e.ChangeId)) - written;
            var reverted = Session.Entries.Count(e => e.State is EntryState.Reverted);
            var interrupted = Session.Entries.Count(e => e.State is EntryState.Pending);
            var changedSince = Session.Entries.Count(e => e.State is EntryState.RevertSkipped);
            var point = Session.RestorePoint is { } rp
                ? T("point de restauration n° {0}", rp.SequenceNumber)
                : T("sans point de restauration");

            // Seuls les comptes qui existent ; s'il n'y en a aucun, le premier reste, pour que la ligne dise quelque chose.
            static string? Part(int count, string one, string many) => count == 0 ? null : Plural(count, one, many);
            var parts = new[]
            {
                Part(_notInPlace.Count, T("{0} correction n'est plus en place"), T("{0} corrections ne sont plus en place")),
                _notInPlace.Count == 0
                    ? Part(applied, T("{0} valeur en place"), T("{0} valeurs en place"))
                    : Part(applied, T("{0} autre valeur en place"), T("{0} autres valeurs en place")),
                Part(written, T("{0} valeur écrite"), T("{0} valeurs écrites")),
                Part(reverted, T("{0} valeur restaurée"), T("{0} valeurs restaurées")),
                interrupted == 0 ? null : T("{0} à vérifier", interrupted),
                Part(changedSince, T("{0} valeur modifiée depuis"), T("{0} valeurs modifiées depuis")),
            }.OfType<string>().ToList();
            return (parts.Count == 0 ? Plural(0, T("{0} valeur en place"), T("{0} valeurs en place")) : string.Join(", ", parts)) + " · " + point;
        }
    }
}

/// <summary>Une correction d'une séance, avec son propre bouton « Annuler ».</summary>
public sealed class SessionChangeViewModel
{
    public override string ToString() => Title;

    private readonly IReadOnlyList<JournalEntry> _entries;
    private readonly JournalSession _session;
    private readonly string? _accountSid;
    private readonly bool _comeBack;
    private readonly bool _notChecked;
    private readonly DateTimeOffset? _lastBoot;
    private readonly DateTimeOffset? _sessionOpened;
    private readonly Func<string, bool>? _isConform;

    public SessionChangeViewModel(IReadOnlyList<JournalEntry> entries, Func<Task> revert, JournalSession session, string? accountSid = null, bool comeBack = false, DateTimeOffset? lastBoot = null, DateTimeOffset? sessionOpened = null, bool notChecked = false, Func<string, bool>? isConform = null)
    {
        _isConform = isConform;
        _entries = entries;
        _session = session;
        _accountSid = accountSid;
        _comeBack = comeBack;
        _notChecked = notChecked;
        _lastBoot = lastBoot;
        _sessionOpened = sessionOpened;
        Title = SessionViewModel.TitleOf(session, entries[0]);
        RevertCommand = new AsyncCommand(revert);
    }

    public ICommand RevertCommand { get; }

    /// <summary>L'identifiant de la correction dans sa séance.</summary>
    public string ChangeId => _entries[0].ChangeId;

    public string Title { get; }

    /// <summary>Le nom du bouton « Annuler cette correction » pour un lecteur d'écran : la correction, puis la date de sa séance (la même correction peut avoir été faite plusieurs fois).</summary>
    public string RevertName => Named(Ui.Revert);

    /// <summary>Le nom de « Détails techniques » pour un lecteur d'écran, avec la même suite.</summary>
    public string DetailsName => Named(Ui.TechnicalDetails);

    private string Named(string label) => T("{0} : {1}", label, Title + "  ·  " + _session.CreatedAt.ToLocalTime().ToString("f", Culture));

    public bool CanRevert => _entries.Any(e => e.State.IsOutstanding() && !_session.IsInAnotherProfile(e, _accountSid));

    /// <summary>Une valeur attend d'être remise, mais seul le compte de la séance peut le faire.</summary>
    private bool WaitsForItsAccount => _entries.Any(e => e.State.IsOutstanding() && _session.IsInAnotherProfile(e, _accountSid));

    public string State => _entries.Select(e => e.State).Distinct().ToList() switch
    {
        [EntryState.Applied] when _comeBack => T("n'est plus en place"),
        [EntryState.Applied] when _notChecked => T("faite"),
        [EntryState.Applied] => T("en place"),
        [EntryState.Reverted] => T("annulée"),
        [EntryState.RevertSkipped] => T("modifiée depuis"),
        [EntryState.Failed] => T("échec, origine remise"),
        [EntryState.Pending] => ShownText.WithSignsKept(T("interrompue : peut-être appliquée, « Annuler cette correction » vérifie"))!,
        _ when _entries.Any(e => e.State == EntryState.RollbackFailed) => ShownText.WithSignsKept(T("retour arrière raté : peut-être encore en place, « Annuler cette correction » réessaie"))!,

        // Une valeur jamais écrite (correction coupée en route) ou déjà remise n'a plus rien à rendre : le reste est annulé, tout l'est.
        _ when _entries.All(e => e.State is EntryState.Reverted or EntryState.Failed) => T("annulée"),
        _ => T("en partie annulée"),
    };

    /// <summary>
    /// Note gardée par le journal, sauf une attente finie depuis (redémarrage du PC ou de l'Explorateur, ouverture de session), et sauf
    /// « sans effet » quand la correction est en place et que le dernier audit trouve son constat conforme (comme dans le rapport).
    /// </summary>
    public string? Note => WaitsForItsAccount
        ? JournalSession.InAnotherProfileNotice
        : NoEffectIsOver(_entries.Select(e => FixVerification.NoteOf(e, _session.CreatedAt, _lastBoot, _sessionOpened)).FirstOrDefault(n => n is not null));

    private string? NoEffectIsOver(string? note) =>
        FixVerification.IsNoEffectNote(note) && !_comeBack && !_notChecked && _isConform?.Invoke(ChangeId) == true ? null : note;

    public bool HasNote => Note is not null;

    /// <summary>Chaque valeur écrite, avant et après : sous « Détails techniques ».</summary>
    public string Details => string.Join(Environment.NewLine, _entries.Select(e =>
        $"{e.Key.Describe()} = {SettingValue.Display(e.Before)} → {SettingValue.Display(e.After)}"));
}
