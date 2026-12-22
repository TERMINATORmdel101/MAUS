using Maus.Core.Rules;
using Microsoft.Win32;

namespace Maus.Core.Tests.Rules;

public class RegistryRuleEvaluatorTests
{
    private static RegistryRule Rule(RuleExpectation expect, string? value = null, bool absentIsOk = false, Severity severity = Severity.High) => new()
    {
        Id = "T.rule",
        Title = "Règle de test",
        Hive = "HKLM",
        Path = @"SOFTWARE\Test",
        Name = "Value",
        Expect = expect,
        Value = value,
        AbsentIsOk = absentIsOk,
        Severity = severity,
        Explanation = "Explication",
        ExpectedLabel = "valeur attendue",
        Advice = "Conseil",
    };

    [Fact]
    public void Absent_rule_is_ok_when_value_missing()
    {
        var finding = RegistryRuleEvaluator.Evaluate(Rule(RuleExpectation.Absent), new FakeRegistry());

        Assert.Equal(FindingStatus.Ok, finding.Status);
        Assert.Equal("absente", finding.Current);
        Assert.Null(finding.Advice);
    }

    [Fact]
    public void Absent_rule_flags_present_policy_with_severity_mapping()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Test", "Value", 1);

        var finding = RegistryRuleEvaluator.Evaluate(Rule(RuleExpectation.Absent), registry);

        Assert.Equal(FindingStatus.Problem, finding.Status);
        Assert.Equal("1", finding.Current);
        Assert.Equal("Conseil", finding.Advice);
    }

    /// <summary>Règle « taste » : l'écart est une information au choix de la personne, ce qui est constaté ne change pas ; la règle respectée reste conforme.</summary>
    [Fact]
    public void A_taste_rule_reports_a_choice_and_never_a_defect()
    {
        var rule = Rule(RuleExpectation.EqualTo, "0", severity: Severity.Low) with { Taste = true };
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Test", "Value", 1);

        var choice = RegistryRuleEvaluator.Evaluate(rule, registry);

        Assert.Equal((FindingStatus.Info, Severity.Info, true, "1"), (choice.Status, choice.Severity, choice.IsChoice, choice.Current));
        Assert.Equal((Finding.TasteAdvice, "au choix de l'utilisateur"), (choice.Advice, choice.Expected));

        registry.Set(RegistryHive.LocalMachine, @"SOFTWARE\Test", "Value", 0);
        var ok = RegistryRuleEvaluator.Evaluate(rule, registry);
        Assert.Equal((FindingStatus.Ok, false), (ok.Status, ok.IsChoice));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void EqualTo_compares_dword_as_text(int stored, bool compliant)
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Test", "Value", stored);

        var finding = RegistryRuleEvaluator.Evaluate(Rule(RuleExpectation.EqualTo, "1"), registry);

        Assert.Equal(compliant ? FindingStatus.Ok : FindingStatus.Problem, finding.Status);
    }

    [Theory]
    [InlineData(true, FindingStatus.Ok)]
    [InlineData(false, FindingStatus.Warning)]
    public void EqualTo_uses_AbsentIsOk_when_value_missing(bool absentIsOk, FindingStatus expected)
    {
        var finding = RegistryRuleEvaluator.Evaluate(Rule(RuleExpectation.EqualTo, "1", absentIsOk, Severity.Medium), new FakeRegistry());

        Assert.Equal(expected, finding.Status);
    }

    [Fact]
    public void NotEqualTo_is_ok_when_absent_and_flags_forbidden_value()
    {
        var rule = Rule(RuleExpectation.NotEqualTo, "1", severity: Severity.Critical);

        Assert.Equal(FindingStatus.Ok, RegistryRuleEvaluator.Evaluate(rule, new FakeRegistry()).Status);
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Test", "Value", 1);
        Assert.Equal(FindingStatus.Problem, RegistryRuleEvaluator.Evaluate(rule, registry).Status);
    }

    [Fact]
    public void Low_severity_deviation_is_an_optimisation_not_a_warning()
    {
        var finding = RegistryRuleEvaluator.Evaluate(Rule(RuleExpectation.EqualTo, "0", severity: Severity.Low), new FakeRegistry());

        Assert.Equal(FindingStatus.Improvable, finding.Status);
    }

    [Theory]
    [InlineData(1, "activés")]
    [InlineData(0, "désactivés")]
    [InlineData(2, "2")]
    public void A_value_with_a_label_is_said_in_plain_words_and_any_other_value_as_it_is(int stored, string current)
    {
        var rule = EmbeddedCatalog.LoadRegistryRules("m06-visual-rules.json").Single(r => r.Id == "M06.transparency");
        var registry = new FakeRegistry().Set(rule.ParsedHive, rule.Path, rule.Name, stored);

        Assert.Equal(current, RegistryRuleEvaluator.Evaluate(rule, registry).Current);
    }

    [Theory]
    [InlineData("m01-audit-rules.json")]
    [InlineData("m04-privacy-rules.json")]
    [InlineData("m06-visual-rules.json")]
    public void Every_catalog_correction_has_a_title_and_labels_only_name_zero_and_one(string catalog)
    {
        var rules = EmbeddedCatalog.LoadRegistryRules(catalog);

        Assert.All(rules.Where(r => r.Fix is not null), r => Assert.False(string.IsNullOrWhiteSpace(r.Fix!.Title), r.Id));

        // Les traductions ne couvrent que ces deux valeurs (« [].labels.0 » et « [].labels.1 »).
        Assert.All(rules.Where(r => r.Labels is not null), r => Assert.Equal(["0", "1"], r.Labels!.Keys.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void Access_denied_becomes_unknown_admin_required()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, @"SOFTWARE\Test");

        var finding = RegistryRuleEvaluator.Evaluate(Rule(RuleExpectation.Absent), registry);

        Assert.Equal(FindingStatus.Unknown, finding.Status);
        Assert.Contains("administrateur", finding.Explanation);
    }

    [Fact]
    public void Unknown_hive_is_rejected()
    {
        var rule = Rule(RuleExpectation.Absent) with { Hive = "HKCR" };

        Assert.Throws<FormatException>(() => rule.ParsedHive);
    }
}
