using System.Globalization;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;
using static Maus.Core.Modules.M04Privacy.PrivacyFindings;
using static Maus.Core.Modules.M04Privacy.PrivacyKeys;

namespace Maus.Core.Modules.M04Privacy;

/// <summary>
/// Contrôles de registre du Module 4 qui dépendent de l'édition ou combinent plusieurs valeurs.
/// Sur Famille, rien ne garantit que les clés <c>Policies</c> soient honorées : seul l'état effectif compte alors.
/// </summary>
internal static class PrivacyRegistryChecks
{
    private const RegistryHive Hklm = RegistryHive.LocalMachine;
    private const RegistryHive Hkcu = RegistryHive.CurrentUser;

    /// <summary>
    /// Premier build des stratégies <c>HideRecommendedSection</c> (toute la section) et <c>HideRecommendedPersonalizedSites</c> (les seuls
    /// sites web) : 22H2, pour le PC comme pour l'utilisateur, Pro et plus (Policy CSP Start, Microsoft Learn).
    /// </summary>
    private const int HideRecommendedMinBuild = 22621;

    /// <summary>
    /// Premier build où l'historique des activités n'est qu'une information : 24H2, première version sortie après janvier 2024. D'après
    /// Microsoft Learn (« Windows Essential Services and Connected Experiences Guide », page mise à jour le 01/12/2026), la fonction existe
    /// dans les versions sorties avant cette date et elle est abandonnée (« discontinued ») dans les nouvelles.
    /// </summary>
    internal const int ActivityHistoryDiscontinuedBuild = 26100;

    internal static readonly string[] SettingsSuggestionValues =
        ["SubscribedContent-338393Enabled", "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled"];

    internal static readonly string[] TipsAndSilentAppsValues =
        ["SubscribedContent-338389Enabled", "SoftLandingEnabled", "SilentInstalledAppsEnabled"];

    internal static readonly string[] LockScreenTipsValues =
        ["RotatingLockScreenOverlayEnabled", "SubscribedContent-338387Enabled"];

    private static readonly string[] ActivityHistoryValues =
        ["EnableActivityFeed", "PublishUserActivities", "UploadUserActivities"];

    /// <summary>Ce que sont les données de diagnostic, pour le constat et pour sa correction.</summary>
    internal static string DiagnosticDataExplanation => T("Windows envoie à Microsoft des données de diagnostic sur l'état du PC. Le niveau « Requises » se limite à ce qui " +
        "garde Windows sûr et à jour ; « Facultatives » y ajoute des informations sur votre usage (sites visités, applications, " +
        "saisie). Limiter cet envoi ne rend presque pas le PC plus rapide : l'intérêt est surtout la confidentialité.");

    /// <summary>
    /// Ce que couper les données facultatives change pour une protection de Windows, dans le conseil comme dans le risque de la correction.
    /// Source : « Smart App Control Frequently Asked Questions » (support.microsoft.com). La page range ces données coupées parmi les raisons
    /// qui laissent la protection éteinte, et demande alors de réinitialiser le PC ; elle ajoute que des mises à jour récentes permettent
    /// de l'activer sans réinstaller. Rien de plus n'est affirmé ici.
    /// </summary>
    internal static string SmartAppControlNote =>
        T("D'après Microsoft, le Contrôle intelligent des applications de Windows peut rester éteint quand ces données sont coupées ; l'activer ensuite peut demander de réinitialiser le PC.");

    /// <summary>
    /// Ajoute cette note au conseil des données de diagnostic, s'il y en a un. À appeler en dernier : « MAUS peut faire ce changement » doit
    /// suivre le changement dont il parle, pas la note.
    /// </summary>
    public static Finding WithSmartAppControlNote(Finding finding) =>
        finding is { Advice: { } advice, Status: not FindingStatus.Unknown } ? finding with { Advice = advice + " " + SmartAppControlNote } : finding;

    /// <summary>
    /// Contrôle intelligent des applications actif (1) ou en évaluation (2) : la limite des données de diagnostic n'est alors pas cochée
    /// d'avance. Valeur absente ou refusée : rien ne change, le conseil le dit de toute façon.
    /// </summary>
    private static bool SmartAppControlInUse(IRegistryReader registry)
    {
        try
        {
            return registry.GetDword(Hklm, SmartAppControlKey, SmartAppControlValue) is 1 or 2;
        }
        catch (MausAccessDeniedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Niveau des données de diagnostic : la stratégie prime sur l'état choisi dans Paramètres, sauf sur Famille où son effet n'est
    /// pas garanti (si les deux diffèrent, simple information). 0 n'est honoré que sur Entreprise, Éducation et Server ; ailleurs,
    /// Windows le traite comme 1.
    /// </summary>
    public static Finding DiagnosticData(IRegistryReader registry, WindowsInfo windows)
    {
        const string id = "M04.diagnostic-data";
        var title = T("Données de diagnostic envoyées à Microsoft");
        return Guard(id, title, Diagnostic, () =>
        {
            var policy = registry.GetDword(Hklm, DataCollectionPolicy, "AllowTelemetry");
            var state = registry.GetDword(Hklm, DataCollectionState, "AllowTelemetry");

            // Sur Famille, l'effet de la stratégie n'est pas garanti : elle ne passe pas avant l'état choisi dans Paramètres. Si les deux
            // diffèrent (ou si l'état manque), MAUS ne sait pas quel niveau Windows applique : une information, jamais un vert.
            if (windows.IsHomeEdition && policy is not null && (state is null || Math.Max(1, state.Value) != Math.Max(1, policy.Value)))
            {
                return Info(id, title, Diagnostic,
                    T("stratégie : {0} ; Paramètres : {1}", DescribeDiagnosticLevel(policy.Value), state is null ? T("non lu") : DescribeDiagnosticLevel(state.Value)),
                    T("1 (Requises), le minimum sur Famille et Pro"),
                    DiagnosticDataExplanation + " " + T("Sur Windows Famille, l'effet de la stratégie n'est pas garanti : MAUS ne peut pas dire quel niveau Windows applique."),
                    T("Vérifier que « Envoyer des données de diagnostic facultatives » est désactivé dans Paramètres > Confidentialité et sécurité > Diagnostics et commentaires."),
                    settingsPage: FeedbackPage);
            }

            var level = policy ?? state;
            if (level is null)
            {
                return Finding.Unknown(id, title, T("Le niveau des données de diagnostic n'a pas été trouvé dans le registre."), Diagnostic);
            }

            var current = DescribeDiagnosticLevel(level.Value) + (policy is null ? string.Empty : T(" (imposé par stratégie)"));

            if (windows.IsEnterpriseOrEducation)
            {
                // Le niveau 0 coupe aussi les informations d'échec des mises à jour : le Plan le propose sans le pré-cocher, le
                // constat n'est donc pas « corrigeable » d'emblée (lot K7).
                return Choice(id, title, Diagnostic, level <= 0, current, T("0 (diagnostic désactivé), possible sur Entreprise et Éducation"), DiagnosticDataExplanation + AdviceTexts.InRegistry("AllowTelemetry"),
                    T("Sur Entreprise et Éducation, l'envoi peut être coupé entièrement (niveau 0) : c'est un choix, pas une obligation.")) with { Fixable = false };
            }

            if (level <= 0)
            {
                return Info(id, title, Diagnostic, current, T("1 (Requises), le minimum sur cette édition"),
                    T("Le niveau 0 n'est honoré que sur Entreprise, Éducation et Server : sur cette édition, il équivaut à 1 (Requises). " +
                    "La collecte est donc déjà au minimum possible."));
            }

            var finding = Choice(id, title, Diagnostic, level == 1, current, T("1 (Requises), le minimum sur Famille et Pro"), DiagnosticDataExplanation,
                T("Désactiver « Envoyer des données de diagnostic facultatives » dans Paramètres > Confidentialité et sécurité > Diagnostics et commentaires."),
                FeedbackPage);

            // La correction reste proposée, sans être cochée d'avance : le constat n'est donc pas « corrigeable » d'emblée (lot K7).
            return finding.Fixable && SmartAppControlInUse(registry) ? finding with { Fixable = false } : finding;
        });
    }

    public static string DescribeDiagnosticLevel(int level) => level switch
    {
        0 => T("0 (diagnostic désactivé)"),
        1 => T("1 (Requises)"),
        2 => T("2 (Améliorées, ancien niveau de Windows 10)"),
        3 => T("3 (Facultatives)"),
        _ => T("{0} (valeur inconnue)", level.ToString(CultureInfo.InvariantCulture)),
    };

    /// <summary>Garde-fous <c>LimitDiagnosticLogCollection</c> et <c>LimitDumpCollection</c> (Pro et plus, Windows 11 21H2+).</summary>
    public static Finding DiagnosticLogs(IRegistryReader registry, WindowsInfo windows)
    {
        const string id = "M04.diagnostic-logs";
        var title = T("Journaux et vidages mémoire facultatifs");
        return Guard(id, title, Diagnostic, () =>
        {
            var logs = registry.GetDword(Hklm, DataCollectionPolicy, "LimitDiagnosticLogCollection");
            var dumps = registry.GetDword(Hklm, DataCollectionPolicy, "LimitDumpCollection");
            var current = T("journaux : {0} ; vidages mémoire : {1}", DescribeLimit(logs), DescribeLimit(dumps));
            var expected = T("journaux et vidages limités (1 et 1)");

            if (windows.IsHomeEdition)
            {
                return Info(id, title, Diagnostic, current, expected,
                    T("Ces deux stratégies sont réservées aux éditions Pro et plus : elles n'ont pas d'effet garanti sur Windows Famille. " +
                    "Au niveau « Requises », ces journaux ne sont de toute façon pas envoyés."));
            }

            return Choice(id, title, Diagnostic, logs == 1 && dumps == 1, current, expected,
                T("Deux réglages peuvent limiter ce que Windows envoie à Microsoft après un problème : des journaux de diagnostic et des copies de la mémoire (vidages) facultatifs. Ils n'ont pas d'effet " +
                "au niveau « Requises », mais servent de garde-fou si les données facultatives sont réactivées un jour.") + AdviceTexts.InRegistry("LimitDiagnosticLogCollection", "LimitDumpCollection"),
                T("Limiter l'envoi des journaux de diagnostic et des vidages mémoire, même si les données facultatives sont réactivées."));
        });
    }

    public static Finding FeedbackFrequency(IRegistryReader registry, bool policiesHonored)
    {
        const string id = "M04.feedback-frequency";
        var title = T("Demandes de commentaires");
        return Guard(id, title, Diagnostic, () =>
        {
            var policy = registry.GetDword(Hklm, DataCollectionPolicy, "DoNotShowFeedbackNotifications");
            var perPeriod = registry.GetDword(Hkcu, SiufRules, "NumberOfSIUFInPeriod");
            var byPolicy = policiesHonored && policy == 1;
            var current = byPolicy
                ? T("jamais (imposé par stratégie)")
                : perPeriod switch
                {
                    null => T("automatique (par défaut)"),
                    0 => T("jamais"),
                    var n => T("{0} demande(s) par période", n.Value.ToString(CultureInfo.InvariantCulture)),
                };
            return Choice(id, title, Diagnostic, byPolicy || perPeriod == 0, current, T("jamais"),
                T("Windows affiche de temps en temps des questionnaires pour recueillir votre avis. Les couper évite ces interruptions, sans aucun effet sur le fonctionnement du PC."),
                T("Régler « Fréquence des commentaires » sur « Jamais » dans Paramètres > Confidentialité et sécurité > Diagnostics et commentaires."),
                FeedbackPage) with { ReadInProfile = !byPolicy };
        });
    }

    /// <summary>Rapports d'erreurs : conservés par défaut (utiles au diagnostic, voir Module 2). Leur coupure n'est qu'une option avancée déconseillée.</summary>
    public static Finding ErrorReporting(IRegistryReader registry)
    {
        const string id = "M04.error-reporting";
        var title = T("Rapports d'erreurs Windows");
        return Guard(id, title, Diagnostic, () =>
        {
            var disabled = registry.GetDword(Hklm, ErrorReportingPolicy, "Disabled") == 1
                || registry.GetDword(Hklm, ErrorReportingSettings, "Disabled") == 1;
            var explanation = T("Les rapports d'erreurs signalent les plantages à Microsoft et proposent parfois une solution. MAUS les laisse actifs : " +
                "ils servent au diagnostic des pannes (voir Module 2).");
            return disabled
                ? Info(id, title, Diagnostic, T("désactivés"), T("actifs (conseillé)"), explanation,
                    T("Les rapports d'erreurs sont coupés : c'est déconseillé, sauf choix délibéré. Réactivez-les si des plantages sont à diagnostiquer."))
                : new Finding
                {
                    Id = id,
                    Title = title,
                    Category = Diagnostic,
                    Status = FindingStatus.Ok,
                    Severity = Severity.Info,
                    Current = T("actifs"),
                    Expected = T("actifs (conseillé)"),
                    Explanation = explanation,
                };
        });
    }

    public static Finding TailoredExperiences(IRegistryReader registry, bool policiesHonored)
    {
        const string id = "M04.tailored-experiences";
        var title = T("Expériences personnalisées");
        return Guard(id, title, Offers, () =>
        {
            var policy = registry.GetDword(Hkcu, CloudContentPolicy, "DisableTailoredExperiencesWithDiagnosticData");
            var enabled = registry.GetDword(Hkcu, PrivacyUser, "TailoredExperiencesWithDiagnosticDataEnabled");
            var byPolicy = policiesHonored && policy == 1;
            if (!byPolicy && IsUndocumented(enabled))
            {
                return Undocumented(id, title, Offers, enabled!.Value, T("désactivées"), FeedbackPage);
            }

            var current = byPolicy ? T("désactivées (imposé par stratégie)") : DescribeToggle(enabled, T("désactivées"), T("activées"));
            return Choice(id, title, Offers, byPolicy || enabled == 0, current, T("désactivées"),
                T("Microsoft peut se servir de vos données de diagnostic pour vous proposer des astuces, des publicités et des recommandations personnalisées.")
                    + (policiesHonored ? AdviceTexts.InRegistry("DisableTailoredExperiencesWithDiagnosticData") : string.Empty),
                T("Couper les expériences (ou offres) personnalisées dans Paramètres > Confidentialité et sécurité > Diagnostics et commentaires."),
                FeedbackPage) with { ReadInProfile = true };
        });
    }

    public static Finding AdvertisingId(IRegistryReader registry, bool policiesHonored)
    {
        const string id = "M04.advertising-id";
        var title = T("Identifiant de publicité");
        return Guard(id, title, Offers, () =>
        {
            var policy = registry.GetDword(Hklm, AdvertisingPolicy, "DisabledByGroupPolicy");
            var enabled = registry.GetDword(Hkcu, AdvertisingUser, "Enabled");
            var byPolicy = policiesHonored && policy == 1;
            if (!byPolicy && IsUndocumented(enabled))
            {
                return Undocumented(id, title, Offers, enabled!.Value, T("désactivé"), GeneralPrivacyPage);
            }

            var current = byPolicy ? T("désactivé (imposé par stratégie)") : DescribeToggle(enabled, T("désactivé"), T("activé"));
            return Choice(id, title, Offers, byPolicy || enabled == 0, current, T("désactivé"),
                T("L'identifiant de publicité permet aux applications de vous montrer des publicités ciblées d'après votre usage. " +
                "Le couper ne supprime pas les publicités, mais elles ne sont plus personnalisées."),
                T("Couper « Autoriser les applications à utiliser mon identifiant de publicité pour m'afficher des publicités personnalisées » dans Paramètres > Confidentialité et sécurité > Recommandations et offres."),
                GeneralPrivacyPage) with { ReadInProfile = !byPolicy };
        });
    }

    public static Finding SettingsSuggestions(IRegistryReader registry) => ContentDeliveryGroup(
        registry,
        "M04.settings-suggestions",
        T("Contenu suggéré dans Paramètres"),
        Offers,
        SettingsSuggestionValues,
        T("L'application Paramètres peut afficher des suggestions et des offres de Microsoft (applications, services, abonnements)."),
        T("Couper « Me montrer des contenus suggérés dans l'application Paramètres » dans Paramètres > Confidentialité et sécurité > Recommandations et offres."),
        GeneralPrivacyPage);

    public static Finding TipsAndSilentApps(IRegistryReader registry) => ContentDeliveryGroup(
        registry,
        "M04.tips-silent-apps",
        T("Astuces et installations silencieuses d'applications"),
        Tips,
        TipsAndSilentAppsValues,
        T("Windows affiche des astuces et des suggestions, et peut installer sans vous le demander des applications mises en avant par Microsoft (jeux, réseaux sociaux)."),
        T("Couper « Obtenir des conseils et des suggestions lors de l'utilisation de Windows » dans Paramètres > Système > Notifications > Paramètres supplémentaires."),
        NotificationsPage);

    public static Finding LockScreenTips(IRegistryReader registry) => ContentDeliveryGroup(
        registry,
        "M04.lockscreen-tips",
        T("Astuces sur l'écran de verrouillage"),
        Tips,
        LockScreenTipsValues,
        T("L'écran de verrouillage peut afficher des anecdotes et des astuces, qui servent aussi à promouvoir des produits Microsoft."),
        T("Décocher « Afficher des anecdotes, des astuces et plus encore sur l'écran de verrouillage » dans Paramètres > Personnalisation > Écran de verrouillage."),
        LockScreenPage);

    public static Finding StartRecommendations(IRegistryReader registry, WindowsInfo windows)
    {
        const string id = "M04.start-recommendations";
        var title = T("Recommandations du menu Démarrer");
        return Guard(id, title, Tips, () =>
        {
            var iris = registry.GetDword(Hkcu, ExplorerAdvanced, "Start_IrisRecommendations");
            var policiesHonored = !windows.IsHomeEdition && windows.Build >= HideRecommendedMinBuild;
            bool Set(RegistryHive hive, string name) => policiesHonored && registry.GetDword(hive, ExplorerPolicy, name) == 1;
            var hiddenForPc = Set(Hklm, "HideRecommendedSection");
            var byPolicy = hiddenForPc || Set(Hkcu, "HideRecommendedSection");

            // Cette stratégie ne retire que les sites web : l'interrupteur de Paramètres décide toujours du reste.
            var sitesHidden = Set(Hklm, "HideRecommendedPersonalizedSites") || Set(Hkcu, "HideRecommendedPersonalizedSites");
            if (!byPolicy && IsUndocumented(iris))
            {
                return Undocumented(id, title, Tips, iris!.Value, T("désactivées"));
            }

            var current = byPolicy ? T("masquées (imposé par stratégie)") : DescribeToggle(iris, T("désactivées"), T("activées"));
            return Choice(id, title, Tips, byPolicy || iris == 0, current, T("désactivées"),
                T("Le menu Démarrer peut recommander des astuces, des raccourcis, de nouvelles applications et des sites web.")
                    + (sitesHidden && !byPolicy ? " " + T("Les sites web sont déjà retirés par une stratégie.") : string.Empty),
                T("Couper « Afficher des recommandations pour les conseils, les raccourcis, les nouvelles applications, etc. » dans Paramètres > Personnalisation > Démarrer."),
                StartPage) with { ReadInProfile = !hiddenForPc };
        });
    }

    /// <summary>
    /// Résultats web dans Rechercher. L'interrupteur de KB5120998 n'a pas de valeur de registre documentée :
    /// on s'appuie sur les stratégies connues, et <c>BingSearchEnabled</c> n'est qu'un indice. <c>DisableSearchBoxSuggestions</c> aussi :
    /// Microsoft la décrit pour l'historique de recherche de l'Explorateur, et pour l'utilisateur seulement (Policy CSP
    /// ADMX_WindowsExplorer). Seule <c>ConnectedSearchUseWeb</c>, sur Entreprise et Éducation, vaut une réponse sûre.
    /// Pas de bouton « Ouvrir dans Windows » : Microsoft Learn ne dit pas quelle adresse ms-settings ouvre la nouvelle page
    /// « Confidentialité et sécurité > Rechercher » (ms-settings:search ou ms-settings:search-permissions).
    /// </summary>
    public static Finding WebSearch(IRegistryReader registry, WindowsInfo windows)
    {
        const string id = "M04.web-search";
        var title = T("Résultats web dans Rechercher");
        return Guard(id, title, Search, () =>
        {
            var suggestionsOffInProfile = registry.GetDword(Hkcu, ExplorerPolicy, "DisableSearchBoxSuggestions") == 1;
            var suggestionsOff = registry.GetDword(Hklm, ExplorerPolicy, "DisableSearchBoxSuggestions") == 1;
            var connectedOff = windows.IsEnterpriseOrEducation && registry.GetDword(Hklm, SearchPolicy, "ConnectedSearchUseWeb") == 0;
            var bing = registry.GetDword(Hkcu, SearchUser, "BingSearchEnabled");
            var explanation = T("Ce que vous tapez dans la recherche de Windows part vers Bing pour afficher des résultats web. " +
                "Les couper garde la recherche sur le PC : elle est plus rapide et plus discrète.");
            var advice = T("Couper « Recherches sur le web » dans Paramètres > Confidentialité et sécurité > Rechercher.");

            if (connectedOff)
            {
                return Choice(id, title, Search, true, T("désactivés (imposé par stratégie)"), T("désactivés"), explanation, advice);
            }

            if (suggestionsOffInProfile || suggestionsOff)
            {
                // Information, jamais un vert : c'est aussi la valeur qu'écrit la correction, et la relire ne prouve pas son effet.
                return Info(id, title, Search, T("probablement désactivés (DisableSearchBoxSuggestions = 1)"), T("désactivés"),
                    explanation + " " + T("La stratégie DisableSearchBoxSuggestions est posée. Microsoft la décrit seulement pour l'historique de recherche de l'Explorateur de fichiers : son effet sur les résultats web n'est pas garanti, et MAUS ne peut pas le relire."),
                    T("Vérifier l'interrupteur « Recherches sur le web » dans Paramètres > Confidentialité et sécurité > Rechercher.")
                        + " " + T("S'il n'existe pas sur votre PC, tapez un mot dans la recherche de Windows pour voir si des résultats du web s'affichent.")) with
                {
                    ReadInProfile = !suggestionsOff,
                };
            }

            if (bing == 0)
            {
                return Info(id, title, Search, T("probablement désactivés (BingSearchEnabled = 0)"), T("désactivés"),
                    explanation + T(" L'ancien réglage BingSearchEnabled est coupé, mais il n'est plus garanti sur les versions récentes de Windows."),
                    T("Vérifier l'interrupteur « Recherches sur le web » dans Paramètres > Confidentialité et sécurité > Rechercher.")) with { ReadInProfile = true };
            }

            // La stratégie DisableSearchBoxSuggestions n'est qu'un repli : le Plan la propose sans la pré-cocher, le constat n'est donc
            // pas « corrigeable » d'emblée (lot K7). L'interrupteur de Paramètres reste la méthode conseillée.
            return Choice(id, title, Search, false, T("activés"), T("désactivés"),
                explanation + T(" L'interrupteur « Recherches sur le web » arrive peu à peu avec la mise à jour KB5120998.")
                    + " " + T("MAUS ne sait pas encore lire cet interrupteur : si vous l'avez déjà coupé, ne tenez pas compte de ce constat.") + AdviceTexts.InRegistry("DisableSearchBoxSuggestions"),
                advice) with { Fixable = false, ReadInProfile = true };
        });
    }

    public static Finding SearchHighlights(IRegistryReader registry, bool policiesHonored)
    {
        const string id = "M04.search-highlights";
        var title = T("Temps forts de la recherche");
        return Guard(id, title, Search, () =>
        {
            var policy = registry.GetDword(Hklm, SearchPolicy, "EnableDynamicContentInWSB");
            var enabled = registry.GetDword(Hkcu, SearchSettingsUser, "IsDynamicSearchBoxEnabled");
            var byPolicy = policiesHonored && policy == 0;
            if (!byPolicy && IsUndocumented(enabled))
            {
                return Undocumented(id, title, Search, enabled!.Value, T("désactivés"), SearchPermissionsPage);
            }

            var current = byPolicy ? T("désactivés (imposé par stratégie)") : DescribeToggle(enabled, T("désactivés"), T("activés"));
            return Choice(id, title, Search, byPolicy || enabled == 0, current, T("désactivés"),
                T("Les temps forts de la recherche affichent dans Rechercher des illustrations, des événements du jour et des tendances chargés depuis Internet."),
                // Page « Search permissions », réunie peu à peu avec « Searching Windows » sous Confidentialité et sécurité > Rechercher
                // (notes de Microsoft pour la préversion 27919 de Windows).
                T("Couper « Afficher les temps forts de la recherche » dans Paramètres > Confidentialité et sécurité > Autorisations de recherche (ou Rechercher, selon la version de Windows)."),
                SearchPermissionsPage) with { ReadInProfile = !byPolicy };
        });
    }

    public static Finding ActivityHistory(IRegistryReader registry, WindowsInfo windows)
    {
        const string id = "M04.activity-history";
        var title = T("Historique des activités");
        return Guard(id, title, Search, () =>
        {
            var values = ActivityHistoryValues.Select(name => (Name: name, Value: registry.GetDword(Hklm, SystemPolicy, name))).ToList();
            var configured = values.Any(v => v.Value is not null);
            if (windows.Build >= ActivityHistoryDiscontinuedBuild)
            {
                return DiscontinuedActivityHistory(id, title, configured);
            }

            var offCount = values.Count(v => v.Value == 0);
            var current = !configured
                ? T("non configuré (historique enregistré sur l'appareil)")
                : offCount == 0
                    ? T("non coupé")
                    : T("coupé en partie ({0} sur {1})", offCount.ToString(CultureInfo.InvariantCulture), values.Count.ToString(CultureInfo.InvariantCulture));

            // Texte de la 0.8.8 : les marques « voulu » posées dessus valent toujours. Une nouvelle marque garde les trois valeurs lues.
            var former = configured ? string.Join(", ", values.Select(v => $"{v.Name} = {DescribeRaw(v.Value)}")) : null;
            var state = new WantedState(string.Join(",", values.Select(v => v.Value?.ToString(CultureInfo.InvariantCulture) ?? "absent")));
            var explanation =
                T("L'historique des activités garde la trace des applications, fichiers et pages que vous ouvrez. " +
                "Les trois stratégies coupent son enregistrement et son envoi à Microsoft.");
            var advice = T("Couper « Stocker mon historique d'activités sur cet appareil » dans Paramètres > Confidentialité et sécurité > Historique des activités.");
            var off = values.All(v => v.Value == 0);
            if (windows.IsHomeEdition)
            {
                // Aucune valeur documentée ne donne l'état réel de l'interrupteur : sur Famille, des stratégies posées ne prouvent rien.
                explanation += T(" Sur Windows Famille, l'effet de ces stratégies n'est pas garanti, et MAUS ne sait pas lire l'état réel de l'historique : même après correction, il ne peut pas confirmer qu'il est coupé.");
                if (off)
                {
                    return Info(id, title, Search, T("stratégies posées (0, 0, 0), effet non garanti sur Windows Famille"), T("désactivé (0, 0, 0)"), explanation,
                        T("Vérifier l'interrupteur « Stocker mon historique d'activités sur cet appareil » dans Paramètres > Confidentialité et sécurité > Historique des activités."),
                        settingsPage: ActivityHistoryPage);
                }
            }

            return Choice(id, title, Search, off, off ? T("désactivé (0, 0, 0)") : current, T("désactivé (0, 0, 0)"), explanation, advice, ActivityHistoryPage) with
            {
                FormerCurrent = former,
                State = state,
            };
        });
    }

    /// <summary>Fonction abandonnée par Microsoft : une information, sans correction ni page des Paramètres, sur toutes les éditions.</summary>
    private static Finding DiscontinuedActivityHistory(string id, string title, bool configured) => Info(
        id,
        title,
        Search,
        T("abandonné par Microsoft dans les nouvelles versions de Windows"),
        T("rien à régler"),
        T("Cette fonction gardait la trace des applications, fichiers et pages ouverts. Microsoft indique qu'elle existe dans les versions de Windows sorties avant janvier 2024, et qu'elle est abandonnée dans les nouvelles.")
            + (configured ? T(" Des stratégies liées à cet historique sont encore posées sur ce PC : elles peuvent rester. Si MAUS les a posées, vous pouvez annuler cette correction depuis l'Historique.") : string.Empty));

    /// <summary>Groupe de valeurs du ContentDeliveryManager : absente vaut 1 (activée), comme le défaut de Windows.</summary>
    private static Finding ContentDeliveryGroup(
        IRegistryReader registry, string id, string title, string category, string[] names, string explanation, string advice, string settingsPage) =>
        Guard(id, title, category, () =>
        {
            var active = names.Count(name => registry.GetDword(Hkcu, ContentDelivery, name) != 0);
            var current = active == 0
                ? T("désactivées")
                : T("actives ({0} sur {1})", active.ToString(CultureInfo.InvariantCulture), names.Length.ToString(CultureInfo.InvariantCulture));
            return Choice(id, title, category, active == 0, current, T("désactivées"), explanation, advice, settingsPage) with { ReadInProfile = true };
        });

    private static string DescribeToggle(int? value, string off, string on) => value switch
    {
        null => T("{0} (par défaut)", on),
        0 => off,
        _ => on,
    };

    /// <summary>Un interrupteur ne vaut normalement que 0 ou 1 : toute autre valeur ne permet pas de conclure.</summary>
    private static bool IsUndocumented(int? value) => value is not null and not 0 and not 1;

    /// <summary>
    /// Interrupteur du profil hors de 0 et 1 : simple information, pour ne jamais signaler à tort une optimisation.
    /// <paramref name="settingsPage"/> : page de Confidentialité et sécurité qui porte l'interrupteur, seulement s'il s'y trouve vraiment.
    /// </summary>
    private static Finding Undocumented(string id, string title, string category, int value, string expected, string? settingsPage = null) =>
        Info(id, title, category, T("valeur {0} non documentée", value.ToString(CultureInfo.InvariantCulture)), expected,
            T("La valeur lue dans le registre n'est pas documentée par Microsoft : MAUS ne peut pas dire si ce réglage est actif."),
            T("Vérifier l'interrupteur correspondant dans Paramètres > Confidentialité et sécurité."),
            settingsPage: settingsPage) with { ReadInProfile = true };

    private static string DescribeLimit(int? value) => value switch
    {
        null => T("non configuré"),
        1 => T("limités"),
        _ => T("non limités"),
    };

    private static string DescribeRaw(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? T("absente");
}
