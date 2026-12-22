using Maus.Core.Fixes;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Tests.Fixes;

public class FixVerificationTests
{
    private static readonly WindowsInfo Home = new("Windows 11 Famille", "Core", "25H2", 26200, 1000);
    private static readonly WindowsInfo Pro = new("Windows 11 Pro", "Professional", "25H2", 26200, 1000);

    private const string DataCollection = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";

    /// <param name="name">Pour un changement réellement écrit : une valeur que la liste blanche permet sur cette clé.</param>
    private static PlannedChange Change(string id, string path, ChangeEffect effect = ChangeEffect.Immediate, string name = "X") => new()
    {
        Id = id,
        ModuleId = "M04",
        Title = id,
        Description = "d",
        Effect = effect,
        Writes = [new SettingWrite(SettingKey.Registry("HKLM", path, name), SettingValue.Dword(0))],
    };

    private static Finding Found(string id, FindingStatus status) => new() { Id = id, Title = id, Status = status, Explanation = "e" };

    [Fact]
    public void Ignored_policy_on_home_is_reported_as_without_effect_on_this_edition()
    {
        PlannedChange[] changes =
        [
            Change("M04.policy", @"SOFTWARE\Policies\Microsoft\Windows\System"),
            Change("M04.ok", @"SOFTWARE\Microsoft\Other"),
            Change("M09.hags", @"SYSTEM\X", ChangeEffect.Restart),
        ];
        var applied = new ApplyResult(null, changes.Select(c => new ChangeOutcome(c.Id, c.Title, ChangeStatus.Applied, "ok", c.Effect)).ToList(), null);
        var after = new[]
        {
            new ModuleResult("M04", "t", [Found("M04.policy", FindingStatus.Improvable), Found("M04.ok", FindingStatus.Ok), Found("M09.hags", FindingStatus.Improvable)], TimeSpan.Zero),
        };

        var home = FixVerification.CompareWithAudit(changes, applied, after, Home);
        var pro = FixVerification.CompareWithAudit(changes, applied, after, Pro);

        Assert.Equal(EffectCheck.NoEffect, home[0].Check);

        // Les deux notes « sans effet » se reconnaissent, pour qu'un audit conforme fait plus tard puisse les démentir ; les autres non.
        Assert.True(FixVerification.IsNoEffectNote(home[0].Message));
        Assert.True(FixVerification.IsNoEffectNote(pro[0].Message));
        Assert.False(FixVerification.IsNoEffectNote(home[1].Message));
        Assert.False(FixVerification.IsNoEffectNote(home[2].Message));
        Assert.False(FixVerification.IsNoEffectNote(null));
        Assert.Contains("Windows Famille", home[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Famille", pro[0].Message, StringComparison.Ordinal);
        Assert.Equal(EffectCheck.Confirmed, home[1].Check);
        Assert.Equal(EffectCheck.PendingRestart, home[2].Check);
    }

    /// <summary>
    /// Deux programmes détournés, un seul corrigé : le constat commun reste rouge à cause de l'autre. La correction faite n'est
    /// pas dite « sans effet », et rien n'est noté dans le journal.
    /// </summary>
    [Fact]
    public void A_shared_finding_still_flagged_after_one_of_its_fixes_is_never_without_effect()
    {
        var change = Change("M01.ifeo-debugger.notepad.exe", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\notepad.exe") with { FindingId = "M01.ifeo-debugger" };
        var applied = new ApplyResult(null, [new ChangeOutcome(change.Id, change.Title, ChangeStatus.Applied, "ok", ChangeEffect.Immediate)], null);
        var after = new[] { new ModuleResult("M01", "t", [Found("M01.ifeo-debugger", FindingStatus.Problem)], TimeSpan.Zero) };

        var verified = FixVerification.CompareWithAudit([change], applied, after, Pro).Single();
        var alone = FixVerification.CompareWithAudit([change with { FindingId = null, Id = "M01.ifeo-debugger" }],
            new ApplyResult(null, [new ChangeOutcome("M01.ifeo-debugger", "t", ChangeStatus.Applied, "ok", ChangeEffect.Immediate)], null), after, Pro).Single();

        Assert.Equal(EffectCheck.NotChecked, verified.Check);
        Assert.Contains("regroupe plusieurs éléments", verified.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("n'en tient pas compte", verified.Message, StringComparison.Ordinal);
        Assert.Equal(EffectCheck.NoEffect, alone.Check);
    }

    [Fact]
    public void Policy_that_only_becomes_information_on_home_is_not_confirmed()
    {
        PlannedChange[] changes = [Change("M04.activity-history", @"SOFTWARE\Policies\Microsoft\Windows\System")];
        var applied = new ApplyResult(null, [new ChangeOutcome("M04.activity-history", "t", ChangeStatus.Applied, "ok", ChangeEffect.Immediate)], null);
        var after = new[] { new ModuleResult("M04", "t", [Found("M04.activity-history", FindingStatus.Info)], TimeSpan.Zero) };

        var home = FixVerification.CompareWithAudit(changes, applied, after, Home).Single();
        var pro = FixVerification.CompareWithAudit(changes, applied, after, Pro).Single();

        Assert.Equal(EffectCheck.NotChecked, home.Check);
        Assert.Contains("n'est pas garanti", home.Message, StringComparison.Ordinal);
        Assert.Equal(EffectCheck.Confirmed, pro.Check);
    }

    /// <summary>Effet qu'aucune lecture ne prouve : ni l'édition ni un constat vert ne le font dire « confirmé ». Les autres corrections ne changent pas.</summary>
    [Fact]
    public void An_effect_that_cannot_be_read_back_is_never_confirmed()
    {
        var plain = Change("M04.a", @"Software\Policies\Microsoft\Windows\Explorer", ChangeEffect.ExplorerRestart);
        var unreadable = plain with { UnreadableEffect = "à voir vous-même" };
        var applied = new ApplyResult(null, [new ChangeOutcome("M04.a", "t", ChangeStatus.Applied, "ok", ChangeEffect.ExplorerRestart)], null);
        VerifiedOutcome Verify(PlannedChange change, FindingStatus status, WindowsInfo windows) =>
            FixVerification.CompareWithAudit([change], applied, [new ModuleResult("M04", "t", [Found("M04.a", status)], TimeSpan.Zero)], windows).Single();

        foreach (var windows in new[] { Home, Pro })
        {
            foreach (var status in new[] { FindingStatus.Ok, FindingStatus.Info })
            {
                var verified = Verify(unreadable, status, windows);
                Assert.Equal((EffectCheck.NotChecked, "à voir vous-même"), (verified.Check, verified.Message));
            }

            Assert.Equal(EffectCheck.PendingRestart, Verify(unreadable, FindingStatus.Improvable, windows).Check);
        }

        Assert.Equal(EffectCheck.Confirmed, Verify(plain, FindingStatus.Info, Pro).Check);
    }

    /// <summary>Marqué « voulu » pendant les corrections, le constat devient une information : l'état d'avant la marque dit si la correction a tenu.</summary>
    [Theory]
    [InlineData(ChangeEffect.Immediate, EffectCheck.NoEffect)]
    [InlineData(ChangeEffect.Restart, EffectCheck.PendingRestart)]
    public void A_finding_marked_during_the_fixes_does_not_confirm_them(ChangeEffect effect, EffectCheck expected)
    {
        var change = Change("M04.a", @"SOFTWARE\Microsoft\Other", effect);
        var applied = new ApplyResult(null, [new ChangeOutcome("M04.a", "t", ChangeStatus.Applied, "ok", effect)], null);
        var marked = Found("M04.a", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Improvable };

        Assert.Equal(expected, FixVerification.CompareWithAudit([change], applied, [new ModuleResult("M04", "t", [marked], TimeSpan.Zero)], Pro).Single().Check);
    }

    [Fact]
    public void Failed_verification_audit_leaves_changes_not_checked_instead_of_without_effect()
    {
        var registry = new FakeRegistry();
        var audit = TestContext.Create(registry);
        var journal = new InMemoryJournalStore();
        var engine = new FixEngine(TestFixContext.Create(audit, registry, journal: journal));
        var change = Change("M04.a", DataCollection, name: "AllowTelemetry");
        var applied = engine.Apply([change], new ApplyOptions { CreateRestorePoint = false });

        // Le piège : comparer aux résultats d'AVANT les corrections (audit de vérification en échec) donnerait « sans effet ».
        var stale = new[] { new ModuleResult("M04", "t", [Found("M04.a", FindingStatus.Improvable)], TimeSpan.Zero) };
        Assert.Equal(EffectCheck.NoEffect, FixVerification.CompareWithAudit([change], applied, stale, Pro).Single().Check);

        var verified = FixVerification.AuditFailed(applied);
        engine.RecordVerification(applied.Session!.Id, verified);

        var outcome = Assert.Single(verified);
        Assert.Equal(EffectCheck.NotChecked, outcome.Check);
        Assert.Contains("l'audit de vérification a échoué", outcome.Message, StringComparison.Ordinal);
        Assert.Null(journal.Load(applied.Session.Id)!.Entries.Single().EffectNote);
    }

    /// <summary>Les textes déjà écrits dans des journaux, dans les cinq langues : les changer demande de garder ceux-ci reconnus.</summary>
    [Theory]
    [InlineData("Appliqué : effet après redémarrage du PC.", "Appliqué : effet à la prochaine ouverture de session.", "Appliqué : effet complet après redémarrage de l'Explorateur.")]
    [InlineData("Applied: takes effect after restarting the PC.", "Applied: takes effect at the next sign-in.", "Applied: takes full effect after restarting Explorer.")]
    [InlineData("Applied: effect after restarting the PC.", "Applied: effect at the next sign-in.", "Applied: full effect after restarting Explorer.")]
    [InlineData("Aplicado: efecto tras reiniciar el PC.", "Aplicado: efecto en el próximo inicio de sesión.", "Aplicado: efecto completo tras reiniciar el Explorador.")]
    [InlineData("Angewendet: wirksam nach Neustart des PCs.", "Angewendet: wirksam ab der nächsten Anmeldung.", "Angewendet: voll wirksam nach Neustart des Explorers.")]
    [InlineData("Aplicado: efeito após reiniciar o PC.", "Aplicado: efeito no próximo logon.", "Aplicado: efeito completo após reiniciar o Explorador.")]
    public void A_waiting_note_is_recognised_in_every_language(string restart, string signOut, string explorer)
    {
        var written = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var (before, after) = (written.AddHours(-1), written.AddHours(1));

        Assert.True(FixVerification.IsNoteOver(restart, written, after, after));
        Assert.False(FixVerification.IsNoteOver(restart, written, before, after));
        Assert.True(FixVerification.IsNoteOver(signOut, written, before, after));
        Assert.False(FixVerification.IsNoteOver(signOut, written, after, null));
        Assert.False(FixVerification.IsNoteOver(restart, written, after, null));
        Assert.False(FixVerification.IsNoteOver(signOut, written, before, before));
        Assert.False(FixVerification.IsNoteOver(restart, written, null, null));

        // Ouvrir une session lance l'Explorateur, avec ou sans vrai redémarrage du PC.
        Assert.True(FixVerification.IsNoteOver(explorer, written, after, after));
        Assert.True(FixVerification.IsNoteOver(explorer, written, before, after));
        Assert.False(FixVerification.IsNoteOver(explorer, written, after, before));
        Assert.False(FixVerification.IsNoteOver(explorer, written, after, null));
        Assert.False(FixVerification.IsNoteOver(restart + " ", written, after, after));
        Assert.False(FixVerification.IsNoteOver(null, written, after, after));
    }

    /// <summary>Windows démarre à 9 h 30, la correction est faite à 10 h, puis l'horloge avance de deux heures : le PC n'a pas redémarré.</summary>
    [Fact]
    public void A_clock_put_right_is_not_a_restart()
    {
        var written = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var (opened, shiftedBoot) = (written.AddMinutes(-29), written.AddMinutes(90));

        Assert.False(FixVerification.IsNoteOver("Appliqué : effet après redémarrage du PC.", written, shiftedBoot, opened));
        Assert.False(FixVerification.IsNoteOver("Appliqué : effet à la prochaine ouverture de session.", written, shiftedBoot, opened));
        Assert.True(FixVerification.IsNoteOver("Appliqué : effet après redémarrage du PC.", written, shiftedBoot, shiftedBoot.AddMinutes(1)));
    }

    [Theory]
    [InlineData(ChangeEffect.Restart)]
    [InlineData(ChangeEffect.SignOut)]
    [InlineData(ChangeEffect.ExplorerRestart)]
    public void The_waiting_note_written_today_is_the_one_recognised(ChangeEffect effect)
    {
        var change = Change("M04.a", @"SOFTWARE\Essai", effect);
        var applied = new ApplyResult(null, [new ChangeOutcome("M04.a", "a", ChangeStatus.Applied, "ok", effect)], null);
        var after = new[] { new ModuleResult("M04", "t", [Found("M04.a", FindingStatus.Improvable)], TimeSpan.Zero) };

        var outcome = FixVerification.CompareWithAudit([change], applied, after, Pro).Single();

        Assert.Equal(EffectCheck.PendingRestart, outcome.Check);
        Assert.True(FixVerification.IsNoteOver(outcome.Message, DateTimeOffset.Now.AddHours(-1), DateTimeOffset.Now, DateTimeOffset.Now));
    }

    [Fact]
    public void Failed_verification_keeps_the_message_of_changes_that_were_not_applied()
    {
        var failed = new ChangeOutcome("M04.b", "b", ChangeStatus.Failed, "valeur d'origine remise", ChangeEffect.Immediate);

        var verified = FixVerification.AuditFailed(new ApplyResult(null, [failed], null));

        Assert.Equal(EffectCheck.NotChecked, verified.Single().Check);
        Assert.Equal("valeur d'origine remise", verified.Single().Message);
    }

    [Fact]
    public void Single_change_can_be_reverted_and_verification_is_journaled()
    {
        var registry = new FakeRegistry();
        var audit = TestContext.Create(registry);
        var journal = new InMemoryJournalStore();
        var engine = new FixEngine(TestFixContext.Create(audit, registry, journal: journal));
        var a = Change("M04.a", DataCollection, name: "AllowTelemetry");
        var b = Change("M04.b", DataCollection, name: "LimitDumpCollection");
        var applied = engine.Apply([a, b], new ApplyOptions { CreateRestorePoint = false });

        engine.RecordVerification(applied.Session!.Id, [new VerifiedOutcome(applied.Changes[1], EffectCheck.NoEffect, "sans effet")]);
        var reverted = engine.Revert(applied.Session.Id, changeId: "M04.a");

        Assert.True(reverted.Completed);
        Assert.Null(registry.GetValue(RegistryHive.LocalMachine, DataCollection, "AllowTelemetry"));
        Assert.Equal(0, registry.GetDword(RegistryHive.LocalMachine, DataCollection, "LimitDumpCollection"));
        var session = journal.Load(applied.Session.Id)!;
        Assert.True(session.CanRevert);
        Assert.Null(session.RevertedAt);
        Assert.Equal("sans effet", session.Entries.Single(e => e.ChangeId == "M04.b").EffectNote);
        Assert.NotNull(engine.Revert(applied.Session.Id, changeId: "M04.a").Error);
    }
}
