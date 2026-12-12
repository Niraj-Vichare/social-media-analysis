using Confluent.Kafka;
using Enterprise.CommentService.Configuration;
using Enterprise.Shared.Contracts;
using Microsoft.Extensions.Options;

namespace Enterprise.CommentService.Messaging;

/// <summary>Publishes <see cref="DlqMessageV1"/> records. Throws if the broker does not acknowledge (caller must not commit).</summary>
public interface IDeadLetterPublisher
{
    Task PublishAsync(DlqMessageV1 message, string? key, CancellationToken ct);
}

/// <summary>
/// Kafka DLQ producer (<c>Kafka:DlqTopic</c>) with idempotent, fully-acknowledged delivery. The producer is created lazily
/// so the service starts (and the API serves) while the broker is down.
/// </summary>
public sealed class KafkaDeadLetterPublisher : IDeadLetterPublisher, IDisposable
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(5);
    private const int DeliveryTimeoutMs = 15_000;

    private readonly string _topic;
    private readonly Lazy<IProducer<string, string>> _producer;

    public KafkaDeadLetterPublisher(IOptions<KafkaOptions> options)
    {
        var o = options.Value;
        _topic = o.DlqTopic;
        _producer = new Lazy<IProducer<string, string>>(() => new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = o.BootstrapServers,
            ClientId = "comment-service-dlq",
            EnableIdempotence = true,
            Acks = Acks.All,
            MessageTimeoutMs = DeliveryTimeoutMs,
        }).Build());
    }

    public async Task PublishAsync(DlqMessageV1 message, string? key, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        // `!`: Kafka permits null keys and the string serializer writes them as null; we keep the original key (normally comment_id)
        // so the DLQ record lands in a predictable partition for replay.
        await _producer.Value.ProduceAsync(_topic,
            new Message<string, string> { Key = key!, Value = ContractJson.Serialize(message) }, ct);
    }

    public void Dispose()
    {
        if (!_producer.IsValueCreated) return;
        _producer.Value.Flush(FlushTimeout);
        _producer.Value.Dispose();
    }
}
