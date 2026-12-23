using System.IO;
using System.Text;
using System.Windows.Input;
using Maus.Core.Diagnostics;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Atelier, En direct : relevé pendant une partie (une mesure par seconde, bilan, export CSV).</summary>
public sealed partial class WorkshopViewModel
{
    private SessionRecording? _recording;

    /// <summary>PresentMon tourne dans le moteur pendant le relevé (session « MAUS_Releve »).</summary>
    private bool _frameCapture;
    private const string RecordingSession = "MAUS_Releve";
    private SessionRecording? _lastRecording;
    private TimeSpan? _recordLimit;
    private int _missedSamples;

    /// <summary>Le bilan des images du relevé précédent, encore en route : le suivant l'attend, sinon sa ligne irait dans le mauvais bilan.</summary>
    private Task _finishingFrames = Task.CompletedTask;

    /// <summary>Relevé arrêté, mais ses images par seconde arrivent encore : son bilan n'est pas complet.</summary>
    internal bool IsFinishingRecording => !_finishingFrames.IsCompleted;

    /// <summary>Relevé demandé, mais le moteur prépare encore la mesure des images : il démarrera dans cette fenêtre, sans autre clic.</summary>
    internal bool IsPreparingRecording { get; private set; }

    /// <summary>
    /// Plafond de « jusqu'à l'arrêt », choisi par MAUS et annoncé dans la liste : le moteur garde en mémoire chaque image de tous
    /// les programmes, et les mesures aussi ; un relevé oublié ne doit pas remplir la mémoire.
    /// </summary>
    private static readonly TimeSpan LongestSession = TimeSpan.FromHours(12);
    private bool _isRecording;
    private string _sessionStatus = T("Lancez l'enregistrement, jouez, puis arrêtez-le (ou laissez-le s'arrêter tout seul) : MAUS fait le bilan. Il continue même si vous quittez cet onglet ou réduisez la fenêtre.");
    private string _sessionSummary = string.Empty;
    private TestOption<TimeSpan?>? _sessionDuration;
    private ICommand? _startSession;
    private ICommand? _stopSession;
    private ICommand? _exportSession;

    /// <summary>Durées proposées (créées avec l'atelier, donc dans la langue choisie).</summary>
    public IReadOnlyList<TestOption<TimeSpan?>> SessionDurations { get; } =
    [
        new(T("15 minutes"), TimeSpan.FromMinutes(15)),
        new(T("30 minutes (recommandé)"), TimeSpan.FromMinutes(30)),
        new(T("1 heure"), TimeSpan.FromHours(1)),
        new(T("2 heures"), TimeSpan.FromHours(2)),
        new(T("jusqu'à l'arrêt (12 heures au plus)"), null),
    ];

    public TestOption<TimeSpan?> SessionDuration
    {
        get => _sessionDuration ?? SessionDurations[1];
        set => SetProperty(ref _sessionDuration, value);
    }

    public bool IsRecording
    {
        get => _isRecording;
        private set
        {
            if (SetProperty(ref _isRecording, value))
            {
                OnPropertyChanged(nameof(IsNotRecording));
                RefreshActivity();
            }
        }
    }

    public bool IsNotRecording => !IsRecording;

    public string SessionStatus
    {
        get => _sessionStatus;
        private set => SetProperty(ref _sessionStatus, value);
    }

    public string SessionSummary
    {
        get => _sessionSummary;
        private set
        {
            if (SetProperty(ref _sessionSummary, value))
            {
                OnPropertyChanged(nameof(HasSessionSummary));
            }
        }
    }

    public bool HasSessionSummary => SessionSummary.Length > 0;

    public ICommand StartSessionCommand => _startSession ??= new AsyncCommand(async () =>
    {
        IsPreparingRecording = true;
        try
        {
            await StartSessionAsync();
        }
        finally
        {
            IsPreparingRecording = false;
        }
    });

    private async Task StartSessionAsync()
    {
        // WhenAny : une erreur de cet arrêt, déjà notée, n'empêche pas de démarrer.
        await Task.WhenAny(_finishingFrames);
        _recording = new SessionRecording(DateTimeOffset.Now);
        _recordLimit = SessionDuration.Value ?? LongestSession;
        _missedSamples = 0;
        SessionSummary = string.Empty;
        // Images par seconde : seulement avec toutes les fonctionnalités (PresentMon passe par le moteur). En mode limité, le
        // relevé se fait sans elles, sans demande d'autorisation.
        var full = EngineHost.IsElevated;
        try
        {
            _frameCapture = full && await EngineHost.Current.StartFramesAsync(RecordingSession, null, CancellationToken.None);
        }
        catch (Maus.Core.Engine.Broker.EngineException)
        {
            _frameCapture = false;
        }

        if (_stopped)
        {
            // Fenêtre fermée pendant l'attente : PresentMon, qui vient de démarrer, n'a plus de relevé à servir.
            _recording = null;
            StopFrameCapture();
            return;
        }

        SessionStatus = _frameCapture
            ? T("Enregistrement en cours… lancez votre jeu.")
            : full
                ? T("Enregistrement en cours… lancez votre jeu. (Images par seconde non mesurées : PresentMon indisponible.)")
                : T("Enregistrement en cours… lancez votre jeu. (Images par seconde non mesurées en mode limité : elles demandent toutes les fonctionnalités.)");
        IsRecording = true;
    }

    public ICommand StopSessionCommand => _stopSession ??= new AsyncCommand(FinishSession);

    public ICommand ExportSessionCommand => _exportSession ??= new AsyncCommand(ExportSessionAsync);

    /// <summary>Appelé à chaque mesure : ajoute l'échantillon.</summary>
    private void OnRecordedSample(SensorSnapshot snapshot)
    {
        if (_recording is not { } recording)
        {
            return;
        }

        recording.Add(snapshot with { Readings = [], Disks = [] });
        SessionStatus = T("Enregistrement en cours : {0:hh\\:mm\\:ss}, {1} mesures.", recording.Elapsed, recording.Count);
    }

    /// <summary>Une mesure a échoué pendant l'enregistrement : il continue, et l'écran le dit.</summary>
    private void OnMissedSample()
    {
        if (_recording is not { } recording)
        {
            return;
        }

        _missedSamples++;
        SessionStatus = T("Enregistrement en cours : {0:hh\\:mm\\:ss}, {1} mesures.", DateTimeOffset.Now - recording.Start, recording.Count)
            + " " + T("La dernière mesure a échoué ; MAUS réessaie.");
    }

    /// <summary>Arrête l'enregistrement à la durée choisie, que les mesures reviennent ou non.</summary>
    private void FinishSessionOnTime()
    {
        if (_recording is { } recording && _recordLimit is { } limit && DateTimeOffset.Now - recording.Start >= limit)
        {
            FinishSession();
        }
    }

    private void FinishSession()
    {
        if (_recording is not { } recording)
        {
            return;
        }

        _recording = null;
        _lastRecording = recording;
        IsRecording = false;
        if (_frameCapture)
        {
            _frameCapture = false;
            _finishingFrames = FinishFramesAsync(recording);
            _finishingFrames.Forget("relevé : images par seconde");
        }

        if (recording.Count < 5)
        {
            SessionStatus = _missedSamples > 0
                ? T("Pas assez de mesures pour un bilan : des mesures ont échoué pendant l'enregistrement.")
                : T("Enregistrement trop court pour un bilan.");
            return;
        }

        var summary = recording.Summarize(Live.CpuMaxC);
        SessionSummary = SessionText(summary);
        SessionStatus = T("Session terminée : {0:hh\\:mm\\:ss}, {1} mesures.", summary.Duration, summary.Samples)
            + (_missedSamples > 0 ? " " + T("Mesures ratées, absentes du bilan : {0}.", _missedSamples) : string.Empty);
    }

    /// <summary>Le bilan des mesures, sans les images : une ligne par grandeur, puis ce qu'elles disent.</summary>
    private static string SessionText(SessionSummary summary)
    {
        string Stat(string label, SessionStat stat, string unit) => stat.Max is null
            ? string.Empty
            : T("{0} : moyenne {1:0} {3}, maximum {2:0} {3}", label, stat.Average, stat.Max, unit) + Environment.NewLine;
        var text = new StringBuilder();
        text.Append(Stat(T("Processeur"), summary.CpuLoad, "%"))
            .Append(Stat(T("Fréquence du processeur"), summary.CpuMhz, "MHz"))
            .Append(Stat(T("Température du processeur"), summary.CpuTemperature, "°C"))
            .Append(Stat(T("Puissance du processeur"), summary.CpuPower, "W"))
            .Append(Stat(T("Carte graphique"), summary.GpuLoad, "%"))
            .Append(Stat(T("Température de la carte graphique"), summary.GpuTemperature, "°C"))
            .Append(Stat(T("Fréquence de la carte graphique"), summary.GpuClock, "MHz"))
            .Append(Stat(T("Puissance de la carte graphique"), summary.GpuPower, "W"))
            .Append(Stat(T("Mémoire vive"), summary.Memory, "%"))
            .AppendLine();
        foreach (var finding in summary.Findings)
        {
            text.AppendLine("• " + finding);
        }

        text.AppendLine().Append(SessionRecording.ThresholdNote);
        return text.ToString().TrimEnd();
    }

    /// <summary>
    /// Arrête PresentMon hors du fil de l'interface (quelques secondes), puis ajoute son bilan en tête du relevé. Les images disent mieux
    /// que les charges ce qui a limité la partie : le reste du bilan est refait avec leur avis, pour n'en donner qu'un seul.
    /// </summary>
    private async Task FinishFramesAsync(SessionRecording recording)
    {
        var exited = (await EngineHost.Current.ReadFramesAsync(RecordingSession, null, null, FrameTimeLog.MinimumFrames, CancellationToken.None)).Exited;
        var frames = await EngineHost.Current.StopFramesAsync(RecordingSession, CancellationToken.None);
        var refresh = Maus.Core.Platform.DisplayRefresh.PrimaryHz();
        var line = frames is null
            ? exited
                ? T("Images par seconde : PresentMon s'est arrêté pendant le relevé, le compte des images n'est pas allé au bout.")
                : T("Images par seconde : pas assez d'images d'un même jeu pendant le relevé (au moins {0}).", FrameTimeLog.MinimumFrames)
            : string.Join(Environment.NewLine, [T("Images par seconde : {0}", frames.Describe()), .. FrameAdvice.Explain(frames, refresh).Select(l => "• " + l), FrameAdvice.ThresholdNote]);
        var measures = SessionSummary.Length == 0 || frames is null ? SessionSummary : SessionText(recording.Summarize(Live.CpuMaxC, FrameAdvice.Limit(frames, refresh)));
        SessionSummary = measures.Length == 0 ? line : line + Environment.NewLine + Environment.NewLine + measures;
    }

    /// <summary>
    /// Fermeture de MAUS pendant un relevé : PresentMon est arrêté tout de suite (quelques secondes au plus), sinon la fin
    /// du processus de MAUS pourrait le laisser tourner avec sa session d'écoute ouverte.
    /// </summary>
    private void StopFrameCapture()
    {
        if (_frameCapture)
        {
            _frameCapture = false;
            EngineHost.Current.StopFramesAsync(RecordingSession, CancellationToken.None).Forget("relevé : arrêt de PresentMon");
        }
    }

    private async Task ExportSessionAsync()
    {
        if (_lastRecording is not { } recording)
        {
            return;
        }

        // Format régional de Windows (séparateur, virgule décimale), pas celui de la langue de MAUS : c'est lui qu'Excel attend.
        await CsvExport.SaveAsync(
            T("MAUS-session") + $"-{recording.Start:yyyy-MM-dd-HHmm}.csv",
            () => recording.ToCsv(RegionalCulture),
            path => SessionStatus = T("Relevé enregistré : {0}", path),
            ex => SessionStatus = T("Le relevé n'a pas pu être enregistré : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
    }
}
