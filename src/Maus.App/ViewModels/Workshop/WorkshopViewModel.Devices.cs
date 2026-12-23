using System.IO;
using System.Media;
using System.Net;
using System.Windows;
using System.Windows.Input;
using Maus.App.Views;
using Maus.Core.Modules.M18Network;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>
/// Atelier, onglet Tests : écran, clavier et souris, haut-parleurs, batterie, balade Wi-Fi (demande du porteur du 1/11/2026).
/// Rien de tout cela ne demande de droits ni ne passe par le moteur.
/// </summary>
public sealed partial class WorkshopViewModel
{
    private static readonly TimeSpan BatteryDuration = TimeSpan.FromMinutes(10);

    private ICommand? _openScreenTest;
    private ICommand? _openInputTest;
    private ICommand? _playLeft;
    private ICommand? _playRight;
    private ICommand? _playBoth;
    private ICommand? _startBattery;
    private ICommand? _stopBattery;
    private ICommand? _startWifiWalk;
    private ICommand? _stopWifiWalk;
    private SoundPlayer? _player;
    private CancellationTokenSource? _batteryStop;
    private CancellationTokenSource? _wifiStop;
    private InputTestWindow? _inputTest;
    private bool _wifiStoppedByHand;
    private string _deviceStatus = string.Empty;
    private string _batteryStatus = string.Empty;
    private string _wifiWalkStatus = string.Empty;
    private double[] _wifiSeries = [];

    public ICommand OpenScreenTestCommand => _openScreenTest ??= new AsyncCommand(() => new ScreenTestWindow().ShowDialog());

    public ICommand OpenInputTestCommand => _openInputTest ??= new AsyncCommand(OpenInputTest);

    public ICommand PlayLeftCommand => _playLeft ??= new AsyncCommand(() => Play(true, false, T("Le son vient-il seulement de la gauche ?")));

    public ICommand PlayRightCommand => _playRight ??= new AsyncCommand(() => Play(false, true, T("Le son vient-il seulement de la droite ?")));

    public ICommand PlayBothCommand => _playBoth ??= new AsyncCommand(() => Play(true, true, T("Le son vient-il des deux côtés ?")));

    // Une commande reste occupée tant que son action dure : l'arrêt a donc la sienne.
    public ICommand StartBatteryCommand => _startBattery ??= new AsyncCommand(MeasureBatteryAsync);

    public ICommand StopBatteryCommand => _stopBattery ??= new AsyncCommand(() => _batteryStop?.Cancel());

    public ICommand StartWifiWalkCommand => _startWifiWalk ??= new AsyncCommand(WalkWifiAsync);

    public ICommand StopWifiWalkCommand => _stopWifiWalk ??= new AsyncCommand(() =>
    {
        _wifiStoppedByHand = true;
        _wifiStop?.Cancel();
    });

    /// <summary>
    /// Ouvre le test du clavier et de la souris, ou le ramène devant s'il est déjà ouvert : Windows n'envoie le rythme de la souris qu'à une
    /// fenêtre par programme (Microsoft Learn, « RegisterRawInputDevices »).
    /// </summary>
    internal void OpenInputTest()
    {
        if (_inputTest is { } open)
        {
            if (open.WindowState == WindowState.Minimized)
            {
                open.WindowState = WindowState.Normal;
            }

            open.Activate();
            return;
        }

        var window = new InputTestWindow();
        window.Closed += (_, _) => _inputTest = null;
        _inputTest = window;
        window.Show();
    }

    public bool IsBatteryMeasuring => _batteryStop is not null;

    public bool IsNotBatteryMeasuring => !IsBatteryMeasuring;

    public bool IsWifiWalking => _wifiStop is not null;

    public bool IsNotWifiWalking => !IsWifiWalking;

    /// <summary>Lecture de la batterie ; remplaçable pour les tests.</summary>
    internal Func<BatteryProbe.State> ReadBattery { get; init; } = BatteryProbe.Read;

    /// <summary>Heure et pause de la mesure de la batterie ; remplaçables pour les tests.</summary>
    internal Func<DateTimeOffset> BatteryClock { get; init; } = () => DateTimeOffset.Now;

    internal Func<TimeSpan, CancellationToken, Task> BatteryPause { get; init; } = Task.Delay;

    /// <summary>Une balade oubliée s'arrête d'elle-même au bout de cette durée, choisie par MAUS ; remplaçable pour les tests.</summary>
    internal TimeSpan WifiWalkLimit { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Lecture du signal Wi-Fi ; remplaçable pour les tests.</summary>
    internal IWifiSource WifiSignal { get; init; } = new WindowsWifiSource();

    /// <summary>Adresse de la box ; remplaçable pour les tests.</summary>
    internal Func<IPAddress?> ReadGateway { get; init; } = ConnectionTest.DefaultGateway;

    /// <summary>
    /// Ce PC a-t-il sa propre batterie ? Un onduleur branché en USB n'en est pas une. L'accueil donne sa réponse, qui peut changer après
    /// un audit (<see cref="RefreshBattery"/>) ; remplaçable pour les tests.
    /// </summary>
    internal Func<bool> HasOwnBattery { get; init; } = () => BatteryProbe.Read().HasBattery && !BatteryProbe.LooksLikeUps();

    public bool ShowBatteryTest => ShowDeviceTests && HasOwnBattery();

    /// <summary>Un audit vient de dire si ce PC est fixe ou portable : la mesure de l'autonomie et la carte « Batterie » suivent.</summary>
    internal void RefreshBattery()
    {
        OnPropertyChanged(nameof(ShowBatteryTest));
        if (_shownInventory is { Inventory.Batteries.Count: 0 } shown && Components.Any(c => c.Letter == ComponentCardViewModel.BatteryLetter) != HasOwnBattery())
        {
            ShowInventory(shown.Inventory, shown.Limits, shown.Spd, shown.Access);
        }
    }

    /// <summary>Ligne de la tuile « Écran et périphériques ».</summary>
    public string DeviceStatus
    {
        get => _deviceStatus;
        private set => SetProperty(ref _deviceStatus, value);
    }

    public string BatteryStatus
    {
        get => _batteryStatus;
        private set => SetProperty(ref _batteryStatus, value);
    }

    public string WifiWalkStatus
    {
        get => _wifiWalkStatus;
        private set => SetProperty(ref _wifiWalkStatus, value);
    }

    public double[] WifiSeries
    {
        get => _wifiSeries;
        private set
        {
            if (SetProperty(ref _wifiSeries, value))
            {
                OnPropertyChanged(nameof(HasWifiCurve));
            }
        }
    }

    /// <summary>Une courbe demande deux mesures : avant, sa place n'est pas gardée.</summary>
    public bool HasWifiCurve => WifiSeries.Length > 1;

    private void Play(bool left, bool right, string question)
    {
        _player?.Dispose();
        _player = new SoundPlayer(new MemoryStream(TestTone.Wave(left, right)));
        _player.Play();
        DeviceStatus = question;
    }

    private void SetBatteryStop(CancellationTokenSource? stop)
    {
        _batteryStop = stop;
        OnPropertyChanged(nameof(IsBatteryMeasuring));
        OnPropertyChanged(nameof(IsNotBatteryMeasuring));
    }

    private void SetWifiStop(CancellationTokenSource? stop)
    {
        _wifiStop = stop;
        OnPropertyChanged(nameof(IsWifiWalking));
        OnPropertyChanged(nameof(IsNotWifiWalking));
    }

    private async Task MeasureBatteryAsync()
    {
        var start = ReadBattery();
        if (start.OnBattery != true || start.Percent is not { } first)
        {
            BatteryStatus = T("Débranchez le chargeur, puis relancez la mesure.");
            return;
        }

        using var stop = new CancellationTokenSource();
        SetBatteryStop(stop);
        var began = BatteryClock();
        try
        {
            while (BatteryClock() - began < BatteryDuration)
            {
                BatteryStatus = T("Mesure en cours : {0:0} s sur {1:0} s. Utilisez le PC normalement.", (BatteryClock() - began).TotalSeconds, BatteryDuration.TotalSeconds);
                var before = BatteryClock();
                await BatteryPause(TimeSpan.FromSeconds(5), stop.Token);
                if (SleptBetween(before, BatteryClock()))
                {
                    BatteryStatus = T("Le PC s'est mis en veille : mesure arrêtée. Relancez-la.");
                    return;
                }

                if (ReadBattery().OnBattery != true)
                {
                    BatteryStatus = T("Le chargeur a été rebranché : mesure arrêtée.");
                    return;
                }
            }

            var last = ReadBattery().Percent ?? first;
            BatteryStatus = BatteryText(first, last, BatteryClock() - began);
        }
        catch (OperationCanceledException)
        {
            BatteryStatus = T("Mesure arrêtée.");
        }
        finally
        {
            SetBatteryStop(null);
            SayEnd(BatteryStatus);
        }
    }

    /// <summary>Autonomie en heures entières : la charge n'est connue qu'au pour cent près, un chiffre plus fin serait faux.</summary>
    internal static string BatteryText(int first, int last, TimeSpan elapsed)
    {
        if (BatteryProbe.Remaining(first, last, elapsed) is not var (least, most) || (most is null && least < TimeSpan.FromHours(1)))
        {
            return T("La batterie n'a pas assez baissé en 10 minutes pour estimer l'autonomie.");
        }

        var from = (int)least.TotalHours;
        if (most is not { } longest)
        {
            return T("{0} % → {1} % en 10 minutes. Autonomie restante estimée : plus de {2} h, au même rythme. La baisse est trop faible pour être plus précis.", first, last, from);
        }

        var to = Math.Max(1, (int)Math.Ceiling(longest.TotalHours));
        return from == 0
            ? T("{0} % → {1} % en 10 minutes. Autonomie restante estimée : moins de {2} h, au même rythme.", first, last, to)
            : T("{0} % → {1} % en 10 minutes. Autonomie restante estimée : entre {2} et {3} h, au même rythme.", first, last, from, to);
    }

    /// <summary>Une pause de 5 secondes qui en a duré plus de 60 : le PC dormait, l'autonomie calculée serait fausse.</summary>
    internal static bool SleptBetween(DateTimeOffset before, DateTimeOffset after) => after - before > TimeSpan.FromMinutes(1);

    private async Task WalkWifiAsync()
    {
        using var stop = new CancellationTokenSource(WifiWalkLimit);
        _wifiStoppedByHand = false;
        SetWifiStop(stop);
        var pinger = new SystemPinger();
        var series = new List<double>();
        try
        {
            var gateway = await Task.Run(ReadGateway, stop.Token);
            while (true)
            {
                var reading = await Task.Run(WifiSignal.Read, stop.Token);
                if (reading.Link is not { } link)
                {
                    WifiWalkStatus = reading.LocationDenied
                        ? T("Windows refuse de donner le signal : autorisez la localisation dans les Paramètres de Windows.")
                        : T("Pas de connexion Wi-Fi active sur ce PC.");
                    return;
                }

                series.Add(link.SignalPercent);
                if (series.Count > 180)
                {
                    series.RemoveAt(0);
                }

                WifiSeries = [.. series];
                var ping = gateway is IPAddress address ? await pinger.PingAsync(address, TimeSpan.FromSeconds(1), stop.Token) : null;
                WifiWalkStatus = ping is { } ms
                    ? T("Signal : {0} %. Réponse de la box : {1:0} ms. Marchez, la courbe suit.", link.SignalPercent, ms)
                    : T("Signal : {0} %. La box ne répond pas pour l'instant. Marchez, la courbe suit.", link.SignalPercent);
                await Task.Delay(TimeSpan.FromSeconds(1), stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Le bouton, la fermeture de MAUS ou la durée atteinte : la même exception.
            WifiWalkStatus = _wifiStoppedByHand || _stopped
                ? T("Balade terminée.")
                : T("Balade terminée au bout de {0:0} minutes.", WifiWalkLimit.TotalMinutes);
        }
        finally
        {
            SetWifiStop(null);
        }
    }
}
