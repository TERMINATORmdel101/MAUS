using System.Net;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

public class ConnectionTestTests
{
    private static readonly IPAddress Box = IPAddress.Parse("192.168.1.1");

    /// <summary>Réponses scriptées par cible ; au-delà du script, la dernière valeur se répète.</summary>
    private sealed class FakePinger(Dictionary<string, double?[]> script) : IPinger
    {
        private readonly Dictionary<string, int> _next = [];

        public Task<double?> PingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = address.ToString();
            var values = script.TryGetValue(key, out var v) ? v : [null];
            var index = _next.GetValueOrDefault(key);
            _next[key] = index + 1;
            return Task.FromResult(values[Math.Min(index, values.Length - 1)]);
        }
    }

    private static Task<ConnectionResult> Run(Dictionary<string, double?[]> script, IPAddress? gateway = null, int rounds = 50) =>
        ConnectionTest.RunAsync(new FakePinger(script), gateway ?? Box, rounds, TimeSpan.Zero, null, CancellationToken.None);

    [Fact]
    public void A_test_stopped_before_any_answer_has_nothing_to_judge()
    {
        var nothing = PingStats.From("Box", Box, []);
        Assert.True(new ConnectionResult(nothing, [nothing], ConnectionVerdict.Offline, Aborted: true).StoppedBeforeFirstMeasure);
        Assert.False(new ConnectionResult(nothing, [nothing], ConnectionVerdict.Offline, Aborted: false).StoppedBeforeFirstMeasure);
        Assert.False(new ConnectionResult(nothing, [PingStats.From("Google", Box, [null])], ConnectionVerdict.Offline, Aborted: true).StoppedBeforeFirstMeasure);
    }

    [Fact]
    public void Stats_give_median_jitter_and_losses()
    {
        var stats = PingStats.From("x", Box, [10, 12, null, 14, 30]);

        Assert.Equal(4, stats.Sent - stats.Lost);
        Assert.Equal(20, stats.LossPercent);
        Assert.Equal(13, stats.Median);
        Assert.Equal(30, stats.Worst);
        Assert.Equal((2 + 2 + 16) / 3.0, stats.Jitter!.Value, 6);
    }

    [Fact]
    public async Task Stable_connection_is_good()
    {
        var result = await Run(new() { ["192.168.1.1"] = [1, 2], ["1.1.1.1"] = [12, 13], ["8.8.8.8"] = [15, 14] });

        Assert.Equal(ConnectionVerdict.Good, result.Verdict);
        Assert.Equal("Cloudflare (1.1.1.1)", ConnectionTest.BestInternet(result.Internet)!.Label);
        Assert.False(result.Aborted);
        Assert.Equal(50, result.Gateway!.Sent);
    }

    [Fact]
    public async Task Unstable_box_points_to_the_local_network()
    {
        var box = Enumerable.Range(0, 50).Select(i => (double?)(i % 2 == 0 ? 2 : 40)).ToArray();
        var result = await Run(new() { ["192.168.1.1"] = box, ["1.1.1.1"] = box, ["8.8.8.8"] = box });

        Assert.Equal(ConnectionVerdict.LocalNetwork, result.Verdict);
    }

    [Fact]
    public async Task Losses_beyond_a_stable_box_point_to_the_line()
    {
        var lossy = Enumerable.Range(0, 50).Select(i => i % 10 == 0 ? null : (double?)20).ToArray();
        var result = await Run(new() { ["192.168.1.1"] = [1], ["1.1.1.1"] = lossy, ["8.8.8.8"] = lossy });

        Assert.Equal(ConnectionVerdict.Internet, result.Verdict);
        Assert.Equal(10, ConnectionTest.BestInternet(result.Internet)!.LossPercent);
    }

    [Fact]
    public async Task One_lossy_server_is_not_enough_to_blame_the_line()
    {
        var lossy = Enumerable.Range(0, 50).Select(i => i % 2 == 0 ? null : (double?)20).ToArray();
        var result = await Run(new() { ["192.168.1.1"] = [1], ["1.1.1.1"] = lossy, ["8.8.8.8"] = [18] });

        Assert.Equal(ConnectionVerdict.Good, result.Verdict);
    }

    [Fact]
    public async Task Box_that_ignores_ping_is_not_blamed()
    {
        var result = await Run(new() { ["192.168.1.1"] = [null], ["1.1.1.1"] = [12], ["8.8.8.8"] = [14] });

        Assert.Equal(ConnectionVerdict.Good, result.Verdict);
        Assert.Contains("aucune réponse", ConnectionTest.Describe(result.Gateway!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_answer_at_all_is_offline()
    {
        var result = await Run(new() { ["192.168.1.1"] = [null] });

        Assert.Equal(ConnectionVerdict.Offline, result.Verdict);
        Assert.Contains("hors ligne", ConnectionTest.Advice(result), StringComparison.Ordinal);
    }

    /// <summary>« Connexion stable. » reste la première phrase, la seule que le lecteur d'écran dit à la fin du test.</summary>
    [Fact]
    public async Task A_stable_connection_says_that_the_line_was_not_loaded()
    {
        var result = await Run(new() { ["192.168.1.1"] = [1], ["1.1.1.1"] = [12], ["8.8.8.8"] = [14] });

        Assert.Equal(ConnectionVerdict.Good, result.Verdict);
        var advice = ConnectionTest.Advice(result);
        Assert.Equal("Connexion stable.", Maus.Core.Simple.SimpleVerdict.FirstSentence(advice));
        Assert.Contains("Ce test ne charge pas la ligne.", advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_box_that_answers_without_internet_is_not_called_offline()
    {
        var result = await Run(new() { ["192.168.1.1"] = [1] });

        Assert.Equal(ConnectionVerdict.Offline, result.Verdict);
        var advice = ConnectionTest.Advice(result);
        Assert.Contains("La box répond", advice, StringComparison.Ordinal);
        Assert.Contains("ne peut pas les départager", advice, StringComparison.Ordinal);
        Assert.DoesNotContain("hors ligne", advice, StringComparison.Ordinal);
    }

    /// <summary>Des réponses régulières, sauf les premières de la liste, perdues.</summary>
    private static double?[] Losing(int lost) => [.. Enumerable.Repeat<double?>(null, lost), 5];

    [Fact]
    public async Task A_single_lost_answer_blames_nobody()
    {
        Assert.Equal(ConnectionVerdict.Good, (await Run(new() { ["192.168.1.1"] = Losing(1), ["1.1.1.1"] = Losing(1), ["8.8.8.8"] = Losing(1) })).Verdict);
        Assert.Equal(ConnectionVerdict.Good, (await Run(new() { ["192.168.1.1"] = [1], ["1.1.1.1"] = Losing(1), ["8.8.8.8"] = Losing(1) })).Verdict);
    }

    [Fact]
    public async Task Losses_at_the_box_only_count_when_internet_also_loses_answers()
    {
        // Les réponses d'Internet passent par la box : aucune ne manque, donc la box a seulement négligé des pings.
        Assert.Equal(ConnectionVerdict.Good, (await Run(new() { ["192.168.1.1"] = Losing(2), ["1.1.1.1"] = [12], ["8.8.8.8"] = Losing(2) })).Verdict);
        Assert.Equal(ConnectionVerdict.LocalNetwork, (await Run(new() { ["192.168.1.1"] = Losing(2), ["1.1.1.1"] = Losing(2), ["8.8.8.8"] = Losing(2) })).Verdict);

        // Une box lente reste en cause, même sans perte sur Internet.
        Assert.Equal(ConnectionVerdict.LocalNetwork, (await Run(new() { ["192.168.1.1"] = [40], ["1.1.1.1"] = [52], ["8.8.8.8"] = [54] })).Verdict);
    }

    [Fact]
    public async Task A_test_stopped_after_a_few_rounds_gives_figures_but_no_conclusion()
    {
        var stopped = await Run(new() { ["192.168.1.1"] = Losing(2), ["1.1.1.1"] = Losing(2), ["8.8.8.8"] = Losing(2) }, rounds: 5);
        Assert.Equal(ConnectionVerdict.TooFewMeasures, stopped.Verdict);
        Assert.StartsWith("Trop peu de mesures pour conclure", ConnectionTest.Advice(stopped), StringComparison.Ordinal);

        // Rien n'a encore répondu : le PC n'est pas dit hors ligne pour autant.
        Assert.DoesNotContain("hors ligne", ConnectionTest.Advice(await Run([], rounds: 5)), StringComparison.Ordinal);
        Assert.Contains("au moins 2 réponses perdues", ConnectionTest.ThresholdNote, StringComparison.Ordinal);
        Assert.Contains("au moins 20 mesures", ConnectionTest.ThresholdNote, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_gateway_only_internet_is_measured()
    {
        var result = await ConnectionTest.RunAsync(new FakePinger(new() { ["1.1.1.1"] = [12], ["8.8.8.8"] = [14] }), null, 20, TimeSpan.Zero, null, CancellationToken.None);

        Assert.Null(result.Gateway);
        Assert.Equal(2, result.Internet.Count);
        Assert.Equal(ConnectionVerdict.Good, result.Verdict);
    }

    [Fact]
    public async Task Cancel_stops_and_keeps_what_was_measured()
    {
        using var cancellation = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p >= 20)
            {
                cancellation.Cancel();
            }
        });

        var result = await ConnectionTest.RunAsync(new FakePinger(new() { ["1.1.1.1"] = [12], ["8.8.8.8"] = [14] }), Box, 50, TimeSpan.Zero, progress, cancellation.Token);

        Assert.True(result.Aborted);
        Assert.InRange(result.Internet[0].Sent, 1, 49);
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
