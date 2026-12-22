using System.Globalization;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Localization;
using Maus.Core.Modules.M03Updates;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Tests.Modules.M03Updates;
using Microsoft.Win32;

namespace Maus.Core.Tests.Localization;

/// <summary>Ces tests changent la langue active (état global) : ils tournent seuls, après les autres.</summary>
[CollectionDefinition(nameof(LanguageSwitch), DisableParallelization = true)]
public sealed class LanguageSwitch;

[Collection(nameof(LanguageSwitch))]
public class LanguageSwitchTests
{
    /// <summary>La langue de Windows reste celle de Windows, même une fois que MAUS parle une autre langue.</summary>
    [Fact]
    public void The_language_of_windows_does_not_follow_the_one_of_maus()
    {
        var windows = Texts.FromWindows();
        var cultures = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture, CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture);
        try
        {
            foreach (var language in new[] { "de", "es" })
            {
                Texts.UseWithCulture(language);
                Assert.Equal(windows, Texts.FromWindows());
            }
        }
        finally
        {
            Texts.Use("fr");
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture, CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture) = cultures;
        }
    }

    /// <summary>Windows en anglais avec les dates et les nombres français : c'est la langue de ses menus qui compte.</summary>
    [Fact]
    public void The_display_language_counts_before_the_format_of_dates()
    {
        var (english, french) = (CultureInfo.GetCultureInfo("en-US"), CultureInfo.GetCultureInfo("fr-FR"));

        Assert.Same(english, Texts.DisplayCulture(english, french));
        Assert.Same(french, Texts.DisplayCulture(CultureInfo.InvariantCulture, french));
    }

    [Theory]
    [InlineData("en", "Widgets", "Disabled effects", "Task view button", "Interface and visual effects")]
    [InlineData("es", "Widgets", "Efectos desactivados", "Botón Vista de tareas", "Interfaz y efectos visuales")]
    [InlineData("de", "Widgets", "Deaktivierte Effekte", "Schaltfläche „Taskansicht“", "Oberfläche und visuelle Effekte")]
    [InlineData("pt-BR", "Widgets", "Efeitos desativados", "Botão Visão de Tarefas", "Interface e efeitos visuais")]
    public async Task Findings_code_and_catalogs_follow_the_active_language(string language, string widgets, string category, string catalogRule, string moduleTitle)
    {
        try
        {
            Texts.Use(language);
            var module = new VisualEffectsModule();
            var findings = await module.DetectAsync(TestContext.Create(), CancellationToken.None);

            Assert.Equal(widgets, findings.Single(f => f.Id == "M06.widgets").Title);
            Assert.Equal(category, findings.Single(f => f.Id == "M06.menu-animation").Category);
            Assert.Equal(catalogRule, findings.Single(f => f.Id == "M06.taskview").Title);
            Assert.Equal(moduleTitle, module.Title);
        }
        finally
        {
            Texts.Use("fr");
        }
    }

    /// <summary>La ligne de commande met l'effet d'une correction dans une phrase : elle se lit aussi en anglais.</summary>
    [Theory]
    [InlineData(ChangeEffect.Restart, "For some fixes, the change takes effect after restarting the PC.")]
    [InlineData(ChangeEffect.SignOut, "For some fixes, the change takes effect at the next sign-in.")]
    [InlineData(ChangeEffect.ExplorerRestart, "For some fixes, the change takes full effect after restarting Explorer.")]
    public void A_delayed_effect_reads_as_a_sentence_in_english(ChangeEffect effect, string expected)
    {
        const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        try
        {
            Texts.Use("en");
            var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", 1);
            var audit = TestContext.Create(registry, elevated: true, hardware: new HardwareProfile { FormFactor = FormFactor.Desktop });
            var change = new PlannedChange
            {
                Id = "M06.taskview",
                ModuleId = "M06",
                Title = "Titre",
                Description = "Explication",
                Effect = effect,
                Writes = [new SettingWrite(SettingKey.Registry("HKCU", Advanced, "ShowTaskViewButton"), SettingValue.Dword(0))],
            };
            var output = new StringWriter();

            Maus.Cli.FixCommands.Apply(TestFixContext.Create(audit, registry), [change], new ApplyOptions { CreateRestorePoint = false }, assumeYes: true, output);

            Assert.Contains(expected, output.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Texts.Use("fr");
        }
    }

    /// <summary>Un texte qui renvoie à un bouton pour défaire une correction donne son nom entier : « Annuler » seul renonce.</summary>
    [Fact]
    public void No_text_sends_to_a_button_named_only_annuler() =>
        Assert.DoesNotContain(TranslationCoverageTests.SourceTexts(), key => key.Length > "« Annuler »".Length && key.Replace('\u00A0', ' ').Contains("« Annuler »", StringComparison.Ordinal));

    /// <summary>
    /// 0.8.7.1 : « Annuler » seul est le bouton qui renonce (fenêtres de choix) : « Cancel », « Cancelar ». Défaire une correction s'écrit
    /// « Annuler cette correction » : « Undo », « Deshacer ».
    /// </summary>
    [Theory]
    [InlineData("en", "Cancel", "Undo this fix")]
    [InlineData("es", "Cancelar", "Deshacer esta corrección")]
    [InlineData("de", "Abbrechen", "Diese Korrektur rückgängig machen")]
    [InlineData("pt-BR", "Cancelar", "Desfazer esta correção")]
    public void Cancel_gives_up_and_undo_takes_back_a_fix(string language, string cancel, string undo)
    {
        try
        {
            Texts.Use(language);
            Assert.Equal(cancel, Texts.T("Annuler"));
            Assert.Equal(undo, Texts.T("Annuler cette correction"));
        }
        finally
        {
            Texts.Use("fr");
        }
    }

    /// <summary>Règles du pluriel d'Unicode CLDR : zéro au singulier en français et en portugais (« pt »), au pluriel en anglais et en allemand.</summary>
    [Fact]
    public void Zero_is_singular_in_french_and_brazilian_portuguese_only()
    {
        try
        {
            Texts.Use("fr");
            Assert.Equal("0 ligne", Texts.Plural(0, "{0} ligne", "{0} lignes"));
            Assert.Equal("2 lignes", Texts.Plural(2, "{0} ligne", "{0} lignes"));

            Texts.Use("en");
            Assert.Equal("0 lines", Texts.Plural(0, "{0} line", "{0} lines"));
            Assert.Equal("1 line", Texts.Plural(1, "{0} line", "{0} lines"));

            Texts.Use("de");
            Assert.Equal("0 Zeilen", Texts.Plural(0, "{0} Zeile", "{0} Zeilen"));
            Assert.Equal("1 Zeile", Texts.Plural(1, "{0} Zeile", "{0} Zeilen"));

            Texts.Use("pt-BR");
            Assert.Equal("0 linha", Texts.Plural(0, "{0} linha", "{0} linhas"));
            Assert.Equal("2 linhas", Texts.Plural(2, "{0} linha", "{0} linhas"));
        }
        finally
        {
            Texts.Use("fr");
        }
    }

    [Fact]
    public async Task French_stays_the_source_after_switching_back()
    {
        Texts.Use("en");
        Texts.Use("fr");

        var findings = await new VisualEffectsModule().DetectAsync(TestContext.Create(), CancellationToken.None);

        Assert.Equal("Widgets", findings.Single(f => f.Id == "M06.widgets").Title);
    }

    /// <summary>
    /// Une marque posée en français ne se compare pas à un texte anglais : le constat est de nouveau signalé, avec la raison,
    /// jusqu'à une nouvelle marque ; revenu au français, la marque vaut de nouveau, mot pour mot.
    /// </summary>
    [Fact]
    public void Acknowledgement_of_another_language_is_shown_again_with_the_reason_and_holds_again_in_its_language()
    {
        try
        {
            Texts.Use("fr");
            var finding = new Finding { Id = "M06.widgets", Title = "Widgets", Status = FindingStatus.Improvable, Explanation = "…", Current = "activés" };
            var preferences = UserPreferences.Default.Acknowledge(finding, DateTimeOffset.Now);

            Texts.Use("en");
            var english = finding with { Current = "on", Advice = "Turn them off in Settings." };
            Assert.Null(preferences.AcknowledgementFor(english));
            Assert.NotNull(preferences.OtherLanguageMarkFor(english));
            var shown = Assert.Single(Acknowledgements.Apply(new ModuleResult("M06", "M", [english], TimeSpan.Zero), preferences).Findings);
            Assert.Equal(FindingStatus.Improvable, shown.Status);
            Assert.Null(shown.AcknowledgedFrom);
            Assert.EndsWith("Turn them off in Settings.", shown.Advice, StringComparison.Ordinal);
            Assert.True(shown.Advice!.Length > english.Advice!.Length);

            var marked = preferences.Acknowledge(english, DateTimeOffset.Now);
            Assert.Equal("en", Assert.Single(marked.Acknowledged).Language);
            Assert.NotNull(marked.AcknowledgementFor(english));
            Assert.Null(marked.AcknowledgementFor(english with { Current = "off" }));

            Texts.Use("fr");
            Assert.NotNull(preferences.AcknowledgementFor(finding));
            Assert.Null(preferences.OtherLanguageMarkFor(finding));
        }
        finally
        {
            Texts.Use("fr");
        }
    }
    /// <summary>
    /// Familles M·A·U·S (décision du porteur du 25/11/2026, « garder M·A·U·S ») : à côté de sa lettre et sous le logo, chaque nom
    /// commence par M, A, U ou S dans toutes les langues ; « Updates » reste en anglais, comme sous le logo en français.
    /// </summary>
    [Theory]
    [InlineData("fr", "Maintenance · Audit · Updates · Sécurité")]
    [InlineData("en", "Maintenance · Audit · Updates · Security")]
    [InlineData("es", "Mantenimiento · Auditoría · Updates · Seguridad")]
    [InlineData("de", "Maintenance · Audit · Updates · Sicherheit")]
    [InlineData("pt-BR", "Manutenção · Auditoria · Updates · Segurança")]
    public void Family_names_start_with_their_letter_in_every_language(string language, string names)
    {
        try
        {
            Texts.Use(language);
            var families = HealthScore.Summaries([]);

            Assert.Equal(names, string.Join(" · ", families.Select(f => f.Name)));
            Assert.All(families, f => Assert.StartsWith(f.Letter, f.Name, StringComparison.Ordinal));
            Assert.Equal(names, Texts.T("Maintenance · Audit · Updates · Sécurité"));
        }
        finally
        {
            Texts.Use("fr");
        }
    }

    /// <summary>
    /// Nombres accordés selon la langue, même quand le code assemble un nombre et un mot déjà traduit : « noch 0 Tage » (zéro au
    /// pluriel en allemand), « 1 month » (« mois » ne change pas en français). Et plus de morceau resté en français (« mode : »).
    /// </summary>
    [Fact]
    public async Task Counts_follow_the_plural_rule_of_each_language()
    {
        var home24H2 = new WindowsInfo("Windows 11 Famille", "Core", "24H2", 26100, 6000);
        var lastDay = new DateTimeOffset(2026, 10, 13, 12, 0, 0, TimeSpan.FromHours(2));
        try
        {
            Texts.Use("de");
            Assert.EndsWith("noch 0 Tage", WindowsUpdateModuleTests.Get(await WindowsUpdateModuleTests.Detect(windows: home24H2, now: lastDay), "M03.windows-support").Current, StringComparison.Ordinal);
            Assert.EndsWith("noch 1 Tag", WindowsUpdateModuleTests.Get(await WindowsUpdateModuleTests.Detect(windows: home24H2, now: lastDay.AddDays(-1)), "M03.windows-support").Current, StringComparison.Ordinal);
            Assert.Equal("1 Monat", BiosModule.FormatAge(1));
            Assert.Equal("1 Jahr und 1 Monat", BiosModule.FormatAge(13));
            Assert.Equal("2 Jahre und 3 Monate", BiosModule.FormatAge(27));

            Texts.Use("en");
            Assert.EndsWith("in 1 day", WindowsUpdateModuleTests.Get(await WindowsUpdateModuleTests.Detect(windows: home24H2, now: lastDay.AddDays(-1)), "M03.windows-support").Current, StringComparison.Ordinal);
            Assert.Equal("1 month", BiosModule.FormatAge(1));
            Assert.Equal("1 year and 1 month", BiosModule.FormatAge(13));

            Texts.Use("pt-BR");
            Assert.EndsWith("daqui a 0 dia", WindowsUpdateModuleTests.Get(await WindowsUpdateModuleTests.Detect(windows: home24H2, now: lastDay), "M03.windows-support").Current, StringComparison.Ordinal);
        }
        finally
        {
            Texts.Use("fr");
        }
    }

    [Theory]
    [InlineData("en", "Defender is not the active antivirus (mode: Passive Mode)")]
    [InlineData("de", "Defender ist nicht das aktive Antivirenprogramm (Modus: Passive Mode)")]
    [InlineData("pt-BR", "O Defender não é o antivírus ativo (modo: Passive Mode)")]
    public async Task Defender_mode_is_written_in_the_active_language(string language, string expected)
    {
        var cim = WindowsUpdateModuleTests.HealthyCim().Answer(
            WindowsUpdateModule.DefenderQuery,
            CimScopes.Defender,
            new Dictionary<string, object?> { ["AMRunningMode"] = "Passive Mode", ["AntivirusEnabled"] = true, ["AntivirusSignatureAge"] = 30u });
        try
        {
            Texts.Use(language);
            Assert.Equal(expected, WindowsUpdateModuleTests.Get(await WindowsUpdateModuleTests.Detect(cim: cim), "M03.defender-signatures").Current);
        }
        finally
        {
            Texts.Use("fr");
        }
    }

    /// <summary>Rapport texte de la ligne de commande : l'espace avant « : » n'existe qu'en français.</summary>
    [Fact]
    public void Text_report_puts_a_space_before_colons_in_french_only()
    {
        Finding[] findings =
        [
            new() { Id = "M00.a", Title = "Réglage A", Status = FindingStatus.Problem, Explanation = "…", Current = "1", Expected = "2" },
            new() { Id = "M00.b", Title = "Réglage B", Status = FindingStatus.Ok, Explanation = "…", Current = "3" },
        ];
        try
        {
            foreach (var (language, both, single) in new[] { ("fr", "Réglage A : 1 (attendu : 2)", "Réglage B : 3"), ("de", "Réglage A: 1 (erwartet: 2)", "Réglage B: 3"), ("en", "Réglage A: 1 (expected: 2)", "Réglage B: 3") })
            {
                Texts.Use(language);
                var report = AuditReport.Create(TestContext.Create(), [new ModuleResult("M00", "Test", findings, TimeSpan.Zero)]);
                var text = new StringWriter();
                TextReport.Write(report, text, useColor: false, new PrivacyFilter(null, null, null));

                Assert.Contains(both, text.ToString(), StringComparison.Ordinal);
                Assert.Contains(single, text.ToString(), StringComparison.Ordinal);
            }
        }
        finally
        {
            Texts.Use("fr");
        }
    }
}
