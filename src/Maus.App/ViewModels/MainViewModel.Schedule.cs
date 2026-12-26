using System.Windows.Input;
using Maus.Core.Diagnostics;
using Maus.Core.Engine;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Vos choix : audit automatique chaque semaine (tâche planifiée créée ou retirée à la demande).</summary>
public sealed partial class MainViewModel
{
    private ChoiceOption<DayOfWeek?>? _scheduleChoice;
    private bool _loadingSchedule;

    /// <summary>Jour de la tâche à remettre en place (dossier d'une version précédente du Store, ou droits d'une version précédente) ; <c>null</c> si tout va bien.</summary>
    private DayOfWeek? _outdatedDay;

    /// <summary>La tâche à remettre en place a encore les droits d'une version précédente, sans être sur un ancien dossier.</summary>
    private bool _outdatedRightsOnly;

    /// <summary>La tâche à remettre en place est désactivée dans le Planificateur : la recréer la remettrait en marche, la question le dit.</summary>
    private bool _outdatedDisabled;

    /// <summary>Désactivé (par défaut) ou un jour de la semaine, à midi.</summary>
    public IReadOnlyList<ChoiceOption<DayOfWeek?>> ScheduleOptions { get; } =
    [
        new(T("Désactivé"), null),
        new(T("Chaque lundi à midi"), DayOfWeek.Monday),
        new(T("Chaque mardi à midi"), DayOfWeek.Tuesday),
        new(T("Chaque mercredi à midi"), DayOfWeek.Wednesday),
        new(T("Chaque jeudi à midi"), DayOfWeek.Thursday),
        new(T("Chaque vendredi à midi"), DayOfWeek.Friday),
        new(T("Chaque samedi à midi"), DayOfWeek.Saturday),
        new(T("Chaque dimanche à midi"), DayOfWeek.Sunday),
    ];

    public IReadOnlyList<ChoiceOption<Maus.Core.Preferences.WeeklyNotification>> WeeklyNotificationOptions { get; } =
    [
        new(T("Seulement si un problème rouge est trouvé (recommandé)"), Maus.Core.Preferences.WeeklyNotification.RedOnly),
        new(T("À chaque audit, avec un résumé"), Maus.Core.Preferences.WeeklyNotification.Always),
        new(T("Jamais (voir la page Suivi)"), Maus.Core.Preferences.WeeklyNotification.Never),
    ];

    /// <summary>Dernière valeur connue : la lire par le moteur bloquerait le fil de l'interface à chaque affichage.</summary>
    private Maus.Core.Preferences.WeeklyNotification _weeklyNotification;

    /// <summary>Choix protégé : il s'enregistre par le moteur, et la liste est grisée en mode limité comme tous les choix protégés.</summary>
    public ChoiceOption<Maus.Core.Preferences.WeeklyNotification> WeeklyNotificationChoice
    {
        get => WeeklyNotificationOptions.FirstOrDefault(o => o.Value == _weeklyNotification) ?? WeeklyNotificationOptions[0];
        set
        {
            if (value is not null && value != WeeklyNotificationChoice)
            {
                SaveWeeklyNotificationAsync(value.Value).Forget("audit hebdomadaire : notification", ReportWeeklyNotificationError);
            }
        }
    }

    /// <summary>Erreur imprévue, à l'enregistrement ou à la relecture : dite aussi à côté de la liste et sur l'accueil simple.</summary>
    private void ReportWeeklyNotificationError(Exception ex)
    {
        SayRefusedChoice(T("Votre choix n'a pas pu être enregistré ou relu : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        ScheduleResult = StatusText;
    }

    private void ShowWeeklyNotification(Maus.Core.Preferences.WeeklyNotification level)
    {
        _weeklyNotification = level;
        OnPropertyChanged(nameof(WeeklyNotificationChoice));
    }

    /// <summary>Choix enregistré ou refusé : la liste reprend ce que le magasin a vraiment gardé.</summary>
    private async Task SaveWeeklyNotificationAsync(Maus.Core.Preferences.WeeklyNotification level)
    {
        try
        {
            ScheduleResult = await UpdatePreferencesAsync(p => p with { WeeklyNotification = level }) ? string.Empty : StatusText;
        }
        finally
        {
            ShowWeeklyNotification(await Task.Run(() => PreferencesStore.Load().WeeklyNotification));
        }
    }

    /// <summary>La tâche telle qu'elle a été lue en dernier ; <c>null</c> avant la première lecture, ou si la dernière a échoué.</summary>
    private Maus.Core.Engine.Broker.ScheduleState? _schedule;

    /// <summary>L'état de la tâche est connu : avant, la liste dirait « Désactivé » sans l'avoir lu.</summary>
    public bool IsScheduleRead => _schedule is not null;

    public bool HasScheduleNotice => ScheduleNotice is not null;

    /// <summary>À côté de la liste : la tâche est celle d'un autre compte (ce choix-ci la remplacerait), ou elle ne se lance plus.</summary>
    public string? ScheduleNotice => _schedule is { OfAnotherAccount: true }
        ? T("L'audit automatique actuel n'a pas été programmé depuis ce compte : il tourne pour un autre compte de ce PC.")
        : Maus.Core.Follow.QuietWeek.StoppedText(_schedule);

    private string _scheduleResult = string.Empty;

    /// <summary>Résultat du dernier changement, répété dans les Paramètres : la barre d'état de la fenêtre principale ne s'y voit pas.</summary>
    public string ScheduleResult
    {
        get => _scheduleResult;
        private set
        {
            if (SetProperty(ref _scheduleResult, value))
            {
                OnPropertyChanged(nameof(HasScheduleResult));
            }
        }
    }

    public bool HasScheduleResult => ScheduleResult.Length > 0;

    private void SayScheduleResult(string text)
    {
        StatusText = text;
        ScheduleResult = text;
    }

    public ChoiceOption<DayOfWeek?> ScheduleChoice
    {
        get => _scheduleChoice ?? ScheduleOptions[0];
        set
        {
            if (value is null || value == ScheduleChoice || _loadingSchedule)
            {
                return;
            }

            ChangeScheduleAsync(value).Forget("audit hebdomadaire : changement", ex => SayScheduleResult(T("L'audit automatique n'a pas pu être modifié : {0}", Maus.Core.Diagnostics.ErrorText.For(ex))));
        }
    }

    /// <summary>Chemin de MAUS que la tâche devrait lancer ; remplaçable pour les tests.</summary>
    internal string CurrentExecutable { get; set; } = TaskSchedulerClient.Executable;

    /// <summary>Type d'un lecteur, d'après sa racine (« E:\ ») ; remplaçable pour les tests.</summary>
    internal Func<string, System.IO.DriveType> DriveTypeOf { get; set; } = root => new System.IO.DriveInfo(root).DriveType;

    /// <summary>MAUS est dans Program Files, ou c'est celui du Microsoft Store, même rangé sur un autre disque : la tâche l'y retrouvera.</summary>
    private bool IsInstalled => ScheduledAudit.IsInStoreFolder(CurrentExecutable)
        || ScheduledAudit.IsInProtectedFolder(CurrentExecutable, ScheduledAudit.ProtectedRoots());

    /// <summary>
    /// Pourquoi l'audit de la semaine ne se programme pas d'ici ; <c>null</c> s'il se programme. Une clé USB retirée, la tâche échouerait
    /// chaque semaine. Un disque branché en USB se dit souvent fixe : il n'est pas refusé, et <see cref="ScheduleRisk"/> prévient.
    /// Un partage réseau (« \\serveur\partage ») n'a pas de lettre : son type n'est pas demandé, .NET répondrait par une erreur.
    /// </summary>
    private string? ScheduleRefusal =>
        !IsInstalled && System.IO.Path.GetPathRoot(CurrentExecutable) is [_, ':', ..] root && DriveTypeOf(root) == System.IO.DriveType.Removable
            ? T("Ce MAUS est lancé depuis {0}, un lecteur que l'on retire : l'audit de la semaine ne pourrait plus se faire. Installez MAUS, puis programmez l'audit.", root)
            : null;

    /// <summary>Ce que la question dit de plus quand MAUS n'est pas installé : la tâche garde le chemin de son dossier.</summary>
    private string? ScheduleRisk => IsInstalled
        ? null
        : T("Ce MAUS est lancé depuis {0} : si ce dossier est déplacé ou supprimé, l'audit ne se fera plus.", System.IO.Path.GetDirectoryName(CurrentExecutable) ?? CurrentExecutable);

    /// <summary>La tâche de la semaine n'est plus celle que cette version poserait : l'accueil le dit, et seul son bouton la remet en place.</summary>
    public bool IsScheduleOutdated => _outdatedDay is not null;

    public string ScheduleOutdatedText => _outdatedRightsOnly
        ? T("La tâche de l'audit de la semaine date d'une version précédente de MAUS, qui lui donnait les droits administrateur. Cette version la fait tourner sans ces droits.")
        : Ui.ScheduleOutdated;

    public ICommand MoveScheduleCommand { get; }

    /// <summary>Alerte de l'audit de la semaine restée sans réponse : dite à l'ouverture suivante, jusqu'au prochain audit.</summary>
    public string MissedAlert { get; private set; } = string.Empty;

    public bool HasMissedAlert => MissedAlert.Length > 0;

    /// <summary>Date et compte de cette alerte : sa note n'est plus sur le disque, et la phrase se refait dans une autre langue.</summary>
    private (DateTimeOffset At, int Problems)? _missedAlert;

    private void LoadMissedAlert() => ShowMissedAlert(_histories.MissedAlert?.Take());

    /// <summary>Changement de langue : l'alerte à laquelle aucun audit n'a encore répondu est redite, dans la nouvelle langue.</summary>
    private void KeepMissedAlertOf(MainViewModel replaced)
    {
        if (!HasMissedAlert)
        {
            ShowMissedAlert(replaced._missedAlert);
        }
    }

    private void ShowMissedAlert((DateTimeOffset At, int Problems)? alert)
    {
        if (alert is { } missed)
        {
            _missedAlert = missed;
            MissedAlert = missed.Problems > 1
                ? T("L'audit de la semaine du {0:d} a trouvé {1} problèmes, et son alerte est restée sans réponse. Lancez un audit pour les revoir.", missed.At.LocalDateTime, missed.Problems)
                : T("L'audit de la semaine du {0:d} a trouvé {1} problème, et son alerte est restée sans réponse. Lancez un audit pour le revoir.", missed.At.LocalDateTime, missed.Problems);
            OnPropertyChanged(nameof(MissedAlert));
            OnPropertyChanged(nameof(HasMissedAlert));
        }
    }

    /// <summary>Un audit vient de se faire, avec ou sans droits : l'alerte de la semaine a eu sa réponse.</summary>
    private void ForgetMissedAlert()
    {
        _missedAlert = null;
        MissedAlert = string.Empty;
        OnPropertyChanged(nameof(MissedAlert));
        OnPropertyChanged(nameof(HasMissedAlert));
    }

    /// <summary>
    /// À l'ouverture, version du Store seulement : lit la tâche sans rien recréer ni rien demander.
    /// Celui qui a choisi l'audit automatique pour ne plus y penser apprend ainsi qu'il ne se lance plus.
    /// </summary>
    internal async Task CheckScheduleAtOpeningAsync()
    {
        if (ScheduledAudit.IsInStoreFolder(CurrentExecutable))
        {
            await LoadScheduleAsync();
        }
    }

    /// <summary>Paramètres ouverts : relit la tâche et le choix de notification, sans rien demander ni rien changer.</summary>
    internal async Task LoadWeeklySettingsAsync()
    {
        ScheduleResult = string.Empty;
        ShowWeeklyNotification(await Task.Run(() => PreferencesStore.Load().WeeklyNotification));
        await LoadScheduleAsync();
    }

    /// <summary>Lit l'état réel de la tâche (elle peut avoir été retirée ou désactivée dans le Planificateur de tâches).</summary>
    private async Task LoadScheduleAsync()
    {
        Maus.Core.Engine.Broker.ScheduleState state;
        try
        {
            state = await Engine.GetScheduleAsync(CancellationToken.None);
            _schedule = state;
        }
        catch
        {
            _schedule = null;
            throw;
        }
        finally
        {
            OnPropertyChanged(nameof(IsScheduleRead));
            OnPropertyChanged(nameof(ScheduleNotice));
            OnPropertyChanged(nameof(HasScheduleNotice));
        }

        var day = state.Day;

        // La tâche d'un autre compte n'est jamais proposée ici : la remplacer passe par la liste, qui le dit. Une tâche désactivée
        // non plus pour son dossier : elle l'a peut-être été exprès.
        var oldFolder = state is { Command: { } command, Disabled: false } && ScheduledAudit.IsOlderStoreFolder(command, CurrentExecutable);
        _outdatedDay = state is { Day: { } taskDay, OfAnotherAccount: false } && (oldFolder || state.KeepsOldRights) ? taskDay : null;
        _outdatedRightsOnly = _outdatedDay is not null && !oldFolder;
        _outdatedDisabled = state.Disabled;
        OnPropertyChanged(nameof(IsScheduleOutdated));
        OnPropertyChanged(nameof(ScheduleOutdatedText));
        _loadingSchedule = true;
        try
        {
            _scheduleChoice = ScheduleOptions.FirstOrDefault(o => o.Value == day) ?? ScheduleOptions[0];
            OnPropertyChanged(nameof(ScheduleChoice));
        }
        finally
        {
            _loadingSchedule = false;
        }
    }

    /// <summary>Relit la tâche après un changement : un échec de cette lecture ne remplace jamais le résultat du changement.</summary>
    private async Task ReloadScheduleAsync()
    {
        try
        {
            await LoadScheduleAsync();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Security.SecurityException or Maus.Core.Engine.Broker.EngineException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("audit hebdomadaire : tâche non relue après un changement (" + ex.GetType().Name + ")");
        }
    }

    /// <summary>« Remettre en place » : même jour, par le moteur (autorisation de Windows), après une question.</summary>
    private async Task MoveScheduleAsync()
    {
        if (_outdatedDay is not { } day)
        {
            return;
        }

        if (ScheduleRefusal is { } refusal)
        {
            Say(refusal);
            return;
        }

        var question = _outdatedRightsOnly
            ? T("La tâche de l'audit de la semaine a encore les droits administrateur que lui donnait une version précédente de MAUS. MAUS va la recréer sur cette version, le même jour et sans ces droits. Windows peut demander votre autorisation.")
            : T("La tâche de l'audit de la semaine pointe encore vers le dossier de l'ancienne version de MAUS. MAUS va la recréer sur cette version, le même jour et sans droits administrateur. Windows peut demander votre autorisation.");
        if (_outdatedDisabled)
        {
            question += " " + T("Cette tâche est désactivée dans le Planificateur de tâches : elle sera de nouveau active.");
        }

        if (!Confirm(T("Audit automatique chaque semaine ?"), Maus.Core.Reporting.ConfirmationText.Build(question, risk: ScheduleRisk, undo: T("choisissez « Désactivé » dans la même liste : la tâche est retirée du Planificateur."))))
        {
            return;
        }

        try
        {
            var error = await Engine.SetScheduleAsync(day, CancellationToken.None);
            if (error is null)
            {
                // Vrai dès maintenant, même si la relecture échoue ; une relecture réussie remet l'état réel.
                _outdatedDay = null;
                OnPropertyChanged(nameof(IsScheduleOutdated));
            }

            Say(error is null ? T("L'audit de la semaine est remis en place sur cette version de MAUS.") : T("La tâche n'a pas pu être créée : {0}", error));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Security.SecurityException or Maus.Core.Engine.Broker.EngineException)
        {
            Say(T("L'audit automatique n'a pas pu être modifié : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        }
        finally
        {
            await ReloadScheduleAsync();
        }
    }

    private async Task ChangeScheduleAsync(ChoiceOption<DayOfWeek?> choice)
    {
        ScheduleResult = string.Empty;
        try
        {
            // Refusé avant toute demande de droits à Windows. « Désactivé » ne l'est jamais : il retire la tâche, d'où que MAUS soit lancé.
            if (choice.Value is not null && ScheduleRefusal is { } refusal)
            {
                SayScheduleResult(refusal);
                return;
            }

            // Relue avec les droits juste avant de demander : sans eux, Windows dit absente la tâche d'un autre compte. Le moteur
            // tourne déjà, sinon la liste est grisée ; s'il vient de s'arrêter, c'est lui qui repart, ce choix en a besoin.
            if (EngineHost.OnDemand is { } onDemand)
            {
                await onDemand.EnsureElevatedAsync(CancellationToken.None);
            }

            if ((await Engine.GetScheduleAsync(CancellationToken.None)).OfAnotherAccount
                && !Confirm(T("Tâche d'un autre compte"), T("L'audit automatique actuel n'a pas été programmé depuis ce compte : Windows n'en garde qu'un par PC. Si vous continuez, il sera remplacé ou retiré, et l'autre compte n'aura plus le sien.") + Environment.NewLine + T("Continuer ?")))
            {
                return;
            }

            if (choice.Value is not null
                && !Confirm(T("Audit automatique chaque semaine ?"), Maus.Core.Reporting.ConfirmationText.Build(T("MAUS va créer une tâche dans le Planificateur de tâches de Windows (« {0} ») : si vous êtes connecté à ce moment-là (sinon à la prochaine occasion), MAUS fait un audit en lecture seule, sans fenêtre, en priorité basse et sans réseau : il lit ce que Windows Update a déjà trouvé, et la liste des logiciels à mettre à jour attend votre prochain audit. À la fin, il se signale selon votre choix dans « Prévenir après l'audit » (par défaut : seulement s'il trouve un problème rouge). Rien n'est envoyé. Vous pouvez l'arrêter ici à tout moment.", choice.Label), risk: ScheduleRisk, undo: T("choisissez « Désactivé » dans la même liste : la tâche est retirée du Planificateur."))))
            {
                return;
            }

            var error = await Engine.SetScheduleAsync(choice.Value, CancellationToken.None);
            if (error is null)
            {
                // La liste et le bandeau de l'accueil suivent le changement même si la relecture échoue ; une relecture réussie
                // remet l'état réel.
                _scheduleChoice = choice;
                _outdatedDay = null;
                OnPropertyChanged(nameof(ScheduleChoice));
                OnPropertyChanged(nameof(IsScheduleOutdated));
            }

            if (choice.Value is not null)
            {
                SayScheduleResult(error is null ? T("Audit automatique programmé (« {0} »).", choice.Label) : T("La tâche n'a pas pu être créée : {0}", error));
            }
            else
            {
                SayScheduleResult(error is null ? T("Audit automatique arrêté : la tâche planifiée a été retirée.") : T("La tâche n'a pas pu être retirée : {0}", error));
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Security.SecurityException or Maus.Core.Engine.Broker.EngineException)
        {
            SayScheduleResult(T("L'audit automatique n'a pas pu être modifié : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        }
        finally
        {
            // Toujours l'état réel : la liste ne doit jamais afficher un jour pour lequel aucune tâche n'existe.
            await ReloadScheduleAsync();

            // La liste des Paramètres disparaît quand la tâche n'est pas lue : jamais sans un mot.
            if (!IsScheduleRead && !HasScheduleResult)
            {
                SayScheduleResult(T("L'état de l'audit de la semaine n'a pas pu être lu pour l'instant : cette carte ne peut rien en dire."));
            }
        }
    }
}
