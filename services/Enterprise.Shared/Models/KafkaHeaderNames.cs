namespace Enterprise.Shared.Models
{
    public static class KafkaHeaderNames
    {
        public const string CorrelationId = "x-correlation-id";
        public const string EventType = "x-event-type";
        public const string EventVersion = "x-event-version";
        public const string ProducedAt = "x-produced-at";
        public const string Source = "x-source";
    }
}
