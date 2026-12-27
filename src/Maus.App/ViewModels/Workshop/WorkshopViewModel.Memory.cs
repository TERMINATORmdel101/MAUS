using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Maus.App.Appearance;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Memory;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Une ligne de la fiche Mémoire : nom, valeur, explication en infobulle.</summary>
public sealed class TimingRowViewModel(string key, string value, string? hint = null)
{
    /// <summary>Un timing : cycles, et parfois nanosecondes.</summary>
    public TimingRowViewModel(MemoryTiming timing)
        : this(timing.Key, ValueOf(timing), MemoryDetails.Describe(timing.Key))
    {
    }

    public override string ToString() => Key;

    public string Key { get; } = key;

    public string Value { get; } = value;

    public string? Hint { get; } = hint;

    private static string ValueOf(MemoryTiming timing) => (timing.Nanoseconds is { } ns
        ? T("{0} ({1:0.#} ns)", timing.Clocks, ns)
        : timing.Clocks?.ToString(CultureInfo.InvariantCulture) ?? "—")
        + (timing.Derived ? T(" (déduit)") : string.Empty);
}

/// <summary>Un bloc de lignes (réglages, tensions, timings primaires, secondaires ou tertiaires, ou un profil SPD).</summary>
public sealed class TimingBlockViewModel(string title, string? subtitle, IReadOnlyList<TimingRowViewModel> rows)
{
    public TimingBlockViewModel(string title, string? subtitle, IEnumerable<MemoryTiming> timings)
        : this(title, subtitle, timings.Select(t => new TimingRowViewModel(t)).ToList())
    {
    }

    public TimingBlockViewModel(string title, IReadOnlyList<TimingRowViewModel> rows)
        : this(title, null, rows)
    {
    }

    public override string ToString() => Title;

    public string Title { get; } = title;

    public string? Subtitle { get; } = subtitle;

    public IReadOnlyList<TimingRowViewModel> Rows { get; } = rows;

    /// <summary>Couleur du titre dans le tableau de la fiche Mémoire.</summary>
    public Tone Tone { get; init; } = Tone.Grey;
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
            DramChip.MakerAndDie(module) ?? T("fabricant inconnu"),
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
    private MemoryPanelViewModel? _memoryPanel;
    private MemoryPcIdentity? _memoryPc;
    private string _memoryNotes = string.Empty;
    private string _memoryConfiguration = string.Empty;
    private IReadOnlyList<MemorySlotConfiguration> _memorySlots = [];
    private MemoryDetailReport? _memoryReport;
    private ICommand? _readMemory;
    private ICommand? _copyMemory;

    public ObservableCollection<MemoryModuleViewModel> MemoryModules { get; } = [];

    /// <summary>Toutes les puces que MAUS connaît, pour les comparer ou en choisir : la liste ne dépend pas de la lecture.</summary>
    public IReadOnlyList<KnownChipsViewModel> KnownChips { get; } = [new("DDR5"), new("DDR4"), new("DDR3")];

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

    /// <summary>Le tableau de la dernière lecture ; <c>null</c> avant la première, ou si le contrôleur mémoire n'a pas répondu.</summary>
    public MemoryPanelViewModel? MemoryPanel
    {
        get => _memoryPanel;
        private set
        {
            if (SetProperty(ref _memoryPanel, value))
            {
                OnPropertyChanged(nameof(HasMemoryPanel));
            }
        }
    }

    public bool HasMemoryPanel => MemoryPanel is not null;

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
        (_memorySlots, _memoryPc) = await Task.Run(() => (WindowsMemoryConfiguration.Read(new WmiCimReader()), MemoryPcIdentity.Read(new WindowsRegistryReader())));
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
            Show(report, _memoryPc);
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

    /// <summary>Affiche une fiche lue. Les essais de pages lui donnent celle d'un PC inventé.</summary>
    internal void Show(MemoryDetailReport report, MemoryPcIdentity? pc)
    {
        Maus.Core.Diagnostics.Breadcrumbs.Add($"fiche mémoire : affichage ({report.Modules.Count} barrette(s), contrôleur {(report.Intel is null && report.Live is null ? "non lu" : "lu")})");
        _memoryReport = report;
        OnPropertyChanged(nameof(HasMemoryReport));
        MemoryModules.Clear();
        MemoryPanel = MemoryPanelViewModel.From(report, pc);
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
}
