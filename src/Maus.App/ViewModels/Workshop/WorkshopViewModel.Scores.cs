using System.Collections.ObjectModel;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Atelier, Tests : « Mes résultats précédents » (courbe et derniers résultats), pour voir l'effet d'un réglage dans le temps.</summary>
public sealed partial class WorkshopViewModel
{
    private IReadOnlyList<BenchmarkEntry> _scoreEntries = [];
    private TestOption<string>? _scoreKind;
    private IReadOnlyList<double> _scoreSeries = [];
    private string _scoreTrend = string.Empty;

    public ObservableCollection<TestOption<string>> ScoreKinds { get; } = [];

    public ObservableCollection<string> ScoreLines { get; } = [];

    public TestOption<string>? ScoreKind
    {
        get => _scoreKind;
        set
        {
            if (SetProperty(ref _scoreKind, value))
            {
                ShowScores();
            }
        }
    }

    public IReadOnlyList<double> ScoreSeries
    {
        get => _scoreSeries;
        private set
        {
            if (SetProperty(ref _scoreSeries, value))
            {
                OnPropertyChanged(nameof(HasScoreCurve));
            }
        }
    }

    /// <summary>Une courbe demande deux résultats : avant, sa place n'est pas gardée.</summary>
    public bool HasScoreCurve => ScoreSeries.Count > 1;

    public string ScoreTrend
    {
        get => _scoreTrend;
        private set => SetProperty(ref _scoreTrend, value);
    }

    public bool HasScores => ScoreKinds.Count > 0;

    private void LoadScoreHistory()
    {
        _scoreEntries =
        [
            .. ScoreHistory.Load(),
            .. BenchmarkHistory.CreateHealth().Load().Where(e => ScoreTrends.IsWeeklyHealth(e.Kind)),
            .. BenchmarkHistory.CreateMeasures().Load().Where(e => MeasureHistory.HasCurve(e.Kind)),
        ];
        var selected = ScoreKind?.Value;
        ScoreKinds.Clear();
        foreach (var kind in ScoreTrends.Kinds(_scoreEntries))
        {
            // Une mesure (disque, batterie) porte son nom dans sa dernière entrée.
            var label = MeasureHistory.IsMeasure(kind) ? MeasureHistory.Label(_scoreEntries.Last(e => e.Kind == kind)) : ScoreTrends.Label(kind);
            ScoreKinds.Add(new TestOption<string>(label, kind));
        }

        OnPropertyChanged(nameof(HasScores));
        ScoreKind = ScoreKinds.FirstOrDefault(k => k.Value == selected) ?? ScoreKinds.FirstOrDefault();
        ShowScores();
    }

    private void ShowScores()
    {
        ScoreLines.Clear();
        if (ScoreKind is not { } kind)
        {
            ScoreSeries = [];
            ScoreTrend = T("Pas encore de résultat.");
            return;
        }

        var series = ScoreTrends.Series(_scoreEntries, kind.Value);
        ScoreSeries = series.Select(e => e.Score).ToList();
        ScoreTrend = ScoreTrends.DescribeCurve(_scoreEntries, kind.Value);
        foreach (var entry in series.AsEnumerable().Reverse().Take(10))
        {
            var detail = !MeasureHistory.IsMeasure(entry.Kind) && entry.Detail is { Length: > 0 } text ? " · " + text : string.Empty;
            var conditions = ScoreTrends.Conditions(entry) is { Length: > 0 } known ? " · " + known : string.Empty;
            ScoreLines.Add(T("{0:g} · {1:0.#} {2}{3}", entry.At.LocalDateTime, entry.Score, ScoreTrends.Unit(entry.Kind), detail + conditions));
        }
    }
}
