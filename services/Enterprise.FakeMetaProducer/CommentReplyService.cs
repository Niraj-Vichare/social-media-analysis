using Enterprise.FakeMetaProducer.Models;
using Enterprise.FakeMetaProducer;

namespace Enterprise.FakeMetaProducer
{
    public class CommentReplayService
    {
        private readonly CsvCommentReader _reader;
        private readonly KafkaProducerService _producer;

        public CommentReplayService(
            CsvCommentReader reader,
            KafkaProducerService producer)
        {
            _reader = reader;
            _producer = producer;
        }

        public async Task RunAsync(
            CancellationToken cancellationToken = default)
        {
            var rows = _reader.ReadAll();

            Console.WriteLine($"Loaded {rows.Count} rows from CSV.");

            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var message = CommentMapper.ToRawMessage(row);

                await _producer.PublishAsync(
                    message,
                    cancellationToken);

                // Simulate realistic ingestion delay
                await Task.Delay(1000, cancellationToken);
            }

            Console.WriteLine("Replay completed.");
        }
    }
}