using Maus.Core.Engine;
using Maus.Core.Fixes;
using Maus.Core.Follow;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Simple;
using Microsoft.Win32;

namespace Maus.Core.Tests.Fixes;

/// <summary>
/// Un réglage de goût (<see cref="Finding.IsChoice"/>) n'est pas un défaut : une information, sans point, hors des cartes de l'accueil,
/// dont la correction reste proposée et décochée. Les endroits qui lisent « information = rien à signaler » le distinguent.
/// </summary>
public sealed class ChoicesTests
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string Transparency = "M06.transparency";
    private const string Animation = "M06.menu-animation";
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Windows tel qu'il sort de l'installation, sans l'app Xbox : tout est affiché et animé, les captures sont permises.</summary>
    private static (AuditContext Context, FakeRegistry Registry, FakeSystemParameters Parameters) NewWindows(UserPreferences? preferences = null)
    {
        var registry = new FakeRegistry();
        var parameters = new FakeSystemParameters { MinimizeAnimation = true };
        foreach (var action in VisualEffectsModule.SpiSetters.Keys)
        {
            parameters.Values[action] = true;
        }

        var context = TestContext.Create(registry, parameters: parameters, packages: new FakePackages().Add("MicrosoftWindows.Client.WebExperience").Add("Microsoft.XboxGamingOverlay"));
        return (preferences is null ? context : context.WithPreferences(preferences), registry, parameters);
    }

    private static async Task<(IReadOnlyList<ModuleResult> Results, IReadOnlyList<PlannedChange> Plan)> AuditAsync(AuditContext context)
    {
        var engine = new AuditEngine([new VisualEffectsModule(), new GameBarModule()]);
        var results = await engine.RunAsync(context);
        return (results, FixEngine.Plan(engine, results, context));
    }

    private static Finding One(IEnumerable<ModuleResult> results, string id) => results.SelectMany(r => r.Findings).Single(f => f.Id == id);

    private static UserPreferences Marked(string id, string text, WantedState? state = null) =>
        UserPreferences.Default with { Acknowledged = [new Acknowledgement(id, text, Day, "fr", state)] };

    [Fact]
    public async Task A_new_windows_loses_no_point_for_a_matter_of_taste_and_nothing_is_ticked()
    {
        var (results, plan) = await AuditAsync(NewWindows().Context);
        var findings = results.SelectMany(r => r.Findings).ToList();

        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem);
        Assert.Equal(100, HealthScore.Compute(results));

        var choices = findings.Where(f => f.IsChoice).Select(f => f.Id).ToList();
        Assert.Equal(
            ["M06.client-animation", "M06.combobox-animation", "M06.cursor-shadow", "M06.icon-shadow", "M06.menu-animation", "M06.minimize-animation", "M06.peek", "M06.selection-fade",
             "M06.smooth-scrolling", "M06.taskbar-animations", "M06.taskview", "M06.tooltip-animation", Transparency, "M06.widgets", "M06.window-shadow", "M07.captures", "M07.controller-button"],
            choices.Order(StringComparer.Ordinal));

        // Tout reste proposé, rien n'est coché, et chaque ligne dit que c'est une affaire de goût.
        Assert.All(plan, c => Assert.False(c.Recommended, c.Id));
        Assert.All(choices, id => Assert.Contains("affaire de goût", plan.Single(c => c.Id == id).Description, StringComparison.Ordinal));
        Assert.All(findings.Where(f => f.IsChoice), f => Assert.StartsWith("C'est une affaire de goût, pas un défaut", f.Advice, StringComparison.Ordinal));
        Assert.DoesNotContain(plan, c => FixProfile.Recommended.Selects(c));
        Assert.DoesNotContain(plan, c => FixProfile.Gamer.Selects(c));
    }

    /// <summary>Sur l'accueil simple, un réglage de goût n'est ni dans une carte, ni dans un compte, avec ou sans corrections préparées.</summary>
    [Fact]
    public async Task On_the_simple_home_a_matter_of_taste_is_counted_nowhere()
    {
        var (results, plan) = await AuditAsync(NewWindows().Context);
        var fine = results.SelectMany(r => r.Findings).Count(f => f.Status == FindingStatus.Ok);

        foreach (var verdict in new[] { SimpleVerdict.From(results, plan), SimpleVerdict.From(results, null), SimpleVerdict.From(results, plan, fixesBlocked: true) })
        {
            Assert.Empty(verdict.Repair);
            Assert.Empty(verdict.Optimize);
            Assert.Empty(verdict.DoItYourself);
            Assert.Empty(verdict.OptimizeChanges);
            Assert.Equal(fine, verdict.FineCount);
            Assert.Equal("Votre PC va bien : rien à réparer.", verdict.Headline);
        }
    }

    /// <summary>La même transparence laissée au choix, corrigée à la demande : une écriture qui n'a pas tenu n'est pas dite confirmée.</summary>
    [Fact]
    public async Task A_write_that_does_not_hold_is_not_confirmed()
    {
        var (context, registry, _) = NewWindows();
        var (_, plan) = await AuditAsync(context);
        var change = plan.Single(c => c.Id == Transparency);
        var applied = new FixEngine(TestFixContext.Create(context, registry)).Apply([change], new ApplyOptions());
        Assert.Equal(ChangeStatus.Applied, applied.Changes.Single().Status);

        var held = FixVerification.CompareWithAudit([change], applied, (await AuditAsync(context)).Results, context.Windows).Single();
        Assert.Equal(EffectCheck.Confirmed, held.Check);

        registry.Set(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency", 1);
        var after = (await AuditAsync(context)).Results;
        Assert.Equal(FindingStatus.Info, One(after, Transparency).Status);
        var lost = FixVerification.CompareWithAudit([change], applied, after, context.Windows).Single();
        Assert.Equal(EffectCheck.NoEffect, lost.Check);
        Assert.DoesNotContain("confirmé", lost.Message, StringComparison.Ordinal);

        // Effet à la prochaine session : l'écart restant s'attend, il ne se confirme pas ; ni avec un effet que rien ne relit.
        Assert.Equal(EffectCheck.PendingRestart, FixVerification.CompareWithAudit([change with { Effect = ChangeEffect.SignOut }], applied, after, context.Windows).Single().Check);
        Assert.Equal(EffectCheck.NoEffect, FixVerification.CompareWithAudit([change with { UnreadableEffect = "à voir vous-même" }], applied, after, context.Windows).Single().Check);
    }

    /// <summary>
    /// Le mode de la fenêtre « Options de performances » est une simple information quand il n'a pas la valeur de MAUS : revenu en arrière
    /// après l'écriture, il n'est pas dit confirmé, comme « Windows a-t-il défait mes réglages ? » le dit.
    /// </summary>
    [Fact]
    public async Task The_mode_that_does_not_hold_is_not_confirmed()
    {
        const string effects = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects";
        var (context, registry, _) = NewWindows();
        var (_, plan) = await AuditAsync(context);
        List<PlannedChange> chosen = [plan.Single(c => c.Id == Animation), plan.Single(c => c.Id == "M06.visualfx-mode")];
        var applied = new FixEngine(TestFixContext.Create(context, registry, (FakeSystemParameters)context.SystemParameters)).Apply(chosen, new ApplyOptions());
        EffectCheck Mode(IReadOnlyList<ModuleResult> after) =>
            FixVerification.CompareWithAudit(chosen, applied, after, context.Windows).Single(v => v.Outcome.ChangeId == "M06.visualfx-mode").Check;

        Assert.Equal(EffectCheck.Confirmed, Mode((await AuditAsync(context)).Results));

        registry.Set(RegistryHive.CurrentUser, effects, "VisualFXSetting", 0);
        var after = (await AuditAsync(context)).Results;
        Assert.Equal(FindingStatus.Info, One(after, "M06.visualfx-mode").Status);
        Assert.Equal(EffectCheck.NoEffect, Mode(after));
    }

    /// <summary>
    /// Choisir ou quitter un profil de jeu change ce que MAUS dit, pas le PC : ni aggravation, ni progrès d'un audit à l'autre. Une valeur
    /// qui change vraiment se voit toujours.
    /// </summary>
    [Fact]
    public async Task A_profile_chosen_in_maus_is_not_a_change_of_the_pc()
    {
        var (context, registry, _) = NewWindows();
        async Task<AuditSnapshot> Kept(int? profile, int day) =>
            AuditSnapshot.From((await AuditAsync(context.WithPreferences(UserPreferences.Default with { GameBarProfile = profile }))).Results, "26200.1000", Day.AddDays(day));

        var deduced = await Kept(null, 0);
        var chosen = await Kept(1, 1);
        Assert.Equal((true, false), (deduced.Findings.Single(f => f.Id == "M07.captures").IsChoice, chosen.Findings.Single(f => f.Id == "M07.captures").IsChoice));
        Assert.Empty(AuditComparison.Compare(deduced, chosen));
        Assert.Empty(AuditComparison.Compare(chosen, deduced));

        registry.Set(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0)
            .Set(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);
        Assert.Equal([("M07.captures", AuditChangeKind.Better)], AuditComparison.Compare(chosen, await Kept(1, 2)).Select(c => (c.FindingId!, c.Kind)));
    }

    /// <summary>Le mode de gestion d'un fixe est laissé au choix pour une valeur et compté pour une autre : là, c'est le PC qui a changé.</summary>
    [Fact]
    public void A_power_plan_that_really_changed_is_still_compared()
    {
        static AuditSnapshot Audit(FindingStatus status, bool choice) =>
            new(Day, "26200.1000", 90, [new("M05.power-plan", "M05", "Mode", status, IsChoice: choice)], MausVersion: "1");
        var normal = Audit(FindingStatus.Info, choice: true);
        var saver = Audit(FindingStatus.Improvable, choice: false);

        Assert.Equal(AuditChangeKind.Worse, Assert.Single(AuditComparison.Compare(normal, saver)).Kind);
        Assert.Equal(AuditChangeKind.Better, Assert.Single(AuditComparison.Compare(saver, normal)).Kind);
    }

    /// <summary>Marques posées quand MAUS comptait ces réglages comme des optimisations, avec ou sans la situation notée à côté du texte.</summary>
    [Theory]
    [InlineData(Transparency, "activés", null)]
    [InlineData(Transparency, "1", null)]
    [InlineData(Transparency, "enabled", "Improvable|=1")]
    [InlineData(Animation, "activé", null)]
    [InlineData("M06.widgets", "actifs", null)]
    [InlineData("M07.captures", "activées", null)]
    public async Task An_earlier_mark_still_holds_and_its_fix_is_not_offered(string id, string text, string? state)
    {
        var (context, registry, _) = NewWindows(Marked(id, text, state is null ? null : new WantedState(state)));
        registry.Set(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency", 1);

        var (results, plan) = await AuditAsync(context);

        var finding = One(results, id);
        Assert.Equal((FindingStatus.Info, FindingStatus.Improvable), (finding.Status, finding.AcknowledgedFrom));
        Assert.StartsWith("Marqué « voulu »", finding.Advice, StringComparison.Ordinal);

        // Jamais signalé, marqué ou non : rien n'annonce qu'il le sera de nouveau.
        Assert.EndsWith("MAUS ne propose pas de le changer.", finding.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain(plan, c => c.Id == id || c.Follows.Contains(id));
        Assert.Contains(plan, c => c.IsChoice);

        // Sans la marque, la même correction est proposée.
        Assert.Contains((await AuditAsync(context.WithPreferences(UserPreferences.Default))).Plan, c => c.Id == id);
    }

    /// <summary>Une marque d'une autre langue qui ne se compare pas : un réglage au choix n'est pas signalé, MAUS ne demande pas de le marquer de nouveau.</summary>
    [Fact]
    public async Task A_mark_of_another_language_asks_for_nothing()
    {
        var preferences = UserPreferences.Default with { Acknowledged = [new Acknowledgement(Animation, "enabled", Day, "en")] };

        var finding = One((await AuditAsync(NewWindows(preferences).Context)).Results, Animation);

        Assert.True(finding.IsChoice);
        Assert.Null(finding.AcknowledgedFrom);
        Assert.Equal(Finding.TasteAdvice, finding.Advice);
    }

    /// <summary>L'audit gardé dit qu'un réglage de goût n'a pas la valeur de MAUS, et le garde une fois le fichier relu.</summary>
    [Fact]
    public async Task The_kept_audit_remembers_the_choice()
    {
        var (context, _, _) = NewWindows(Marked(Animation, "activé"));
        var results = (await AuditAsync(context)).Results;
        var folder = Directory.CreateTempSubdirectory("maus-choix-");
        try
        {
            var path = Path.Combine(folder.FullName, "audits.json");
            new AuditSnapshotStore(path).Add(AuditSnapshot.From(results, "26200.1000", Day));
            var kept = Assert.Single(new AuditSnapshotStore(path).Load()).Findings;

            var transparency = kept.Single(f => f.Id == Transparency);
            Assert.Equal((true, FindingStatus.Info, false), (transparency.IsChoice, transparency.Status, transparency.Acknowledged));

            // Marqué « voulu » ou non, l'état gardé est le même : retirer la marque ne passe pas pour un progrès du PC.
            var marked = kept.Single(f => f.Id == Animation);
            Assert.Equal((true, FindingStatus.Info, true), (marked.IsChoice, marked.Status, marked.Acknowledged));
            Assert.False(kept.Single(f => f.Id == "M06.keep.fonts").IsChoice);

            // Un résumé d'avant ce champ se relit, et le fichier ne porte le champ que là où il sert.
            var text = await File.ReadAllTextAsync(path);
            Assert.Equal(kept.Count(f => f.IsChoice), text.Split("\"IsChoice\"").Length - 1);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>« Windows a-t-il défait mes réglages ? » : une information n'est « en place » que si ce n'est pas un choix qui diffère.</summary>
    [Fact]
    public async Task A_choice_put_back_since_is_no_longer_in_place()
    {
        var (context, registry, _) = NewWindows();
        var (_, plan) = await AuditAsync(context);
        var applied = new FixEngine(TestFixContext.Create(context, registry)).Apply([plan.Single(c => c.Id == Transparency)], new ApplyOptions());
        FixHoldState StateOf(IReadOnlyList<ModuleResult> results, IReadOnlyList<PlannedChange>? known) =>
            Assert.Single(WindowsUndid.Compare([applied.Session!], AuditSnapshot.From(results, "26200.1000", DateTimeOffset.Now.AddHours(1)), known, null, null).Fixes).State;

        var (inPlace, afterPlan) = await AuditAsync(context);
        Assert.Equal(FixHoldState.InPlace, StateOf(inPlace, null));
        Assert.Equal(FixHoldState.InPlace, StateOf(inPlace, afterPlan));

        registry.Set(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency", 1);
        var (undone, newPlan) = await AuditAsync(context);
        Assert.Equal(FixHoldState.NotInPlace, StateOf(undone, null));
        Assert.Equal(FixHoldState.NotInPlace, StateOf(undone, newPlan));
    }

    /// <summary>Le mode de la fenêtre « Options de performances » suit le premier effet coché, sans être coché d'avance quand tout est au choix.</summary>
    [Fact]
    public async Task The_mode_follows_a_ticked_choice_and_is_not_ticked_alone()
    {
        var (_, plan) = await AuditAsync(NewWindows().Context);
        var mode = plan.Single(c => c.Id == "M06.visualfx-mode");
        Assert.False(mode.Recommended);
        Assert.DoesNotContain(Transparency, mode.Follows);

        var ticked = new HashSet<string>(StringComparer.Ordinal);
        void Click(string id, bool chosen)
        {
            Choose(plan.Single(c => c.Id == id), chosen);
            FollowingChanges.Sync(plan, plan.Single(c => c.Id == id), c => c, c => ticked.Contains(c.Id), Choose);
        }

        void Choose(PlannedChange change, bool chosen) => _ = chosen ? ticked.Add(change.Id) : ticked.Remove(change.Id);

        Click(Transparency, true);
        Assert.Equal([Transparency], ticked);
        Click(Animation, true);
        Assert.Contains(mode.Id, ticked);
        Click(Animation, false);
        Assert.Equal([Transparency], ticked);
    }

    /// <summary>Un des quatre effets conseillés, coupé, gêne vraiment : il reste une optimisation cochée d'avance, et le mode l'accompagne.</summary>
    [Fact]
    public async Task An_effect_worth_keeping_stays_an_optimisation()
    {
        var (context, _, parameters) = NewWindows();
        parameters.Values[SpiGet.FontSmoothing] = false;

        var (results, plan) = await AuditAsync(context);

        Assert.Equal(FindingStatus.Improvable, One(results, "M06.keep.fonts").Status);
        Assert.Equal(["M06.keep.fonts", "M06.visualfx-mode"], plan.Where(FixProfile.Recommended.Selects).Select(c => c.Id));
        Assert.Equal(["M06.keep.fonts", "M06.visualfx-mode"], SimpleVerdict.From(results, plan).OptimizeChanges.Select(c => c.Id));
    }

    /// <summary>Profil « sans Xbox » choisi par la personne puis contredit : le verdict et la case cochée restent.</summary>
    [Fact]
    public async Task Captures_are_judged_only_when_the_person_chose_the_profile_without_xbox()
    {
        var (results, plan) = await AuditAsync(NewWindows(UserPreferences.Default with { GameBarProfile = 1 }).Context);

        foreach (var id in new[] { "M07.captures", "M07.controller-button" })
        {
            Assert.Equal((FindingStatus.Improvable, false), (One(results, id).Status, One(results, id).IsChoice));
            var change = plan.Single(c => c.Id == id);
            Assert.True(change.Recommended);
            Assert.EndsWith("À choisir si vous n'utilisez ni l'app Xbox ni le Game Pass.", change.Description, StringComparison.Ordinal);
        }

        var proposed = (await AuditAsync(NewWindows().Context)).Plan.Single(c => c.Id == "M07.captures");
        Assert.Contains("Gardez les captures si vous enregistrez vos parties avec Win+G.", proposed.Description, StringComparison.Ordinal);
    }
}
