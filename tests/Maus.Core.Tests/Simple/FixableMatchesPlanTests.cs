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
    /// Modules 6, 7, 9 et 13 : empreintes prises à l'ajout de ces scénarios, pour la 0.8.9 (et non sur le code d'avant le lot K7).
    /// Modules 6 et 7 : empreintes reprises quand les réglages de goût n'ont plus été cochés d'avance ; leurs écritures sont restées les mêmes.
    /// Module 5 : deux empreintes reprises quand le démarrage rapide n'a plus été coché d'avance ; les écritures sont restées les mêmes.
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
        ["m05-fixe-api-en-panne"] = "7D8C3A714C0F3A3185AF9C2BDD42024352A8E99BFBFFF08A6F3CA20F425D23D5",
        ["m05-portable-haute"] = "7D8C3A714C0F3A3185AF9C2BDD42024352A8E99BFBFFF08A6F3CA20F425D23D5",
        ["m05-portable-perso"] = "12CEA182FEF82EE92EFC9709860F6BDE8A145FCD29D0DB4F62517ABCA7E5799B",
        ["m05-portable-economie-strategie"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m05-x3d-haute"] = "67F6E0BB03D969AF249F511917C19F9E2FE8A9F6B56AEBDA831CA3EFB45091C1",
        ["m05-hybride-economie"] = "67F6E0BB03D969AF249F511917C19F9E2FE8A9F6B56AEBDA831CA3EFB45091C1",
        ["m05-fixe-processeur-inconnu"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m05-forme-inconnue"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m06-regle"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m06-tout-affiche"] = "FC9F46820C8E78D61EDB7CABD0CB4336D0EC44619629D0884D7DE548568009C3",
        ["m06-tout-affiche-sans-droits"] = "FC9F46820C8E78D61EDB7CABD0CB4336D0EC44619629D0884D7DE548568009C3",
        ["m06-neuf-sans-droits"] = "EAAA91A717A60DE183D34CE70324796813721243EF4A046DD7A7AA2F13D876E5",
        ["m06-famille-sans-droits"] = "4D2C47D33994FC8FB601C672169D6F596117EF89E8295EF844D4767DE3AE68FA",
        ["m06-effets-conserves-coupes-sans-droits"] = "D30D103136061C37FCA3AD47B163269F54EEED00CCFCA98824DA6A9575AA0305",
        ["m07-sans-xbox-regle"] = "649490F2317271F4C235423D85E924DCD9B4CBFDDCEB5BA375F44BA0EC402D89",
        ["m07-sans-xbox-ecarts"] = "9AD16CBED0CFC39AB2AD24198B821B29CE9F593A11900938EC2778C5109946F3",
        ["m07-sans-xbox-ecarts-sans-droits"] = "9AD16CBED0CFC39AB2AD24198B821B29CE9F593A11900938EC2778C5109946F3",
        ["m07-xbox-regle"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m07-xbox-ecarts"] = "4CAF3FBEA3B43EFFF4073F1781D196E58A6C0635E373706EE47FA3762A775ACA",
        ["m07-xbox-ecarts-sans-droits"] = "4CAF3FBEA3B43EFFF4073F1781D196E58A6C0635E373706EE47FA3762A775ACA",
        ["m07-x3d-regle"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m07-x3d-ecarts"] = "4CAF3FBEA3B43EFFF4073F1781D196E58A6C0635E373706EE47FA3762A775ACA",
        ["m07-x3d-ecarts-sans-droits"] = "4CAF3FBEA3B43EFFF4073F1781D196E58A6C0635E373706EE47FA3762A775ACA",
        ["m09-hags-active"] = "7656D0CB46109D50EFB3F2239782395F470BBAD68B9AD070667C39F3AD7438C4",
        ["m09-hags-coupee"] = "29486FFFCC57C709E37F67C5FC1407B2A0F2A26EFA9F9D2C7C3B916C587A96E9",
        ["m09-hags-coupee-sans-droits"] = "29486FFFCC57C709E37F67C5FC1407B2A0F2A26EFA9F9D2C7C3B916C587A96E9",
        ["m09-hags-coupee-famille"] = "80E200B2C4C85C7ED99C71993B541227FBD36AB0F6BCC1A43E1050A76DAB11A6",
        ["m09-hags-coupee-famille-sans-droits"] = "80E200B2C4C85C7ED99C71993B541227FBD36AB0F6BCC1A43E1050A76DAB11A6",
        ["m13-propre"] = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
        ["m13-protections-coupees"] = "6459614750D1D8848141AE5148400CBCC5AA39C74BFB6A8068488C7D356DD301",
        ["m13-protections-coupees-sans-droits"] = "6459614750D1D8848141AE5148400CBCC5AA39C74BFB6A8068488C7D356DD301",
        ["m13-liste-des-pilotes-coupee-sans-droits"] = "D041AA0860547257A576440F08F945CEF6AADED57AE2BEACC4C828FB4B87B29E",
        // L'identifiant d'une tâche rangée dans un dossier porte l'empreinte de ce dossier et de son nom ; le reste du plan est celui d'avant.
        ["m12-demarrage-sans-droits"] = "B31B2AC3B611EC5D90C9DE14AF45BEB89C635116B85C5633E0DE4F0C1E94A92E",
    };

    public static TheoryData<string> Scenarios => [.. FixableScenarios.All.Keys];

    [Fact]
    public void Every_scenario_has_its_plan_from_before_k7()
    {
        Assert.Equal(PlanBeforeK7.Keys.Order(StringComparer.Ordinal), FixableScenarios.All.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>Un module qui corrige sans scénario pourrait annoncer une correction que « Réparer » ne ferait pas.</summary>
    [Fact]
    public void Every_module_that_fixes_has_at_least_one_scenario()
    {
        var covered = FixableScenarios.All.Values.Select(create => create().Module.Id).ToHashSet(StringComparer.Ordinal);
        var missing = Maus.Core.Engine.AuditEngine.CreateWithBuiltInModules().Modules
            .OfType<Maus.Core.Fixes.IFixableModule>().Select(m => m.Id).Where(id => !covered.Contains(id)).ToList();

        Assert.True(
            missing.Count == 0,
            $"Modules corrigeables sans PC simulé : {string.Join(", ", missing)}. Ajouter dans tests/Maus.Core.Tests/Simple/FixableScenarios.cs (All) au moins un PC sain, un PC avec tous les écarts "
            + "et le même sans droits administrateur, puis l'empreinte de leur plan dans PlanBeforeK7.");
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
    // « Utilisation normale » sur un fixe est laissé au choix : « corrigeable » dit alors que « Haute performance » est proposé.
    [InlineData("m05-fixe-normal-sans-haute", "M05.power-plan", false, "aucune")]
    [InlineData("m05-fixe-normal-avec-haute", "M05.power-plan", true, "proposée")]
    [InlineData("m05-fixe-economie-sans-haute", "M05.power-plan", true, "pré-cochée")]
    [InlineData("m05-fixe-economie-avec-haute", "M05.power-plan", false, "proposée")]
    [InlineData("m05-fixe-perso-avec-haute", "M05.power-plan", false, "proposée")]
    [InlineData("m05-fixe-perso-sans-haute", "M05.power-plan", false, "proposée")]
    [InlineData("m05-fixe-economie-strategie", "M05.power-plan", false, "aucune")]
    [InlineData("m05-fixe-normal-avec-haute-strategie", "M05.power-plan", false, "aucune")]
    [InlineData("m05-fixe-liste-avec-haute", "M05.power-plan", true, "proposée")]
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

    /// <summary>Un réglage laissé au choix dit « corrigeable » si et seulement si le Plan propose sa correction, qui n'est jamais pré-cochée.</summary>
    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task A_choice_is_offered_but_never_preselected(string scenario)
    {
        var (module, context) = FixableScenarios.All[scenario]();
        var findings = await module.DetectAsync(context, CancellationToken.None);
        var plan = module.Plan(context, findings);

        foreach (var choice in findings.Where(f => f.IsChoice))
        {
            Assert.Equal((FindingStatus.Info, Severity.Info), (choice.Status, choice.Severity));
            var changes = plan.Where(c => (c.FindingId ?? c.Id) == choice.Id).ToList();
            Assert.True(choice.Fixable == (changes.Count > 0), choice.Id);
            Assert.All(changes, c => Assert.True(c is { IsChoice: true, Recommended: false }, c.Id));
        }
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
