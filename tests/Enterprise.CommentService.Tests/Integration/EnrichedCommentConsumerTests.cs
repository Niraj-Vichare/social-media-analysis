using System.Collections.Concurrent;
using Enterprise.CommentService.Configuration;
using Enterprise.CommentService.Health;
using Enterprise.CommentService.Messaging;
using Enterprise.CommentService.Persistence;
using Enterprise.CommentService.Tests.TestSupport;
using Enterprise.Shared.Contracts;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Enterprise.CommentService.Tests.Integration;

/// <summary>
/// Offset handling of <see cref="EnrichedCommentConsumer"/> against a real broker (regression: X-08/BE-C-06, where a failed
/// message was skipped as soon as a later one committed). Persistence is faked; its SQL has its own integration tests.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EnrichedCommentConsumerTests(KafkaFixture kafka) : IClassFixture<KafkaFixture>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private sealed class RecordingWriter(Func<string, CancellationToken, Task>? onPersist = null) : IEnrichedCommentWriter
    {
        public ConcurrentQueue<string> Persisted { get; } = new();

        public async Task<PersistOutcome> PersistAsync(EnrichedCommentBatch batch, CancellationToken ct)
        {
            if (onPersist is not null) await onPersist(batch.Raw.CommentId, ct);
            Persisted.Enqueue(batch.Raw.CommentId);
            return PersistOutcome.Inserted;
        }
    }

    /// <summary>A DLQ that can be switched off.</summary>
    private sealed class SwitchableDlq : IDeadLetterPublisher
    {
        public volatile bool Down;
        public int Failures;
        public ConcurrentQueue<DlqMessageV1> Published { get; } = new();

        public Task PublishAsync(DlqMessageV1 message, string? key, CancellationToken ct)
        {
            if (Down)
            {
                Interlocked.Increment(ref Failures);
                throw new InvalidOperationException("dlq down (test)");
            }
            Published.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private KafkaOptions OptionsFor(string topic, string dlqTopic = "unused") => new()
    {
        BootstrapServers = kafka.BootstrapServers, EnrichedTopic = topic, DlqTopic = dlqTopic, GroupId = $"g-{topic}",
    };

    private static EnrichedCommentConsumer Consumer(KafkaOptions options, IEnrichedCommentWriter writer, IDeadLetterPublisher dlq) =>
        new(new EnrichedMessageHandler(writer, dlq, Options.Create(new ModerationOptions()), NullLogger<EnrichedMessageHandler>.Instance,
                RetryBackoff.Default, (_, _) => Task.CompletedTask),
            Options.Create(options), NullLogger<EnrichedCommentConsumer>.Instance);

    private static (string Key, string Value) Valid(string id) => (id, ContractJson.Serialize(TestMessages.For(1001, id)));

    private static async Task EventuallyAsync(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Timed out waiting: {because}");
            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task Persisted_messages_are_committed_in_order()
    {
        var options = OptionsFor(await kafka.CreateTopicAsync("ok"));
        await kafka.ProduceAsync(options.EnrichedTopic, Valid("c1"), Valid("c2"), Valid("c3"));
        var writer = new RecordingWriter();
        using var consumer = Consumer(options, writer, new SwitchableDlq());

        await consumer.StartAsync(default);
        await EventuallyAsync(() => writer.Persisted.Count == 3, "three messages persisted");
        await consumer.StopAsync(default);

        Assert.Equal(["c1", "c2", "c3"], writer.Persisted);
        Assert.Equal(3, kafka.CommittedOffset(options.EnrichedTopic, options.GroupId));
    }

    [Fact]
    public async Task Poison_message_goes_to_the_dlq_topic_and_does_not_block_the_next_one()
    {
        var options = OptionsFor(await kafka.CreateNamedTopicAsync(KafkaTopics.Enriched), await kafka.CreateNamedTopicAsync(KafkaTopics.DeadLetter));
        await kafka.ProduceAsync(options.EnrichedTopic, ("bad", "{not json"), Valid("good"));
        var writer = new RecordingWriter();
        using var dlq = new KafkaDeadLetterPublisher(Options.Create(options));
        using var consumer = Consumer(options, writer, dlq);

        await consumer.StartAsync(default);
        await EventuallyAsync(() => writer.Persisted.Count == 1, "the valid message persisted");
        await consumer.StopAsync(default);

        Assert.Equal(["good"], writer.Persisted);
        Assert.Equal(2, kafka.CommittedOffset(options.EnrichedTopic, options.GroupId));
        var record = kafka.ReadFirst(options.DlqTopic);
        Assert.NotNull(record);
        Assert.Equal("bad", record.Message.Key);
        var message = ContractJson.Deserialize<DlqMessageV1>(record.Message.Value);
        Assert.Equal(("parse", "{not json", options.EnrichedTopic, 0L),
            (message.Stage, message.Payload, message.SourceTopic, message.SourceOffset ?? -1));
    }

    [Fact]
    public async Task Message_that_can_be_neither_stored_nor_dead_lettered_is_retried_and_never_skipped()
    {
        var options = OptionsFor(await kafka.CreateTopicAsync("stuck"));
        await kafka.ProduceAsync(options.EnrichedTopic, ("bad", "{not json"), Valid("later"));
        var writer = new RecordingWriter();
        var dlq = new SwitchableDlq { Down = true };
        using var consumer = Consumer(options, writer, dlq);

        await consumer.StartAsync(default);
        await EventuallyAsync(() => Volatile.Read(ref dlq.Failures) >= 2, "the same record retried after a rewind");
        Assert.Empty(writer.Persisted); // the later message must wait, otherwise its commit would skip the failed one
        Assert.Null(kafka.CommittedOffset(options.EnrichedTopic, options.GroupId));

        dlq.Down = false;
        await EventuallyAsync(() => writer.Persisted.Count == 1, "processing resumed after the DLQ recovered");
        await consumer.StopAsync(default);

        Assert.Equal(0, Assert.Single(dlq.Published).SourceOffset);
        Assert.Equal(["later"], writer.Persisted);
        Assert.Equal(2, kafka.CommittedOffset(options.EnrichedTopic, options.GroupId));
    }

    [Fact]
    public async Task Message_in_flight_at_shutdown_is_not_committed_and_is_redelivered()
    {
        var options = OptionsFor(await kafka.CreateTopicAsync("shutdown"));
        await kafka.ProduceAsync(options.EnrichedTopic, Valid("inflight"));
        var started = new TaskCompletionSource();
        var hanging = new RecordingWriter(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        });
        using (var first = Consumer(options, hanging, new SwitchableDlq()))
        {
            await first.StartAsync(default);
            await started.Task.WaitAsync(Patience);
            await first.StopAsync(default);
        }
        Assert.Empty(hanging.Persisted);
        Assert.Null(kafka.CommittedOffset(options.EnrichedTopic, options.GroupId));

        var writer = new RecordingWriter();
        using var second = Consumer(options, writer, new SwitchableDlq());
        await second.StartAsync(default);
        await EventuallyAsync(() => writer.Persisted.Count == 1, "the message redelivered to the next instance");
        await second.StopAsync(default);
        Assert.Equal(["inflight"], writer.Persisted);
    }

    [Fact]
    public async Task Kafka_health_check_is_healthy_when_the_broker_answers()
    {
        using var check = new KafkaHealthCheck(Options.Create(OptionsFor("any")));
        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
    }
}
