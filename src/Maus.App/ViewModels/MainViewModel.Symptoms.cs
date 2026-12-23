using System.Windows.Input;
using Maus.App.ViewModels.Workshop;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une ligne de « Que se passe-t-il ? » : le symptôme en langage courant, où elle mène, et le bouton qui y va.</summary>
public sealed record SymptomRow(string Title, string Detail, string ActionLabel, ICommand Action)
{
    public override string ToString() => Title;

    public string AccessibleName => T("{0} : {1}", Title, ActionLabel);
}

/// <summary>
/// « Que se passe-t-il ? » (0.8.6) : les réponses qui existent déjà, cherchées par symptôme plutôt que par module. Chaque ligne
/// dit où elle mène : c'est un chemin vers un outil, pas un diagnostic. Aucune détection nouvelle, aucune opération du moteur
/// (le redémarrage de l'Explorateur, 0.8.7.2, est fait par la fenêtre elle-même, avec sa confirmation).
/// </summary>
public sealed partial class MainViewModel
{
    private bool? _hasBattery;

    /// <summary>Présence d'une batterie d'après Windows ; remplaçable pour les tests.</summary>
    internal Func<bool> ReadHasBattery { get; set; } = () => BatteryProbe.Read().HasBattery;

    /// <summary>Lue une seule fois : la liste est recalculée souvent.</summary>
    private bool HasBattery => _hasBattery ??= ReadHasBattery();

    private bool? _batteryLooksLikeUps;

    /// <summary>Windows dit-il que cette « batterie » est un onduleur ? Remplaçable pour les tests.</summary>
    internal Func<bool> ReadBatteryLooksLikeUps { get; set; } = BatteryProbe.LooksLikeUps;

    /// <summary>
    /// Sur un PC fixe, la « batterie » est probablement un onduleur branché en USB. Une fois l'audit fait, il le dit (type de PC) ; avant,
    /// les capacités d'alimentation de Windows, que le Module 5 lit aussi, le disent. Lues une seule fois.
    /// </summary>
    private bool BatteryIsProbablyUps => _lastContext is { } audit
        ? audit.Hardware.FormFactor == Maus.Core.Hardware.FormFactor.Desktop
        : _batteryLooksLikeUps ??= ReadBatteryLooksLikeUps();

    /// <summary>La même réponse pour l'accueil et pour l'Atelier.</summary>
    private bool HasOwnBattery => HasBattery && !BatteryIsProbablyUps;

    /// <summary>Recalculée à chaque audit : une ligne qui a besoin de l'audit le dit tant qu'il n'est pas fait, et le propose.</summary>
    public IReadOnlyList<SymptomRow> Symptoms =>
    [
        new(T("Mon PC est lent"), T("Mesure pendant une minute ce qui occupe votre PC. Pendant ce temps, MAUS rappelle ce que le dernier test a vu et la date du dernier vrai redémarrage de Windows."), T("Mesurer"), SlowPcCommand),
        FromAudit(T("Mon PC démarre lentement"), T("Ouvre les constats du démarrage : sa durée et les programmes lancés à l'ouverture de session."), new ParameterCommand(_ => ShowModuleFindings("M12"))),
        FromAudit(T("Mon PC se réveille la nuit"), T("Ouvre les constats de l'alimentation : ce qui peut le réveiller."), new ParameterCommand(_ => ShowModuleFindings("M05"))),
        new(T("Mon PC chauffe ou souffle fort"), T("Ouvre l'Atelier, onglet Tests, sur la tuile Processeur : le test « Refroidissement ». Il fait travailler le processeur à fond pendant 5 minutes, avec votre accord."), T("Voir"), OpenTests(WorkshopViewModel.FamilyCpu)),
        .. BatterySymptom(),
        new(T("Mon PC a planté ou s'est éteint tout seul"), T("Ouvre la page Suivi : la carte « Mon PC a planté » montre les 30 derniers jours sur une seule liste."), T("Voir"), new ParameterCommand(_ => ShowCrashCard())),
        new(T("La barre des tâches ne répond plus"), Ui.RestartStuckExplorerTip, T("Redémarrer l'Explorateur"), RestartStuckExplorerCommand),
        FromAudit(T("Une mise à jour de Windows ne s'installe pas"), T("Ouvre les constats des mises à jour de Windows : celles qui ont échoué et le code noté par Windows. Pour la plupart des numéros KB affichés, un bouton ouvre la page de Microsoft."), new ParameterCommand(_ => ShowModuleFindings("M03"))),
        new(T("Je n'ai plus de place sur le disque"), T("Ouvre l'Atelier, onglet Stockage : cinq endroits à regarder en premier, du plus simple au plus délicat, puis l'analyse de l'espace disque. MAUS ne supprime rien."), T("Voir"), Open(WorkshopViewModel.SectionStorage)),
        new(T("Internet rame"), T("Ouvre l'Atelier, onglet Tests, sur la tuile Réseau : le test de connexion."), T("Voir"), OpenTests(WorkshopViewModel.FamilyNet)),
        new(T("Le son craque ou les jeux saccadent"), T("Ouvre l'Atelier, onglet Tests, sur la tuile Processeur : le test qui cherche si un pilote bloque le PC par moments (latence des pilotes), avec les droits administrateur."), T("Voir"), OpenTests(WorkshopViewModel.FamilyCpu)),
        FromAudit(T("Le son, le Bluetooth ou un appareil ne marche plus"), T("Ouvre les appareils que Windows signale en erreur. Si le vôtre n'y est pas, MAUS ne peut pas en trouver la cause : voyez Paramètres > Système > Résolution des problèmes."), new ParameterCommand(_ => ShowModuleFindings("M17"))),
        FromAudit(T("Mon PC est-il bien protégé ?"), T("Ouvre les constats de la famille Sécurité."), new ParameterCommand(_ => ShowSecurityFindings())),
        FromAudit(T("Je veux demander de l'aide"), T("Prépare un résumé du dernier audit, à relire avant de le copier."), HelpSummaryCommand),
    ];

    /// <summary>
    /// Sans batterie, pas de ligne : elle ne mènerait à rien. Même chose si la « batterie » est probablement un onduleur d'un PC fixe,
    /// comme le dit le Module 5.
    /// </summary>
    private IEnumerable<SymptomRow> BatterySymptom() => HasOwnBattery
        ? [FromAudit(T("La batterie se vide vite"), T("Ouvre les constats du matériel : la capacité qui reste à la batterie, si Windows la donne. Pour mesurer l'autonomie : Atelier, onglet Tests, tuile Écran et périphériques."), new ParameterCommand(_ => ShowModuleFindings("M16")))]
        : [];

    /// <summary>Sans audit, la destination serait vide : la ligne le dit, et son bouton lance l'audit.</summary>
    private SymptomRow FromAudit(string title, string detail, ICommand action) => HasAudit
        ? new(title, detail, T("Voir"), action)
        : new(title, T("La réponse vient de l'audit, pas encore lancé dans cette fenêtre. Il ne modifie rien."), HomeAuditLabel, RunAuditCommand);

    /// <summary>Demandes de cette liste par « Un souci précis ? » : chacune l'amène en haut de la page.</summary>
    public int SymptomRequests { get; private set; }

    /// <summary>« Un souci précis ? » (accueil simple) : la barre de gauche revient, comme avec « Plus d'outils », et la page va à cette liste.</summary>
    private void ShowSymptomList()
    {
        ShowMoreTools();
        SymptomRequests++;
        OnPropertyChanged(nameof(SymptomRequests));
    }

    /// <summary>Demandes de la carte « Mon PC a planté », la première de la page Suivi : chacune ramène cette page en haut.</summary>
    public int CrashCardRequests { get; private set; }

    private void ShowCrashCard()
    {
        SelectedTab = TabFollow;
        CrashCardRequests++;
        OnPropertyChanged(nameof(CrashCardRequests));
    }

    private ParameterCommand Open(int section) => new(_ => GoToCommand.Execute(30 + section));

    /// <summary>
    /// Page Tests sur la tuile du test cité : la tuile est choisie avant l'affichage (rien ne clignote), puis de nouveau une fois
    /// l'atelier affiché, comme sa sous-partie (voir <see cref="OpenWorkshop"/>).
    /// </summary>
    private ParameterCommand OpenTests(int family) => new(_ =>
    {
        Workshop.ShowTestFamily(family);
        OpenWorkshop(WorkshopViewModel.SectionTests, () => Workshop.ShowTestFamily(family));
    });

    /// <summary>« Est-il bien protégé ? » : la liste par importance, sur la seule famille Sécurité.</summary>
    private void ShowSecurityFindings() => OpenWholeFindings(ModuleFamily.Security);
}
