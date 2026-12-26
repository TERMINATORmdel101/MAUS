using Maus.Core.Modules.M02Repair;
using Maus.Core.Platform;
using Maus.Core.Simple;
using Maus.Core.Tests.Published;
using Microsoft.Win32;

namespace Maus.Core.Tests.Simple;

/// <summary>« C'est fait, vérifiez » : « C'est réglé » seulement sur un vrai « conforme », jamais sur un fait daté.</summary>
public class FindingRecheckTests
{
    private static Finding Of(string id, FindingStatus status, string? current = "valeur lue") =>
        new() { Id = id, Title = "Titre de " + id, Status = status, Current = current, Explanation = "Pourquoi" };

    private static ModuleResult Read(params Finding[] findings) => new("M06", "Module", findings, TimeSpan.Zero);

    private static readonly Finding Before = Of("M06.reglage", FindingStatus.Problem);

    [Theory]
    [InlineData(FindingStatus.Problem, true)]
    [InlineData(FindingStatus.Warning, true)]
    [InlineData(FindingStatus.Improvable, true)]
    [InlineData(FindingStatus.Ok, false)]
    [InlineData(FindingStatus.Unknown, false)]
    [InlineData(FindingStatus.Info, false)]
    public void Only_a_difference_that_the_person_may_have_fixed_gets_the_button(FindingStatus status, bool expected) =>
        Assert.Equal(expected, FindingRecheck.CanRecheck(Of("M06.reglage", status)));

    /// <summary>Un ancien plantage ne se règle pas : le relire redonne la même réponse, il n'a donc pas de bouton.</summary>
    [Fact]
    public void A_dated_fact_has_no_button()
    {
        Assert.NotEmpty(FindingRecheck.PastFactIds);
        Assert.All(FindingRecheck.PastFactIds, id => Assert.False(FindingRecheck.CanRecheck(Of(id, FindingStatus.Problem)), id));
    }

    /// <summary>Le bridage du processeur compte les alertes des 30 derniers jours : nettoyer la ventilation ne les efface pas.</summary>
    [Fact]
    public void The_throttling_count_over_thirty_days_is_a_dated_fact() =>
        Assert.False(FindingRecheck.CanRecheck(Of("M11.firmware-throttling", FindingStatus.Warning, "12 alerte(s) en 30 jours")));

    /// <summary>Un identifiant de la liste qui ne serait plus celui d'un module ne protégerait plus rien.</summary>
    [Fact]
    public void Every_dated_fact_is_an_identifier_that_modules_publish()
    {
        var published = PublishedList.Read("identifiants-publies.txt");
        Assert.All(FindingRecheck.PastFactIds, id => Assert.Contains(id, published));
    }

    [Fact]
    public void A_conforming_reading_settles_the_point()
    {
        var answer = FindingRecheck.Judge(Before, Read(Of("M06.autre", FindingStatus.Problem), Before with { Status = FindingStatus.Ok, Current = "valeur voulue" }));

        Assert.Equal(RecheckKind.Settled, answer.Kind);
        Assert.Equal("C'est réglé : « Titre de M06.reglage » est maintenant comme MAUS l'attend.", FindingRecheck.Sentence(answer, Before, restartPending: true));
    }

    [Fact]
    public void The_same_value_is_said_with_the_value_read()
    {
        var answer = FindingRecheck.Judge(Before, Read(Before));

        Assert.Equal(RecheckKind.Still, answer.Kind);
        Assert.False(answer.Changed);
        Assert.Equal("MAUS voit encore la même chose pour « Titre de M06.reglage » : valeur lue", FindingRecheck.Sentence(answer, Before, restartPending: false));
    }

    [Fact]
    public void Another_value_is_not_called_the_same()
    {
        var answer = FindingRecheck.Judge(Before, Read(Before with { Current = "autre valeur" }));

        Assert.Equal(RecheckKind.Still, answer.Kind);
        Assert.True(answer.Changed);
        var sentence = FindingRecheck.Sentence(answer, Before, restartPending: false);
        Assert.Contains("autre valeur", sentence, StringComparison.Ordinal);
        Assert.DoesNotContain("la même chose", sentence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_difference_without_a_value_says_only_that_it_is_still_there()
    {
        var answer = FindingRecheck.Judge(Before, Read(Before with { Current = null }));

        Assert.Equal("MAUS voit encore un écart pour « Titre de M06.reglage ».", FindingRecheck.Sentence(answer, Before, restartPending: false));
    }

    /// <summary>Un point marqué « voulu » garde son verdict d'origine : il n'est pas « conforme ».</summary>
    [Fact]
    public void A_wanted_mark_does_not_make_the_point_conforming()
    {
        var wanted = Before with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem };

        Assert.Equal(RecheckKind.Still, FindingRecheck.Judge(Before, Read(wanted)).Kind);
    }

    /// <summary>Un résultat indéterminé ne dit rien du point : « n'a pas pu être relu », jamais « réglé ».</summary>
    [Fact]
    public void An_undetermined_reading_never_settles_the_point()
    {
        var answer = FindingRecheck.Judge(Before, Read(Before with { Status = FindingStatus.Unknown, Current = null, Explanation = "Lecture impossible : raison lue" }));

        Assert.Equal(RecheckKind.NotRead, answer.Kind);
        Assert.StartsWith("« Titre de M06.reglage » n'a pas pu être relu. ", FindingRecheck.Sentence(answer, Before, restartPending: false), StringComparison.Ordinal);
    }

    /// <summary>Une partie a été lue : la réponse donne les valeurs et ce qui manque, sans dire « n'a pas pu être relu ».</summary>
    [Fact]
    public void A_point_read_in_part_says_its_values_and_what_is_missing()
    {
        var answer = FindingRecheck.Judge(Before, Read(Before with { Status = FindingStatus.Unknown, Current = "35 °C", Explanation = "Explication générale.", Reason = "Il manque une valeur." }));

        Assert.Equal(RecheckKind.NotRead, answer.Kind);
        Assert.Equal("« Titre de M06.reglage » : MAUS ne peut pas conclure. Constaté : 35 °C. Il manque une valeur.", FindingRecheck.Sentence(answer, Before, restartPending: false));
    }

    /// <summary>
    /// Un point qui n'est plus qu'une information (une sauvegarde est maintenant détectée) a été lu avec succès : MAUS dit la valeur lue,
    /// et ne dit pas « réglé ».
    /// </summary>
    [Fact]
    public void A_point_that_became_information_is_read_and_said_without_saying_settled()
    {
        var answer = FindingRecheck.Judge(Before, Read(Before with { Status = FindingStatus.Info, Current = "sauvegarde détectée" }));

        Assert.Equal(RecheckKind.NoLongerSeen, answer.Kind);
        Assert.Equal("MAUS ne voit plus d'écart pour « Titre de M06.reglage » (sauvegarde détectée). Il ne peut pas dire que tout est réglé.", FindingRecheck.Sentence(answer, Before, restartPending: true));

        var bare = FindingRecheck.Judge(Before, Read(Before with { Status = FindingStatus.Info, Current = null }));
        Assert.Equal("MAUS ne voit plus d'écart pour « Titre de M06.reglage ». Il ne peut pas dire que tout est réglé.", FindingRecheck.Sentence(bare, Before, restartPending: false));
    }

    [Fact]
    public void An_unknown_reading_gives_its_own_reason()
    {
        var answer = FindingRecheck.Judge(Before, Read(Finding.AdminRequired(Before.Id, Before.Title)));

        Assert.Equal(RecheckKind.NotRead, answer.Kind);
        Assert.Contains("Lecture impossible sans droits administrateur", FindingRecheck.Sentence(answer, Before, restartPending: false), StringComparison.Ordinal);

        // Relu avec les droits : la réponse ne demande pas de les donner.
        var withRights = FindingRecheck.Judge(Before, Read(Finding.AdminRequired(Before.Id, Before.Title).ReadWithRights()));
        Assert.Equal(
            "« Titre de M06.reglage » n'a pas pu être relu. Windows a refusé cette lecture, même avec les droits administrateur.",
            FindingRecheck.Sentence(withRights, Before, restartPending: false));
    }

    /// <summary>Le module a été lu sans erreur et le point n'y est plus : MAUS le dit tel quel, sans dire qu'il est réglé.</summary>
    [Fact]
    public void A_point_that_is_no_longer_reported_is_said_so_and_not_called_settled()
    {
        var answer = FindingRecheck.Judge(Before, Read(Of("M06.autre", FindingStatus.Ok)));

        Assert.Equal(RecheckKind.NoLongerSeen, answer.Kind);
        Assert.Null(answer.Now);
        Assert.Equal("MAUS ne voit plus « Titre de M06.reglage » dans la nouvelle lecture.", FindingRecheck.Sentence(answer, Before, restartPending: true));
    }

    /// <summary>Un appareil en erreur n'a de constat que tant qu'il est en panne : plus aucun appareil en erreur est un vrai « conforme ».</summary>
    [Fact]
    public void A_device_no_longer_failing_is_settled_only_when_no_device_fails()
    {
        var device = Of("M17.device.pci-1a2b", FindingStatus.Warning, "code 28 : pilote absent");
        var summaryOk = Of("M17.devices", FindingStatus.Ok, "aucun périphérique en erreur");
        var summaryOther = Of("M17.devices", FindingStatus.Info, "1 périphérique(s) en erreur");

        var settled = FindingRecheck.Judge(device, Read(summaryOk));
        Assert.Equal(RecheckKind.Settled, settled.Kind);
        Assert.StartsWith("C'est réglé", FindingRecheck.Sentence(settled, device, restartPending: false), StringComparison.Ordinal);

        // Un autre appareil reste en erreur : le résumé n'est pas « conforme », et celui-ci n'est simplement plus vu.
        Assert.Equal(RecheckKind.NoLongerSeen, FindingRecheck.Judge(device, Read(summaryOther)).Kind);

        // Le résumé n'est pas celui d'un autre point.
        Assert.Equal(RecheckKind.NoLongerSeen, FindingRecheck.Judge(Before, Read(summaryOk)).Kind);
    }

    [Fact]
    public void A_module_that_failed_or_was_not_read_never_settles_the_point()
    {
        Assert.Equal(RecheckKind.NotRead, FindingRecheck.Judge(Before, null).Kind);

        var failed = new ModuleResult("M06", "Module", [Before with { Status = FindingStatus.Ok }], TimeSpan.Zero, "Délai dépassé (30 s).");
        var answer = FindingRecheck.Judge(Before, failed);
        Assert.Equal(RecheckKind.NotRead, answer.Kind);
        Assert.Equal("Délai dépassé (30 s).", answer.Reason);
    }

    /// <summary>Un redémarrage en attente peut faire que l'écart reste : MAUS le dit, sans conclure, et seulement quand l'écart est là.</summary>
    [Fact]
    public void A_pending_restart_is_mentioned_only_when_the_difference_is_still_there()
    {
        var still = FindingRecheck.Judge(Before, Read(Before));
        var pending = FindingRecheck.Sentence(still, Before, restartPending: true);
        Assert.EndsWith(" : valeur lue. Windows attendait un redémarrage : le changement ne compte peut-être qu'après.", pending, StringComparison.Ordinal);

        // Une valeur qui finit déjà par un point, ou coupée par « … », n'en reçoit pas un second.
        foreach (var value in new[] { "35 °C.", "une longue liste…" })
        {
            var ended = Before with { Current = value };
            Assert.EndsWith(value + " Windows attendait un redémarrage : le changement ne compte peut-être qu'après.",
                FindingRecheck.Sentence(FindingRecheck.Judge(ended, Read(ended)), ended, restartPending: true), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("redémarrage", FindingRecheck.Sentence(still, Before, restartPending: false), StringComparison.Ordinal);

        var restart = Of("M02.pending-reboot", FindingStatus.Improvable);
        Assert.DoesNotContain("redémarrage : le changement", FindingRecheck.Sentence(FindingRecheck.Judge(restart, Read(restart)), restart, restartPending: true), StringComparison.Ordinal);

        var settled = FindingRecheck.Judge(Before, Read(Before with { Status = FindingStatus.Ok }));
        Assert.DoesNotContain("redémarrage", FindingRecheck.Sentence(settled, Before, restartPending: true), StringComparison.Ordinal);
    }

    /// <summary>Le redémarrage en attente est lu maintenant, dans le registre : le geste de la personne a pu le mettre en attente depuis le test.</summary>
    [Fact]
    public void A_restart_is_waiting_when_the_registry_says_so_now()
    {
        Assert.False(FindingRecheck.WindowsWaitsForRestart(new FakeRegistry()));
        Assert.True(FindingRecheck.WindowsWaitsForRestart(new FakeRegistry().Set(RegistryHive.LocalMachine, WindowsHealthModule.CbsRebootPendingKey, "Owners", 1)));
        Assert.True(FindingRecheck.WindowsWaitsForRestart(new FakeRegistry().Set(RegistryHive.LocalMachine, WindowsHealthModule.WindowsUpdateRebootKey, "Owners", 1)));

        // Windows Update à part : ses mises à jour demandent « Mettre à jour et redémarrer ». Un accès refusé ne dit rien.
        Assert.True(FindingRecheck.WindowsUpdateWaitsForRestart(new FakeRegistry().Set(RegistryHive.LocalMachine, WindowsHealthModule.WindowsUpdateRebootKey, "Owners", 1)));
        Assert.False(FindingRecheck.WindowsUpdateWaitsForRestart(new FakeRegistry().Set(RegistryHive.LocalMachine, WindowsHealthModule.CbsRebootPendingKey, "Owners", 1)));
        Assert.False(FindingRecheck.WindowsUpdateWaitsForRestart(new FakeRegistry()));
        Assert.False(FindingRecheck.WindowsUpdateWaitsForRestart(new FakeRegistry().Deny(RegistryHive.LocalMachine, WindowsHealthModule.WindowsUpdateRebootKey)));
    }

    /// <summary>Un autre module n'est relu que si son constat, en écart, prendrait la place de la ligne : le Module 3 peut chercher en ligne longtemps.</summary>
    [Theory]
    [InlineData(FindingStatus.Ok, false)]
    [InlineData(FindingStatus.Unknown, false)]
    [InlineData(FindingStatus.Info, false)]
    [InlineData(FindingStatus.Improvable, true)]
    [InlineData(FindingStatus.Problem, true)]
    public void Another_module_is_read_again_only_for_a_difference_on_the_same_subject(FindingStatus status, bool readToo)
    {
        static Finding One(string id, FindingStatus status) => new() { Id = id, Title = id, Status = status, Explanation = "x" };
        var pause = One("M01.wu-pause", FindingStatus.Warning);
        ModuleResult[] results = [new("M01", "M01", [pause], TimeSpan.Zero), new("M03", "M03", [One("M03.automatic-updates", status)], TimeSpan.Zero), new("M06", "M06", [One("M06.autre", FindingStatus.Problem)], TimeSpan.Zero)];

        Assert.Equal(readToo ? ["M03"] : [], FindingRecheck.AlsoToRead(pause, "M01", results));
    }
}
