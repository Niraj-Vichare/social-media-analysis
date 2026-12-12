using Confluent.Kafka;
using Enterprise.Shared.Contracts;
using Microsoft.Extensions.Options;

namespace Enterprise.FakeMetaProducer;

/// <summary>Publishes <c>comments.raw</c> v1 messages (seam for tests; Kafka is the only production implementation).</summary>
public interface IRawCommentPublisher
{
    /// <summary>Publish one message keyed by <c>comment_id</c>; throws <see cref="ProduceException{TKey,TValue}"/> after the client's retries.</summary>
    Task PublishAsync(RawCommentV1 message, CancellationToken cancellationToken);

    /// <summary>Wait for in-flight deliveries (bounded).</summary>
    void Flush(TimeSpan timeout);
}

/// <summary>Idempotent Kafka producer (<c>enable.idempotence=true</c>, <c>acks=all</c>), JSON via <see cref="ContractJson"/>.</summary>
public sealed class KafkaRawCommentPublisher : IRawCommentPublisher, IDisposable
{
    private readonly IProducer<string, string> _producer;
    private readonly string _topic;

    public KafkaRawCommentPublisher(IOptions<KafkaOptions> options)
    {
        var kafka = options.Value;
        _topic = kafka.RawTopic;
        _producer = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = kafka.BootstrapServers,
            EnableIdempotence = true,
            Acks = Acks.All,
            LingerMs = 5,
            MessageTimeoutMs = 30_000,
        }).Build();
    }

    public async Task PublishAsync(RawCommentV1 message, CancellationToken cancellationToken)
    {
        await _producer.ProduceAsync(_topic,
            new Message<string, string> { Key = message.CommentId, Value = ContractJson.Serialize(message) },
            cancellationToken);
    }

    public void Flush(TimeSpan timeout) => _producer.Flush(timeout);

    public void Dispose() => _producer.Dispose();
}
