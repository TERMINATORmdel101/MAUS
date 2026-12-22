using Maus.Core.Fixes;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;
using static Maus.Core.Modules.M04Privacy.PrivacyKeys;

namespace Maus.Core.Modules.M04Privacy;

/// <summary>
/// Étape Plan du Module 4 : lignes « Standard » de la fiche qui passent par le registre. Les stratégies d'appoint ne sont posées
/// que sur Pro et plus ; ailleurs, MAUS écrit l'interrupteur de l'utilisateur, celui que change l'application Paramètres. Deux
/// corrections n'ont qu'une stratégie et la posent aussi sur Famille (décision du 31/10/2026) : données de diagnostic et
/// historique des activités (avant la 24H2 : ensuite, simple information). Toute correction qui pose une stratégie dit ce que Paramètres affichera ensuite
/// (<see cref="PlannedChange.PolicyRisk"/>).
/// Recall : stratégie DisableAIDataAnalysis (Pro et plus). Copilot n'a pas de stratégie officielle sur Famille et Pro : renvoi vers Paramètres.
/// Le service DiagTrack et les tâches planifiées CEIP n'ont pas de correction : leurs constats restent de simples informations.
/// </summary>
internal static class PrivacyPlanner
{
    public static IReadOnlyList<PlannedChange> Plan(string moduleId, AuditContext context, IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(findings);

        var plan = new PlanBuilder(moduleId, context.Windows, findings);
        PlanDiagnostics(plan);
        PlanOffersAndTips(plan);
        PlanSearchAndHistory(plan);
        PlanDownloads(plan);
        PlanRecall(plan);
        return plan.Changes;
    }

    /// <summary>Stratégies posées aussi sur Famille (décision du 31/10/2026) : la correction le dit.</summary>
    private static string HomeNote(PlanBuilder plan) =>
        plan.Windows.IsHomeEdition ? T(" Sur Windows Famille, l'effet de ces stratégies n'est pas garanti.") : string.Empty;

    /// <summary>Données de diagnostic, journaux facultatifs, demandes de commentaires.</summary>
    private static void PlanDiagnostics(PlanBuilder plan)
    {
        if (plan.Deviates("M04.diagnostic-data"))
        {
            var level = plan.Windows.IsEnterpriseOrEducation ? 0 : 1;
            plan.Add("M04.diagnostic-data",
                level == 0 ? T("Couper les données de diagnostic (niveau 0)") : T("Limiter les données de diagnostic à « Requises » (niveau 1)"),
                plan.Finding("M04.diagnostic-data").Explanation + HomeNote(plan),
                Diagnostic,
                [Hklm(DataCollectionPolicy, "AllowTelemetry", level)],
                c => level == 0
                    ? c with
                    {
                        Recommended = false,
                        Risk = T("Au niveau 0, les informations d'échec des mises à jour ne partent plus vers Microsoft (voir Module 3)."),
                    }
                    : c with
                    {
                        // Policy CSP System/AllowTelemetry (Microsoft Learn) : la valeur 1 désactive l'interrupteur des données
                        // facultatives dans Paramètres ; « Get started with the Windows Insider Program » (Microsoft Learn) : le
                        // programme peut demander de l'activer.
                        Risk = T("Dans Paramètres, l'interrupteur « Envoyer des données de diagnostic facultatives » sera grisé (Microsoft Learn, Policy CSP System/AllowTelemetry). Le programme Windows Insider peut demander de l'activer (Microsoft Learn, « Get started with the Windows Insider Program ») : pour y entrer, annulez d'abord cette correction."),
                    });
        }

        if (plan.Deviates("M04.diagnostic-logs") && plan.Policies)
        {
            plan.Add("M04.diagnostic-logs", T("Limiter les journaux et vidages mémoire facultatifs"),
                T("Garde-fou : si les données facultatives sont réactivées un jour, journaux et vidages mémoire ne partent toujours pas."),
                Diagnostic,
                [Hklm(DataCollectionPolicy, "LimitDiagnosticLogCollection", 1), Hklm(DataCollectionPolicy, "LimitDumpCollection", 1)]);
        }

        if (plan.Deviates("M04.feedback-frequency"))
        {
            var writes = new List<SettingWrite> { Hkcu(SiufRules, "NumberOfSIUFInPeriod", 0) };
            if (plan.Policies)
            {
                writes.Add(Hklm(DataCollectionPolicy, "DoNotShowFeedbackNotifications", 1));
            }

            plan.Add("M04.feedback-frequency", T("Ne plus demander de commentaires"), T("Windows n'affiche plus de questionnaires pour recueillir votre avis."), Diagnostic, writes);
        }
    }

    /// <summary>Expériences personnalisées, identifiant de publicité, contenus suggérés et astuces.</summary>
    private static void PlanOffersAndTips(PlanBuilder plan)
    {
        if (plan.Deviates("M04.tailored-experiences"))
        {
            var writes = new List<SettingWrite> { Hkcu(PrivacyUser, "TailoredExperiencesWithDiagnosticDataEnabled", 0) };
            if (plan.Policies)
            {
                writes.Add(Hkcu(CloudContentPolicy, "DisableTailoredExperiencesWithDiagnosticData", 1));
            }

            plan.Add("M04.tailored-experiences", T("Couper les expériences personnalisées"),
                T("Microsoft ne se sert plus de vos données de diagnostic pour personnaliser astuces, publicités et recommandations."), Offers, writes);
        }

        if (plan.Deviates("M04.advertising-id"))
        {
            var writes = new List<SettingWrite> { Hkcu(AdvertisingUser, "Enabled", 0) };
            if (plan.Policies)
            {
                writes.Add(Hklm(AdvertisingPolicy, "DisabledByGroupPolicy", 1));
            }

            plan.Add("M04.advertising-id", T("Couper l'identifiant de publicité"),
                T("Les applications ne peuvent plus personnaliser leurs publicités d'après votre usage. Les publicités restent, sans ciblage."), Offers, writes);
        }

        plan.AddContentDelivery("M04.settings-suggestions", T("Couper le contenu suggéré dans Paramètres"),
            PrivacyRegistryChecks.SettingsSuggestionValues, Offers);
        plan.AddContentDelivery("M04.tips-silent-apps", T("Couper les astuces et les installations silencieuses d'applications"),
            PrivacyRegistryChecks.TipsAndSilentAppsValues, Tips);
        plan.AddContentDelivery("M04.lockscreen-tips", T("Couper les astuces de l'écran de verrouillage"),
            PrivacyRegistryChecks.LockScreenTipsValues, Tips);
    }

    /// <summary>Recommandations du menu Démarrer, recherche, historique des activités.</summary>
    private static void PlanSearchAndHistory(PlanBuilder plan)
    {
        if (plan.Deviates("M04.start-recommendations"))
        {
            plan.Add("M04.start-recommendations", T("Couper les recommandations du menu Démarrer"),
                T("Le menu Démarrer ne recommande plus astuces, nouvelles applications ni sites web."), Tips,
                [Hkcu(ExplorerAdvanced, "Start_IrisRecommendations", 0)],
                c => c with { Effect = ChangeEffect.ExplorerRestart });
        }

        if (plan.Deviates("M04.web-search"))
        {
            plan.Add("M04.web-search", T("Couper les suggestions web de la recherche (stratégie DisableSearchBoxSuggestions)"),
                T("Pose la stratégie qui coupe les suggestions de la zone de recherche. Microsoft ne la documente que pour l'historique de l'Explorateur ; " +
                "son effet sur les résultats web est rapporté par la presse spécialisée (Tom's Hardware, Pureinfotech). L'interrupteur « Recherches sur le web » de Paramètres reste la méthode préférée.") + HomeNote(plan),
                Search,
                [Hkcu(ExplorerPolicy, "DisableSearchBoxSuggestions", 1)],
                c => c with
                {
                    Recommended = false,
                    Effect = ChangeEffect.ExplorerRestart,
                    Risk = T("L'Explorateur de fichiers ne propose plus l'historique de vos recherches."),
                });
        }

        if (plan.Deviates("M04.search-highlights"))
        {
            var writes = new List<SettingWrite> { Hkcu(SearchSettingsUser, "IsDynamicSearchBoxEnabled", 0) };
            if (plan.Policies)
            {
                writes.Add(Hklm(SearchPolicy, "EnableDynamicContentInWSB", 0));
            }

            plan.Add("M04.search-highlights", T("Couper les points forts de la recherche"),
                T("La recherche n'affiche plus d'illustrations ni de tendances chargées depuis Internet."), Search, writes,
                c => c with { Effect = ChangeEffect.ExplorerRestart });
        }

        if (plan.Deviates("M04.activity-history"))
        {
            plan.Add("M04.activity-history", T("Couper l'historique des activités"),
                T("Windows n'enregistre plus la trace des applications, fichiers et pages ouverts, et ne l'envoie plus.") + HomeNote(plan),
                Search,
                [Hklm(SystemPolicy, "EnableActivityFeed", 0), Hklm(SystemPolicy, "PublishUserActivities", 0), Hklm(SystemPolicy, "UploadUserActivities", 0)]);
        }
    }

    /// <summary>Optimisation de la distribution (pair-à-pair des mises à jour).</summary>
    private static void PlanDownloads(PlanBuilder plan)
    {
        if (plan.Deviates("M04.delivery-optimization") && plan.Policies)
        {
            var sharesOnLanOnly = plan.Finding("M04.delivery-optimization").Measures?.GetValueOrDefault(PrivacySystemChecks.DownloadModeMeasure) == 1;
            plan.Add("M04.delivery-optimization", T("Ne plus échanger les mises à jour avec d'autres PC (pair-à-pair)"),
                T("Votre connexion ne sert plus à envoyer des morceaux de mises à jour à d'autres PC."), Downloads,
                [Hklm(DeliveryOptimizationPolicy, "DODownloadMode", 0)],
                c => c with
                {
                    Recommended = !sharesOnLanOnly,
                    Risk = sharesOnLanOnly ? T("Avec plusieurs PC à la maison, chacun retélécharge les mises à jour depuis Internet.") : null,
                });
        }
    }

    /// <summary>
    /// Recall : stratégie <c>DisableAIDataAnalysis</c> = 1 (Policy CSP WindowsAI, Microsoft Learn), qui empêche l'enregistrement
    /// des instantanés et, d'après la même page, supprime ceux déjà enregistrés. Jamais pré-cochée, avertissement renforcé.
    /// </summary>
    private static void PlanRecall(PlanBuilder plan)
    {
        if (!plan.Policies || !plan.Fixable("M04.recall"))
        {
            return;
        }

        plan.Add("M04.recall", T("Bloquer les instantanés de Recall (stratégie DisableAIDataAnalysis)"),
            T("Pose la stratégie officielle de Microsoft qui empêche Recall d'enregistrer des instantanés de l'écran. Recall reste installé ; « Annuler » retire la stratégie."),
            Ai,
            [Hklm(WindowsAiPolicy, "DisableAIDataAnalysis", 1)],
            c => c with
            {
                Recommended = false,
                Gain = T("Aucun gain de vitesse : Windows n'enregistre plus d'instantanés de l'écran."),
                Warning = T("Les instantanés déjà enregistrés par Recall seront supprimés (documentation de la stratégie, Microsoft Learn). " +
                    "« Annuler » permet à Recall d'enregistrer de nouveau, mais ne rend pas les instantanés effacés."),
            });
    }

    /// <summary>Constats du dernier audit et corrections prévues, partagés par les étapes de <see cref="Plan"/>.</summary>
    private sealed class PlanBuilder(string moduleId, WindowsInfo windows, IReadOnlyList<Finding> findings)
    {
        private readonly Dictionary<string, Finding> _byId = findings.ToDictionary(f => f.Id, StringComparer.Ordinal);

        public List<PlannedChange> Changes { get; } = [];

        public WindowsInfo Windows => windows;

        /// <summary>Stratégies posées seulement sur Pro et plus.</summary>
        public bool Policies => !windows.IsHomeEdition;

        public Finding Finding(string id) => _byId[id];

        public bool Fixable(string id) => _byId.TryGetValue(id, out var f) && f.Fixable;

        public bool Deviates(string id) => _byId.TryGetValue(id, out var f) && f.Status is FindingStatus.Improvable or FindingStatus.Warning;

        public void Add(string id, string title, string description, string category, IEnumerable<SettingWrite> writes, Func<PlannedChange, PlannedChange>? tune = null)
        {
            var change = new PlannedChange
            {
                Id = id,
                ModuleId = moduleId,
                Title = title,
                Description = description,
                Category = category,
                Gain = T("Moins de collecte de données et de publicités ; gain de vitesse faible."),
                Writes = writes.ToList(),
            };
            change = tune is null ? change : tune(change);
            Changes.Add(change with { Risk = PlannedChange.WithPolicyRisk(change.Risk, change.SetsPolicy) });
        }

        public void AddContentDelivery(string id, string title, string[] names, string category)
        {
            if (Deviates(id))
            {
                Add(id, title, _byId[id].Explanation, category,
                    names.Select(name => Hkcu(ContentDelivery, name, 0)),
                    c => c with { Risk = T("Valeurs non documentées par Microsoft, relevées sur Windows 11 : leur effet est vérifié après correction.") });
            }
        }
    }

    private static SettingWrite Hklm(string path, string name, int value) => new(SettingKey.Registry("HKLM", path, name), SettingValue.Dword(value));

    private static SettingWrite Hkcu(string path, string name, int value) => new(SettingKey.Registry("HKCU", path, name), SettingValue.Dword(value));
}
