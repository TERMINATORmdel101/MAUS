using Maus.Core.Fixes;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M01Audit;

/// <summary>Catégorie « Defender » : protection en temps réel, falsifications, exclusions, et contexte du PC géré.</summary>
public sealed partial class RiskyChangesAuditModule
{
    private const string DefenderCategory = "Defender";
    internal const string DefenderStatusQuery = "SELECT RealTimeProtectionEnabled, IsTamperProtected FROM MSFT_MpComputerStatus";

    /// <summary>
    /// Parties de la protection en temps réel (Microsoft Learn, « MSFT_MpComputerStatus class ») et mode de fonctionnement
    /// (« Microsoft Defender Antivirus compatibility with other security products »). Requête à part : une propriété inconnue
    /// ne fait pas perdre l'état principal.
    /// </summary>
    internal const string DefenderPartsQuery =
        "SELECT AMRunningMode, RealTimeProtectionEnabled, BehaviorMonitorEnabled, IoavProtectionEnabled, OnAccessProtectionEnabled FROM MSFT_MpComputerStatus";

    internal const string DefenderPreferenceQuery = "SELECT ExclusionPath, ExclusionExtension, ExclusionProcess FROM MSFT_MpPreference";
    private const string RealtimePolicyKey = @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection";

    /// <summary>
    /// Page « Sécurité Windows » des Paramètres (Microsoft Learn, « Launch Windows Settings ») : elle liste les zones de protection
    /// (virus et menaces, pare-feu, sécurité des appareils…). Aucune adresse « ms-settings: » n'ouvre directement une de ces zones.
    /// </summary>
    internal const string WindowsSecurityPage = "ms-settings:windowsdefender";

    private static Check ManagedCheck => new("M01.managed-pc", T("PC géré par une organisation"), "Contexte", Severity.Info);

    private static Check RealtimeCheck => new("M01.defender-realtime", T("Protection en temps réel de l'antivirus"), DefenderCategory, Severity.Critical, Fixable: true, SettingsPage: WindowsSecurityPage);

    private static Check DefenderPartsCheck => new("M01.defender-parts", T("Autres protections de Microsoft Defender"), DefenderCategory, Severity.Medium, SettingsPage: WindowsSecurityPage);

    private static Check TamperCheck => new("M01.defender-tamper", T("Protection contre les falsifications"), DefenderCategory, Severity.High, SettingsPage: WindowsSecurityPage);

    private static Check ExclusionsCheck => new("M01.defender-exclusions", T("Exclusions de l'antivirus"), DefenderCategory, Severity.Critical, SettingsPage: WindowsSecurityPage);

    private static Finding ManagedFinding() => ManagedCheck.Neutral(
        T("joint à un domaine ou inscrit dans une gestion à distance (MDM)"),
        null,
        T("Ce PC est administré par une organisation (entreprise, école). Certains réglages signalés ici peuvent avoir été voulus par elle : " +
        "les constats restent affichés, mais MAUS ne proposera aucune correction sur ce PC."),
        T("En cas de doute, adressez-vous au service informatique qui gère ce PC."));

    /// <summary>
    /// Sur un PC géré, ou dont la gestion n'a pas pu être lue, MAUS ne corrige rien : ni l'explication ni le conseil n'y demandent
    /// de retirer la stratégie, et aucune correction n'est annoncée.
    /// </summary>
    private static Finding DetectRealtimeProtection(AuditContext context, CimQueryResult defender, IReadOnlyList<SecurityProduct>? antivirus)
    {
        var registry = context.Registry;
        var explanation = T("La protection en temps réel analyse chaque fichier au moment où il est ouvert ou téléchargé. " +
            "Sans elle, un logiciel malveillant peut s'exécuter sans être arrêté.");
        var expected = T("active");
        var policy = registry.GetDword(Hklm, RealtimePolicyKey, "DisableRealtimeMonitoring") == 1;
        var realtime = defender.First?.GetBool("RealTimeProtectionEnabled");
        var thirdParty = SecurityProduct.ActiveThirdParty(antivirus);
        var policyName = T(" Réglage en cause : la stratégie DisableRealtimeMonitoring = 1.");
        var policyAdvice = PolicyRemovalAdvice(context);
        var fixesBlocked = !AdviceTexts.FixesThisPc(context);

        if (thirdParty is not null && realtime != true)
        {
            return RealtimeCheck.Neutral(
                T("assurée par {0}", thirdParty.Name),
                T("un antivirus actif"),
                T("Un autre antivirus ({0}) protège ce PC : Microsoft Defender se met alors en retrait. C'est le fonctionnement normal.", thirdParty.Name),
                policy ? T("Un réglage imposé à Windows demande aussi de couper Microsoft Defender (stratégie DisableRealtimeMonitoring). Si vous désinstallez un jour cet antivirus, relancez un audit pour savoir s'il faut retirer ce réglage.") : null);
        }

        if (policy && realtime == true)
        {
            return RealtimeCheck.Deviation(
                T("active, mais un réglage imposé à Windows demande de la couper"),
                expected,
                (fixesBlocked
                    ? T("Un réglage imposé à Windows demande de couper la protection en temps réel, mais Microsoft Defender indique qu'elle reste active. ")
                    : T("Un réglage imposé à Windows demande de couper la protection en temps réel, mais Microsoft Defender indique qu'elle reste active. Mieux vaut retirer ce réglage. ")) + explanation + policyName,
                policyAdvice,
                Severity.Medium) with
            {
                // Texte de la 0.8.8 : les marques « voulu » posées dessus valent toujours.
                FormerCurrent = T("stratégie présente, mais protection active d'après Defender"),
            };
        }

        if (policy)
        {
            return RealtimeCheck.Deviation(
                T("coupée par un réglage imposé à Windows"),
                T("activée"),
                T("Microsoft Defender est coupé par un réglage imposé à Windows. Votre PC n'a plus de protection en temps réel. ") + explanation + policyName,
                fixesBlocked ? policyAdvice : policyAdvice + " " + T("Si la protection reste coupée ensuite, réactivez-la dans Sécurité Windows > Protection contre les virus et menaces.")) with
            {
                // Texte de la 0.8.8 : les marques « voulu » posées dessus valent toujours.
                FormerCurrent = T("coupée par une stratégie (DisableRealtimeMonitoring = 1)"),
            };
        }

        // Protection coupée sans la stratégie : l'étape Plan ne sait que supprimer la valeur DisableRealtimeMonitoring, quelle
        // qu'elle soit. Sans cette valeur, la protection se réactive dans Sécurité Windows : MAUS ne la répare pas seul.
        var policyValue = Read(registry, RealtimePolicyKey, "DisableRealtimeMonitoring") is not null;
        Finding Planned(Finding deviation) => deviation with { Fixable = deviation.Fixable && policyValue };

        switch (realtime)
        {
            case true:
                return RealtimeCheck.Compliant(T("active"), expected, explanation);
            case false:
                return Planned(RealtimeCheck.Deviation(
                    T("désactivée"),
                    T("activée"),
                    explanation,
                    T("Réactiver la protection en temps réel dans Sécurité Windows > Protection contre les virus et menaces > Gérer les paramètres.")));
        }

        // Defender illisible : le Centre de sécurité dit encore si un antivirus, quel qu'il soit, fonctionne.
        if (antivirus is { Count: > 0 } && antivirus.All(product => !product.IsActive))
        {
            return Planned(RealtimeCheck.Deviation(
                T("aucun antivirus actif"),
                T("un antivirus actif"),
                T("Le Centre de sécurité Windows ne signale aucun antivirus en fonctionnement. ") + explanation,
                T("Ouvrir Sécurité Windows et réactiver Microsoft Defender, ou réinstaller votre antivirus.")));
        }

        return defender.AccessDenied ? RealtimeCheck.AdminRequired() : RealtimeCheck.Unknown(T("État de Microsoft Defender illisible sur ce PC."));
    }

    /// <summary>
    /// Partie de Defender à l'arrêt alors qu'il protège ce PC : mode « Normal », protection en temps réel active et aucun autre
    /// antivirus en marche. Dans tout autre cas (Defender en retrait, état illisible), ces valeurs ne disent rien : <c>null</c>.
    /// Le conseil suit le PC : « Protection contre les falsifications » n'est à activer que si elle ne l'est pas déjà, et un PC géré
    /// relève de son service informatique.
    /// </summary>
    private static Finding? DetectDefenderParts(ICimReader cim, CimQueryResult defender, IReadOnlyList<SecurityProduct>? antivirus, bool managed)
    {
        if (CimQueryResult.Run(cim, DefenderPartsQuery, CimScopes.Defender).First is not { } row
            || !string.Equals(row.GetString("AMRunningMode"), "Normal", StringComparison.OrdinalIgnoreCase)
            || row.GetBool("RealTimeProtectionEnabled") != true
            || SecurityProduct.ActiveThirdParty(antivirus) is not null)
        {
            return null;
        }

        var stopped = new List<string>();
        if (row.GetBool("BehaviorMonitorEnabled") == false)
        {
            stopped.Add(T("surveillance du comportement des programmes"));
        }

        if (row.GetBool("IoavProtectionEnabled") == false)
        {
            stopped.Add(T("analyse des fichiers téléchargés et des pièces jointes"));
        }

        if (row.GetBool("OnAccessProtectionEnabled") == false)
        {
            stopped.Add(T("surveillance de l'activité des fichiers et des programmes"));
        }

        if (stopped.Count == 0)
        {
            return null;
        }

        var advice = managed
            ? T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »), puis relancez l'audit. Si une protection reste à l'arrêt, signalez-le au service informatique qui gère ce PC.")
            : T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »), puis relancez l'audit. Si une protection reste à l'arrêt, cherchez quel outil ou quelle stratégie l'a coupée.");
        if (!managed && defender.First?.GetBool("IsTamperProtected") != true)
        {
            advice = T("Activez « Protection contre les falsifications » dans Sécurité Windows > Protection contre les virus et menaces > Gérer les paramètres : d'après Microsoft, elle garde actives la surveillance du comportement et l'analyse des téléchargements.") + " " + advice;
        }

        return DefenderPartsCheck.Deviation(
            T("à l'arrêt : {0}", Join(stopped)),
            T("toutes actives"),
            T("La protection en temps réel de Microsoft Defender est active, mais une partie de ses protections est à l'arrêt : certaines menaces peuvent passer. " +
            "Cela peut venir d'une stratégie, d'un script ou d'un outil d'« optimisation »."),
            advice);
    }

    private static Finding DetectTamperProtection(CimQueryResult defender, IReadOnlyList<SecurityProduct>? antivirus)
    {
        var explanation = T("Cette protection empêche les programmes, y compris les scripts lancés en administrateur, de désactiver Microsoft Defender dans votre dos. " +
            "Seul un réglage manuel dans Sécurité Windows peut la couper.");
        var tamper = defender.First?.GetBool("IsTamperProtected");
        if (tamper == true)
        {
            return TamperCheck.Compliant(T("active"), T("active"), explanation);
        }

        var thirdParty = SecurityProduct.ActiveThirdParty(antivirus);
        if (thirdParty is not null)
        {
            return TamperCheck.Neutral(
                T("sans objet ({0} protège ce PC)", thirdParty.Name),
                T("active"),
                T("Microsoft Defender est en retrait derrière un autre antivirus : sa protection contre les falsifications n'est alors pas utilisée."));
        }

        if (tamper == false)
        {
            return TamperCheck.Deviation(
                T("désactivée"),
                T("activée"),
                explanation,
                T("Ouvrir Sécurité Windows > Protection contre les virus et menaces > Gérer les paramètres, puis activer « Protection contre les falsifications ». " +
                "Ce réglage ne peut pas être changé par un programme."));
        }

        return defender.AccessDenied ? TamperCheck.AdminRequired() : TamperCheck.Unknown(T("État de Microsoft Defender illisible sur ce PC."));
    }

    /// <summary>
    /// Un autre antivirus protège le PC et Defender n'est pas en temps réel (même condition que <see cref="DetectRealtimeProtection"/>) :
    /// ses exclusions ne servent pas en ce moment. Des exclusions larges réellement lues restent pourtant affichées, en information :
    /// d'après Microsoft (« Microsoft Defender Antivirus compatibility with other security products »), Defender peut reprendre seul si
    /// l'autre antivirus expire ou est désinstallé.
    /// </summary>
    private static Finding DetectExclusions(AuditContext context, CimQueryResult defender, IReadOnlyList<SecurityProduct>? antivirus)
    {
        var explanation = T("Une exclusion demande à l'antivirus de ne pas analyser un dossier, un type de fichier ou un programme. " +
            "Exclure un disque entier, un dossier système, les fichiers .exe ou PowerShell ouvre une porte que les logiciels malveillants savent utiliser.");
        var expected = T("aucune exclusion large");
        var otherAntivirus = defender.First?.GetBool("RealTimeProtectionEnabled") == true ? null : SecurityProduct.ActiveThirdParty(antivirus)?.Name;
        var preferences = CimQueryResult.Run(context.Cim, DefenderPreferenceQuery, CimScopes.Defender);
        var exclusions = preferences.First is { } row ? DefenderExclusion.ReadAll(row) : null;
        if (exclusions is null)
        {
            if (otherAntivirus is not null)
            {
                return ExclusionsCheck.Neutral(
                    T("sans objet ({0} protège ce PC)", otherAntivirus),
                    expected,
                    T("Microsoft Defender est en retrait : ses exclusions ne servent pas en ce moment, et MAUS ne lit pas celles de {0}.", otherAntivirus),
                    T("Si cet antivirus expire ou si vous le désinstallez, relancez un audit : MAUS relira alors les exclusions de Microsoft Defender."));
            }

            // Un réglage peut masquer les exclusions même aux administrateurs : relancer MAUS avec ces droits n'y changerait alors rien.
            return !context.IsElevated && (preferences.AccessDenied || preferences.First is not null)
                ? ExclusionsCheck.AdminRequired()
                : ExclusionsCheck.Unknown(T("Réglages de Microsoft Defender illisibles sur ce PC."));
        }

        var broad = exclusions.Where(DefenderExclusionClassifier.IsBroad).ToList();
        if (broad.Count > 0)
        {
            var current = T("{0} exclusion(s) trop large(s) : {1}", broad.Count, Join(broad.Select(e => e.ToString())));
            if (otherAntivirus is not null)
            {
                // Derrière un autre antivirus, les réglages de Defender ne s'affichent qu'une fois l'analyse périodique activée (Microsoft
                // Learn, « Use limited periodic scanning in Microsoft Defender Antivirus »).
                return ExclusionsCheck.Neutral(
                    current,
                    expected,
                    explanation,
                    T("Elles ne servent pas tant que {0} protège ce PC, mais Defender reprend seul si cet antivirus expire ou est désinstallé : retirez-les si vous ne les reconnaissez pas.", otherAntivirus)
                        + T(" Pour cela, ouvrez Sécurité Windows > Protection contre les virus et menaces. Sous le nom de votre antivirus, ouvrez les options de Microsoft Defender et activez l'analyse périodique : ses réglages s'affichent. Allez alors dans Gérer les paramètres > Exclusions. Vous pourrez ensuite couper l'analyse périodique."),
                    WindowsSecurityPage);
            }

            return ExclusionsCheck.Deviation(
                current,
                expected,
                explanation,
                T("Retirer ces exclusions dans Sécurité Windows > Protection contre les virus et menaces > Gérer les paramètres > Exclusions. " +
                "Si un jeu ou un logiciel en avait besoin, exclure seulement son dossier précis."));
        }

        if (exclusions.Count > 0)
        {
            return ExclusionsCheck.Neutral(
                T("{0} exclusion(s) ciblée(s) : {1}", exclusions.Count, Join(exclusions.Select(e => e.ToString()))),
                expected,
                T("Ces exclusions visent des emplacements précis ; elles sont en général voulues (dossier d'un jeu, d'un outil de développement). " +
                "Vérifiez simplement que vous les reconnaissez."));
        }

        return ExclusionsCheck.Compliant(T("aucune"), expected, explanation);
    }
}
