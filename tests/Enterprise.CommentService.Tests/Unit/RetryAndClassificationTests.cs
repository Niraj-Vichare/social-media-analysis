using Enterprise.CommentService.Messaging;
using Enterprise.CommentService.Persistence;
using Npgsql;
using Xunit;

namespace Enterprise.CommentService.Tests.Unit;

/// <summary>Backoff schedule (200 ms × 2, ±20 % jitter) and permanent-vs-transient classification.</summary>
public sealed class RetryAndClassificationTests
{
    [Theory]
    [InlineData(1, 200)]
    [InlineData(2, 400)]
    [InlineData(3, 800)]
    public void Backoff_is_exponential_with_bounded_jitter(int retry, double nominalMs)
    {
        Assert.Equal(nominalMs, new RetryBackoff(() => 0.5).DelayFor(retry).TotalMilliseconds, 6);
        Assert.Equal(nominalMs * 0.8, new RetryBackoff(() => 0.0).DelayFor(retry).TotalMilliseconds, 6);
        Assert.True(new RetryBackoff(() => 0.999999).DelayFor(retry).TotalMilliseconds < nominalMs * 1.2);
    }

    [Fact]
    public void Default_backoff_stays_within_jitter_bounds()
    {
        for (var i = 0; i < 1000; i++)
        {
            var ms = RetryBackoff.Default.DelayFor(1).TotalMilliseconds;
            Assert.InRange(ms, 160, 240);
        }
    }

    [Fact]
    public void Retry_number_must_be_positive() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RetryBackoff.Default.DelayFor(0));

    [Theory]
    [InlineData("23505", true)]  // unique violation
    [InlineData("23503", true)]  // FK violation
    [InlineData("22003", true)]  // numeric out of range
    [InlineData("40001", false)] // serialization failure → retry
    [InlineData("57P01", false)] // admin shutdown → retry
    [InlineData("53300", false)] // too many connections → retry
    public void Postgres_errors_are_classified_by_sqlstate(string sqlState, bool permanent) =>
        Assert.Equal(permanent, FailureClassifier.IsPermanent(new PostgresException("x", "ERROR", "ERROR", sqlState)));

    [Fact]
    public void Other_failures_are_classified()
    {
        Assert.True(FailureClassifier.IsPermanent(new PermanentPersistenceException("tenant mismatch")));
        Assert.False(FailureClassifier.IsPermanent(new TimeoutException()));
        Assert.False(FailureClassifier.IsPermanent(new NpgsqlException("socket closed")));
        Assert.False(FailureClassifier.IsPermanent(new InvalidOperationException()));
    }
}
