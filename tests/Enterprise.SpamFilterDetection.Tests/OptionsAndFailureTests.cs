using Enterprise.SpamFilterDetection.Configuration;
using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Protos;
using Enterprise.SpamFilterDetection.Redis;
using Enterprise.SpamFilterDetection.Scoring;
using Enterprise.SpamFilterDetection.Services;
using Grpc.Core;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using StackExchange.Redis;
using Xunit;

namespace Enterprise.SpamFilterDetection.Tests;

/// <summary>Startup validation of the D5 settings: a bad cap or threshold must stop the service, not silently score 0.</summary>
public sealed class SpamScoringOptionsTests
{
    private static string[] Errors(Action<SpamScoringOptions> change, params string[] signals)
    {
        var options = new SpamScoringOptions();
        change(options);
        var result = new SpamScoringOptionsValidator(signals.Select(s => StubSignal.Fixed(s, 0))).Validate(null, options);
        Assert.Equal(result.Failures?.Any() ?? false, result.Failed);
        return result.Failures?.ToArray() ?? [];
    }

    [Fact]
    public void Defaults_are_valid_for_the_production_signals() =>
        Assert.Empty(Errors(_ => { }, "KeywordSignal", "DuplicateHashSignal", "VelocitySignal", "UsernamePatternSignal"));

    [Theory]
    [InlineData(0)]
    [InlineData(1.01)]
    [InlineData(double.NaN)]
    public void Thresholds_outside_the_range_are_rejected(double value)
    {
        Assert.Contains("SpamThreshold", Assert.Single(Errors(o => o.SpamThreshold = value)));
        Assert.Contains("SignalTriggerThreshold", Assert.Single(Errors(o => o.SignalTriggerThreshold = value)));
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    public void Caps_outside_the_range_are_rejected(double cap) =>
        Assert.Contains("KeywordSignal", Assert.Single(Errors(o => o.Caps["KeywordSignal"] = cap)));

    [Fact]
    public void Non_positive_timeout_is_rejected() => Assert.Single(Errors(o => o.SignalTimeoutMs = 0));

    [Fact]
    public void Registered_signal_without_a_cap_is_rejected() => Assert.Contains("NewSignal", Assert.Single(Errors(_ => { }, "NewSignal")));
}

/// <summary>gRPC failure mapping and the Redis health state.</summary>
public sealed class SpamFailureTests
{
    private static readonly CheckCommentRequest Request = new() { CommentId = "c", Comment = "x", Username = "n", UserId = "u" };

    private static SpamDetectionGrpcService Failing(Exception error)
    {
        var scorer = Substitute.For<ISpamScorer>();
        scorer.ScoreAsync(Arg.Any<CommentContext>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
        return new SpamDetectionGrpcService(scorer, NullLogger<SpamDetectionGrpcService>.Instance);
    }

    [Fact]
    public async Task Unexpected_error_is_internal_without_details()
    {
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            Failing(new InvalidOperationException("redis:6379,password=hunter2")).CheckComment(Request, new FakeServerCallContext()));
        Assert.Equal((StatusCode.Internal, "Internal error."), (ex.StatusCode, ex.Status.Detail));
    }

    [Fact]
    public async Task Cancelled_call_is_cancelled()
    {
        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            Failing(new OperationCanceledException()).CheckComment(Request, new FakeServerCallContext(new CancellationToken(canceled: true))));
        Assert.Equal(StatusCode.Cancelled, ex.StatusCode);
    }

    [Fact]
    public async Task Unreachable_redis_is_degraded_not_unhealthy()
    {
        var database = Substitute.For<IDatabase>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);

        database.PingAsync(Arg.Any<CommandFlags>()).Returns(TimeSpan.FromMilliseconds(1));
        Assert.Equal(HealthStatus.Healthy, (await new RedisHealthCheck(redis).CheckHealthAsync(new HealthCheckContext())).Status);

        database.PingAsync(Arg.Any<CommandFlags>()).ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "host secret"));
        var down = await new RedisHealthCheck(redis).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Degraded, down.Status);
        Assert.DoesNotContain("secret", down.Description);
    }
}
