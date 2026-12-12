using Confluent.Kafka;
using Enterprise.IngestionService.Configuration;
using Microsoft.Extensions.Options;

namespace Enterprise.IngestionService.Outbox;

/// <summary>
/// Idempotent Kafka producer for outbox rows (TARGET_SPEC §6): <c>enable.idempotence=true</c>, <c>acks=all</c>.
/// <see cref="SendAsync"/> completes after the broker acknowledged the write; failures surface as exceptions.
/// Flushes in-flight messages on dispose (graceful shutdown).
/// </summary>
public sealed class KafkaOutboxSender : IOutboxSender, IDisposable
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(10);
    private readonly IProducer<string, string> _producer;

    public KafkaOutboxSender(IOptions<KafkaOptions> options)
    {
        var o = options.Value;
        _producer = new ProducerBuilder<string, string>(BuildConfig(o)).Build();
    }

    /// <summary>Producer settings; exposed for tests that assert the durability flags.</summary>
    public static ProducerConfig BuildConfig(KafkaOptions o) => new()
    {
        BootstrapServers = o.BootstrapServers,
        ClientId = "ingestion-service",
        EnableIdempotence = true,
        Acks = Acks.All,
        MaxInFlight = 5,
        MessageTimeoutMs = o.MessageTimeoutMs,
        LingerMs = 5,
    };

    public async Task SendAsync(OutboxMessage message, CancellationToken ct)
    {
        await _producer.ProduceAsync(message.Topic, new Message<string, string> { Key = message.Key, Value = message.Payload }, ct);
    }

    public void Dispose()
    {
        _producer.Flush(FlushTimeout);
        _producer.Dispose();
    }
}
