using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Maus.Core.Preferences;

namespace Maus.Core.Tests.Preferences;

/// <summary>0.8.1 : choix d'affichage dans le fichier de l'utilisateur, choix protégés seulement par le moteur.</summary>
public sealed class SplitPreferencesStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "maus-choix-" + Guid.NewGuid().ToString("N"));

    private sealed class Machine(UserPreferences stored) : IMachinePreferences
    {
        public bool IsAvailable { get; set; }

        public UserPreferences Stored { get; set; } = stored;

        public int Saves { get; private set; }

        public int Loads { get; private set; }

        public UserPreferences Load()
        {
            Loads++;
            return Stored;
        }

        /// <summary>L'enregistrement attend ce signal, comme la confirmation Oui/Non du moteur.</summary>
        public ManualResetEventSlim? Hold { get; set; }

        public ManualResetEventSlim Saving { get; } = new();

        public void Save(UserPreferences preferences)
        {
            Saving.Set();
            Hold?.Wait(TimeSpan.FromSeconds(20));
            Saves++;
            Stored = preferences;
        }
    }

    private sealed class CopyingMachine : IMachinePreferences
    {
        public bool IsAvailable => true;

        public int Saves { get; private set; }

        public int Copies { get; private set; }

        public UserPreferences Load() => UserPreferences.Default;

        public void Save(UserPreferences preferences) => Saves++;

        public void CopyIfRunning(UserPreferences preferences) => Copies++;
    }

    private FilePreferencesStore UserFile() => new(_directory, new UserDirectoryProtector(), _ => { });

    /// <summary>Fichier protégé illisible : le moteur garde le choix en mémoire et le dit.</summary>
    private sealed class MemoryMachine : IMachinePreferences
    {
        private UserPreferences _kept = UserPreferences.Default;

        public bool IsAvailable => true;

        public UserPreferences Load() => _kept;

        public void Save(UserPreferences preferences)
        {
            _kept = preferences;
            throw new PreferencesNotSavedException("illisible", preferences);
        }
    }

    [Fact]
    public void A_choice_the_engine_keeps_until_maus_closes_is_the_one_shown()
    {
        var user = UserFile();
        var store = new SplitPreferencesStore(user, new MemoryMachine());

        Assert.Throws<PreferencesNotSavedException>(() => store.Update(p => p with { LaptopPower = LaptopPowerChoice.Battery }));

        Assert.Equal(LaptopPowerChoice.Battery, store.Load().LaptopPower);
        Assert.Equal(LaptopPowerChoice.NotChosen, user.Load().LaptopPower);
    }

    [Fact]
    public void Unchanged_protected_choices_are_only_copied_and_a_change_is_saved()
    {
        var machine = new CopyingMachine();
        var store = new SplitPreferencesStore(UserFile(), machine);
        store.Refresh();

        store.Save(UserPreferences.Default with { Theme = ThemeChoice.Dark });
        Assert.Equal((0, 1), (machine.Saves, machine.Copies));

        store.Save(UserPreferences.Default with { Theme = ThemeChoice.Dark, GameBarProfile = 3 });
        Assert.Equal((1, 1), (machine.Saves, machine.Copies));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    /// <summary>Le moteur attend un « Oui » dans sa fenêtre : la fenêtre de MAUS doit pouvoir lire ses choix pendant ce temps.</summary>
    [Fact]
    public async Task Reading_choices_never_waits_for_the_answer_in_the_engine_window()
    {
        using var hold = new ManualResetEventSlim();
        var machine = new Machine(UserPreferences.Default) { IsAvailable = true, Hold = hold };
        var store = new SplitPreferencesStore(UserFile(), machine);
        store.Load();

        var save = Task.Run(() => store.Save(UserPreferences.Default with { GameBarProfile = 3 }));
        Assert.True(machine.Saving.Wait(TimeSpan.FromSeconds(20)));

        var read = Task.Run(store.Load);
        var refresh = Task.Run(store.Refresh);
        try
        {
            Assert.Same(read, await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(20))));
            Assert.Null((await read).GameBarProfile);
        }
        finally
        {
            hold.Set();
        }

        await save;
        await refresh;
        Assert.Equal(3, store.Load().GameBarProfile);
    }

    [Fact]
    public void The_engine_is_read_once_then_again_only_when_it_starts()
    {
        var machine = new Machine(UserPreferences.Default with { GameBarProfile = 2 }) { IsAvailable = true };
        var store = new SplitPreferencesStore(UserFile(), machine);

        store.Load();
        store.Load();
        Assert.Equal(1, machine.Loads);

        store.Refresh();
        Assert.Equal(2, machine.Loads);
    }

    private static Acknowledgement Mark(string id, int minute = 0) => new(id, "valeur lue", DateTimeOffset.UnixEpoch.AddMinutes(minute));

    /// <summary>Fenêtre restée ouverte pendant qu'un autre compte, ou la ligne de commande, change un choix protégé.</summary>
    [Fact]
    public void A_protected_choice_made_elsewhere_survives_every_save_of_this_window()
    {
        var machine = new Machine(UserPreferences.Default with { Acknowledged = [Mark("M01.ici")], SkippedModules = ["M19"] }) { IsAvailable = true };
        var store = new SplitPreferencesStore(UserFile(), machine);
        store.Refresh();
        machine.Stored = machine.Stored with { Acknowledged = [Mark("M01.ici"), Mark("M02.ailleurs")], SkippedModules = ["M20"], WeeklyNotification = WeeklyNotification.Always };

        store.Update(p => p with { Theme = ThemeChoice.Dark });
        Assert.Equal(["M01.ici", "M02.ailleurs"], machine.Stored.Acknowledged.Select(a => a.FindingId));
        Assert.Equal(["M20"], machine.Stored.SkippedModules);
        Assert.Equal(WeeklyNotification.Always, machine.Stored.WeeklyNotification);
        Assert.Equal(ThemeChoice.Dark, machine.Stored.Theme);
        Assert.Equal(2, store.Load().Acknowledged.Count);
    }

    [Fact]
    public void Changing_one_protected_choice_changes_only_that_one()
    {
        var machine = new Machine(UserPreferences.Default with { Acknowledged = [Mark("M01.retirée"), Mark("M03.reprise")], SkippedModules = ["M19", "M18"] }) { IsAvailable = true };
        var store = new SplitPreferencesStore(UserFile(), machine);
        store.Refresh();
        machine.Stored = machine.Stored with { Acknowledged = [.. machine.Stored.Acknowledged, Mark("M02.ailleurs")], SkippedModules = ["M19", "M18", "M20"], GameBarProfile = 2 };

        store.Update(p => p.Unacknowledge("M01.retirée") with { SkippedModules = ["M19", "M17"], LaptopPower = LaptopPowerChoice.Performance });
        store.Update(p => p with { Acknowledged = [.. p.Acknowledged.Where(a => a.FindingId != "M03.reprise"), Mark("M03.reprise", 5)] });

        Assert.Equal(["M02.ailleurs", "M03.reprise"], machine.Stored.Acknowledged.Select(a => a.FindingId).Order(StringComparer.Ordinal));
        Assert.Contains(Mark("M03.reprise", 5), machine.Stored.Acknowledged);
        Assert.Equal(["M19", "M20", "M17"], machine.Stored.SkippedModules);
        Assert.Equal(2, machine.Stored.GameBarProfile);
        Assert.Equal(LaptopPowerChoice.Performance, machine.Stored.LaptopPower);
    }

    [Fact]
    public void Display_choices_are_saved_without_asking_for_permission()
    {
        var machine = new Machine(UserPreferences.Default);
        var store = new SplitPreferencesStore(UserFile(), machine);

        store.Update(p => p with { Language = "en", DisclaimerAccepted = 1 });

        Assert.Equal(0, machine.Saves);
        Assert.Equal(0, machine.Loads);
        Assert.Equal("en", new SplitPreferencesStore(UserFile(), machine).Load().Language);
    }

    [Fact]
    public void Protected_choices_go_through_the_engine_and_override_the_user_file()
    {
        var machine = new Machine(UserPreferences.Default with { GameBarProfile = 2 });
        var store = new SplitPreferencesStore(UserFile(), machine);

        store.Update(p => p with { GameBarProfile = 3 });
        Assert.Equal(1, machine.Saves);
        Assert.Equal(3, machine.Stored.GameBarProfile);

        // Le fichier de l'utilisateur, modifiable sans droits, ne décide jamais des choix protégés.
        UserFile().Save(UserPreferences.Default with { GameBarProfile = 1, Language = "es" });
        machine.IsAvailable = true;
        var read = new SplitPreferencesStore(UserFile(), machine).Load();
        Assert.Equal(3, read.GameBarProfile);
        Assert.Equal("es", read.Language);
    }

    [Fact]
    public void Engine_running_receives_every_choice_so_the_weekly_audit_speaks_the_same_language()
    {
        var machine = new Machine(UserPreferences.Default) { IsAvailable = true };
        var store = new SplitPreferencesStore(UserFile(), machine);

        store.Update(p => p with { Language = "es" });

        Assert.Equal("es", machine.Stored.Language);
    }

    /// <summary>
    /// Les choix protégés, avec deux valeurs d'essai chacun : ils changent ce que MAUS signale ou corrige, et passent donc par le moteur.
    /// </summary>
    private static readonly Dictionary<string, Func<UserPreferences, int, UserPreferences>> Protected = new(StringComparer.Ordinal)
    {
        [nameof(UserPreferences.GameBarProfile)] = (p, value) => p with { GameBarProfile = value },
        [nameof(UserPreferences.LaptopPower)] = (p, value) => p with { LaptopPower = value == 1 ? LaptopPowerChoice.Battery : LaptopPowerChoice.Performance },
        [nameof(UserPreferences.WeeklyNotification)] = (p, value) => p with { WeeklyNotification = value == 1 ? WeeklyNotification.Never : WeeklyNotification.Always },
        [nameof(UserPreferences.Acknowledged)] = (p, value) => p with { Acknowledged = [new Acknowledgement($"M12.essai-{value}", "activé", DateTimeOffset.UnixEpoch)] },
        [nameof(UserPreferences.SkippedModules)] = (p, value) => p with { SkippedModules = [value == 1 ? "M18" : "M20"] },
    };

    /// <summary>Les choix d'affichage et de fenêtre : ils ne changent ni l'audit ni les corrections, et restent dans le fichier de l'utilisateur.</summary>
    private static readonly string[] Display =
    [
        nameof(UserPreferences.DisclaimerAccepted), nameof(UserPreferences.SearchEngine), nameof(UserPreferences.Language), nameof(UserPreferences.Theme),
        nameof(UserPreferences.Accent), nameof(UserPreferences.Animations), nameof(UserPreferences.RefreshMilliseconds), nameof(UserPreferences.MonitorOnTop),
        nameof(UserPreferences.OfferAllFeatures), nameof(UserPreferences.RestartPendingSince), nameof(UserPreferences.RestartPendingSession),
        nameof(UserPreferences.RestartPendingUptime), nameof(UserPreferences.AuditWhenElevated), nameof(UserPreferences.TechnicianMode),
        nameof(UserPreferences.HelpTipsOff), nameof(UserPreferences.KeptRefreshRates), nameof(UserPreferences.UiZoom), nameof(UserPreferences.MainWindow),
        nameof(UserPreferences.LastTab), nameof(UserPreferences.LastWorkshopSection), nameof(UserPreferences.LastSeenVersion),
        nameof(UserPreferences.LastFollowVisit), nameof(UserPreferences.LastTestAt), nameof(UserPreferences.LastFixAt), nameof(UserPreferences.FixStartedAt),
        nameof(UserPreferences.LastCrashUnderstood), nameof(UserPreferences.ThreeMonthsCardSeen), nameof(UserPreferences.ThreeMonthsCardClosed),
        nameof(UserPreferences.OverlayEnabled), nameof(UserPreferences.OverlayScale), nameof(UserPreferences.OverlayOpacity), nameof(UserPreferences.OverlayCorner),
    ];

    private const string ProtectedAdvice =
        "Un choix protégé (il change ce que MAUS signale ou corrige) se complète à cinq endroits : Merged, WithMachineChoices et SameMachineChoices dans "
        + "src/Maus.Core/Preferences/SplitPreferencesStore.cs, la confirmation de SavePreferencesAsync dans src/Maus.Core/Engine/Broker/LocalMausEngine.cs, "
        + "et EngineServer.CheckedPreferences dans src/Maus.Core/Engine/Broker/EngineServer.cs.";

    public static TheoryData<string> ProtectedChoices => [.. Protected.Keys];

    /// <summary>
    /// Chaque choix enregistré est rangé d'un côté ou de l'autre. <see cref="UserPreferences.UnknownSettings"/> est à part : ni protégé
    /// ni d'affichage, chaque fichier garde les siens.
    /// </summary>
    [Fact]
    public void Every_saved_choice_is_either_protected_or_for_display()
    {
        var saved = typeof(UserPreferences).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>() is null && p.Name != nameof(UserPreferences.UnknownSettings))
            .Select(p => p.Name)
            .ToList();

        var unanswered = saved.Except(Protected.Keys).Except(Display).ToList();
        Assert.True(
            unanswered.Count == 0,
            $"Choix nouveau dans src/Maus.Core/Preferences/UserPreferences.cs : {string.Join(", ", unanswered)}. Dire dans ce fichier de test s'il est protégé (liste Protected) "
            + "ou d'affichage (liste Display) ; en cas de doute, demander à l'auteur. " + ProtectedAdvice);
        Assert.Empty(Protected.Keys.Intersect(Display));
        Assert.Empty(Protected.Keys.Concat(Display).Except(saved));
    }

    /// <summary>Le choix protégé affiché est celui du moteur, jamais celui du fichier de l'utilisateur ; le changer passe par le moteur.</summary>
    [Theory]
    [MemberData(nameof(ProtectedChoices))]
    public void A_protected_choice_is_read_from_and_written_by_the_engine(string choice)
    {
        var user = UserFile();
        user.Save(Protected[choice](UserPreferences.Default, 1));
        var machine = new Machine(Protected[choice](UserPreferences.Default, 2)) { IsAvailable = true };

        Assert.True(
            Text(machine.Stored, choice) == Text(new SplitPreferencesStore(user, machine).Load(), choice),
            $"{choice} est lu dans le fichier de l'utilisateur au lieu de celui du moteur : compléter WithMachineChoices. {ProtectedAdvice}");

        machine = new Machine(UserPreferences.Default);
        user.Save(UserPreferences.Default);
        new SplitPreferencesStore(user, machine).Save(Protected[choice](UserPreferences.Default, 1));
        Assert.True(machine.Saves == 1, $"{choice} change sans passer par le moteur : compléter SameMachineChoices. {ProtectedAdvice}");
    }

    /// <summary>Un autre compte a changé un choix protégé pendant qu'on en changeait un autre ici : les deux restent.</summary>
    [Theory]
    [MemberData(nameof(ProtectedChoices))]
    public void A_protected_choice_changed_elsewhere_is_kept_when_another_one_changes(string choice)
    {
        foreach (var other in Protected.Keys.Where(name => name != choice))
        {
            var machine = new Machine(UserPreferences.Default) { IsAvailable = true };
            var store = new SplitPreferencesStore(UserFile(), machine);
            store.Refresh();
            var elsewhere = Protected[other](UserPreferences.Default, 2);
            machine.Stored = elsewhere;

            var here = Protected[choice](UserPreferences.Default, 1);
            store.Save(here);

            Assert.True(
                Text(here, choice) == Text(machine.Stored, choice) && Text(elsewhere, other) == Text(machine.Stored, other),
                $"{choice} changé ici et {other} changé ailleurs : l'un des deux s'est perdu, compléter Merged. {ProtectedAdvice}");
        }
    }

    private static string Text(UserPreferences preferences, string choice) =>
        JsonSerializer.Serialize(typeof(UserPreferences).GetProperty(choice)!.GetValue(preferences));

    [Fact]
    public void Display_choices_of_the_protected_file_never_replace_those_of_the_user()
    {
        var machine = new Machine(UserPreferences.Default with { Language = "es", DisclaimerAccepted = 0, GameBarProfile = 2 });
        var store = new SplitPreferencesStore(UserFile(), machine);

        Assert.Null(store.Load().Language);
        store.Update(p => p with { DisclaimerAccepted = 1 });

        // Le moteur démarre (première action administrateur) : les anciens choix d'affichage sont repris.
        machine.IsAvailable = true;
        var read = store.Load();
        Assert.Null(read.Language);
        Assert.Equal(1, read.DisclaimerAccepted);
        Assert.Equal(2, read.GameBarProfile);
    }
}
