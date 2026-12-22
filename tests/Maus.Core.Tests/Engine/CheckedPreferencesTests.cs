using Maus.Core.Engine.Broker;
using Maus.Core.Preferences;

namespace Maus.Core.Tests.Engine;

/// <summary>Bornes de <c>prefs.save</c> (0.8.6) : la liste des constats « voulus » et les énumérations sont vérifiées avant d'atteindre le moteur.</summary>
public class CheckedPreferencesTests
{
    private static Acknowledgement Wanted(string id, string? current = "x") => new(id, current, DateTimeOffset.UnixEpoch);

    [Fact]
    public void Ordinary_choices_pass_unchanged()
    {
        var preferences = UserPreferences.Default with
        {
            GameBarProfile = 2,
            Acknowledged = [Wanted("M09.driver.nvidia-geforce-rtx-4070", new string('v', 2000)), Wanted("M11.disk-c-nvme", null)],
        };

        Assert.Same(preferences, EngineServer.CheckedPreferences(preferences));
    }

    [Fact]
    public void Too_many_acknowledgements_are_refused() =>
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with
        {
            Acknowledged = [.. Enumerable.Range(0, 501).Select(i => Wanted("M01.x" + i))],
        }));

    [Theory]
    [InlineData("")]
    [InlineData("M01.\n")]
    public void A_malformed_finding_id_is_refused(string id) =>
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { Acknowledged = [Wanted(id)] }));

    [Fact]
    public void An_id_or_value_that_is_too_long_is_refused()
    {
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { Acknowledged = [Wanted(new string('a', 201))] }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { Acknowledged = [Wanted("M01.x", new string('v', 2001))] }));
    }

    [Fact]
    public void A_new_long_mark_passes_the_engine_and_a_short_value_stays_as_it_is()
    {
        var value = new string('v', 5000);
        var marked = UserPreferences.Default.Acknowledge(new Finding { Id = "M17.x", Title = "t", Status = FindingStatus.Warning, Current = value, Explanation = "e" }, DateTimeOffset.UnixEpoch);

        Assert.Same(marked, EngineServer.CheckedPreferences(marked));
        Assert.Equal(Acknowledgement.Bounded(value), Acknowledgement.Bounded(Acknowledgement.Bounded(value)));
        Assert.NotEqual(Acknowledgement.Bounded(value), Acknowledgement.Bounded(value[..4999] + "w"));
        Assert.Equal("court", Acknowledgement.Bounded("court"));
        Assert.Null(Acknowledgement.Bounded(null));
    }

    /// <summary>Une marque longue gardée telle quelle est reconnue ; reprise dans une autre langue, elle repasse par la question.</summary>
    [Fact]
    public void A_long_mark_is_known_as_it_was_and_asked_again_in_another_language()
    {
        var value = new string('v', 5000);
        var old = new Acknowledgement("M17.x", Acknowledgement.Bounded(value), DateTimeOffset.UnixEpoch, "fr");

        Assert.True(LocalMausEngine.IsKnownAcknowledgement(old, [old]));
        Assert.False(LocalMausEngine.IsKnownAcknowledgement(old with { Language = "en" }, [old]));
        Assert.False(LocalMausEngine.IsKnownAcknowledgement(old with { Current = Acknowledgement.Bounded(value + "x") }, [old]));
    }

    /// <summary>La situation gardée avec une marque décide de ce qui n'est plus signalé : la changer demande la confirmation du moteur, comme la valeur.</summary>
    [Fact]
    public void A_mark_with_another_situation_is_asked_again_and_its_length_is_bounded()
    {
        var old = Wanted("M11.free-space") with { State = new WantedState("Warning|C:", 0) };

        Assert.True(LocalMausEngine.IsKnownAcknowledgement(old with { State = new WantedState("Warning|C:", 0) }, [old]));
        Assert.False(LocalMausEngine.IsKnownAcknowledgement(old with { State = new WantedState("Warning|C:", 9) }, [old]));
        Assert.False(LocalMausEngine.IsKnownAcknowledgement(old, [old with { State = null }]));
        Assert.False(LocalMausEngine.IsKnownAcknowledgement(old with { State = null }, [old]));

        var preferences = UserPreferences.Default with { Acknowledged = [old] };
        Assert.Same(preferences, EngineServer.CheckedPreferences(preferences));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { Acknowledged = [old with { State = new WantedState(new string('v', 2001)) }] }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { Acknowledged = [old with { State = new WantedState("Warning|C:", double.PositiveInfinity) }] }));

        var marked = UserPreferences.Default.Acknowledge(
            new Finding { Id = "M99.x", Title = "t", Status = FindingStatus.Warning, Current = "c", Explanation = "e", State = new WantedState(new string('v', 5000)) }, DateTimeOffset.UnixEpoch);
        Assert.Same(marked, EngineServer.CheckedPreferences(marked));
    }

    /// <summary>L'appareil gardé avec une marque limite ce qu'elle cache : le changer demande la confirmation du moteur.</summary>
    [Fact]
    public void A_mark_for_another_device_is_asked_again_and_its_length_is_bounded()
    {
        var old = Wanted("M14.refresh.display-1") with { Item = "ZX27" };

        Assert.True(LocalMausEngine.IsKnownAcknowledgement(old with { Item = "ZX27" }, [old]));
        Assert.False(LocalMausEngine.IsKnownAcknowledgement(old with { Item = "QW32" }, [old]));
        Assert.False(LocalMausEngine.IsKnownAcknowledgement(old with { Item = null }, [old]));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { Acknowledged = [old with { Item = new string('v', 2001) }] }));

        var marked = UserPreferences.Default.Acknowledge(
            new Finding { Id = "M99.x", Title = "t", Status = FindingStatus.Warning, Current = "c", Explanation = "e", MeasuredItem = new string('v', 5000) }, DateTimeOffset.UnixEpoch);
        Assert.Same(marked, EngineServer.CheckedPreferences(marked));
    }

    [Fact]
    public void Undefined_enumerations_and_profiles_are_refused()
    {
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { LaptopPower = (LaptopPowerChoice)99 }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { WeeklyNotification = (WeeklyNotification)99 }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { Theme = (ThemeChoice)99 }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { Accent = (AccentChoice)99 }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { Animations = (AnimationChoice)99 }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { OverlayCorner = (OverlayCorner)99 }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { SearchEngine = (Maus.Core.Workshop.SearchEngine)99 }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { GameBarProfile = 4 }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { GameBarProfile = 0 }));
    }
}
