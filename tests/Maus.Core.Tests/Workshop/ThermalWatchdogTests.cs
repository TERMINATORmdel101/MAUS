using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Pendant un test de plusieurs heures, l'arrêt automatique en cas de surchauffe ne doit jamais disparaître sans prévenir :
/// mesures en échec ou bloquées, température du processeur qui n'est plus lue (pilote PawnIO occupé), alarme figée.
/// </summary>
public class ThermalWatchdogTests
{
    private static string? HeldAtLimit(ThermalTarget target, Func<int, double> temperature, int seconds)
    {
        var now = TimeSpan.Zero;
        var watchdog = new ThermalWatchdog(() => now);
        watchdog.Begin(target, CpuTemperatureWatch.CappedAtLimit);
        for (var second = 0; second <= seconds; second += 5)
        {
            now = TimeSpan.FromSeconds(second);
            watchdog.Record(Sample(cpuC: temperature(second), tjMax: 100, gpuC: 60, gpuSlowdown: 90), null, pawnIoInstalled: true);
        }

        return watchdog.AbortReason();
    }

    [Fact]
    public void A_processor_held_at_its_limit_stops_the_test_after_the_chosen_time()
    {
        Assert.Null(HeldAtLimit(ThermalTarget.Cpu, _ => 100, 595));
        Assert.Contains("reste à sa limite", HeldAtLimit(ThermalTarget.Cpu, _ => 100, 600), StringComparison.Ordinal);
        Assert.NotNull(HeldAtLimit(ThermalTarget.Cpu, second => second % 10 == 0 ? 100 : 97, 600));
    }

    [Fact]
    public void Time_at_the_limit_restarts_when_the_processor_cools_down()
    {
        Assert.Null(HeldAtLimit(ThermalTarget.Cpu, second => second == 300 ? 96 : 100, 600));
        Assert.Null(HeldAtLimit(ThermalTarget.Cpu, _ => 96, 3600));
    }

    [Fact]
    public void A_graphics_card_test_is_not_stopped_by_the_processor_at_its_limit() =>
        Assert.Null(HeldAtLimit(ThermalTarget.Gpu, _ => 100, 3600));

    /// <summary>
    /// Ryzen (Z5-04) : la limite vient du catalogue et le processeur ralentit pour ne pas la dépasser, sans jamais
    /// la dépasser de 5 °C ; avant la 0.8.8, un ventilateur en panne laissait donc tourner un test de plusieurs heures à 95 °C.
    /// </summary>
    private static string? CatalogLimitHeld(bool heldAtLimit, Func<int, double> temperature, int seconds, bool byDesign = false)
    {
        var now = TimeSpan.Zero;
        var watchdog = new ThermalWatchdog(() => now);
        var first = Sample(cpuC: temperature(0));
        watchdog.Begin(ThermalTarget.Cpu, ThermalWatchdog.Assess(first, Limit, pawnIoInstalled: true, cpuHeldAtLimit: heldAtLimit, cpuHeldByDesign: byDesign));
        for (var second = 0; second <= seconds; second += 5)
        {
            now = TimeSpan.FromSeconds(second);
            watchdog.Record(Sample(cpuC: temperature(second)), Limit, pawnIoInstalled: true, cpuHeldAtLimit: heldAtLimit, cpuHeldByDesign: byDesign);
        }

        return watchdog.AbortReason();
    }

    [Fact]
    public void A_processor_that_holds_its_catalog_limit_stops_the_test_after_the_chosen_time()
    {
        Assert.Null(CatalogLimitHeld(heldAtLimit: true, _ => Limit, 595));
        var reason = CatalogLimitHeld(heldAtLimit: true, second => second % 10 == 0 ? Limit : Limit - 2, 600);
        Assert.NotNull(reason);
        Assert.Contains("reste à sa limite", reason, StringComparison.Ordinal);

        // Sans source qui le dise (X3D, Ryzen 9000), MAUS n'affirme pas qu'AMD a conçu le modèle pour rester à sa limite.
        Assert.DoesNotContain("AMD", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("conçu", reason, StringComparison.Ordinal);

        // Refroidi entre-temps (plus de 3 °C sous la limite) : la durée repart de zéro.
        Assert.Null(CatalogLimitHeld(heldAtLimit: true, second => second == 300 ? Limit - 10 : Limit, 600));
    }

    /// <summary>
    /// Modèles qu'AMD dit conçus pour monter jusqu'à leur limite en forte charge. L'arrêt après 10 minutes est gardé
    /// (décision du porteur du 25/11/2026), et le message dit que ce n'est pas forcément le signe d'une panne.
    /// </summary>
    [Fact]
    public void A_processor_designed_to_hold_its_limit_still_stops_but_says_it_is_not_a_fault()
    {
        Assert.Null(CatalogLimitHeld(heldAtLimit: true, _ => Limit, 595, byDesign: true));
        var reason = CatalogLimitHeld(heldAtLimit: true, _ => Limit, 600, byDesign: true);
        Assert.NotNull(reason);
        Assert.Contains("D'après AMD", reason, StringComparison.Ordinal);
        Assert.Contains("pas forcément le signe d'une panne", reason, StringComparison.Ordinal);

        // L'information seule ne vaut rien sans la limite du catalogue : sans elle, rien n'est inventé.
        Assert.Equal(CpuTemperatureWatch.Watched, ThermalWatchdog.Assess(Sample(cpuC: 60), Limit, pawnIoInstalled: true, cpuHeldByDesign: true));
        Assert.Equal(CpuTemperatureWatch.HeldByDesign, ThermalWatchdog.Assess(Sample(cpuC: 60), Limit, pawnIoInstalled: true, cpuHeldAtLimit: true, cpuHeldByDesign: true));

        var caveat = ThermalWatchdog.Caveat(CpuTemperatureWatch.HeldByDesign);
        Assert.Contains("il peut donc l'atteindre même avec un bon refroidissement", caveat, StringComparison.Ordinal);
        Assert.NotNull(caveat);
        Assert.Contains("même sur un PC bien refroidi", caveat, StringComparison.Ordinal);
        Assert.Contains("10 minutes", caveat, StringComparison.Ordinal);
    }

    /// <summary>Limite et règle lues au catalogue, comme dans l'application : un processeur mal refroidi finit par arrêter le test.</summary>
    [Theory]
    [InlineData("AMD Ryzen 9 5950X 16-Core Processor", 90)]
    [InlineData("AMD Ryzen 5 5600X 6-Core Processor", 95)]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", 90)]
    [InlineData("AMD Ryzen 9 5900X 12-Core Processor", 90)]
    [InlineData("AMD Ryzen 5 3600 6-Core Processor", 95)]
    [InlineData("AMD Ryzen 7 2700X Eight-Core Processor", 85)]
    public void A_Ryzen_held_at_its_catalog_limit_stops_the_test(string cpu, int degrees)
    {
        var limit = SafetyLimits.Load().ForCpu(cpu);
        Assert.NotNull(limit);
        var now = TimeSpan.Zero;
        var watchdog = new ThermalWatchdog(() => now);
        var watch = ThermalWatchdog.Assess(Sample(cpuC: 60), limit.MaxC, pawnIoInstalled: true, cpuHeldAtLimit: limit.HeldAtLimit, cpuHeldByDesign: limit.HeldByDesign);
        watchdog.Begin(ThermalTarget.Cpu, watch);
        for (var second = 0; second <= 600; second += 5)
        {
            now = TimeSpan.FromSeconds(second);
            watchdog.Record(Sample(cpuC: degrees), limit.MaxC, pawnIoInstalled: true, cpuHeldAtLimit: limit.HeldAtLimit, cpuHeldByDesign: limit.HeldByDesign);
            Assert.Equal(second == 600, watchdog.AbortReason() is not null);
        }

        Assert.NotNull(ThermalWatchdog.Caveat(watch));
    }

    [Fact]
    public void A_catalog_limit_without_that_behaviour_keeps_the_danger_rule_only()
    {
        // Limite dont la source ne décrit pas ce maintien : seul le dépassement arrête.
        Assert.Null(CatalogLimitHeld(heldAtLimit: false, _ => Limit, 3600));
        Assert.Contains("dépasse sa limite", CatalogLimitHeld(heldAtLimit: true, _ => Limit + 6, 10), StringComparison.Ordinal);
    }

    [Fact]
    public void The_confirmation_says_how_a_held_limit_is_watched()
    {
        Assert.Equal(CpuTemperatureWatch.HeldAtLimit, ThermalWatchdog.Assess(Sample(cpuC: 60), Limit, pawnIoInstalled: true, cpuHeldAtLimit: true));
        Assert.Equal(CpuTemperatureWatch.Watched, ThermalWatchdog.Assess(Sample(cpuC: 60), Limit, pawnIoInstalled: true, cpuHeldAtLimit: false));

        // La limite donnée par le processeur (Intel) passe avant celle du catalogue ; sans limite connue, rien n'est inventé.
        Assert.Equal(CpuTemperatureWatch.CappedAtLimit, ThermalWatchdog.Assess(Sample(cpuC: 60, tjMax: 100), Limit, pawnIoInstalled: true, cpuHeldAtLimit: true));
        Assert.Equal(CpuTemperatureWatch.NoLimit, ThermalWatchdog.Assess(Sample(cpuC: 60), null, pawnIoInstalled: true, cpuHeldAtLimit: true));

        var caveat = ThermalWatchdog.Caveat(CpuTemperatureWatch.HeldAtLimit);
        Assert.NotNull(caveat);
        Assert.Contains("ne la dépasse donc pas", caveat, StringComparison.Ordinal);
        Assert.Contains("10 minutes", caveat, StringComparison.Ordinal);
        Assert.DoesNotContain("AMD", caveat, StringComparison.Ordinal);
    }

    [Fact]
    public void A_held_limit_that_is_no_longer_read_stops_the_test_as_a_precaution()
    {
        var now = TimeSpan.Zero;
        var watchdog = new ThermalWatchdog(() => now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.HeldAtLimit);
        watchdog.Record(Sample(cpuC: 80), Limit, pawnIoInstalled: true, cpuHeldAtLimit: true);
        now = ThermalWatchdog.Grace + TimeSpan.FromSeconds(1);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: true, cpuHeldAtLimit: true);

        Assert.Contains("n'est plus lue", watchdog.AbortReason(), StringComparison.Ordinal);
    }

    private const int Limit = 95;

    private static readonly DateTimeOffset Start = new(2026, 9, 30, 22, 0, 0, TimeSpan.FromHours(2));

    private static SensorSnapshot Sample(double? cpuC = null, int? tjMax = null, double? gpuC = null, int? gpuSlowdown = null) => new()
    {
        At = Start,
        CpuPercent = 100,
        CpuTemperatureC = cpuC,
        CpuTjMaxC = tjMax,
        Gpus = gpuC is null ? [] : [new GpuSensor("RTX 4070", 99, gpuC, 2000, 60, 90, 200, 2600, 6L << 30, gpuSlowdown)],
    };

    [Fact]
    public void Danger_alarm_of_the_last_sample_stops_the_test_and_a_cleared_one_does_not_linger()
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.Watched);

        watchdog.Record(Sample(cpuC: Limit + 6), Limit, pawnIoInstalled: true);
        Assert.Contains("dépasse sa limite", watchdog.AbortReason(), StringComparison.Ordinal);

        clock.Advance(1);
        watchdog.Record(Sample(cpuC: 70), Limit, pawnIoInstalled: true);
        Assert.Null(watchdog.AbortReason());

        watchdog.Record(Sample(cpuC: Limit + 6), Limit, pawnIoInstalled: true);
        watchdog.End();
        Assert.Null(watchdog.AbortReason());
    }

    [Fact]
    public void Failing_measurements_stop_the_test_as_a_precaution_after_the_grace_delay_only()
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.Watched);
        watchdog.Record(Sample(cpuC: 70), Limit, pawnIoInstalled: true);

        // Avant : une mesure qui lève une exception arrêtait les mesures pour de bon, et le test continuait sans protection.
        var failures = 0;
        for (var second = 1; second <= 15; second++)
        {
            clock.Advance(1);
            failures = watchdog.RecordFailure("PDH en panne");
            Assert.Null(watchdog.AbortReason());
        }

        Assert.Equal(15, failures);
        clock.Advance(1);
        watchdog.RecordFailure("PDH en panne");
        var reason = watchdog.AbortReason();
        Assert.NotNull(reason);
        Assert.StartsWith("Les mesures en direct ne répondent plus depuis 16 s", reason, StringComparison.Ordinal);
        Assert.EndsWith("Dernière erreur : PDH en panne", reason, StringComparison.Ordinal);

        // Les mesures reviennent : le test peut continuer, et le nombre d'échecs est rendu pour le journal.
        Assert.Equal(16, watchdog.Record(Sample(cpuC: 70), Limit, pawnIoInstalled: true));
        Assert.Null(watchdog.AbortReason());
    }

    [Fact]
    public void Measurements_that_hang_without_error_stop_the_test_too()
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.NoDriver);

        // Aucune mesure réussie (première mesure bloquée) : l'alarme n'est pas « aucune » par défaut pour toujours.
        clock.Advance(15);
        Assert.Null(watchdog.AbortReason());
        clock.Advance(1);
        var reason = watchdog.AbortReason();
        Assert.NotNull(reason);
        Assert.Contains("arrêté par prudence", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("Dernière erreur", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Processor_temperature_that_disappears_during_the_test_stops_it_after_the_grace_delay()
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.Watched);
        watchdog.Record(Sample(cpuC: 80, tjMax: 100), null, pawnIoInstalled: true);

        // PawnIO ne répond plus : les mesures continuent, mais sans la température du processeur.
        for (var second = 1; second <= 15; second++)
        {
            clock.Advance(1);
            watchdog.Record(Sample(), null, pawnIoInstalled: true);
            Assert.Null(watchdog.AbortReason());
        }

        clock.Advance(1);
        watchdog.Record(Sample(), null, pawnIoInstalled: true);
        var reason = watchdog.AbortReason();
        Assert.NotNull(reason);
        Assert.StartsWith("La température du processeur n'est plus lue depuis 16 s", reason, StringComparison.Ordinal);
        Assert.Contains("PawnIO", reason, StringComparison.Ordinal);
    }

    /// <summary>Moteur administrateur arrêté pendant le test : même arrêt, au même moment, et le conseil dit la vraie raison.</summary>
    [Fact]
    public void An_engine_that_stops_during_the_test_is_named_instead_of_the_driver()
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.Watched);
        watchdog.Record(Sample(cpuC: 80), Limit, pawnIoInstalled: true);
        for (var second = 1; second <= 15; second++)
        {
            clock.Advance(1);
            watchdog.Record(Sample(), Limit, pawnIoInstalled: true, engineElevated: false);
            Assert.Null(watchdog.AbortReason());
        }

        clock.Advance(1);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: true, engineElevated: false);
        var reason = watchdog.AbortReason();
        Assert.StartsWith("La température du processeur n'est plus lue depuis 16 s, car le moteur administrateur", reason, StringComparison.Ordinal);
        Assert.Contains("« Toutes les fonctionnalités »", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("PawnIO", reason, StringComparison.Ordinal);
    }

    /// <summary>Sans température lue avec son seuil, la confirmation dit que la chaleur de la carte graphique n'arrêtera pas le test.</summary>
    [Fact]
    public void A_graphics_card_without_a_threshold_is_said_before_the_test()
    {
        Assert.Null(ThermalWatchdog.GraphicsCaveat(Sample(gpuC: 60, gpuSlowdown: 90)));
        Assert.Contains("ne peut pas arrêter le test sur ce critère", ThermalWatchdog.GraphicsCaveat(Sample(gpuC: 60)), StringComparison.Ordinal);
        Assert.NotNull(ThermalWatchdog.GraphicsCaveat(Sample()));
        Assert.NotNull(ThermalWatchdog.GraphicsCaveat(null));
    }

    /// <summary>Deux cartes : la mise en garde parle de la carte testée, pas de celle dont le seuil est lu.</summary>
    [Fact]
    public void With_two_graphics_cards_the_tested_one_decides_the_warning()
    {
        var one = Sample(gpuC: 60, gpuSlowdown: 90);
        var two = one with { Gpus = [.. one.Gpus, new GpuSensor("Radeon RX 6600", 99, 60, 2000, null, 90, null, null, null, null)] };

        Assert.Null(ThermalWatchdog.GraphicsCaveat(two, "RTX 4070"));
        Assert.NotNull(ThermalWatchdog.GraphicsCaveat(two, "Radeon RX 6600"));

        // Nom inconnu de la mesure : une carte seule est la bonne, entre deux MAUS ne devine pas.
        Assert.NotNull(ThermalWatchdog.GraphicsCaveat(two, "Autre nom"));
        Assert.Null(ThermalWatchdog.GraphicsCaveat(one, "Autre nom"));
        Assert.NotNull(ThermalWatchdog.GraphicsCaveat(null, "RTX 4070"));

        // Même carte donnée deux fois par Windows : une seule entrée porte la mesure.
        Assert.Null(ThermalWatchdog.GraphicsCaveat(one with { Gpus = [.. one.Gpus, one.Gpus[0] with { TemperatureC = null, SlowdownTemperatureC = null }] }, "RTX 4070"));
    }

    [Fact]
    public void Temperature_read_before_the_test_must_keep_arriving()
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.Watched);

        clock.Advance(10);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: true);
        Assert.Null(watchdog.AbortReason());
        clock.Advance(6);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: true);
        Assert.Contains("La température du processeur n'est plus lue", watchdog.AbortReason(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CpuTemperatureWatch.NoDriver, false, null)]
    [InlineData(CpuTemperatureWatch.NoTemperature, true, null)]
    [InlineData(CpuTemperatureWatch.NoLimit, true, 70.0)]
    public void Temperature_that_was_not_watched_at_the_start_changes_nothing(CpuTemperatureWatch atStart, bool pawnIo, double? cpuC)
    {
        // L'utilisateur en a été prévenu à la confirmation (Caveat) : le test continue, comme avant.
        Assert.NotNull(ThermalWatchdog.Caveat(atStart));
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, atStart);
        for (var second = 0; second < 3600; second += 5)
        {
            clock.Advance(5);
            watchdog.Record(Sample(cpuC: cpuC), null, pawnIo);
            Assert.Null(watchdog.AbortReason());
            Assert.Null(watchdog.Notice());
        }
    }

    [Fact]
    public void Expected_temperature_that_never_arrives_is_announced_without_stopping_the_test()
    {
        // Aucune mesure avant la confirmation, PawnIO installé : rien n'a été annoncé, la température est attendue.
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.Pending);

        for (var second = 1; second <= 15; second++)
        {
            clock.Advance(1);
            watchdog.Record(Sample(), Limit, pawnIoInstalled: true);
            Assert.Null(watchdog.Notice());
        }

        clock.Advance(1);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: true);
        Assert.Null(watchdog.AbortReason());
        Assert.Equal(ThermalWatchdog.Caveat(CpuTemperatureWatch.NoTemperature), watchdog.Notice());

        // Lue avec sa limite, mais sans limite connue : l'avertissement le dit.
        watchdog.Record(Sample(cpuC: 70), null, pawnIoInstalled: true);
        Assert.Equal(ThermalWatchdog.Caveat(CpuTemperatureWatch.NoLimit), watchdog.Notice());
    }

    [Fact]
    public void Expected_temperature_that_arrives_then_disappears_stops_the_test()
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.Pending);

        // Le pilote s'ouvre en arrière-plan : la température arrive au bout de quelques secondes.
        clock.Advance(4);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: true);
        clock.Advance(1);
        watchdog.Record(Sample(cpuC: 75), Limit, pawnIoInstalled: true);
        clock.Advance(20);
        watchdog.Record(Sample(cpuC: 76), Limit, pawnIoInstalled: true);
        Assert.Null(watchdog.AbortReason());
        Assert.Null(watchdog.Notice());

        clock.Advance(16);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: true);
        Assert.Contains("La température du processeur n'est plus lue", watchdog.AbortReason(), StringComparison.Ordinal);
    }

    [Fact]
    public void Graphics_test_watches_the_card_temperature_not_the_processor()
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Gpu, CpuTemperatureWatch.Watched);
        watchdog.Record(Sample(cpuC: 60, gpuC: 70, gpuSlowdown: 90), Limit, pawnIoInstalled: true);

        // Température du processeur perdue pendant un test de la mémoire vidéo : pas d'arrêt pour ça.
        clock.Advance(20);
        watchdog.Record(Sample(gpuC: 72, gpuSlowdown: 90), Limit, pawnIoInstalled: true);
        Assert.Null(watchdog.AbortReason());

        // Température de la carte perdue (pilote graphique réinitialisé) : arrêt par prudence.
        clock.Advance(16);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: true);
        Assert.StartsWith("La température de la carte graphique n'est plus lue depuis 16 s", watchdog.AbortReason(), StringComparison.Ordinal);
    }

    /// <summary>Charge combinée : la carte graphique chauffe aussi, sa température doit rester lue une fois qu'elle l'a été.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void The_combined_load_stops_when_the_card_temperature_is_no_longer_read(bool graphicsToo, bool readAtFirst, bool stops)
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.NoDriver, graphicsToo);
        watchdog.Record(readAtFirst ? Sample(gpuC: 70, gpuSlowdown: 90) : Sample(), Limit, pawnIoInstalled: false);
        clock.Advance(14);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: false);
        Assert.Null(watchdog.AbortReason());

        clock.Advance(2);
        watchdog.Record(Sample(), Limit, pawnIoInstalled: false);
        if (stops)
        {
            Assert.StartsWith("La température de la carte graphique n'est plus lue depuis 16 s", watchdog.AbortReason(), StringComparison.Ordinal);
        }
        else
        {
            Assert.Null(watchdog.AbortReason());
        }

        // Le test suivant repart sans ce souvenir.
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.NoDriver);
        Assert.Null(watchdog.AbortReason());
    }

    [Fact]
    public void Begin_forgets_the_previous_test()
    {
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.Watched);
        watchdog.Record(Sample(cpuC: Limit + 6), Limit, pawnIoInstalled: true);
        watchdog.End();

        clock.Advance(600);
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.NoDriver);
        Assert.Null(watchdog.AbortReason());
    }

    [Fact]
    public void Assessment_follows_the_same_limit_as_the_alarms()
    {
        Assert.Equal(CpuTemperatureWatch.Pending, ThermalWatchdog.Assess(null, null, pawnIoInstalled: true));
        Assert.Equal(CpuTemperatureWatch.NoDriver, ThermalWatchdog.Assess(null, Limit, pawnIoInstalled: false));
        Assert.Equal(CpuTemperatureWatch.NoDriver, ThermalWatchdog.Assess(Sample(), Limit, pawnIoInstalled: false));
        Assert.Equal(CpuTemperatureWatch.NoTemperature, ThermalWatchdog.Assess(Sample(), Limit, pawnIoInstalled: true));
        Assert.Equal(CpuTemperatureWatch.NoRights, ThermalWatchdog.Assess(Sample(), Limit, pawnIoInstalled: true, engineElevated: false));
        Assert.Equal(CpuTemperatureWatch.NoRights, ThermalWatchdog.Assess(null, Limit, pawnIoInstalled: true, engineElevated: false));
        Assert.Equal(CpuTemperatureWatch.NoDriver, ThermalWatchdog.Assess(null, Limit, pawnIoInstalled: false, engineElevated: false));
        Assert.NotNull(ThermalWatchdog.Caveat(CpuTemperatureWatch.NoRights));
        Assert.Equal(CpuTemperatureWatch.NoLimit, ThermalWatchdog.Assess(Sample(cpuC: 60), null, pawnIoInstalled: true));
        Assert.Equal(CpuTemperatureWatch.CappedAtLimit, ThermalWatchdog.Assess(Sample(cpuC: 60, tjMax: 100), null, pawnIoInstalled: true));
        Assert.Contains("s'arrête à sa limite", ThermalWatchdog.Caveat(CpuTemperatureWatch.CappedAtLimit), StringComparison.Ordinal);
        Assert.Equal(CpuTemperatureWatch.Watched, ThermalWatchdog.Assess(Sample(cpuC: 60), Limit, pawnIoInstalled: true));

        // Rien à signaler quand la température est lue avec sa limite, ou attendue.
        Assert.Null(ThermalWatchdog.Caveat(CpuTemperatureWatch.Watched));
        Assert.Null(ThermalWatchdog.Caveat(CpuTemperatureWatch.Pending));
        Assert.Contains("limite publiée", ThermalWatchdog.Caveat(CpuTemperatureWatch.NoLimit), StringComparison.Ordinal);
    }

    [Fact]
    public void Driver_that_stops_answering_in_the_combined_source_stops_the_test()
    {
        // Chaîne réelle : lecture PawnIO qui se bloque, dernières valeurs encore montrées pendant 6 s (MaxAge), puis arrêt par
        // prudence après le délai de grâce : au plus MaxAge + Grace (21 s) sans nouvelle lecture de la température.
        using var hang = new ManualResetEventSlim(true);
        var basic = new StepBasic();
        using var source = new CombinedSensorSource(basic, new BlockingAdvanced(hang), TimeSpan.FromMilliseconds(100));
        var clock = new FakeClock();
        var watchdog = new ThermalWatchdog(clock.Now);

        // Le pilote s'ouvre en arrière-plan : sur une machine lente (GitHub Actions), la première mesure peut arriver avant
        // lui. On attend la première température, au plus 10 s.
        var first = source.Sample();
        for (var attempt = 0; attempt < 100 && first.CpuTemperatureC is null; attempt++)
        {
            Thread.Sleep(100);
            first = source.Sample();
        }

        Assert.Equal(CpuTemperatureWatch.Watched, ThermalWatchdog.Assess(first, Limit, pawnIoInstalled: true));
        watchdog.Begin(ThermalTarget.Cpu, CpuTemperatureWatch.Watched);
        watchdog.Record(first, Limit, pawnIoInstalled: true);

        hang.Reset();
        string? reason = null;
        for (var second = 1; second <= 40 && reason is null; second++)
        {
            clock.Advance(1);
            basic.At = Start.AddSeconds(second);
            watchdog.Record(source.Sample(), Limit, pawnIoInstalled: true);
            reason = watchdog.AbortReason();
        }

        hang.Set();
        Assert.NotNull(reason);
        Assert.Contains("La température du processeur n'est plus lue", reason, StringComparison.Ordinal);
        Assert.True(clock.Elapsed > ThermalWatchdog.Grace);
        Assert.True(clock.Elapsed <= CombinedSensorSource.MaxAge + ThermalWatchdog.Grace + TimeSpan.FromSeconds(1));
    }

    private sealed class FakeClock
    {
        public TimeSpan Elapsed { get; private set; }

        public TimeSpan Now() => Elapsed;

        public void Advance(double seconds) => Elapsed += TimeSpan.FromSeconds(seconds);
    }

    private sealed class StepBasic : ISensorSource
    {
        public DateTimeOffset At { get; set; } = Start;

        public SensorSnapshot Sample() => new() { At = At, CpuPercent = 100 };

        public void Dispose()
        {
        }
    }

    private sealed class BlockingAdvanced(ManualResetEventSlim gate) : IAdvancedSensors
    {
        public IReadOnlyList<HardwareReading> Read()
        {
            gate.Wait(TimeSpan.FromSeconds(10));
            return [new HardwareReading("AMD Ryzen 7 7800X3D", ReadingGroup.Cpu, "Core (Tctl/Tdie)", ReadingKind.Temperature, 72)];
        }

        public void Dispose()
        {
        }
    }
}
