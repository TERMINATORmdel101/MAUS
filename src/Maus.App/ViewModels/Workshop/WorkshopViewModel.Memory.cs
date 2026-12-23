using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Memory;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Une ligne de timing : nom, valeur (cycles et parfois nanosecondes), explication en infobulle.</summary>
public sealed class TimingRowViewModel(MemoryTiming timing)
{
    public override string ToString() => Key;

    public string Key { get; } = timing.Key;

    public string Value { get; } = (timing.Nanoseconds is { } ns
        ? T("{0} ({1:0.#} ns)", timing.Clocks, ns)
        : timing.Clocks?.ToString(CultureInfo.InvariantCulture) ?? "—")
        + (timing.Derived ? T(" (déduit)") : string.Empty);

    public string? Hint { get; } = MemoryDetails.Describe(timing.Key);
}

/// <summary>Un bloc de timings (primaires, secondaires, tertiaires, ou un profil SPD).</summary>
public sealed class TimingBlockViewModel(string title, string? subtitle, IEnumerable<MemoryTiming> timings)
{
    public override string ToString() => Title;

    public string Title { get; } = title;

    public string? Subtitle { get; } = subtitle;

    public IReadOnlyList<TimingRowViewModel> Rows { get; } = timings.Select(t => new TimingRowViewModel(t)).ToList();
}

/// <summary>Une barrette : identité, organisation et profils SPD.</summary>
public sealed class MemoryModuleViewModel(SpdModule module)
{
    public override string ToString() => Title;

    public string Title { get; } = T("Emplacement {0} · {1} {2}", module.Slot + 1, module.ModuleManufacturer ?? T("fabricant inconnu"), module.PartNumber);

    public IReadOnlyList<string> Lines { get; } =
    [
        T("{0} {1} {2}, {3}", module.CapacityText, module.MemoryType, module.ModuleType, module.Organization),
        T("Puces : {0}{1}, {2} groupes de {3} banques, {4} lignes / {5} colonnes (bits d'adresse)",
            module.DramManufacturer ?? T("fabricant inconnu"),
            module.DramStepping is { } stepping ? T(" (révision 0x{0:X2})", stepping) : string.Empty,
            module.BankGroups, module.BanksPerGroup, module.RowBits, module.ColumnBits),
        module.FirstPageOnly ? T("ECC et alimentation inconnus : seul le début de la puce est lisible.")
        : module.MemoryType == "DDR5"
            ? T("{0} sous-canaux · {1} · capteur de température : {2} · alimentation : {3}", module.SubChannels, module.Ecc ? "ECC" : T("sans ECC"), module.HasThermalSensor ? T("oui") : T("non"), module.Pmic ?? "?")
            : T("{0} · capteur de température : {1}", module.Ecc ? "ECC" : T("sans ECC"), module.HasThermalSensor ? T("oui") : T("non")),
        T("Fabriquée : {0} · révision SPD {1} · somme de contrôle : {2}",
            module.ManufacturedYear is { } year ? T("{0}, semaine {1}", year, module.ManufacturedWeek ?? 0) : "?",
            module.SpdRevision, module.FirstPageOnly ? T("non vérifiée") : module.ChecksumOk ? T("correcte") : T("INCORRECTE")),
    ];

    public IReadOnlyList<TimingBlockViewModel> Profiles { get; } = module.Profiles.Select(p => new TimingBlockViewModel(
        MemoryDetails.ProfileName(p),
        T("{0} MT/s · {1}{2}{3}", p.SpeedMts, p.Summary,
            p.TrueLatencyNs is { } latency ? T(" · latence réelle {0:0.0} ns", latency).Replace(" ns", "\u00A0ns", StringComparison.Ordinal) : string.Empty,
            p.Vdd is { } vdd ? T(" · VDD {0:0.00} V{1}", vdd, p.Vddq is { } vddq ? T(" / VDDQ {0:0.00} V", vddq) : string.Empty) : string.Empty),
        p.Timings)).ToList();
}

/// <summary>Atelier, onglet Mémoire : fiche complète (SPD, timings réels, FCLK/UCLK/MCLK), par le pilote PawnIO.</summary>
public sealed partial class WorkshopViewModel
{
    public const int SectionMemory = 5;

    /// <summary>Au-delà, la lecture est tenue pour bloquée (4 barrettes DDR5 se lisent en une vingtaine de secondes).</summary>
    private static readonly TimeSpan MemoryReadTimeout = TimeSpan.FromSeconds(90);

    private bool _isReadingMemory;
    private bool _memoryDriverMissing;
    private string _dramVoltage = string.Empty;
    private Task? _pendingMemoryRead;
    private string _memoryStatus = T("« Lire la mémoire » interroge la puce SPD de chaque barrette et le contrôleur mémoire (AMD Ryzen, Intel Core). Lecture seule, quelques secondes.");
    private string _memoryClocks = string.Empty;
    private string _memorySettings = string.Empty;
    private string _memoryNotes = string.Empty;
    private string _memoryConfiguration = string.Empty;
    private IReadOnlyList<MemorySlotConfiguration> _memorySlots = [];
    private MemoryDetailReport? _memoryReport;
    private ICommand? _readMemory;
    private ICommand? _copyMemory;

    public ObservableCollection<TimingBlockViewModel> LiveTimingBlocks { get; } = [];

    public ObservableCollection<MemoryModuleViewModel> MemoryModules { get; } = [];

    public bool IsReadingMemory
    {
        get => _isReadingMemory;
        private set
        {
            if (SetProperty(ref _isReadingMemory, value))
            {
                OnPropertyChanged(nameof(IsNotReadingMemory));
            }
        }
    }

    public bool IsNotReadingMemory => !IsReadingMemory;

    public string MemoryStatus
    {
        get => _memoryStatus;
        private set => SetProperty(ref _memoryStatus, value);
    }

    public string MemoryClocks
    {
        get => _memoryClocks;
        private set
        {
            if (SetProperty(ref _memoryClocks, value))
            {
                OnPropertyChanged(nameof(HasMemoryClocks));
            }
        }
    }

    public bool HasMemoryClocks => MemoryClocks.Length > 0;

    public string MemorySettings
    {
        get => _memorySettings;
        private set => SetProperty(ref _memorySettings, value);
    }

    public string MemoryNotes
    {
        get => _memoryNotes;
        private set
        {
            if (SetProperty(ref _memoryNotes, value))
            {
                OnPropertyChanged(nameof(HasMemoryNotes));
            }
        }
    }

    public bool HasMemoryNotes => MemoryNotes.Length > 0;

    /// <summary>Vitesse et tension réellement appliquées, lues sans pilote : seule valeur réelle disponible sur Intel.</summary>
    public string MemoryConfiguration
    {
        get => _memoryConfiguration;
        private set
        {
            if (SetProperty(ref _memoryConfiguration, value))
            {
                OnPropertyChanged(nameof(HasMemoryConfiguration));
            }
        }
    }

    public bool HasMemoryConfiguration => MemoryConfiguration.Length > 0;

    public bool HasMemoryReport => _memoryReport is not null;

    /// <summary>PawnIO absent, constaté à la lecture : le bouton d'installation s'affiche dans l'onglet Mémoire.</summary>
    public bool IsMemoryDriverMissing
    {
        get => _memoryDriverMissing;
        private set => SetProperty(ref _memoryDriverMissing, value);
    }

    public ICommand ReadMemoryCommand => _readMemory ??= new AsyncCommand(ReadMemoryAsync);

    public ICommand CopyMemoryCommand => _copyMemory ??= new AsyncCommand(() =>
    {
        if (_memoryReport is { } report)
        {
            MemoryStatus = ClipboardText.TryCopy(MemoryConfiguration + Environment.NewLine + Environment.NewLine + MemoryDetails.ToText(report))
                ? T("Fiche copiée : collez-la avec Ctrl+V.")
                : ClipboardText.Busy;
        }
    });

    private ICommand? _reportMemory;

    /// <summary>Comme le signalement de l'aide : la fiche passe par le presse-papiers, jamais par l'adresse de la page, et MAUS n'envoie rien.</summary>
    public ICommand ReportMemoryCommand => _reportMemory ??= new AsyncCommand(() =>
    {
        if (_memoryReport is not { } report)
        {
            return;
        }

        try
        {
            var text = MemoryConfiguration + Environment.NewLine + Environment.NewLine + MemoryDetails.ToText(report);
            Clipboard.SetText(Maus.Core.Reporting.PrivacyFilter.ForCurrentUser().Mask(text));
            ShellLauncher.OpenUrl(Maus.Core.ProjectLinks.HardwareReport);
            MemoryStatus = T("Fiche copiée : collez-la sur la page qui vient de s'ouvrir (Ctrl+V).");
        }
        catch (ExternalException)
        {
            MemoryStatus = T("Le presse-papiers est occupé : réessayez.");
        }
    });

    private async Task ReadMemoryAsync()
    {
        if (IsReadingMemory)
        {
            return;
        }

        // Sans pilote et sans droits particuliers : vitesse appliquée et tension déclarée par le BIOS, pour tous les processeurs.
        _memorySlots = await Task.Run(() => WindowsMemoryConfiguration.Read(new WmiCimReader()));
        _dramVoltage = T("La tension donnée par Windows est celle que le BIOS déclare, souvent la tension par défaut plutôt que celle que vous avez réglée. La tension mesurée se lit avec le pilote PawnIO, si la carte mère la communique.");
        ShowMemoryConfiguration();

        var registry = new WindowsRegistryReader();
        var installed = PawnIo.State(registry).Installed;
        IsMemoryDriverMissing = !installed;
        if (!installed)
        {
            MemoryStatus = T("Pour lire les puces des barrettes et les timings réels, il faut le pilote libre PawnIO : bouton « Installer PawnIO » ci-dessus, puis relancez MAUS. La vitesse appliquée et la tension déclarée par le BIOS, lues sans pilote, sont déjà affichées ci-dessous.");
            return;
        }

        // Les puces des barrettes se lisent avec les droits administrateur : le bouton n'est actif qu'avec le moteur. S'il
        // s'est arrêté entre-temps (15 minutes sans demande), on le dit au lieu de redemander l'autorisation par surprise.
        if (EngineHost.OnDemand is { IsElevatedRunning: false })
        {
            MemoryStatus = T("Le moteur administrateur ne tourne plus : cliquez sur « Toutes les fonctionnalités », puis relancez la lecture.");
            return;
        }

        await ReadMemoryWithDriverAsync();
    }

    /// <summary>La partie qui passe par le pilote : la tension d'abord, puis les barrettes. L'écran dit que MAUS lit dès le début, car la tension peut se faire attendre.</summary>
    private async Task ReadMemoryWithDriverAsync()
    {
        IsReadingMemory = true;
        MemoryStatus = T("Lecture en cours (jusqu'à une vingtaine de secondes avec 4 barrettes)…");
        try
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("Mémoire : tension mesurée par la carte mère");
            _dramVoltage = await ReadDramVoltageAsync();
            Maus.Core.Diagnostics.Breadcrumbs.Add("Mémoire : tension lue");
            ShowMemoryConfiguration();

            if (_pendingMemoryRead is { IsCompleted: false })
            {
                MemoryStatus = T("La lecture précédente est toujours bloquée. Fermez toutes les fenêtres de MAUS et les logiciels de surveillance, puis relancez MAUS.");
                return;
            }

            // Lecture faite par le moteur (pilote PawnIO, lecture seule) ; une lecture bloquée y est gardée et signalée.
            var reading = EngineHost.Current.ReadMemoryDetailsAsync(CancellationToken.None);
            _pendingMemoryRead = reading;
            if (await Task.WhenAny(reading, Task.Delay(MemoryReadTimeout)) != reading)
            {
                // La lecture continue en arrière-plan (on ne peut pas interrompre un appel au pilote) ; l'interface, elle, reste libre.
                MemoryStatus = T("La lecture ne se termine pas au bout de {0} secondes : un autre programme bloque probablement le bus des barrettes (une autre fenêtre de MAUS, HWiNFO, CPU-Z, un logiciel d'éclairage RGB ou de la carte mère). Fermez-les, fermez MAUS, puis relancez-le.",
                    (int)MemoryReadTimeout.TotalSeconds);
                return;
            }

            var report = await reading;
            Show(report);
            await SaveSnapshotAsync(report);
            MemoryStatus = T("Lu le {0:g}. Survolez un timing pour savoir ce qu'il mesure. MAUS ne modifie aucun réglage mémoire : cela se fait dans le BIOS.", DateTime.Now);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MemoryStatus = T("La lecture a échoué : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }
        finally
        {
            IsReadingMemory = false;
        }
    }

    private void Show(MemoryDetailReport report)
    {
        Maus.Core.Diagnostics.Breadcrumbs.Add($"fiche mémoire : affichage ({report.Modules.Count} barrette(s), contrôleur {(report.Intel is null && report.Live is null ? "non lu" : "lu")})");
        _memoryReport = report;
        OnPropertyChanged(nameof(HasMemoryReport));
        LiveTimingBlocks.Clear();
        MemoryModules.Clear();
        MemoryClocks = report.Clocks is { } clocks
            ? T("FCLK {0} · UCLK {1} · MCLK {2}{3}", Mhz(clocks.FclkMhz), Mhz(clocks.UclkMhz), Mhz(clocks.MclkMhz), clocks.UclkMode is { } mode ? T(" (UCLK:MCLK {0})", mode) : string.Empty)
              + Environment.NewLine
              + T("Tensions : SoC {0} · VDDP {1} · VDDG IOD {2} · VDDG CCD {3}", Volts(clocks.SocVolts), Volts(clocks.VddpVolts), Volts(clocks.VddgIodVolts), Volts(clocks.VddgCcdVolts))
            : report.Live is { } onlyLive
                ? T("MCLK {0:0} MHz (d'après le coefficient du contrôleur, BCLK de 100 MHz supposée)", onlyLive.MclkMhz)
                : report.Intel is { } intelClocks
                    ? MemoryDetails.IntelClocks(intelClocks)
                    : string.Empty;

        if (report.Intel is { } intel)
        {
            MemorySettings = MemoryDetails.IntelSettings(intel)
                + (intel.ChannelsDiffer ? Environment.NewLine + T("Attention : les canaux n'ont pas tous les mêmes timings ; ceux du premier canal sont affichés.") : string.Empty);
            foreach (var group in Enum.GetValues<TimingGroup>())
            {
                var timings = SharedRcdRp(intel, intel.Timings.Where(t => t.Group == group)).ToList();
                if (timings.Count > 0)
                {
                    LiveTimingBlocks.Add(new TimingBlockViewModel(MemoryDetails.GroupName(group), null, timings));
                }
            }
        }
        else if (report.Live is { } live)
        {
            var s = live.Settings;
            var channels = string.Join(", ", live.Channels.Select(c => (char)('A' + c)));
            MemorySettings = (s is { BankGroupSwap: { } bgs, BankGroupSwapAlt: { } bgsAlt }
                ? T("{0}-{1} · canaux {2} · GDM {3} · commande {4} · Power Down {5} · BGS {6} · BGS Alt {7} · rafraîchissement {8}",
                    live.TypeName, live.SpeedMts, channels,
                    OnOff(s.GearDownMode), s.Command2T ? "2T" : "1T", OnOff(s.PowerDown), OnOff(bgs), OnOff(bgsAlt), s.RefreshMode)
                : T("{0}-{1} · canaux {2} · GDM {3} · commande {4} · Power Down {5} · rafraîchissement {6}",
                    live.TypeName, live.SpeedMts, channels, OnOff(s.GearDownMode), s.Command2T ? "2T" : "1T", OnOff(s.PowerDown), s.RefreshMode))
                + (MemoryDetails.ChannelDifferences(live) is { } differences ? Environment.NewLine + differences : string.Empty);
            foreach (var group in Enum.GetValues<TimingGroup>())
            {
                LiveTimingBlocks.Add(new TimingBlockViewModel(MemoryDetails.GroupName(group), null, live.Timings.Where(t => t.Group == group)));
            }
        }
        else
        {
            MemorySettings = string.Empty;
        }

        foreach (var module in report.Modules)
        {
            MemoryModules.Add(new MemoryModuleViewModel(module));
        }

        _spdComparison = WindowsMemoryConfiguration.CompareWithSpd(_memorySlots, report.Modules);
        ShowMemoryConfiguration();
        MemoryNotes = string.Join(Environment.NewLine, report.Notes.Select(n => "• " + n));
    }

    /// <summary>Comparaison aux profils des barrettes : gardée pour survivre à une nouvelle lecture de la tension.</summary>
    private string? _spdComparison;

    /// <summary>Carte « Vitesse appliquée et tension » : Windows, tension mesurée si possible, comparaison aux profils.</summary>
    private void ShowMemoryConfiguration()
    {
        var text = WindowsMemoryConfiguration.Describe(_memorySlots);
        if (_dramVoltage.Length > 0)
        {
            text += Environment.NewLine + Environment.NewLine + _dramVoltage;
        }

        if (_spdComparison is not null)
        {
            text += Environment.NewLine + Environment.NewLine + _spdComparison;
        }

        MemoryConfiguration = text;
    }

    /// <summary>Contrôleur qui n'a qu'une valeur pour tRCD et tRP : une seule ligne « tRCD / tRP » plutôt que deux.</summary>
    private static IEnumerable<MemoryTiming> SharedRcdRp(IntelMemoryReport report, IEnumerable<MemoryTiming> timings)
    {
        foreach (var timing in timings)
        {
            if (!report.RcdRpShared)
            {
                yield return timing;
            }
            else if (timing.Key == "tRCD")
            {
                yield return timing with { Key = "tRCD / tRP" };
            }
            else if (timing.Key != "tRP")
            {
                yield return timing;
            }
        }
    }

    private static string OnOff(bool value) => MemoryDetails.OnOff(value);

    private static string Mhz(double? value) => MemoryDetails.Mhz(value);

    private static string Volts(double? value) => MemoryDetails.VoltsIn(value, Culture);
}
