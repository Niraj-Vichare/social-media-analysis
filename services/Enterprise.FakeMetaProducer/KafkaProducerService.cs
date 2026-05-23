using Confluent.Kafka;
using Enterprise.FakeMetaProducer.Models.Config;
using Enterprise.FakeMetaProducer.Models.Message;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Enterprise.FakeMetaProducer
{
    public class KafkaProducerService : IDisposable
    {
        private readonly KafkaConfig _config;
        private readonly IProducer<string, string> _producer;

        public KafkaProducerService(KafkaConfig config)
        {
            _config = config;

            var producerConfig = new ProducerConfig
            {
                BootstrapServers = _config.BootstrapServers,
                Acks = Acks.All
            };

            _producer = new ProducerBuilder<string, string>(producerConfig)
                .Build();
        }

        public async Task PublishAsync(
            RawComments message,
            CancellationToken cancellationToken = default)
        {
            var kafkaMessage = new Message<string, string>
            {
                Key = message.CommentId,
                Value = JsonSerializer.Serialize(message)
            };

            var result = await _producer.ProduceAsync(
                _config.Topics.CommentsTopic,
                kafkaMessage,
                cancellationToken);

            Console.WriteLine(
                $"Produced CommentId={message.CommentId} " +
                $"to {result.TopicPartitionOffset}");
        }

        public void Dispose()
        {
            _producer.Flush(TimeSpan.FromSeconds(5));
            _producer.Dispose();
        }
    }
}
