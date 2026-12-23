using Maus.Core.Fixes;
using Maus.Core.Rules;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M04Privacy;

/// <summary>
/// Module 4 — Confidentialité et télémétrie. Ramène la collecte de Microsoft au plancher de chaque édition
/// (« Requises » sur Famille et Pro, 0 sur Entreprise et Éducation) et signale publicités, suggestions et fonctions d'IA.
/// Ce sont des choix, pas des dangers : aucun constat ne dépasse « optimisation possible ».
/// </summary>
public sealed class PrivacyModule : IFixableModule
{
    private static readonly Lazy<IReadOnlyList<RegistryRule>> Rules = new(() => EmbeddedCatalog.LoadRegistryRules("m04-privacy-rules.json"));

    public string Id => "M04";

    public string Title => T("Confidentialité et télémétrie");

    public int Order => 40;

    public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var registry = context.Registry;
        var windows = context.Windows;

        // Sur Famille, les clés Policies ne sont pas garanties : seul l'état effectif est pris en compte.
        var policiesHonored = !windows.IsHomeEdition;

        // Correction proposée sans être cochée d'avance (Entreprise et Éducation, Contrôle intelligent des applications en service) :
        // le conseil dit alors que MAUS peut faire ce changement, avant la note sur cette protection.
        var diagnosticData = PrivacyRegistryChecks.DiagnosticData(registry, windows);
        var findings = new List<Finding>
        {
            PrivacyRegistryChecks.WithSmartAppControlNote(diagnosticData.Fixable ? diagnosticData : diagnosticData.OfferFix(context)),
            PrivacySystemChecks.DiagTrack(context.Cim, registry),
            PrivacyRegistryChecks.DiagnosticLogs(registry, windows).OfferFix(context),
        };

        cancellationToken.ThrowIfCancellationRequested();
        findings.Add(PrivacySystemChecks.CeipTasksState(context.Cim));
        findings.Add(PrivacyRegistryChecks.FeedbackFrequency(registry, policiesHonored));
        findings.Add(PrivacyRegistryChecks.TailoredExperiences(registry, policiesHonored));
        findings.Add(PrivacyRegistryChecks.AdvertisingId(registry, policiesHonored));
        findings.Add(PrivacyRegistryChecks.SettingsSuggestions(registry));

        // Réglages simples, valables sur toutes les éditions : catalogue JSON.
        findings.AddRange(RegistryRuleEvaluator.EvaluateAll(Rules.Value, registry)
            .Select(finding => finding.Status == FindingStatus.Improvable ? finding with { Fixable = true } : finding));

        findings.Add(PrivacyRegistryChecks.TipsAndSilentApps(registry));
        findings.Add(PrivacyRegistryChecks.StartRecommendations(registry, windows));
        findings.Add(PrivacyRegistryChecks.LockScreenTips(registry));
        findings.Add(PrivacyRegistryChecks.WebSearch(registry, windows).OfferFix(
            context,
            T(" Si ce réglage n'existe pas encore sur votre PC, MAUS peut couper les suggestions web d'une autre façon."),
            withoutRights: T(" Si ce réglage n'existe pas encore sur votre PC, MAUS peut couper les suggestions web d'une autre façon, une fois l'audit relancé avec les droits administrateur.")));
        findings.Add(PrivacyRegistryChecks.SearchHighlights(registry, policiesHonored));
        findings.Add(PrivacyRegistryChecks.ActivityHistory(registry, windows));

        cancellationToken.ThrowIfCancellationRequested();
        findings.Add(PrivacySystemChecks.Copilot(context.Packages));
        findings.Add(PrivacySystemChecks.Recall(context.Cim, registry, windows).OfferFix(
            context,
            T(" MAUS peut aussi le faire pour vous. Attention : cela supprime les instantanés déjà enregistrés ; une confirmation est demandée."),
            withoutRights: T(" MAUS peut aussi le faire pour vous, une fois l'audit relancé avec les droits administrateur. Attention : cela supprime les instantanés déjà enregistrés ; une confirmation est demandée.")));

        cancellationToken.ThrowIfCancellationRequested();
        findings.Add(PrivacySystemChecks.DeliveryOptimization(context.Cim, registry, windows, Fixes.AdviceTexts.FixesThisPc(context)));
        findings.Add(PrivacyRegistryChecks.ErrorReporting(registry));

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    public IReadOnlyList<PlannedChange> Plan(AuditContext context, IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(context);
        return [.. PrivacyPlanner.Plan(Id, context, findings), .. RegistryRulePlanner.Plan(Id, Rules.Value, findings)];
    }
}
