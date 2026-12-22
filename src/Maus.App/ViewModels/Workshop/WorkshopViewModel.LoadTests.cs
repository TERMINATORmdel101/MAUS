using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Maus.Core.Follow;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Atelier, onglet Tests : refroidissement, charge combinée et vraie capacité d'une clé USB (demande du porteur du 1/11/2026).</summary>
public sealed partial class WorkshopViewModel
{
    private static readonly TimeSpan CoolingLoad = TimeSpan.FromMinutes(5);

    private ICommand? _startCooling;
    private ICommand? _startCombined;
    private ICommand? _startUsb;
    private string _coolingStatus = string.Empty;
    private string _combinedStatus = string.Empty;
    private string _usbStatus = string.Empty;
    private double _usbProgress;
    private TestOption<string>? _removableDrive;

    public ICommand StartCoolingCommand => _startCooling ??= new AsyncCommand(RunCoolingTestAsync);

    public ICommand StartCombinedCommand => _startCombined ??= new AsyncCommand(RunCombinedTestAsync);

    public ICommand StartUsbCommand => _startUsb ??= new AsyncCommand(RunUsbTestAsync);

    public string CoolingStatus
    {
        get => _coolingStatus;
        private set
        {
            SetProperty(ref _coolingStatus, value);
            ActiveStatus = value;
        }
    }

    public string CombinedStatus
    {
        get => _combinedStatus;
        private set
        {
            SetProperty(ref _combinedStatus, value);
            ActiveStatus = value;
        }
    }

    public string UsbStatus
    {
        get => _usbStatus;
        private set
        {
            SetProperty(ref _usbStatus, value);
            ActiveStatus = value;
        }
    }

    public double UsbProgress
    {
        get => _usbProgress;
        private set
        {
            SetProperty(ref _usbProgress, value);
            ActiveProgress = value;
        }
    }

    public ObservableCollection<TestOption<string>> RemovableDrives { get; } = [];

    public TestOption<string>? RemovableDrive
    {
        get => _removableDrive;
        set => SetProperty(ref _removableDrive, value);
    }

    /// <summary>
    /// Message du bouton « Enregistrer le contrôle technique », dans la carte du bilan. Jamais dans <see cref="FullCheckLines"/> :
    /// le rapport recopie ces lignes comme des résultats de tests.
    /// </summary>
    public string CheckHint
    {
        get => _checkHint;
        private set
        {
            if (SetProperty(ref _checkHint, value))
            {
                OnPropertyChanged(nameof(HasCheckHint));
            }
        }
    }

    private string _checkHint = string.Empty;

    public bool HasCheckHint => CheckHint.Length > 0;

    /// <param name="saved">Le document que cette phrase dit enregistré ; <c>null</c> pour toute autre réponse.</param>
    public void ShowCheckHint(string text, string? saved = null)
    {
        CheckHint = text;
        SavedCheck = saved;
        OnPropertyChanged(nameof(HasSavedCheck));
    }

    /// <summary>Le contrôle technique dont <see cref="CheckHint"/> donne l'emplacement ; <c>null</c> sinon.</summary>
    internal string? SavedCheck { get; private set; }

    public bool HasSavedCheck => SavedCheck is not null;

    private double? CpuDegrees() => Live.Samples.LastOrDefault()?.CpuTemperatureC;

    private async Task RunCoolingTestAsync()
    {
        if (Busy)
        {
            return;
        }

        if (!await CanReadCpuTemperatureAsync())
        {
            CoolingStatus = _coolingRefusal = NoCoolingMeasure();
            return;
        }

        if (!_confirm(T("Lancer le test de refroidissement ?"), Maus.Core.Reporting.ConfirmationText.Build(
            T("30 secondes au repos, 5 minutes de charge sur tous les cœurs, puis jusqu'à 2 minutes de retour au calme : ne lancez rien d'autre pendant ce temps."),
            T("Le PC chauffera et ses ventilateurs accéléreront. Le test s'arrête tout seul si une température devient trop haute.") + TemperatureCaveat())))
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        var (idle, load) = (new List<double>(), new List<double>());
        var after = new List<(double Seconds, double C)>();
        var errors = 0;
        var started = DateTimeOffset.Now;

        // Lu une seule fois par test, à sa fin ou à son arrêt.
        Task<WheaCount?> HardwareErrorsAsync() => Task.Run(() => ReadHardwareErrors(started));
        try
        {
            await StartTestAsync(cancellation, TestTrace.Cooling);
            CoolingStatus = T("Mesure au repos…");
            await Collect(idle, CoolingRest, cancellation.Token);
            if (idle.Count == 0)
            {
                Report(TestOutcome.Incomplete);
                CoolingStatus = _coolingRefusal = NoCoolingMeasure();
                return;
            }

            CoolingStatus = T("Charge en cours : 5 minutes…");
            var progress = new Progress<CpuTestProgress>(p => ActiveProgress = Math.Min(100, 100 * p.Elapsed.TotalSeconds / CoolingLoad.TotalSeconds));
            // Toujours la charge « Automatique » : deux tests ne se comparent qu'à la même charge.
            var running = RunCpuLoad(new CpuTestOptions(CoolingLoad, Environment.ProcessorCount, CpuStressMode.Automatic), progress, _watchdog.AbortReason, cancellation.Token);
            while (!running.IsCompleted)
            {
                await Collect(load, TimeSpan.FromSeconds(2), CancellationToken.None);
            }

            var result = await running;
            errors = result.Errors;
            if (result.Aborted)
            {
                var noted = await HardwareErrorsAsync();
                Report(TestOutcome.Stopped, errorsFound: errors > 0 || HasErrors(noted));
                CoolingStatus = T("Test interrompu : {0}", result.AbortReason) + ErrorsBeforeStop(errors) + HardwareErrorsNote(noted);
                return;
            }

            CoolingStatus = T("Retour au calme…");
            var began = DateTimeOffset.Now;
            var (lastRead, afterGap) = (began, false);
            while (DateTimeOffset.Now - began < CoolingCalm && !cancellation.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellation.Token);
                // Une mesure ancienne n'est pas la température du moment : les mesures peuvent s'être arrêtées depuis la charge.
                if (Live.Samples.LastOrDefault() is { CpuTemperatureC: { } now } sample && DateTimeOffset.Now - sample.At <= CoolingGrace)
                {
                    (lastRead, afterGap) = (sample.At, sample.At - lastRead > CoolingGrace);
                    after.Add(((DateTimeOffset.Now - began).TotalSeconds, now));
                    if (now <= idle.Average() + CoolingResult.CalmMarginC)
                    {
                        break;
                    }
                }
            }

            var hardwareErrors = await HardwareErrorsAsync();
            if (CoolingResult.From(idle, load, after) is not { } cooling)
            {
                Report(errors > 0 || HasErrors(hardwareErrors) ? TestOutcome.Problem : TestOutcome.Incomplete);
                CoolingStatus = ((errors > 0 ? T("INSTABLE : {0} erreur(s) de calcul. Revenez aux réglages d'origine du BIOS (overclocking, tension) et vérifiez le refroidissement.", errors) : string.Empty)
                    + HardwareErrorsNote(hardwareErrors) + (errors > 0 ? string.Empty : HardwareErrorsAdvice(hardwareErrors))
                    + " " + T("MAUS n'a pas pu lire la température pendant la charge : pas de résultat.")).TrimStart();
                return;
            }

            // Calme trouvé après une coupure de la lecture : il a pu revenir pendant celle-ci, sa durée n'a pas été mesurée.
            var calmUndated = afterGap && cooling.BackInSeconds is not null;
            if (calmUndated)
            {
                cooling = cooling with { BackInSeconds = null };
            }

            // Le carnet de santé garde chaque test, daté ; il reprend l'ancien chiffre sans date de cooling.txt.
            var log = HealthLogStore.CreateDefault();
            var limit = ThermalRules.CpuLimit(Live.Samples.LastOrDefault()?.CpuTjMaxC, Live.CpuMaxC);
            var finished = DateTimeOffset.Now;
            var previous = await Task.Run(log.LastCooling);
            var kept = await Task.Run(() =>
            {
                try
                {
                    log.AddCooling(cooling, finished, limit);
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            });
            // Lue jusqu'au bout du retour au calme : sinon, MAUS ne sait pas s'il a eu lieu.
            var calmRead = !calmUndated && after.Count > 0 && after[^1].Seconds >= (CoolingCalm - CoolingGrace).TotalSeconds;
            var (outcome, text) = CoolingVerdict(cooling, result, limit, previous, hardwareErrors, calmRead);
            Report(outcome);
            CoolingStatus = text
                + (kept ? string.Empty : " " + T("Ce résultat n'a pas pu être noté dans le carnet de santé."));
        }
        catch (OperationCanceledException)
        {
            var noted = await HardwareErrorsAsync();
            Report(TestOutcome.Stopped, errorsFound: errors > 0 || HasErrors(noted));
            CoolingStatus = T("Test interrompu.") + ErrorsBeforeStop(errors) + HardwareErrorsNote(noted);
        }
        finally
        {
            await StopTestAsync();
        }
    }

    /// <summary>
    /// Température du processeur lisible, demandée avant la question et l'attente au repos. Avec PawnIO, la première valeur n'arrive
    /// qu'après quelques mesures : MAUS l'attend un court moment (<see cref="CoolingWait"/>). Le résultat du test précédent reste affiché
    /// tant qu'un nouveau test n'a pas commencé.
    /// </summary>
    private async Task<bool> CanReadCpuTemperatureAsync()
    {
        // Un ancien refus n'est pas un résultat : la température est peut-être lue maintenant.
        var shown = CoolingStatus == _coolingRefusal ? string.Empty : CoolingStatus;
        await WithPreparingAsync(async () =>
        {
            // Compté après la première mesure, qui ouvre les capteurs et peut être lente.
            await SampleLiveAsync();
            var end = DateTimeOffset.Now + CoolingWait;
            while (CpuDegrees() is null && DateTimeOffset.Now < end && CpuTemperatureState() is CpuTemperatureWatch.Pending or CpuTemperatureWatch.NoTemperature)
            {
                CoolingStatus = T("Lecture de la température du processeur…");
                await Task.Delay(TimeSpan.FromSeconds(1));
                await SampleLiveAsync();
            }
        });
        CoolingStatus = shown;
        return CpuDegrees() is not null;
    }

    /// <summary>Attente la plus longue de la température, après la première mesure ; remplaçable pour les tests.</summary>
    internal TimeSpan CoolingWait { get; init; } = ThermalWatchdog.Grace;

    /// <summary>Mesure au repos avant la charge ; remplaçable pour les tests.</summary>
    internal TimeSpan CoolingRest { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Retour au calme le plus long, après la charge ; remplaçable pour les tests.</summary>
    internal TimeSpan CoolingCalm { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Âge d'une mesure, ou écart entre deux mesures, au-delà duquel le retour au calme n'est plus suivi ; remplaçable pour les tests.</summary>
    internal TimeSpan CoolingGrace { get; init; } = ThermalWatchdog.Grace;

    /// <summary>Dernier refus affiché faute de température.</summary>
    private string? _coolingRefusal;

    /// <summary>Pourquoi le test de refroidissement ne peut rien mesurer : pilote absent, droits manquants, ou installé mais muet en ce moment.</summary>
    private string NoCoolingMeasure() => CpuTemperatureState() switch
    {
        CpuTemperatureWatch.NoDriver => T("MAUS ne lit pas la température du processeur sur ce PC : ce test ne peut rien mesurer. Les capteurs avancés (PawnIO) peuvent la donner."),
        CpuTemperatureWatch.NoRights => T("MAUS ne lit pas la température du processeur en ce moment, car il est en mode limité : ce test ne peut rien mesurer. Cliquez sur « Toutes les fonctionnalités », en haut de la fenêtre, puis recommencez."),
        _ => T("MAUS ne lit pas la température du processeur en ce moment : ce test ne peut rien mesurer. Regardez l'état des capteurs avancés dans l'onglet En direct, puis recommencez."),
    };

    /// <summary>
    /// Verdict du refroidissement : une erreur de calcul est un problème, et une erreur matérielle notée par Windows suit les règles du test
    /// du processeur (<see cref="CpuVerdict"/>). Un processeur monté à sa limite de température ne vaut ni réussite ni problème : c'est
    /// normal en pleine charge sur certains modèles, et l'écart mesuré est alors plafonné.
    /// </summary>
    /// <param name="limitC">Limite de température du processeur, si elle est connue.</param>
    /// <param name="previous">Dernier test noté avant celui-ci.</param>
    /// <param name="hardwareErrors"><c>null</c> si le journal n'a pas pu être lu.</param>
    /// <param name="calmRead">La température a été lue pendant tout le retour au calme : sans cela, sa durée est inconnue.</param>
    internal static (TestOutcome Outcome, string Text) CoolingVerdict(CoolingResult cooling, CpuTestResult cpu, int? limitC, HealthLogEntry? previous, WheaCount? hardwareErrors, bool calmRead = true)
    {
        ArgumentNullException.ThrowIfNull(cooling);
        ArgumentNullException.ThrowIfNull(cpu);

        var note = HardwareErrorsNote(hardwareErrors);
        if (!cpu.Verified)
        {
            return (HasErrors(hardwareErrors) ? TestOutcome.Problem : TestOutcome.Incomplete, T("Le test n'a rien vérifié (durée trop courte, ou arrêt dès le début) : pas de verdict.") + note);
        }

        var measured = T("Au repos {0:0} °C, pic à {1:0} °C : +{2:0} °C.", cooling.IdleC, cooling.PeakC, cooling.RiseC)
            + " " + (cooling.BackInSeconds is { } back ? T("Revenu au calme en {0:0} s.", back)
                : calmRead ? T("Pas revenu au calme en 2 minutes.")
                : T("La température n'a plus été lue pendant le retour au calme : MAUS ne peut pas dire en combien de temps le processeur a refroidi."));
        if (cpu.Errors > 0)
        {
            return (TestOutcome.Problem, T("INSTABLE : {0} erreur(s) de calcul. Revenez aux réglages d'origine du BIOS (overclocking, tension) et vérifiez le refroidissement.", cpu.Errors) + note + " " + measured);
        }

        if (HasErrors(hardwareErrors))
        {
            return (TestOutcome.Problem, T("Aucune erreur de calcul en {0:0} s.", cpu.Duration.TotalSeconds) + note + HardwareErrorsAdvice(hardwareErrors) + " " + measured);
        }

        // Journal illisible : la mesure reste affichée, sans coche verte ni fausse alerte.
        var unread = hardwareErrors is null ? HardwareErrorsAdvice(null) : string.Empty;
        if (cooling.AtLimit(limitC) == true)
        {
            return (TestOutcome.Incomplete, measured + " " + T("Le processeur est monté à sa limite de température ({0:0} °C sur {1} °C) : il ralentit alors de lui-même pour se protéger. C'est normal en pleine charge pour certains modèles récents ; sinon, vérifiez le ventilateur et la poussière. À cette limite, l'écart ne dit plus si le refroidissement est bon : MAUS ne donne pas de verdict et ne compare pas ce test aux autres.", cooling.PeakC, limitC) + unread);
        }

        var again = T("Refaites ce test plus tard : c'est la comparaison qui parle.");
        var comparison = previous is not { Cooling: { } last } ? again
            : last.JudgedWith(limitC).IsComparable ? T("La dernière fois, le {0:d} : +{1:0} °C.", previous.At.LocalDateTime, last.RiseC) + " " + T("La température de la pièce compte aussi.")
            : T("Le test du {0:d} ne se compare pas à celui-ci : il avait atteint la limite de température, ou MAUS ne notait pas encore ce détail.", previous.At.LocalDateTime) + " " + again;
        return (hardwareErrors is null ? TestOutcome.Incomplete : TestOutcome.Good,
            measured + " " + comparison + (limitC is null ? " " + HealthLogSummary.UnknownLimitNote : string.Empty) + unread);
    }

    private async Task Collect(List<double> into, TimeSpan during, CancellationToken cancellationToken)
    {
        var end = DateTimeOffset.Now + during;
        while (DateTimeOffset.Now < end)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            if (CpuDegrees() is { } degrees)
            {
                into.Add(degrees);
            }
        }
    }

    private async Task RunCombinedTestAsync()
    {
        if (Busy)
        {
            return;
        }

        // Liste pas encore lue, ou lecture sans réponse : relue ici, comme pour le test de la mémoire vidéo.
        if (VramAdapter is null)
        {
            await WithPreparingAsync(LoadGpuAdaptersAsync);
        }

        if (VramAdapter?.Value is not { } adapter)
        {
            // « Aucune carte » seulement si la liste a été lue ; sinon la raison que la lecture vient d'écrire.
            CombinedStatus = _noDedicatedGpu ? T("Aucune carte graphique testable sur ce PC.") : ShownText.For(_noCardReason)!;
            return;
        }

        // 1 Go, plafonné comme le test de la mémoire vidéo : sur une carte presque pleine ou à petite mémoire, Windows placerait
        // le reste en mémoire partagée, et ce ne serait plus la mémoire de la carte qui serait testée.
        var bytes = Math.Min(VramSizes[2].Value, VramTest.MaximumBytes(adapter.DedicatedBytes, AvailableVideoMemory(adapter)));
        await SampleBeforeTestAsync();
        if (!_confirm(T("Lancer la charge combinée ?"), Maus.Core.Reporting.ConfirmationText.Build(
            T("Pendant 5 minutes, tous les cœurs du processeur travaillent à 100 % pendant que MAUS écrit et relit {0:0.0} Go de mémoire vidéo.", bytes / 1073741824.0),
            T("Le PC chauffera et ses ventilateurs accéléreront. Le test s'arrête tout seul si une température devient trop haute.") + HeavyWarning(CpuMode) + TemperatureCaveat() + GraphicsCaveat(adapter.Name))))
        {
            return;
        }

        await RunGuardedTestAsync(TestTrace.Combined, status => CombinedStatus = status, async cancellationToken =>
        {
            CombinedStatus = T("Charge combinée en cours : 5 minutes…");
            var started = DateTimeOffset.Now;
            var progress = new Progress<CpuTestProgress>(p => ActiveProgress = Math.Min(100, 100 * p.Elapsed.TotalSeconds / CoolingLoad.TotalSeconds));
            var cpu = RunCpuLoad(new CpuTestOptions(CoolingLoad, Environment.ProcessorCount, CpuMode.Value), progress, _watchdog.AbortReason, cancellationToken);
            var memory = new CombinedVramTally();
            while (!cpu.IsCompleted)
            {
                var round = await VramTest.RunAsync(_gpuProvider, adapter, new VramTestOptions(bytes), null, _watchdog.AbortReason, cancellationToken);
                if (!memory.Add(round, stopping: cancellationToken.IsCancellationRequested || _watchdog.AbortReason() is not null))
                {
                    break;
                }

                if (memory.FailuresInARow > 0)
                {
                    // Une seconde chance, après une courte pause (pilote qui se rétablit) ; jamais d'exception à l'arrêt.
                    await Task.WhenAny(cpu, Task.Delay(CombinedVramTally.RetryDelay, cancellationToken));
                }
            }

            var result = await cpu;
            var hardwareErrors = await Task.Run(() => ReadHardwareErrors(started));
            var (outcome, text) = CombinedVerdict(result, memory, hardwareErrors);
            Report(outcome, errorsFound: result.Errors + memory.Errors > 0 || HasErrors(hardwareErrors));
            CombinedStatus = text;
        });
    }

    /// <summary>
    /// Verdict de la charge combinée (0.8.8) : une mémoire vidéo qui n'a pas pu être testée le dit, et ne vaut ni réussite ni
    /// erreur ; avant, un passage refusé par la carte comptait comme réussi, et une carte pleine comme une erreur. Une erreur matérielle
    /// notée par Windows suit les règles du test du processeur (<see cref="CpuVerdict"/>). Un processeur qui n'a vérifié aucun calcul
    /// n'est ni réussi ni en erreur : le résultat est incomplet.
    /// </summary>
    /// <param name="hardwareErrors"><c>null</c> si le journal n'a pas pu être lu.</param>
    internal static (TestOutcome Outcome, string Text) CombinedVerdict(CpuTestResult cpu, CombinedVramTally memory, WheaCount? hardwareErrors)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(memory);

        var failure = memory.Failure ?? "?";
        var note = HardwareErrorsNote(hardwareErrors);
        if (cpu.Aborted)
        {
            return (TestOutcome.Stopped, T("Test interrompu : {0}", cpu.AbortReason) + ErrorsBeforeStop(cpu.Errors + memory.Errors) + note);
        }

        var vram = memory.State switch
        {
            CombinedVramState.Errors => T("avec erreurs"),
            CombinedVramState.NotTested => T("non testée ({0})", failure),
            _ => T("sans erreur"),
        };
        if (!cpu.Verified && memory.State != CombinedVramState.Errors)
        {
            var seen = memory.State == CombinedVramState.Partial
                ? T("Le processeur n'a vérifié aucun calcul pendant la charge combinée : pas de verdict. Mémoire vidéo sans erreur, mais la carte graphique a refusé de continuer {0} fois ({1}). Relancez le test.", memory.Failures, failure)
                : T("Le processeur n'a vérifié aucun calcul pendant la charge combinée : pas de verdict. Mémoire vidéo : {0}. Relancez le test.", vram);
            return (HasErrors(hardwareErrors) ? TestOutcome.Problem : TestOutcome.Incomplete,
                seen + note + HardwareErrorsAdvice(hardwareErrors));
        }

        if (!cpu.Stable || memory.State == CombinedVramState.Errors)
        {
            var processor = !cpu.Verified ? T("non vérifié") : cpu.Stable ? T("sans erreur") : T("avec erreurs");
            return (TestOutcome.Problem, T("ERREURS pendant la charge combinée : processeur {0}, mémoire vidéo {1}. Revenez aux réglages d'origine et vérifiez le refroidissement et l'alimentation.", processor, vram) + note);
        }

        if (HasErrors(hardwareErrors))
        {
            var calculated = memory.State switch
            {
                CombinedVramState.NotTested => T("Aucune erreur de calcul du processeur. La mémoire vidéo n'a pas pu être testée ({0}).", failure),
                CombinedVramState.Partial => T("Aucune erreur de calcul du processeur ni de la mémoire vidéo, mais la carte graphique a refusé de continuer {0} fois ({1}).", memory.Failures, failure),
                _ => T("Aucune erreur de calcul du processeur ni de la mémoire vidéo."),
            };
            return (TestOutcome.Problem, calculated + note + HardwareErrorsAdvice(hardwareErrors));
        }

        var unread = hardwareErrors is null ? HardwareErrorsAdvice(null) : string.Empty;
        return memory.State switch
        {
            CombinedVramState.NotTested => (TestOutcome.Incomplete, T("Processeur sans erreur, mais la mémoire vidéo n'a pas pu être testée ({0}) : la charge n'a pas été combinée, donc pas de verdict. Fermez les jeux et applications 3D, puis relancez le test.", failure) + unread),
            CombinedVramState.Partial => (TestOutcome.Incomplete, T("Processeur et mémoire vidéo sans erreur, mais la carte graphique a refusé de continuer {0} fois ({1}) : la charge n'a été combinée qu'une partie du temps, donc pas de verdict complet. Si l'écran est devenu noir un instant, le pilote a été réinitialisé, ce qui peut venir d'une instabilité sous charge : relancez le test, et si cela se répète, revenez aux réglages d'origine.", memory.Failures, failure) + unread),
            _ when hardwareErrors is null => (TestOutcome.Incomplete, T("Aucune erreur de calcul du processeur ni de la mémoire vidéo.") + unread),
            // VramTest n'envoie à la carte que des copies par le bus : ce verdict ne dit rien de sa puissance de calcul.
            _ => (TestOutcome.Good, T("Aucune erreur en 5 minutes de charge combinée.") + " " + T("La carte graphique n'a fait que des copies de mémoire : pour l'éprouver, lancez aussi le benchmark.")),
        };
    }

    private async Task RunUsbTestAsync()
    {
        if (Busy)
        {
            return;
        }

        // Occupé dès le clic : la lecture des lecteurs et la confirmation prennent du temps, aucun autre test ne doit partir.
        await WithPreparingAsync(UsbTestAsync);
    }

    private async Task UsbTestAsync()
    {
        // Relu au clic : la clé a pu être branchée, ou retirée, depuis l'ouverture de la tuile.
        var chosen = RemovableDrive?.Value;
        await ReadDrivesAsync();
        if (RemovableDrive?.Value is not { } root)
        {
            UsbStatus = T("Branchez une clé USB, puis recommencez.");
            return;
        }

        var (space, existing, leftovers) = await Task.Run(() => (RealCapacityTest.Space(root), RealCapacityTest.ExistingEntries(root), RealCapacityTest.Leftovers(root).Count));
        if ((chosen is not null && chosen != root) || space is not { } volume)
        {
            // La clé choisie n'est plus là : jamais une autre à sa place sans un nouveau clic.
            UsbStatus = T("Ce support ne répond plus : vérifiez qu'il est toujours branché, puis recommencez.");
            return;
        }

        var bytes = volume.Testable;
        if (bytes <= 0)
        {
            UsbStatus = T("Pas assez de place libre sur ce support.");
            return;
        }

        var (title, question) = UsbConfirmation(root, bytes, volume.Total, existing, leftovers);
        if (!_confirm(title, question))
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        try
        {
            await StartTestAsync(cancellation, TestTrace.Usb);
            var progress = new Progress<CapacityProgress>(p =>
            {
                UsbProgress = p.Writing ? 50.0 * p.Bytes / p.Total : 50 + (50.0 * p.Bytes / Math.Max(1, p.Total));
                UsbStatus = p.Writing ? T("Écriture : {0} sur {1}", FormatSize(p.Bytes), FormatSize(p.Total)) : T("Relecture : {0} sur {1}", FormatSize(p.Bytes), FormatSize(p.Total));
            });
            var result = await RealCapacityTest.RunAsync(root, bytes, progress, cancellation.Token);
            var (outcome, text) = UsbVerdict(result, bytes, volume.Total);
            Report(outcome);
            UsbStatus = text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UsbStatus = T("Le test n'a pas pu se dérouler : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            ReportFailure(UsbStatus);
        }
        finally
        {
            await StopTestAsync();
        }
    }

    /// <summary>
    /// Confirmation du test de la clé (0.8.7.1) : il ne touche pas aux fichiers présents, mais sur une clé contrefaite, remplir la place libre
    /// peut les abîmer. Elle le dit toujours, et, si la clé contient déjà des fichiers, la question porte sur eux.
    /// </summary>
    /// <param name="total">Taille annoncée par le volume : si la place libre en est loin, la question dit que le test ne la prouvera pas.</param>
    /// <param name="existing">Fichiers et dossiers déjà sur la clé ; <c>-1</c> si la racine n'a pas pu être lue.</param>
    /// <param name="leftovers">Fichiers laissés par un test interrompu, retirés au début du test.</param>
    internal static (string Title, string Text) UsbConfirmation(string root, long bytes, long total, int existing, int leftovers)
    {
        var what = T("MAUS va écrire {0} sur {1}, tout relire, puis retirer ses fichiers. Cela peut durer longtemps sur une clé lente.", FormatSize(bytes), root);
        if (!CoversTheVolume(bytes, total))
        {
            what += " " + T("Ce volume annonce {0} : même sans erreur, ce test ne prouvera pas cette capacité. Pour la vérifier, videz d'abord la clé.", FormatSize(total));
        }

        if (leftovers > 0)
        {
            what += " " + T("Les fichiers MAUS-capacite laissés par un test interrompu seront retirés d'abord.");
        }

        var risk = T("MAUS n'ouvre pas vos fichiers, mais une clé contrefaite peut écrire par-dessus ce qu'elle contient déjà quand on remplit sa place libre : ses fichiers peuvent devenir illisibles. Utilisez une clé vide, ou copiez d'abord ses fichiers ailleurs. Ne retirez pas la clé pendant le test.");
        if (existing == 0)
        {
            return (T("Vérifier la vraie capacité de ce support ?"), Maus.Core.Reporting.ConfirmationText.Build(what, risk));
        }

        var files = existing > 0
            ? T("La clé {0} contient déjà {1} fichier(s) ou dossier(s). Si cette clé est contrefaite, ils peuvent être abîmés par le test.", root, existing)
            : T("MAUS n'a pas pu lire le contenu de la clé {0} : elle contient peut-être des fichiers. Si cette clé est contrefaite, ils peuvent être abîmés par le test.", root);
        return (T("Cette clé contient des fichiers : lancer le test quand même ?"),
            Maus.Core.Reporting.ConfirmationText.Build(files + Environment.NewLine + Environment.NewLine + what, risk,
                T("aucun : un fichier abîmé par une clé contrefaite ne se récupère pas. Répondez Non si vous n'avez pas de copie de ces fichiers.")));
    }

    /// <summary>
    /// Part du volume à tester pour conclure sur la capacité annoncée. Choisie par MAUS, sans source publiée : le système de
    /// fichiers prend un peu de place, même sur une clé vide.
    /// </summary>
    private const double WholeVolumeShare = 0.9;

    private static bool CoversTheVolume(long bytes, long total) => bytes >= total * WholeVolumeShare;

    /// <summary>
    /// Verdict du test de la clé (0.8.7.1). Une erreur du support compte aussi : sur une clé qui annonce plus qu'elle n'a, c'est souvent ainsi
    /// que se montre la fausse capacité. MAUS dit ce qu'il a mesuré, et que l'erreur peut aussi venir d'une clé retirée pendant le test.
    /// Une partie seulement du volume, relue sans erreur, ne prouve pas la capacité annoncée.
    /// </summary>
    internal static (TestOutcome Outcome, string Text) UsbVerdict(CapacityResult result, long bytes, long total)
    {
        ArgumentNullException.ThrowIfNull(result);
        var whole = result.GoodBytes == result.TestedBytes && result.TestedBytes == bytes && !result.ReadFailed;
        var (outcome, text) = result switch
        {
            { Aborted: true } => (TestOutcome.Stopped, T("Test interrompu : {0} relus correctement.", FormatSize(result.GoodBytes))),
            _ when whole && !CoversTheVolume(bytes, total) => (TestOutcome.Incomplete, T("{0} testés sur {1}, sans erreur : cela ne prouve pas la capacité annoncée. Videz la clé et recommencez. MAUS conclut à partir de {2:0} % du volume, un seuil qu'il a choisi.", FormatSize(bytes), FormatSize(total), WholeVolumeShare * 100)),
            _ when whole => (TestOutcome.Good, T("Capacité vérifiée : les {0} testés se relisent correctement.", FormatSize(bytes))),
            { ReadFailed: true } => (TestOutcome.Problem, T("ATTENTION : la clé a répondu par une erreur à la relecture, après {0} relus correctement sur {1} écrits. Si elle n'a pas été retirée pendant le test, elle est abîmée, ou annonce plus qu'elle ne contient.", FormatSize(result.GoodBytes), FormatSize(result.TestedBytes))),
            { WriteFailed: true } when result.GoodBytes == result.TestedBytes => (TestOutcome.Problem, T("ATTENTION : la clé a refusé d'écrire au-delà de {0}, alors qu'elle annonçait {1} de libre ; ce qui a été écrit se relit correctement. Si elle n'a pas été retirée pendant le test, elle annonce peut-être plus qu'elle ne contient : relancez le test pour confirmer.", FormatSize(result.TestedBytes), FormatSize(bytes))),
            _ => (TestOutcome.Problem, T("ATTENTION : la relecture a trouvé une donnée fausse après {0} relus correctement, sur {1} écrits ; MAUS s'est arrêté là et n'a pas relu la suite. Ce support est abîmé, ou annonce plus qu'il ne contient.", FormatSize(result.GoodBytes), FormatSize(result.TestedBytes))),
        };
        return result.LeftFiles > 0
            ? (outcome, text + " " + T("{0} fichier(s) MAUS-capacite sont restés sur la clé : supprimez-les, ou relancez ce test, qui les retire d'abord.", result.LeftFiles))
            : (outcome, text);
    }
}
