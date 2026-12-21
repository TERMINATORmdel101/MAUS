using Maus.Core.Platform;

namespace Maus.Core.Tests.Platform;

public class ProcessHardeningTests
{
    private const int AccessDenied = 5;

    private static readonly ProcessHardening.Protection[] Engine = ProcessHardening.EngineProtections;

    [Fact]
    public void Protections_are_applied_on_windows_and_never_throw_elsewhere()
    {
        // Seule la protection de la fenêtre est essayée ici : celles du moteur changeraient le processus des tests.
        // Celle-ci est irréversible aussi : ce processus de tests ne peut plus charger d'image depuis le réseau jusqu'à sa fin.
        var report = ProcessHardening.HardenInterface();

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(["images"], report.Applied);
            Assert.Empty(report.Refused);
            Assert.False(report.RequiredMissing);
            Assert.Equal("images", report.Describe());
        }
        else
        {
            Assert.Empty(report.Applied);
            Assert.Empty(report.Refused);
        }
    }

    [Fact]
    public void Windows_itself_says_the_protection_is_in_place_after_it_was_asked()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        _ = ProcessHardening.HardenInterface();

        // Relu à Windows, et non au compte rendu de MAUS.
        const uint asked = ProcessHardening.NoRemoteImages | ProcessHardening.NoLowMandatoryLabelImages;
        Assert.Equal(asked, ProcessHardening.Read(ProcessHardening.ImageLoadPolicy) & asked);
    }

    [Fact]
    public void The_engine_asks_for_three_protections_and_two_of_them_are_required()
    {
        Assert.Equal(["images", "extension-points", "redirection-guard"], Engine.Select(p => p.Name));
        Assert.Equal(["images", "redirection-guard"], Engine.Where(p => p.Required).Select(p => p.Name));
        Assert.All(ProcessHardening.ElevatedWindowProtections, p => Assert.True(p.Required));
        Assert.All(ProcessHardening.InterfaceProtections, p => Assert.False(p.Required));
    }

    [Fact]
    public void When_windows_accepts_everything_nothing_is_reported_refused()
    {
        var report = ProcessHardening.Apply(Engine, (_, _) => 0, _ => null);

        Assert.Equal(["images", "extension-points", "redirection-guard"], report.Applied);
        Assert.Empty(report.Refused);
        Assert.False(report.RequiredMissing);
        Assert.Equal("images, extension-points, redirection-guard", report.Describe());
    }

    [Fact]
    public void A_required_protection_windows_refuses_is_named_with_its_error_code()
    {
        var report = ProcessHardening.Apply(
            Engine,
            (policy, _) => policy == ProcessHardening.RedirectionTrustPolicy ? AccessDenied : 0,
            _ => 0);

        Assert.Equal(["images", "extension-points"], report.Applied);
        Assert.Equal([new RefusedProtection("redirection-guard", AccessDenied, Required: true)], report.Refused);
        Assert.True(report.RequiredMissing);
        Assert.Equal("images, extension-points ; refusées : redirection-guard (indispensable, erreur 5)", report.Describe());
    }

    [Fact]
    public void A_refused_optional_protection_is_reported_but_no_required_one_is_missing()
    {
        var report = ProcessHardening.Apply(
            Engine,
            (policy, _) => policy == ProcessHardening.ExtensionPointDisablePolicy ? 87 : 0,
            _ => 0);

        Assert.Equal([new RefusedProtection("extension-points", 87, Required: false)], report.Refused);
        Assert.False(report.RequiredMissing);
        Assert.Equal("images, redirection-guard ; refusées : extension-points (erreur 87)", report.Describe());
    }

    [Fact]
    public void A_protection_already_in_place_counts_even_when_windows_refuses_to_set_it_again()
    {
        // Windows refuse tout, mais les bits demandés sont déjà actifs dans le processus (avec d'autres).
        var report = ProcessHardening.Apply(Engine, (_, _) => AccessDenied, _ => 0xFF);

        Assert.Equal(["images", "extension-points", "redirection-guard"], report.Applied);
        Assert.Empty(report.Refused);
    }

    [Fact]
    public void A_protection_only_partly_in_place_is_refused()
    {
        // « images » demande trois bits au moteur : deux seulement sont actifs.
        var report = ProcessHardening.Apply(
            Engine,
            (_, _) => AccessDenied,
            policy => policy == ProcessHardening.ImageLoadPolicy
                ? ProcessHardening.NoRemoteImages | ProcessHardening.NoLowMandatoryLabelImages
                : 0xFF);

        Assert.Equal(["extension-points", "redirection-guard"], report.Applied);
        Assert.Equal([new RefusedProtection("images", AccessDenied, Required: true)], report.Refused);
        Assert.True(report.RequiredMissing);
    }

    [Fact]
    public void A_windows_without_the_function_refuses_everything_and_says_so()
    {
        var report = ProcessHardening.Apply(ProcessHardening.InterfaceProtections, (_, _) => ProcessHardening.FunctionMissing, _ => null);

        Assert.Empty(report.Applied);
        Assert.Equal("aucune ; refusées : images (fonction absente)", report.Describe());
        Assert.False(report.RequiredMissing);
    }

    /// <summary>
    /// La règle « sans protection indispensable, pas de travail avec les droits administrateur » ne peut jamais fermer un MAUS
    /// sans droits : il n'a aucune protection indispensable. Une fenêtre lancée en administrateur n'a que des indispensables.
    /// </summary>
    [Fact]
    public void Only_a_process_with_administrator_rights_has_required_protections()
    {
        Assert.DoesNotContain(ProcessHardening.InterfaceProtections, protection => protection.Required);
        Assert.All(ProcessHardening.ElevatedWindowProtections, protection => Assert.True(protection.Required));
        Assert.Contains(ProcessHardening.EngineProtections, protection => protection.Required);
    }

    [Fact]
    public void A_report_without_a_required_refusal_never_stops_maus()
    {
        var onlyOptional = ProcessHardening.Apply(ProcessHardening.InterfaceProtections, (_, _) => 5, _ => 0u);

        Assert.NotEmpty(onlyOptional.Refused);
        Assert.False(onlyOptional.RequiredMissing);
    }
}
