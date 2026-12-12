using Confluent.Kafka;
using Enterprise.IngestionService.Configuration;
using Enterprise.IngestionService.Outbox;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Enterprise.IngestionService.Tests;

/// <summary>Outbox publishing pass, retry/backoff and error sanitization (X-15, BE-S-08).</summary>
public sealed class OutboxDispatcherTests
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeBatch(IReadOnlyList<OutboxMessage> messages) : IOutboxBatch
    {
        public IReadOnlyList<OutboxMessage> Messages { get; } = messages;
        public List<long> Published { get; } = [];
        public List<(long Id, string Error, DateTimeOffset Next)> Failed { get; } = [];
        public bool Committed { get; private set; }
        public bool Disposed { get; private set; }

        public Task MarkPublishedAsync(long outboxId, CancellationToken ct) { Published.Add(outboxId); return Task.CompletedTask; }
        public Task MarkFailedAsync(long outboxId, string error, DateTimeOffset next, CancellationToken ct) { Failed.Add((outboxId, error, next)); return Task.CompletedTask; }
        public Task CommitAsync(CancellationToken ct) { Committed = true; return Task.CompletedTask; }
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    private sealed class FakeRepository(FakeBatch batch) : IOutboxRepository
    {
        public Task<IOutboxBatch> ClaimBatchAsync(int maxRows, CancellationToken ct) => Task.FromResult<IOutboxBatch>(batch);
    }

    private sealed class FakeSender(Func<OutboxMessage, Exception?> failure) : IOutboxSender
    {
        public List<string> Sent { get; } = [];
        public Task SendAsync(OutboxMessage message, CancellationToken ct)
        {
            var ex = failure(message);
            if (ex is not null) return Task.FromException(ex);
            lock (Sent) Sent.Add(message.Key);
            return Task.CompletedTask;
        }
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly OutboxOptions Options = new() { BatchSize = 10, BaseBackoffMs = 2000, MaxBackoffMs = 300_000 };

    private static OutboxDispatcher Create(FakeBatch batch, FakeSender sender) =>
        new(new FakeRepository(batch), sender, Microsoft.Extensions.Options.Options.Create(Options), new FixedTime(Now), NullLogger<OutboxDispatcher>.Instance);

    private static OutboxMessage Msg(long id, int attempts = 0) => new(id, "comments.raw", $"c{id}", "{}", attempts);

    [Fact]
    public async Task AllRowsDelivered_AreMarkedPublished_AndCommitted()
    {
        var batch = new FakeBatch([Msg(1), Msg(2)]);
        var sender = new FakeSender(_ => null);

        var claimed = await Create(batch, sender).DispatchOnceAsync(CancellationToken.None);

        Assert.Equal(2, claimed);
        Assert.Equal([1L, 2L], batch.Published);
        Assert.Empty(batch.Failed);
        Assert.True(batch.Committed);
        Assert.True(batch.Disposed);
    }

    [Fact]
    public async Task FailedRow_IsRescheduledWithBackoff_OthersStillPublished()
    {
        var batch = new FakeBatch([Msg(1), Msg(2, attempts: 3), Msg(3)]);
        var sender = new FakeSender(m => m.OutboxId == 2
            ? new ProduceException<string, string>(new Error(ErrorCode.Local_MsgTimedOut, "Local: Message timed out"), new DeliveryResult<string, string>())
            : null);

        await Create(batch, sender).DispatchOnceAsync(CancellationToken.None);

        Assert.Equal([1L, 3L], batch.Published);
        var (id, error, next) = Assert.Single(batch.Failed);
        Assert.Equal(2, id);
        Assert.Contains("Local_MsgTimedOut", error);
        // 4th failure: base 2 s · 2^3 = 16 s, ±20 % jitter.
        Assert.InRange(next - Now, TimeSpan.FromSeconds(12.8), TimeSpan.FromSeconds(19.2));
        Assert.True(batch.Committed);
    }

    [Fact]
    public async Task EmptyBatch_DoesNothing()
    {
        var batch = new FakeBatch([]);

        Assert.Equal(0, await Create(batch, new FakeSender(_ => null)).DispatchOnceAsync(CancellationToken.None));
        Assert.False(batch.Committed);
        Assert.True(batch.Disposed);
    }

    [Theory]
    [InlineData(1, 2000)]
    [InlineData(2, 4000)]
    [InlineData(5, 32000)]
    [InlineData(20, 300000)]
    [InlineData(int.MaxValue, 300000)]
    public void Backoff_IsExponential_AndCapped(int attempts, double expectedMs)
    {
        var noJitter = OutboxBackoff.Compute(attempts, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(5), 0.5);
        Assert.Equal(expectedMs, noJitter.TotalMilliseconds, precision: 3);

        var low = OutboxBackoff.Compute(attempts, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(5), 0);
        var high = OutboxBackoff.Compute(attempts, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(5), 0.999999);
        Assert.InRange(low.TotalMilliseconds, expectedMs * 0.8 - 0.01, expectedMs);
        Assert.InRange(high.TotalMilliseconds, expectedMs, Math.Min(300000, expectedMs * 1.2) + 0.01);
    }

    [Fact]
    public void ErrorDescription_NeverEchoesArbitraryExceptionMessages_AndIsTruncated()
    {
        var generic = OutboxDispatcher.DescribeError(new InvalidOperationException("user travel_vibes said: secret text"));
        Assert.Equal(nameof(InvalidOperationException), generic);

        var kafka = OutboxDispatcher.DescribeError(new KafkaException(new Error(ErrorCode.BrokerNotAvailable, new string('r', 1000))));
        Assert.True(kafka.Length <= OutboxDispatcher.MaxErrorLength);
        Assert.StartsWith("KafkaException: BrokerNotAvailable", kafka);
    }

    [Fact]
    public void ProducerConfig_IsIdempotent_WithAcksAll()
    {
        var config = KafkaOutboxSender.BuildConfig(new KafkaOptions { BootstrapServers = "kafka:29092" });

        Assert.True(config.EnableIdempotence);
        Assert.Equal(Acks.All, config.Acks);
        Assert.True(config.MaxInFlight <= 5);
    }
}
