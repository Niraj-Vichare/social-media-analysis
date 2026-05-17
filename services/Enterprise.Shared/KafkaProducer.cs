
using Confluent.Kafka;
using Enterprise.Shared.Kafka;
using Enterprise.Shared.Models;
using Microsoft;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Enterprise.IngestionService.Kafka
{
    public class KafkaProducer : IKafkaProducer, IDisposable
    {
        private readonly IProducer<string, string> _producer;
        private readonly ILogger<KafkaProducer> _logger;
        private bool _disposed;

        public KafkaProducer(IOptions<KafkaConfig> options, ILogger<KafkaProducer> logger)
        {
            _logger = logger;

            var settings = options.Value;
            if (string.IsNullOrWhiteSpace(settings.BootstrapServers))
                throw new InvalidOperationException("Kafka BootstrapServers is missing.");

            var config = new ProducerConfig
            {
                BootstrapServers = settings.BootstrapServers,

                // Reliability
                Acks = Acks.All,
                EnableIdempotence = true,

                // Retries
                MessageSendMaxRetries = 5,
                RetryBackoffMs = 1000,

                // Throughput
                CompressionType = CompressionType.Snappy,
                LingerMs = 5,
                BatchSize = 32_768,

                // Timeouts
                MessageTimeoutMs = 10_000,
                SocketKeepaliveEnable = true,

                ClientId = "ingestion-service"
            };

            _producer = new ProducerBuilder<string, string>(config)
                .SetErrorHandler((_, e) =>
                {
                    _logger.LogError(
                        "Kafka producer error. Code={Code}, Reason={Reason}",
                        e.Code,
                        e.Reason);
                })
                .Build();
        }

        public async Task PublishAsync<T>(string topic,string key,T message,string? correlationId = null,CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (string.IsNullOrWhiteSpace(topic))
                throw new ArgumentException("Topic cannot be empty.", nameof(topic));

            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Key cannot be empty.", nameof(key));

            correlationId ??= Guid.NewGuid().ToString("N");

            var envelope = new KafkaEnvelope<T>
            {
                CorrelationId = correlationId,
                EventType = typeof(T).Name,
                Version = "1.0",
                ProducedAt = DateTimeOffset.UtcNow,
                Payload = message
            };

            var json = JsonSerializer.Serialize(envelope);

            var kafkaMessage = new Message<string, string>
            {
                Key = key,
                Value = json,
                Headers = new Headers
                {
                    { KafkaHeaderNames.CorrelationId, Encoding.UTF8.GetBytes(correlationId) },
                    { KafkaHeaderNames.EventType, Encoding.UTF8.GetBytes(typeof(T).Name) },
                    { KafkaHeaderNames.EventVersion, Encoding.UTF8.GetBytes("1.0") },
                    { KafkaHeaderNames.ProducedAt, Encoding.UTF8.GetBytes(DateTimeOffset.UtcNow.ToString("O")) },
                    { KafkaHeaderNames.Source, Encoding.UTF8.GetBytes("ingestion-service") }
                }
            };

            var sw = Stopwatch.StartNew();

            try
            {
                var result = await _producer.ProduceAsync(topic, kafkaMessage, ct);

                sw.Stop();

                _logger.LogInformation(
                    "Kafka message published. Topic={Topic}, Partition={Partition}, Offset={Offset}, Key={Key}, CorrelationId={CorrelationId}, DurationMs={DurationMs}",
                    result.Topic,
                    result.Partition.Value,
                    result.Offset.Value,
                    key,
                    correlationId,
                    sw.ElapsedMilliseconds);
            }
            catch (ProduceException<string, string> ex)
            {
                sw.Stop();

                _logger.LogError(
                    ex,
                    "Kafka publish failed. Topic={Topic}, Key={Key}, CorrelationId={CorrelationId}, Reason={Reason}, DurationMs={DurationMs}",
                    topic,
                    key,
                    correlationId,
                    ex.Error.Reason,
                    sw.ElapsedMilliseconds);

                throw;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try
            {
                _producer.Flush(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Kafka producer flush failed during shutdown.");
            }

            _producer.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}