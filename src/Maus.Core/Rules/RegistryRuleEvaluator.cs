using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Rules;

public static class RegistryRuleEvaluator
{
    public static IReadOnlyList<Finding> EvaluateAll(IEnumerable<RegistryRule> rules, IRegistryReader registry) =>
        rules.Select(rule => Evaluate(rule, registry)).ToList();

    public static Finding Evaluate(RegistryRule rule, IRegistryReader registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(rule);

        string? current;
        try
        {
            current = RegistryReaderExtensions.Normalize(registry.GetValue(rule.ParsedHive, rule.Path, rule.Name));
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(rule.Id, T(rule.Title), Optional(rule.Category));
        }

        var compliant = IsCompliant(rule, current);
        var label = current is null ? null : Optional(rule.Labels?.GetValueOrDefault(current));
        var finding = new Finding
        {
            Id = rule.Id,
            Title = T(rule.Title),
            Category = Optional(rule.Category),
            Status = compliant ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(rule.Severity),
            Severity = rule.Severity,
            // Valeur absente et règle non respectée : c'est le réglage par défaut de Windows qui s'applique. « absente », lu après
            // « Constaté : », se comprenait « déjà retiré », donc à l'envers.
            Current = label ?? current ?? (compliant ? T("absente") : T("réglage de Windows par défaut")),
            // Une marque « voulu » garde la valeur lue, pas son libellé : elle vaut dans toutes les langues, et tombe si la valeur change.
            FormerCurrent = label is null ? null : current,
            State = new WantedState(current is null ? "absent" : "=" + current),
            Expected = T(rule.ExpectedLabel),
            Explanation = T(rule.Explanation),
            Advice = compliant ? null : Optional(rule.Advice),
            Fixable = !compliant && rule.Fix is not null,
            ReadInProfile = rule.ParsedHive == Microsoft.Win32.RegistryHive.CurrentUser,
        };
        return rule.Taste && !compliant ? finding.AsChoice() : finding;
    }

    public static bool IsCompliant(RegistryRule rule, string? current)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Expect switch
    {
        RuleExpectation.Absent => current is null,
        RuleExpectation.EqualTo => current is null ? rule.AbsentIsOk : Same(current, rule.Value),
        RuleExpectation.NotEqualTo => current is null || !Same(current, rule.Value),
        _ => false,
    };
    }

    private static bool Same(string current, string? expected) =>
        string.Equals(current, expected?.Trim(), StringComparison.OrdinalIgnoreCase);
}
