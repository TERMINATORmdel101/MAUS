using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Fixes;
using Maus.Core.Preferences;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une option de liste déroulante : libellé affiché et valeur.</summary>
public sealed record ChoiceOption<T>(string Label, T Value)
{
    /// <summary>Ce que lit un lecteur d'écran pour un élément de liste.</summary>
    public override string ToString() => Label;
}

/// <summary>Vos choix : profil Game Bar, alimentation du portable, constats marqués « voulu ».</summary>
public sealed partial class MainViewModel
{
    private ChoiceOption<int?> _gameBarChoice;
    private ChoiceOption<LaptopPowerChoice> _laptopChoice;
    private bool _loadingChoices;
    private bool _isLaptop;

    public IReadOnlyList<ChoiceOption<int?>> GameBarOptions { get; } =
    [
        new(T("Automatique : le profil détecté par MAUS"), null),
        new(T("Profil 1 : je n'utilise ni l'app Xbox ni le Game Pass"), 1),
        new(T("Profil 2 : j'utilise l'app Xbox ou le Game Pass"), 2),
        new(T("Profil 3 : Game Bar complète (recommandé sur Ryzen X3D à deux groupes de cœurs)"), 3),
    ];

    /// <summary>Les réponses possibles pour un portable ; refaites quand l'audit reconnaît un processeur pour lequel MAUS ne conseille rien sur secteur.</summary>
    public IReadOnlyList<ChoiceOption<LaptopPowerChoice>> LaptopOptions { get; private set; } = LaptopOptionsFor(noAdviceOnAc: false);

    /// <param name="noAdviceOnAc">Ryzen X3D à deux groupes de cœurs : le Module 5 dit ne rien recommander sur secteur, la liste non plus.</param>
    private static IReadOnlyList<ChoiceOption<LaptopPowerChoice>> LaptopOptionsFor(bool noAdviceOnAc) =>
    [
        new(noAdviceOnAc ? T("Pas encore choisi") : T("Pas encore choisi (proposition : performance sur secteur, Équilibré sur batterie)"), LaptopPowerChoice.NotChosen),
        new(noAdviceOnAc ? T("Performance sur secteur, Équilibré sur batterie") : T("Performance sur secteur, Équilibré sur batterie (recommandé)"), LaptopPowerChoice.Performance),
        new(T("Performance partout (autonomie réduite)"), LaptopPowerChoice.PerformanceEverywhere),
        new(T("Autonomie (Équilibré sur secteur, Meilleure efficacité énergétique sur batterie)"), LaptopPowerChoice.Battery),
    ];

    /// <summary>Le Module 5 ne recommande aucun mode sur secteur à ce processeur (deux groupes de cœurs, dont un avec 3D V-Cache).</summary>
    private static bool HasNoAdviceOnAc(Maus.Core.Engine.Broker.EngineSnapshot context) => context.Hardware.Cpu.IsAsymmetricDualCcdX3D;

    /// <summary>Langues proposées, chacune écrite dans sa propre langue.</summary>
    public IReadOnlyList<ChoiceOption<string>> LanguageOptions { get; } =
        [.. Maus.Core.Localization.Texts.Languages.Select(l => new ChoiceOption<string>(l.Name, l.Code))];

    /// <summary>
    /// Changement de langue (fenêtre recréée) ; <c>false</c> si la fenêtre n'a pas été remplacée. Remplaçable pour les tests.
    /// </summary>
    public Func<string, bool, bool> SwitchLanguage { get; init; } = App.SwitchLanguage;

    /// <summary>
    /// Une opération qu'un changement de langue couperait : la fenêtre est recréée, et l'ancienne emporterait en se fermant le
    /// suivi d'une réparation, d'une annulation ou d'un point de restauration (après la question « Fermer MAUS ? »), et un relevé de
    /// mesures perdrait son bilan ; une mesure de batterie ou de latence, un test de connexion, une analyse du disque ou un diagnostic,
    /// son résultat. Un test qui se prépare poserait sa question, puis partirait, sans fenêtre pour le montrer ni l'arrêter.
    /// La fenêtre qui remplace celle-ci ne saurait plus qu'un benchmark tourne, et personne ne garderait sa passe.
    /// « C'est fait, vérifiez » répondrait dans l'ancienne fenêtre, et la liste des logiciels à mettre à jour s'ouvrirait après elle.
    /// Un relevé compte dès qu'il est demandé, et jusqu'à ce que son bilan soit complet. La balade Wi-Fi n'en fait pas partie : elle n'a pas de bilan.
    /// </summary>
    internal bool IsBusyForLanguageChange =>
        IsRunning || IsWriting || _simpleBusy || Workshop.IsTestRunning || Workshop.IsPreparingTest
        || Workshop.IsPreparingRecording || Workshop.IsRecording || Workshop.IsFinishingRecording
        || _monitorWindow is { IsRecordingByHand: true } or { IsFinishingRecording: true }
        || Workshop.IsBatteryMeasuring || Workshop.IsNetTesting || Workshop.IsScanning || Workshop.IsDiagnosing || Workshop.IsLatencyRunning
        || Workshop.IsBenchmarkRunning || Views.ToolWindow.IsRunning || IsCreatingRestorePoint || Workshop.IsCreatingRestorePoint
        || _rechecking || IsCheckingSoftware;

    public ChoiceOption<string> LanguageChoice
    {
        get => LanguageOptions.FirstOrDefault(o => o.Value == Language) ?? LanguageOptions[0];
        set
        {
            if (value is null || value.Value == Language)
            {
                return;
            }

            // Changer de langue recrée la fenêtre : jamais pendant un audit, une correction, une annulation, un test, une mesure, un relevé,
            // un outil de Windows ou la création d'un point de restauration.
            if (IsBusyForLanguageChange)
            {
                RefuseLanguageChange();
                return;
            }

            ChangeLanguageAsync(value.Value).Forget("changement de langue", ex => SayRefusedChoice(T("La langue n'a pas pu être changée : {0}", Maus.Core.Diagnostics.ErrorText.For(ex))));
        }
    }

    private void RefuseLanguageChange()
    {
        var (refusal, before) = (T("Attendez la fin de l'opération en cours pour changer de langue."), StatusText);
        Say(refusal, duringStep: true);
        OnPropertyChanged(nameof(LanguageChoice));
        EndRefusalWhenFreeAsync().Forget("refus du changement de langue");
        if (before != refusal)
        {
            EndRefusedStatusWhenFreeAsync(refusal, before).Forget("refus du changement de langue : phrase d'état");
        }
    }

    /// <summary>La phrase d'état, lue sur toutes les pages : à la fin de l'opération, celle d'avant le refus revient si rien d'autre ne s'y est écrit.</summary>
    private async Task EndRefusedStatusWhenFreeAsync(string refusal, string before)
    {
        if (!IsBusyForLanguageChange)
        {
            return;
        }

        while (IsBusyForLanguageChange && StatusText == refusal)
        {
            await Task.Delay(500);
        }

        if (StatusText == refusal)
        {
            StatusText = before;
        }
    }

    private bool _refusalShown;

    /// <summary>L'opération peut finir sans que l'accueil simple change d'étape (un relevé de l'Atelier) : la phrase du refus part alors avec elle.</summary>
    private async Task EndRefusalWhenFreeAsync()
    {
        if (_refusalShown || !IsBusyForLanguageChange || _simpleHome is not { HasStepNotice: true } home)
        {
            return;
        }

        _refusalShown = true;
        try
        {
            while (IsBusyForLanguageChange && home.HasStepNotice)
            {
                await Task.Delay(500);
            }

            home.EndStepNotice();
        }
        finally
        {
            _refusalShown = false;
        }
    }

    /// <summary>
    /// Pourquoi le dernier changement de langue n'a pas été enregistré ; la fenêtre qui remplace celle-ci le redit, dans sa langue. Une
    /// erreur propre à MAUS garde le texte de la langue d'avant : la nouvelle fenêtre dit alors le refus sans sa raison.
    /// </summary>
    private Exception? _languageNotSaved;

    /// <summary>Changement de langue : la nouvelle fenêtre dit elle-même que le choix n'a pas été enregistré, l'ancienne n'est plus là pour le dire.</summary>
    internal void SayRefusedLanguageOf(MainViewModel replaced)
    {
        if (replaced._languageNotSaved is { } refusal)
        {
            SayRefusedChoice(refusal is JournalUnsafeException or Maus.Core.Engine.Broker.EngineException
                ? T("Votre choix n'a pas pu être enregistré.")
                : T("Votre choix n'a pas pu être enregistré : {0}", Maus.Core.Diagnostics.ErrorText.For(refusal)));
        }
    }

    /// <summary>Ce que la nouvelle fenêtre ne peut pas reprendre, une ligne par résultat ; le reste passe par <see cref="KeepMoreToolsOf"/>.</summary>
    internal IEnumerable<string> LostWithLanguage()
    {
        if (Workshop.HasCauses)
        {
            yield return T("le résultat de « Pourquoi mon PC est lent ? »");
        }

        if (_monitorWindow is { HasRecordingSummary: true })
        {
            yield return T("le bilan du relevé, dans la fenêtre de surveillance");
        }
    }

    private bool AcceptsLosses()
    {
        var lost = LostWithLanguage().ToList();
        return lost.Count == 0 || Confirm(T("Changer de langue ?"),
            T("MAUS va rouvrir sa fenêtre dans l'autre langue. Vos tests et vos corrections restent, mais ceci sera effacé :") + Environment.NewLine
            + string.Join(Environment.NewLine, lost.Select(l => "• " + l)) + Environment.NewLine + Environment.NewLine + T("Changer de langue quand même ?"));
    }

    private async Task ChangeLanguageAsync(string code)
    {
        // Laisse la liste déroulante terminer sa mise à jour avant une question.
        await Task.Yield();
        if (!AcceptsLosses())
        {
            // Rien n'est enregistré : la liste remontre la langue d'aujourd'hui.
            OnPropertyChanged(nameof(LanguageChoice));
            return;
        }

        _languageNotSaved = null;
        string? previous = null;
        var saved = false;
        try
        {
            await Task.Run(() => PreferencesStore.Update(p =>
            {
                previous = p.Language;
                return p with { Language = code };
            }));
            saved = true;
        }
        catch (Exception ex) when (ex is JournalUnsafeException or Maus.Core.Engine.Broker.EngineException or System.IO.IOException or UnauthorizedAccessException)
        {
            // La langue change quand même pour cette ouverture de MAUS.
            _languageNotSaved = ex;
            SayRefusedChoice(T("Votre choix n'a pas pu être enregistré : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        }

        // Une opération a pu commencer pendant l'enregistrement : la fenêtre reste, dans sa langue, et le choix précédent revient.
        if (!IsBusyForLanguageChange && SwitchLanguage(code, HasAudit))
        {
            return;
        }

        if (saved)
        {
            try
            {
                await Task.Run(() => PreferencesStore.Update(p => p with { Language = previous }));
            }
            catch (Exception ex) when (ex is JournalUnsafeException or Maus.Core.Engine.Broker.EngineException or System.IO.IOException or UnauthorizedAccessException)
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add("langue précédente non remise après un changement refusé (" + ex.GetType().Name + ")");
            }
        }

        RefuseLanguageChange();
    }

    public bool IsLaptop
    {
        get => _isLaptop;
        private set => SetProperty(ref _isLaptop, value);
    }

    public ChoiceOption<int?> GameBarChoice
    {
        get => _gameBarChoice;
        set
        {
            var previous = _gameBarChoice;
            if (value is null || !SetProperty(ref _gameBarChoice, value) || _loadingChoices)
            {
                return;
            }

            ChangeGameBarAsync(previous, value).Forget("choix du profil Game Bar", ReportChoiceError);
        }
    }

    public ChoiceOption<LaptopPowerChoice> LaptopChoice
    {
        get => _laptopChoice;
        set
        {
            if (value is null || !SetProperty(ref _laptopChoice, value) || _loadingChoices)
            {
                return;
            }

            ChangeLaptopAsync(value).Forget("choix de l'alimentation du portable", ReportChoiceError);
        }
    }

    /// <summary>Affiche les choix enregistrés, sans déclencher de mise à jour.</summary>
    private void LoadChoices(Maus.Core.Engine.Broker.EngineSnapshot context)
    {
        _loadingChoices = true;
        try
        {
            IsLaptop = context.Hardware.IsLaptop;
            GameBarChoice = GameBarOptions.FirstOrDefault(o => o.Value == context.Preferences.GameBarProfile) ?? GameBarOptions[0];

            // Seulement si elle change : une liste refaite à chaque audit se refermerait sous la souris.
            var options = LaptopOptionsFor(HasNoAdviceOnAc(context));
            if (!options.SequenceEqual(LaptopOptions))
            {
                LaptopOptions = options;
                OnPropertyChanged(nameof(LaptopOptions));
            }

            LaptopChoice = LaptopOptions.FirstOrDefault(o => o.Value == context.Preferences.LaptopPower) ?? LaptopOptions[0];
            ShowSkippedModules(context.Preferences.SkippedModules);
            ShowWeeklyNotification(context.Preferences.WeeklyNotification);
        }
        finally
        {
            _loadingChoices = false;
        }

        LoadScheduleAsync().Forget("audit hebdomadaire : lecture", ex => StatusText = T("L'état de l'audit automatique n'a pas pu être lu : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
    }

    /// <summary>Erreur imprévue pendant l'application d'un choix (la trace est déjà dans le journal).</summary>
    private void ReportChoiceError(Exception ex) => SayRefusedChoice(T("Votre choix n'a pas pu être appliqué : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));

    private async Task ChangeGameBarAsync(ChoiceOption<int?> previous, ChoiceOption<int?> chosen)
    {
        // Laisse la liste déroulante terminer sa mise à jour avant une éventuelle remise en arrière.
        await Task.Yield();
        if (_lastContext is { Hardware.Cpu.IsAsymmetricDualCcdX3D: true } && chosen.Value is 1 or 2 &&
            !Confirm(T("Ryzen X3D détecté"), T("Sur votre processeur, la Game Bar sert à placer les jeux sur les cœurs dotés du V-Cache. Avec ce profil, vos jeux risquent de tourner sur les cœurs sans V-Cache et d'être moins fluides.") +
                Environment.NewLine + Environment.NewLine + T("Choisir ce profil quand même ?")))
        {
            _loadingChoices = true;
            GameBarChoice = previous;
            _loadingChoices = false;
            return;
        }

        var saved = false;
        try
        {
            saved = await UpdatePreferencesAsync(p => p with { GameBarProfile = chosen.Value }, "M07");
        }
        finally
        {
            if (!saved)
            {
                // Refus ou erreur : la liste reprend la valeur qui compte vraiment, relue. Un choix gardé jusqu'à la fermeture y reste.
                ShowGameBarChoice(await Task.Run(() => PreferencesStore.Load().GameBarProfile));
            }
        }
    }

    private async Task ChangeLaptopAsync(ChoiceOption<LaptopPowerChoice> chosen)
    {
        await Task.Yield();
        var saved = false;
        try
        {
            saved = await UpdatePreferencesAsync(p => p with { LaptopPower = chosen.Value }, "M05");
        }
        finally
        {
            if (!saved)
            {
                ShowLaptopChoice(await Task.Run(() => PreferencesStore.Load().LaptopPower));
            }
        }
    }

    /// <summary>Montre ce choix dans la liste, sans rien enregistrer.</summary>
    private void ShowGameBarChoice(int? profile)
    {
        _loadingChoices = true;
        GameBarChoice = GameBarOptions.FirstOrDefault(o => o.Value == profile) ?? GameBarOptions[0];
        _loadingChoices = false;
    }

    /// <inheritdoc cref="ShowGameBarChoice"/>
    private void ShowLaptopChoice(LaptopPowerChoice choice)
    {
        _loadingChoices = true;
        LaptopChoice = LaptopOptions.FirstOrDefault(o => o.Value == choice) ?? LaptopOptions[0];
        _loadingChoices = false;
    }

    /// <summary>
    /// Première ouverture sur un portable : la question du choix d'alimentation (décision du projet). L'audit est fini quand elle se
    /// pose : une erreur sur ce choix se dit comme telle, jamais comme un audit en échec.
    /// </summary>
    private async Task AskLaptopChoiceOnceAsync(Maus.Core.Engine.Broker.EngineSnapshot context)
    {
        if (_laptopQuestionAsked || !context.Hardware.IsLaptop || context.Preferences.LaptopPower != LaptopPowerChoice.NotChosen)
        {
            return;
        }

        _laptopQuestionAsked = true;
        if (AskLaptopChoice(HasNoAdviceOnAc(context)) is { } choice)
        {
            // Non enregistré : la liste reprend « Pas encore choisi », et la question revient à la prochaine ouverture de MAUS.
            ShowLaptopChoice(choice);
            try
            {
                await ChangeLaptopAsync(LaptopChoice);
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex, "choix de l'alimentation du portable");
                ReportChoiceError(ex);
            }
        }
    }

    /// <summary>Marque (ou démarque) un constat « voulu », puis relance son module.</summary>
    private async Task OnAcknowledgeAsync(string moduleId, Finding finding, bool acknowledge)
    {
        if (acknowledge)
        {
            var warning = finding.Status == FindingStatus.Problem
                ? T("Attention : c'est un problème de sécurité ou de fiabilité.") + Environment.NewLine + Environment.NewLine
                : string.Empty;
            if (!Confirm(T("Marquer « voulu » ?"), Maus.Core.Reporting.ConfirmationText.Build(warning + T("« {0} » ({1}) ne sera plus signalé, et MAUS ne proposera plus de le corriger. Si la situation change, il sera de nouveau signalé. Vous pouvez retirer cette marque à tout moment.", finding.Title, finding.Current), undo: T("le bouton « Signaler de nouveau » du constat retire la marque à tout moment."))))
            {
                return;
            }
        }

        var now = DateTimeOffset.Now;
        var related = FindingsOfSameSubject(moduleId, finding, acknowledge);
        var modules = related.Select(x => x.ModuleId);
        if (related.Exists(x => AdvisesOnItsFix(x.Finding.Id)))
        {
            modules = modules.Append(WindowsUpdateModuleId);
        }

        try
        {
            await UpdatePreferencesAsync(
                p => related.Aggregate(p, (preferences, x) => acknowledge ? preferences.Acknowledge(x.Finding, now) : preferences.Unacknowledge(x.Finding.Id)),
                [.. modules.Distinct(StringComparer.Ordinal)]);
        }
        catch (Maus.Core.Engine.Broker.EngineException ex)
        {
            // Moteur arrêté entre l'enregistrement et la relecture : dit comme pour les autres choix, et la marque vaut au prochain audit.
            CrashLog.Write(ex, "constat « voulu » : relecture");
            ReportChoiceError(ex);
        }
    }

    /// <summary>
    /// Le Module 3 garde sa propre carte sur ce sujet du Module 1, et son conseil parle de la correction que cette marque retire ou rend :
    /// il est relancé aussi. Sans une telle carte, rien ne change pour lui, et sa recherche sur Internet n'est pas refaite pour rien.
    /// </summary>
    private bool AdvisesOnItsFix(string findingId) => findingId is "M01.wu-auto-update" or "M01.wu-services"
        && _results.Where(r => r.ModuleId == WindowsUpdateModuleId).SelectMany(r => r.Findings)
            .Any(f => Maus.Core.Reporting.HealthScore.ShareSubject(findingId, f.Id) && IsPriority(f.AcknowledgedFrom ?? f.Status));

    /// <summary>
    /// Un même sujet signalé par plusieurs modules forme une seule carte : la marque vaut pour tous, sans quoi le constat
    /// suivant, jusque-là caché, prendrait aussitôt la place de la carte qu'on vient de marquer. Elle ne couvre ni une autre carte, ni un
    /// constat plus grave que celui que la question a nommé. La retirer signale de nouveau cette carte, telle qu'elle était avant les
    /// marques : une autre carte, marquée à part, garde la sienne.
    /// </summary>
    private List<(string ModuleId, Finding Finding)> FindingsOfSameSubject(string moduleId, Finding finding, bool acknowledge)
    {
        List<(string ModuleId, Finding Finding)> related = [(moduleId, finding)];
        var all = _results.SelectMany(r => r.Findings.Select(f => (r.ModuleId, Finding: f)));
        var card = Maus.Core.Reporting.HealthScore.PerSubject(all.Where(x => IsPriority(StatusOf(x.Finding))), x => (x.Finding.Id, StatusOf(x.Finding), x.Finding.HasOwnCause))
            .FirstOrDefault(subject => subject.Any(x => x.Finding.Id == finding.Id)) ?? [];
        related.AddRange(card.Where(x => x.Finding.Id != finding.Id && (!acknowledge || x.Finding.Status.Rank() <= finding.Status.Rank())));
        return related;

        FindingStatus StatusOf(Finding f) => acknowledge ? f.Status : f.AcknowledgedFrom ?? f.Status;
    }

    /// <summary>Enregistre un choix et relance les modules concernés.</summary>
    /// <returns><c>false</c> si le choix n'a pas pu être enregistré : l'appelant remet l'affichage sur ce que le magasin a gardé.</returns>
    private async Task<bool> UpdatePreferencesAsync(Func<UserPreferences, UserPreferences> change, params string[] moduleIds)
    {
        var answeredBefore = _homeAnswer;
        UserPreferences updated;
        try
        {
            updated = await Task.Run(() => PreferencesStore.Update(change));
        }
        catch (Exception ex) when (ex is JournalUnsafeException or Maus.Core.Engine.Broker.EngineException or System.IO.IOException or UnauthorizedAccessException)
        {
            SayRefusedChoice(T("Votre choix n'a pas pu être enregistré : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
            return false;
        }

        ForgetRefusedChoice();

        // Un audit lit en ce moment, peut-être avec les choix d'avant : ces modules sont relus à sa fin, s'il se fait avec les droits.
        if (_auditIsReading && moduleIds.Length > 0)
        {
            _choicesDuringAudit.UnionWith(moduleIds);
            _lastContext = _lastContext is null ? null : _lastContext with { Preferences = updated };
            StatusText = ChoiceDuringAuditAnswer ?? StatusText;
        }
        else if (_lastContext is not null)
        {
            _lastContext = _lastContext with { Preferences = updated };

            // Droits rouverts depuis l'audit : le nouveau moteur refait un audit entier avant de relire le module. La phrase de fin remplace celle-ci.
            if (!IsLimitedAudit && moduleIds.Length > 0 && EngineHost.OnDemand is { WillAuditBeforeFixing: true })
            {
                StatusText = T("Choix enregistré. Les droits s'étaient refermés : MAUS refait d'abord son contrôle. Cela peut prendre une minute.");
            }

            await RefreshModulesAsync(moduleIds);
            RefreshSimpleResults();

            // Après un test sans droits, le point est encore dans la liste : la réponse aussi. Une réponse arrivée pendant cet
            // enregistrement est plus récente que le choix : elle reste, sans quoi personne ne la verrait.
            if (!IsLimitedAudit && moduleIds.Length > 0 && ReferenceEquals(_homeAnswer, answeredBefore))
            {
                ForgetRecheckAnswer();
            }

            StatusText = IsLimitedAudit || moduleIds.Length == 0 ? T("Choix enregistré : il compte à partir du prochain audit.") : T("Choix enregistré : les constats et les corrections sont mis à jour.");
        }

        return true;
    }
}
