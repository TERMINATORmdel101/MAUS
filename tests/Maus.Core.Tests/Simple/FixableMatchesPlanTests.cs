using System.Security.Cryptography;
using System.Text;

namespace Maus.Core.Tests.Simple;

/// <summary>
/// Lot K7 : sans droits, l'accueil simple range un constat d'après <see cref="Finding.Fixable"/> ; avec droits, d'après les
/// corrections recommandées du Plan. Le lot change des valeurs de « corrigeable », jamais les corrections : ces tests le vérifient
/// sur les PC simulés de <see cref="FixableScenarios"/>.
/// </summary>
public class FixableMatchesPlanTests
{
    /// <summary>
    /// Empreinte SHA-256 du relevé du plan (<see cref="FixableScenarios.Dump"/>) de chaque scénario, prise sur le code d'avant le lot K7
    /// (commit c42fccb). Une empreinte qui change veut dire qu'une correction a changé. Si ce n'est pas voulu, corriger le code. Si
    /// c'est voulu, relire ligne par ligne le plan affiché par le test, puis recopier ici l'empreinte qu'il donne.
    /// Module 4 : empreintes reprises quand l'historique des activités est devenu une information à partir de la 24H2 ; la seule différence
    /// est cette correction, absente des six relevés.
    /// Module 1 : trois empreintes reprises quand Winlogon a donné deux corrections, tout le PC et profil ; les écritures sont les mêmes.
    /// « E3B0C442… » est l'empreinte d'un relevé vide (aucune correction).
    /// </summary>
    private static readonly Dictionary<string, string> PlanBeforeK7 = new(StringComparer.Ordinal)
    {
        ["m01-propre"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m01-debloque"] = "C5157D34B3EC438B51E0AF8D6CD5236FFE3DF7CB2AC18A9E1C8F41CF691FFA6C",
        ["m01-debloque-sans-droits"] = "C5157D34B3EC438B51E0AF8D6CD5236FFE3DF7CB2AC18A9E1C8F41CF691FFA6C",
        ["m01-ecarts-moyens-sans-droits"] = "E24C6A787AF57C1D7BA1B571517272E66455A2550CE388B6C5F3CB655C8AA8A3",
        ["m01-rien-a-ecrire"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m01-rien-a-ecrire-sans-droits"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m01-temps-reel-coupe-valeur-0-sans-droits"] = "3973CADDEE8F610CC820F7962032C125ACBCF55AEC308896512BCE8A2CECE479",
        ["m01-aucun-antivirus-sans-droits"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m01-aucun-antivirus-valeur-0-sans-droits"] = "3973CADDEE8F610CC820F7962032C125ACBCF55AEC308896512BCE8A2CECE479",
        ["m01-pc-gere"] = "84D3F5262D9A076D4DC81F0807D5289F62CB533CB2F7A373070840A3B9FC59B9",
        ["m04-pro-neuf-mode1-sans-droits"] = "81AE54FB43D5291028421F53476DD11ED7DB0EAEE609B2739AE74ADBC6D97A71",
        ["m04-pro-mode3-sans-droits"] = "658C46454AAC652B71C157540F587B488C53320E4A215BC225ADCB7F20B74A35",
        ["m04-pro-mode100-sans-droits"] = "658C46454AAC652B71C157540F587B488C53320E4A215BC225ADCB7F20B74A35",
        ["m04-famille-mode3-sans-droits"] = "04754150E86FC1DC935770AD9E31EBB4007B9D3EA05D0018F124DA202097B224",
        ["m04-famille-mode1-sans-droits"] = "04754150E86FC1DC935770AD9E31EBB4007B9D3EA05D0018F124DA202097B224",
        ["m04-entreprise-mode3-sans-droits"] = "21B6B182E111EFF2ADC3529C2FE10D12AC000661F50F0D5F27EAE5F41D94A54E",
        ["m05-fixe-normal-sans-haute"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m05-fixe-normal-avec-haute"] = "DB8DB387C988D7EF29EE95F340ACC684499463B59F8AF6A55B99A9B5E0F64802",
        ["m05-fixe-economie-sans-haute"] = "67F6E0BB03D969AF249F511917C19F9E2FE8A9F6B56AEBDA831CA3EFB45091C1",
        ["m05-fixe-economie-avec-haute"] = "DB8DB387C988D7EF29EE95F340ACC684499463B59F8AF6A55B99A9B5E0F64802",
        ["m05-fixe-perso-avec-haute"] = "DB8DB387C988D7EF29EE95F340ACC684499463B59F8AF6A55B99A9B5E0F64802",
        ["m05-fixe-perso-sans-haute"] = "12CEA182FEF82EE92EFC9709860F6BDE8A145FCD29D0DB4F62517ABCA7E5799B",
        ["m05-fixe-economie-strategie"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m05-fixe-normal-avec-haute-strategie"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m05-fixe-liste-avec-haute"] = "DB8DB387C988D7EF29EE95F340ACC684499463B59F8AF6A55B99A9B5E0F64802",
        ["m05-fixe-liste-sans-haute-economie"] = "67F6E0BB03D969AF249F511917C19F9E2FE8A9F6B56AEBDA831CA3EFB45091C1",
        ["m05-fixe-veille-moderne-economie"] = "67F6E0BB03D969AF249F511917C19F9E2FE8A9F6B56AEBDA831CA3EFB45091C1",
        ["m05-fixe-api-en-panne"] = "9D6D07C85507BF7D2386F937FA44F405FF6DBAD5B1095B0F8C1B072189EA3186",
        ["m05-portable-haute"] = "9D6D07C85507BF7D2386F937FA44F405FF6DBAD5B1095B0F8C1B072189EA3186",
        ["m05-portable-perso"] = "12CEA182FEF82EE92EFC9709860F6BDE8A145FCD29D0DB4F62517ABCA7E5799B",
        ["m05-portable-economie-strategie"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m05-x3d-haute"] = "67F6E0BB03D969AF249F511917C19F9E2FE8A9F6B56AEBDA831CA3EFB45091C1",
        ["m05-hybride-economie"] = "67F6E0BB03D969AF249F511917C19F9E2FE8A9F6B56AEBDA831CA3EFB45091C1",
        ["m05-fixe-processeur-inconnu"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m05-forme-inconnue"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m12-demarrage-sans-droits"] = "E2DB089BAC3776785C70E061658493A4509092F3E94F212E4CD34EE4B5C58676",
    };

    public static TheoryData<string> Scenarios => [.. FixableScenarios.All.Keys];

    [Fact]
    public void Every_scenario_has_its_plan_from_before_k7()
    {
        Assert.Equal(PlanBeforeK7.Keys.Order(StringComparer.Ordinal), FixableScenarios.All.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task Plan_proposes_exactly_the_same_changes_as_before_k7(string scenario)
    {
        var (module, context) = FixableScenarios.All[scenario]();
        var findings = await module.DetectAsync(context, CancellationToken.None);

        var dump = FixableScenarios.Dump(module.Plan(context, findings));

        Assert.True(
            PlanBeforeK7[scenario] == Hash(dump),
            $"Le plan du scénario {scenario} a changé :\n{dump}\nSi c'est voulu : relire ce plan ligne par ligne, puis recopier la nouvelle empreinte : {Hash(dump)}");
    }

    /// <summary>
    /// Un cas par écart du rapport K7 : la valeur de « corrigeable » lue sans droits, et ce que le Plan propose pour ce constat
    /// (« pré-cochée », « proposée » sans être cochée, ou « aucune »). Le plan lui-même est celui d'avant le lot (test ci-dessus).
    /// </summary>
    [Theory]
    // B1 : correction proposée sans être pré-cochée, car le constat n'est pas Critique.
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.defender-policy", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.smartscreen", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.wu-auto-update", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.uac-prompt", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.wu-target-version", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.wu-pause", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.core-services", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.ifeo-debugger", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.defender-realtime", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.firewall", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.wu-server", false, "proposée")]
    [InlineData("m01-ecarts-moyens-sans-droits", "M01.appinit", false, "proposée")]
    [InlineData("m01-debloque-sans-droits", "M01.uac-prompt", false, "proposée")]
    [InlineData("m01-debloque-sans-droits", "M01.wu-target-version", false, "proposée")]
    [InlineData("m01-debloque-sans-droits", "M01.core-services", false, "proposée")]
    // B1 : les constats Critiques restent « corrigeables », leur correction reste pré-cochée.
    [InlineData("m01-debloque-sans-droits", "M01.uac", true, "pré-cochée")]
    [InlineData("m01-debloque-sans-droits", "M01.defender-realtime", true, "pré-cochée")]
    [InlineData("m01-debloque-sans-droits", "M01.firewall", true, "pré-cochée")]
    [InlineData("m01-debloque-sans-droits", "M01.wu-server", true, "pré-cochée")]
    [InlineData("m01-debloque-sans-droits", "M01.wu-services", true, "pré-cochée")]
    [InlineData("m01-debloque-sans-droits", "M01.winlogon", true, "pré-cochée")]
    [InlineData("m01-debloque-sans-droits", "M01.appinit", true, "pré-cochée")]
    // B2 : contrôles sans étape Plan.
    [InlineData("m01-rien-a-ecrire-sans-droits", "M01.dep", false, "aucune")]
    [InlineData("m01-rien-a-ecrire-sans-droits", "M01.driver-signing", false, "aucune")]
    [InlineData("m01-rien-a-ecrire-sans-droits", "M01.pagefile", false, "aucune")]
    [InlineData("m01-rien-a-ecrire-sans-droits", "M01.hosts", false, "aucune")]
    [InlineData("m01-rien-a-ecrire-sans-droits", "M01.defender-exclusions", false, "aucune")]
    [InlineData("m01-rien-a-ecrire-sans-droits", "M01.wu-tasks", false, "aucune")]
    [InlineData("m01-rien-a-ecrire", "M01.boot-timer", false, "aucune")]
    // B3 : constat Critique, mais rien à écrire (pas de stratégie à supprimer, service absent).
    [InlineData("m01-rien-a-ecrire-sans-droits", "M01.defender-realtime", false, "aucune")]
    [InlineData("m01-rien-a-ecrire-sans-droits", "M01.firewall", false, "aucune")]
    [InlineData("m01-rien-a-ecrire-sans-droits", "M01.wu-services", false, "aucune")]
    [InlineData("m01-aucun-antivirus-sans-droits", "M01.defender-realtime", false, "aucune")]
    // B3 : la valeur DisableRealtimeMonitoring existe (mais ne vaut pas 1) : le Plan la supprime, pré-cochée.
    [InlineData("m01-temps-reel-coupe-valeur-0-sans-droits", "M01.defender-realtime", true, "pré-cochée")]
    [InlineData("m01-aucun-antivirus-valeur-0-sans-droits", "M01.defender-realtime", true, "pré-cochée")]
    // B4 : recherche web (stratégie de repli), niveau 0 sur Entreprise, mode 1 ou édition Famille pour l'optimisation de la distribution.
    [InlineData("m04-pro-neuf-mode1-sans-droits", "M04.web-search", false, "proposée")]
    [InlineData("m04-pro-neuf-mode1-sans-droits", "M04.delivery-optimization", false, "proposée")]
    [InlineData("m04-pro-neuf-mode1-sans-droits", "M04.diagnostic-data", true, "pré-cochée")]
    [InlineData("m04-pro-mode3-sans-droits", "M04.delivery-optimization", true, "pré-cochée")]
    [InlineData("m04-pro-mode100-sans-droits", "M04.delivery-optimization", true, "pré-cochée")]
    [InlineData("m04-famille-mode3-sans-droits", "M04.delivery-optimization", false, "aucune")]
    [InlineData("m04-famille-mode1-sans-droits", "M04.delivery-optimization", false, "aucune")]
    [InlineData("m04-famille-mode3-sans-droits", "M04.web-search", false, "proposée")]
    [InlineData("m04-entreprise-mode3-sans-droits", "M04.diagnostic-data", false, "proposée")]
    [InlineData("m04-entreprise-mode3-sans-droits", "M04.web-search", false, "proposée")]
    [InlineData("m04-entreprise-mode3-sans-droits", "M04.delivery-optimization", true, "pré-cochée")]
    // B5 : seul le passage à « Utilisation normale », depuis un mode non personnalisé, est pré-coché ; une stratégie bloque tout.
    [InlineData("m05-fixe-normal-sans-haute", "M05.power-plan", false, "aucune")]
    [InlineData("m05-fixe-normal-avec-haute", "M05.power-plan", false, "proposée")]
    [InlineData("m05-fixe-economie-sans-haute", "M05.power-plan", true, "pré-cochée")]
    [InlineData("m05-fixe-economie-avec-haute", "M05.power-plan", false, "proposée")]
    [InlineData("m05-fixe-perso-avec-haute", "M05.power-plan", false, "proposée")]
    [InlineData("m05-fixe-perso-sans-haute", "M05.power-plan", false, "proposée")]
    [InlineData("m05-fixe-economie-strategie", "M05.power-plan", false, "aucune")]
    [InlineData("m05-fixe-normal-avec-haute-strategie", "M05.power-plan", false, "aucune")]
    [InlineData("m05-fixe-liste-avec-haute", "M05.power-plan", false, "proposée")]
    [InlineData("m05-fixe-liste-sans-haute-economie", "M05.power-plan", true, "pré-cochée")]
    [InlineData("m05-fixe-veille-moderne-economie", "M05.power-plan", true, "pré-cochée")]
    [InlineData("m05-fixe-api-en-panne", "M05.power-plan", true, "pré-cochée")]
    [InlineData("m05-portable-haute", "M05.power-plan", true, "pré-cochée")]
    [InlineData("m05-portable-perso", "M05.power-plan", false, "proposée")]
    [InlineData("m05-portable-economie-strategie", "M05.power-plan", false, "aucune")]
    [InlineData("m05-x3d-haute", "M05.power-plan", true, "pré-cochée")]
    [InlineData("m05-hybride-economie", "M05.power-plan", true, "pré-cochée")]
    // B7 : entrée de démarrage au nom dangereux (caractère de contrôle, plus de 255 caractères) : le Plan l'écarte.
    [InlineData("m12-demarrage-sans-droits", "M12.hkcu-run-steam", true, "pré-cochée")]
    [InlineData("m12-demarrage-sans-droits", "M12.hkcu-run-oldtool", true, "pré-cochée")]
    [InlineData("m12-demarrage-sans-droits", "M12.hkcu-run-steam-2", false, "aucune")]
    [InlineData("m12-demarrage-sans-droits", "M12.hkcu-run-ssssssssssssssssssssssssssssssssssssssssssssssss", false, "aucune")]
    public async Task Fixable_without_admin_rights_says_whether_the_plan_preselects_a_fix(string scenario, string findingId, bool fixable, string plan)
    {
        var (module, context) = FixableScenarios.All[scenario]();
        var findings = await module.DetectAsync(context, CancellationToken.None);
        var changes = module.Plan(context, findings).Where(c => (c.FindingId ?? c.Id) == findingId).ToList();

        Assert.Equal(fixable, findings.Single(f => f.Id == findingId).Fixable);
        Assert.Equal(plan, changes.Count == 0 ? "aucune" : changes.Any(c => c.Recommended && !c.Advanced) ? "pré-cochée" : "proposée");
    }

    /// <summary>
    /// But du lot K7, sur chaque scénario : un écart (à améliorer, avertissement, problème) est « corrigeable » si et seulement si
    /// le Plan pré-coche une correction pour lui, comme l'accueil simple le lit une fois les droits obtenus.
    /// </summary>
    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task Fixable_matches_a_preselected_fix_for_every_deviation(string scenario)
    {
        var (module, context) = FixableScenarios.All[scenario]();
        var findings = await module.DetectAsync(context, CancellationToken.None);
        var plan = module.Plan(context, findings);

        var mismatches = findings
            .Where(f => f.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem)
            .Where(f => f.Fixable != plan.Any(c => (c.FindingId ?? c.Id) == f.Id && c.Recommended && !c.Advanced))
            .Select(f => $"{f.Id} (Fixable={f.Fixable})")
            .ToList();

        Assert.True(mismatches.Count == 0, $"Scénario {scenario} : « corrigeable » ne dit pas ce que le Plan pré-coche pour {string.Join(", ", mismatches)}");
    }

    /// <summary>
    /// Un module sans étape Plan ne corrige rien : il ne dit donc jamais « corrigeable ». Seule exception, la fréquence d'écran
    /// (M14), où l'indication sert à l'essai de fréquence de l'Atelier (<see cref="Maus.Core.Simple.SimpleVerdict"/> l'écarte).
    /// </summary>
    [Fact]
    public void A_module_without_a_plan_never_says_fixable()
    {
        var modules = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "..", "src", "Maus.Core", "Modules"));
        var withoutPlan = Maus.Core.Engine.AuditEngine.CreateWithBuiltInModules().Modules.Where(m => m is not Maus.Core.Fixes.IFixableModule).ToList();

        var claims = withoutPlan
            .Select(m => m.GetType().Namespace!.Split('.')[^1])
            .Where(folder => Directory.EnumerateFiles(Path.Combine(modules, folder), "*.cs", SearchOption.AllDirectories)
                .Any(file => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), @"\bFixable\s*=(?!=)")))
            .ToList();

        Assert.Contains(withoutPlan, m => m.Id == "M03");
        Assert.Equal(["M14Display"], claims);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string here = "") => here;

    private static string Hash(string dump) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dump)));
}
