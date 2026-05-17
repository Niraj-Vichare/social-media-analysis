namespace Enterprise.Shared.Kafka
{
    public interface IKafkaProducer
    {
        Task PublishAsync<T>(string topic, string key, T message, string? correlationId = null, CancellationToken ct = default);
    }
}
