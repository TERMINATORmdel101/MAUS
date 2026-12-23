using Maus.Core.Engine;

namespace Maus.Core.Tests.Engine;

public class AuditEngineTests
{
    private sealed class StubModule(string id, int order, Func<CancellationToken, Task<IReadOnlyList<Finding>>> detect, TimeSpan? timeout = null) : IAuditModule
    {
        public string Id => id;

        public string Title => $"Module {id}";

        public int Order => order;

        public TimeSpan Timeout => timeout ?? TimeSpan.FromSeconds(5);

        public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken) => detect(cancellationToken);
    }

    private static Finding Ok(string id) => new() { Id = id, Title = id, Status = FindingStatus.Ok, Explanation = "ok" };

    [Fact]
    public async Task Results_are_ordered_by_module_order()
    {
        var engine = new AuditEngine(
        [
            new StubModule("M02", 20, _ => Task.FromResult<IReadOnlyList<Finding>>([Ok("b")])),
            new StubModule("M01", 10, _ => Task.FromResult<IReadOnlyList<Finding>>([Ok("a")])),
        ]);

        var results = await engine.RunAsync(TestContext.Create());

        Assert.Equal(["M01", "M02"], results.Select(r => r.ModuleId));
    }

    [Fact]
    public async Task A_crashing_module_does_not_stop_the_audit()
    {
        var engine = new AuditEngine(
        [
            new StubModule("M01", 10, _ => throw new InvalidOperationException("boum")),
            new StubModule("M02", 20, _ => Task.FromResult<IReadOnlyList<Finding>>([Ok("b")])),
        ]);

        var results = await engine.RunAsync(TestContext.Create());

        Assert.Contains("boum", results[0].Error);
        Assert.Equal(FindingStatus.Unknown, results[0].WorstStatus);
        Assert.Null(results[1].Error);
    }

    /// <summary>Un refus de Windows ne demande jamais des droits que MAUS a déjà ; une explication propre au constat reste telle quelle.</summary>
    [Fact]
    public async Task A_refused_read_asks_for_rights_only_when_they_are_missing()
    {
        var module = new StubModule("M01", 10, _ => Task.FromResult<IReadOnlyList<Finding>>(
        [
            Finding.Guard("a", "a", "c", () => throw new Maus.Core.Platform.MausAccessDeniedException("refusé")),
            Finding.AdminRequired("b", "b") with { Current = "lu en partie", Explanation = "Son explication." },
            Finding.Unknown("c", "c", "Autre raison."),
        ]));

        async Task<string[]> Explanations(bool elevated) =>
            [.. (await AuditEngine.RunModuleAsync(module, TestContext.Create(elevated: elevated), CancellationToken.None)).Findings.Select(f => f.Explanation)];

        Assert.Equal(["Windows a refusé cette lecture, même avec les droits administrateur.", "Son explication.", "Autre raison."], await Explanations(elevated: true));
        Assert.Equal(["Lecture impossible sans droits administrateur. Relancez MAUS en tant qu'administrateur.", "Son explication.", "Autre raison."], await Explanations(elevated: false));

        // Seule la phrase change : le constat reste indéterminé, et la marque interne n'est écrite nulle part.
        var refused = (await AuditEngine.RunModuleAsync(module, TestContext.Create(elevated: true), CancellationToken.None)).Findings[0];
        Assert.Equal((FindingStatus.Unknown, null, "c"), (refused.Status, refused.Current, refused.Category));
        Assert.DoesNotContain(nameof(Finding.AsksForRights), System.Text.Json.JsonSerializer.Serialize(Finding.AdminRequired("a", "a")), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_slow_module_times_out()
    {
        var engine = new AuditEngine(
        [
            new StubModule("M01", 10, async ct =>
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                return [];
            }, TimeSpan.FromMilliseconds(200)),
        ]);

        var results = await engine.RunAsync(TestContext.Create());

        Assert.Contains("Délai dépassé", results[0].Error);
    }

    [Fact]
    public void Built_in_modules_have_unique_ids_and_ids_match_the_spec_numbering()
    {
        var modules = AuditEngine.CreateWithBuiltInModules().Modules;

        Assert.NotEmpty(modules);
        Assert.Equal(modules.Count, modules.Select(m => m.Id).Distinct().Count());
        Assert.All(modules, m => Assert.Matches(@"^M(0[1-9]|1[0-9]|20)$", m.Id));
    }

    /// <summary>L'audit découvre un module tout seul ; la famille du score, elle, s'écrit à la main.</summary>
    [Fact]
    public void Every_built_in_module_has_its_family_in_the_score()
    {
        var modules = AuditEngine.CreateWithBuiltInModules().Modules.Select(m => m.Id).Order(StringComparer.Ordinal).ToList();
        var families = Maus.Core.Reporting.HealthScore.Families.Keys.Order(StringComparer.Ordinal).ToList();

        Assert.True(
            modules.SequenceEqual(families),
            "HealthScore.Families (src/Maus.Core/Reporting/HealthScore.cs) ne nomme pas exactement les modules de l'audit : un module absent serait compté dans « Maintenance ». "
            + $"L'y ajouter ou l'en retirer. Audit : {string.Join(", ", modules)}. Familles : {string.Join(", ", families)}.");
    }
}
