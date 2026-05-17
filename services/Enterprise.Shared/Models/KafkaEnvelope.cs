namespace Enterprise.Shared.Models
{
    public class KafkaEnvelope<T>
    {
        public string CorrelationId { get; set; } = Guid.NewGuid().ToString();

        public string EventType { get; set; } = typeof(T).Name;

        public string Version { get; set; } = "1.0";

        public DateTimeOffset ProducedAt { get; set; } = DateTimeOffset.UtcNow;

        public T Payload { get; set; } = default!;
    }
}
