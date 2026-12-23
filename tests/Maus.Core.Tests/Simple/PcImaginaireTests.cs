using Maus.Core.Fixes;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M05Power;

namespace Maus.Core.Tests.Simple;

/// <summary>
/// Quatre PC inventés, lus par les vingt modules ensemble, et tout ce que MAUS en dirait. Un essai rouge ici montre, ligne par ligne, ce
/// qu'un changement fait dire à MAUS. Un autre PC s'ajoute quand un défaut le justifie, pas avant.
/// </summary>
public class PcImaginaireTests
{
    private static readonly Dictionary<string, Func<PcImaginaire>> Pcs = new(StringComparer.Ordinal)
    {
        ["pc-sain"] = PcImaginaire.Sain,
        ["pc-abime"] = PcImaginaire.AbimeParUnScript,
        ["pc-abime-gere"] = PcImaginaire.AbimeEtGere,
        ["pc-abime-sans-droits"] = PcImaginaire.AbimeSansDroits,
    };

    [Theory]
    [InlineData("pc-sain")]
    [InlineData("pc-abime")]
    [InlineData("pc-abime-gere")]
    [InlineData("pc-abime-sans-droits")]
    public async Task Maus_says_of_this_pc_exactly_what_is_written_down(string name)
    {
        var lines = Releve.Lines(await Pcs[name]().AuditAsync());
        if (Releve.Rewriting(Environment.GetEnvironmentVariable))
        {
            Releve.Write(name, lines);
            return;
        }

        var differences = Releve.Differences(Releve.Read(name), lines);
        Assert.True(differences.Count == 0, Releve.Explain(name, differences));
    }

    [Theory]
    [InlineData("pc-sain")]
    [InlineData("pc-abime")]
    [InlineData("pc-abime-gere")]
    [InlineData("pc-abime-sans-droits")]
    public async Task Only_the_names_read_in_the_registry_leave_the_explanation(string name)
    {
        // La page Constats les met à part, sous « Détails techniques » : aucune autre phrase ne doit partir avec eux.
        var findings = (await Pcs[name]().AuditAsync()).Results.SelectMany(r => r.Findings).ToList();
        var split = findings.Select(f => AdviceTexts.SplitRegistry(f.Explanation)).ToList();
        var named = split.Where(e => e.Registry is not null).ToList();

        Assert.NotEmpty(named);
        Assert.All(named, e => Assert.Matches(@"^Dans le Registre de Windows : [^.]+\.( Dans le Registre de Windows : [^.]+\.)*$", e.Registry));
        Assert.All(split, e => Assert.DoesNotContain("Dans le Registre de Windows", e.Explanation, StringComparison.Ordinal));
        Assert.All(split, e => Assert.False(e.Explanation.Contains("  ", StringComparison.Ordinal) || e.Explanation.EndsWith(' '), e.Explanation));
        Assert.Equal(name == "pc-abime-gere", split.Exists(e => e.Registry is not null && e.Explanation.Contains("Sur ce PC géré", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_changed_word_shows_the_line_before_and_the_line_after()
    {
        string[] before = ["M01.a | Conforme | constaté : actif", "M01.b | Conforme", "M01.c | Conforme"];

        Assert.Empty(Releve.Differences(before, [.. before]));
        Assert.Equal(
            ["avant : M01.a | Conforme | constaté : actif", "après : M01.a | Conforme | constaté : inactif"],
            Releve.Differences(before, ["M01.a | Conforme | constaté : inactif", "M01.b | Conforme", "M01.c | Conforme"]));

        // Une ligne ajoutée ou retirée est seule à compter : les suivantes n'ont pas changé.
        Assert.Equal(["après : M01.nouveau"], Releve.Differences(before, [before[0], "M01.nouveau", .. before[1..]]));
        Assert.Equal(["avant : M01.b | Conforme"], Releve.Differences(before, [before[0], before[2]]));
        Assert.Contains(Releve.Command, Releve.Explain("pc-sain", ["avant : a", "après : b"]), StringComparison.Ordinal);
    }

    [Fact]
    public void The_written_statements_are_never_rewritten_on_github()
    {
        static Func<string, string?> Variables(string? rewrite, string? gitHub) => name => name == Releve.Variable ? rewrite : name == "GITHUB_ACTIONS" ? gitHub : null;

        Assert.False(Releve.Rewriting(Variables(null, null)));
        Assert.False(Releve.Rewriting(Variables(string.Empty, "true")));
        Assert.True(Releve.Rewriting(Variables("1", null)));
        Assert.Throws<InvalidOperationException>(() => Releve.Rewriting(Variables("1", "true")));
    }

    [Fact]
    public async Task A_question_this_pc_cannot_answer_fails_the_test()
    {
        const string question = "SELECT Exemple FROM Win32_Exemple";
        var pc = PcImaginaire.Sain();
        pc.Cim.Query(question);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => pc.AuditAsync());

        Assert.Contains(question, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_question_asked_while_preparing_the_fixes_fails_the_test_too()
    {
        const string question = "SELECT Exemple FROM Win32_Exemple";

        // La réponse vide ne fait rien échouer dans le module : seule la question sans réponse le dit.
        var asked = await Assert.ThrowsAsync<InvalidOperationException>(() => PcImaginaire.Sain().AuditAsync(new AsksWhilePlanning(context => context.Cim.Query(question))));
        Assert.Contains(question, asked.Message, StringComparison.Ordinal);

        // Le moteur passe au module suivant quand un plan s'arrête : le module et la raison sont nommés ici.
        var stopped = await Assert.ThrowsAsync<InvalidOperationException>(() => PcImaginaire.Sain().AuditAsync(new AsksWhilePlanning(_ => throw new NotSupportedException("raison exemple"))));
        Assert.Contains("M99", stopped.Message, StringComparison.Ordinal);
        Assert.Contains("raison exemple", stopped.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Everything_the_finding_says_is_written_down()
    {
        var audit = await PcImaginaire.Sain().AuditAsync();
        var finding = audit.Results[0].Findings[0] with
        {
            Id = "M99.exemple", Explanation = "Première phrase. Deuxième phrase.\r\nTroisième phrase.", Reason = "La raison.", Callout = "L'encadré.", SideNote = "La note.", ScreenOnlyNote = "À l'écran.",
        };

        var line = Assert.Single(Releve.Lines(audit with { Results = [audit.Results[0] with { Findings = [finding] }] }), l => l.StartsWith("M99.exemple", StringComparison.Ordinal));

        Assert.EndsWith(" | explication : Première phrase. Deuxième phrase. / Troisième phrase. | raison courte : La raison. | encadré : L'encadré. | note : La note. | à l'écran seulement : À l'écran.", line, StringComparison.Ordinal);
    }

    [Fact]
    public void A_module_left_out_of_the_factory_is_named()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => ModuleReaders.RequireEveryModule([new PrivacyModule()]));

        Assert.Contains(nameof(PowerModule), failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(PrivacyModule), failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Un module qui n'interroge Windows qu'en préparant ses corrections.</summary>
    private sealed class AsksWhilePlanning(Action<AuditContext> ask) : IFixableModule
    {
        public string Id => "M99";

        public string Title => "Module exemple";

        public int Order => 990;

        public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Finding>>([]);

        public IReadOnlyList<PlannedChange> Plan(AuditContext context, IReadOnlyList<Finding> findings)
        {
            ask(context);
            return [];
        }
    }
}
