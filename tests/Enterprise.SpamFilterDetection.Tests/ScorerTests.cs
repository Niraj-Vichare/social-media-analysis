using Enterprise.SpamFilterDetection.Configuration;
using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Scoring;
using Enterprise.SpamFilterDetection.Signals;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Enterprise.SpamFilterDetection.Tests;

/// <summary>D5 noisy-OR math, thresholds, configuration and fault isolation (BE-S-29, BE-S-32).</summary>
public sealed class ScorerTests
{
    [Fact]
    public void NoisyOr_MatchesFormula()
    {
        // 1 − (1 − 0.85·1)(1 − 0.6·0.5) = 1 − 0.15·0.7 = 0.895
        Assert.Equal(0.895, NoisyOr.Combine([(0.85, 1.0), (0.6, 0.5)]), precision: 10);
        Assert.Equal(0.0, NoisyOr.Combine([]));
        Assert.Equal(0.0, NoisyOr.Combine([(0.85, 0), (0.8, 0)]));
        Assert.Equal(0.85, NoisyOr.Combine([(0.85, 1)]), precision: 10);
    }

    [Fact]
    public void NoisyOr_ClampsOutOfRangeInputs()
    {
        Assert.Equal(1.0, NoisyOr.Combine([(5, 5)]), precision: 10);
        Assert.Equal(0.0, NoisyOr.Combine([(-1, 1), (1, -3)]), precision: 10);
    }

    [Theory]
    [InlineData("KeywordSignal", 1.0, 0.85, true)]       // saturated keyword alone is spam
    [InlineData("DuplicateHashSignal", 1.0, 0.80, true)]
    [InlineData("VelocitySignal", 1.0, 0.60, false)]     // bursts alone are never spam
    [InlineData("UsernamePatternSignal", 1.0, 0.50, false)]
    [InlineData("KeywordSignal", 0.6, 0.51, false)]      // one strong phrase → review range, not spam
    public async Task DefaultCaps_SingleSignal(string signal, double s, double expectedScore, bool expectedSpam)
    {
        var result = await Scorers.Create([StubSignal.Fixed(signal, s)]).ScoreAsync(Scorers.Comment("x"), CancellationToken.None);

        Assert.Equal(expectedScore, result.SpamScore, precision: 6);
        Assert.Equal(expectedSpam, result.IsSpam);
    }

    [Fact]
    public async Task CombinedWeakSignals_CanCrossThreshold()
    {
        var result = await Scorers.Create([StubSignal.Fixed("KeywordSignal", 0.6), StubSignal.Fixed("VelocitySignal", 0.7)])
            .ScoreAsync(Scorers.Comment("x"), CancellationToken.None);

        // 1 − (1 − 0.51)(1 − 0.42) = 0.7158
        Assert.Equal(0.7158, result.SpamScore, precision: 6);
        Assert.True(result.IsSpam);
        Assert.Equal(["KeywordSignal", "VelocitySignal"], result.TriggeredSignals.Order());
    }

    [Fact]
    public async Task Thresholds_AreConfigurable()
    {
        var options = new SpamScoringOptions { SpamThreshold = 0.5, SignalTriggerThreshold = 0.9 };
        var result = await Scorers.Create([StubSignal.Fixed("VelocitySignal", 1.0), StubSignal.Fixed("KeywordSignal", 0.6)], options)
            .ScoreAsync(Scorers.Comment("x"), CancellationToken.None);

        Assert.True(result.IsSpam);
        Assert.Equal(["VelocitySignal"], result.TriggeredSignals);
    }

    [Fact]
    public async Task ScoreExactlyAtThreshold_IsSpam()
    {
        var options = new SpamScoringOptions { SpamThreshold = 0.85 };
        var result = await Scorers.Create([StubSignal.Fixed("KeywordSignal", 1.0)], options).ScoreAsync(Scorers.Comment("x"), CancellationToken.None);
        Assert.True(result.IsSpam);
    }

    [Fact]
    public async Task FailingSignal_ContributesZero_IsReported_OthersStillScore()
    {
        var result = await Scorers.Create([StubSignal.Fixed("KeywordSignal", 1.0), StubSignal.Throwing("VelocitySignal")])
            .ScoreAsync(Scorers.Comment("x"), CancellationToken.None);

        Assert.Equal(0.85, result.SpamScore, precision: 6);
        Assert.Equal(["VelocitySignal"], result.FailedSignals);
        Assert.False(result.SignalScores.ContainsKey("VelocitySignal"));
    }

    [Fact]
    public async Task SlowSignal_TimesOut_AndIsIsolated()
    {
        var options = new SpamScoringOptions { SignalTimeoutMs = 50 };
        var result = await Scorers.Create([StubSignal.Fixed("KeywordSignal", 0.0), new HangingSignal("VelocitySignal")], options)
            .ScoreAsync(Scorers.Comment("x"), CancellationToken.None);

        Assert.Equal(["VelocitySignal"], result.FailedSignals);
    }

    [Fact]
    public async Task NaNSignal_IsTreatedAsFailed()
    {
        var result = await Scorers.Create([StubSignal.Fixed("KeywordSignal", double.NaN), StubSignal.Fixed("VelocitySignal", 0)])
            .ScoreAsync(Scorers.Comment("x"), CancellationToken.None);

        Assert.Equal(["KeywordSignal"], result.FailedSignals);
        Assert.Equal(0, result.SpamScore);
    }

    [Fact]
    public async Task AllSignalsFailing_Throws()
    {
        var ex = await Assert.ThrowsAsync<AllSignalsFailedException>(() =>
            Scorers.Create([StubSignal.Throwing("KeywordSignal"), StubSignal.Throwing("VelocitySignal")])
                .ScoreAsync(Scorers.Comment("x"), CancellationToken.None));
        Assert.Equal(2, ex.FailedSignals.Count);
    }

    [Fact]
    public async Task CallerCancellation_Propagates()
    {
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Scorers.Create([new HangingSignal("KeywordSignal")], new SpamScoringOptions { SignalTimeoutMs = 10_000 })
                .ScoreAsync(Scorers.Comment("x"), cts.Token));
    }

    [Fact]
    public void ConfigBinding_OverridesOneCap_KeepsOtherDefaults()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SpamScoring:SpamThreshold"] = "0.65",
            ["SpamScoring:Caps:VelocitySignal"] = "0.4",
        }).Build();
        var options = new SpamScoringOptions();

        config.GetSection(SpamScoringOptions.Section).Bind(options);

        Assert.Equal(0.65, options.SpamThreshold);
        Assert.Equal(0.4, options.CapFor("VelocitySignal"));
        Assert.Equal(0.85, options.CapFor("KeywordSignal"));
        Assert.Empty(options.Validate(["KeywordSignal", "VelocitySignal", "DuplicateHashSignal", "UsernamePatternSignal"]));
    }

    [Fact]
    public void Validation_RejectsOutOfRangeValues_AndSignalsWithoutCap()
    {
        var options = new SpamScoringOptions { SpamThreshold = 1.5, SignalTriggerThreshold = 0, SignalTimeoutMs = 0 };
        options.Caps["KeywordSignal"] = 1.2;

        var errors = options.Validate(["KeywordSignal", "NewSignal"]);

        Assert.Equal(5, errors.Count);
        Assert.Contains(errors, e => e.Contains("NewSignal"));
    }
}
