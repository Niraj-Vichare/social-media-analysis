using Confluent.Kafka;
using Enterprise.CommentService.BusinessLogic.Interface;
using Enterprise.Shared.Models;
using Microsoft.Extensions.Options;

namespace Enterprise.CommentService.Kafka
{
    public class EnrichCommentConsumer : BackgroundService
    {
        private readonly ILogger<EnrichCommentConsumer> _logger;
        private readonly IServiceProvider _serviceProvider;
        private readonly ConsumerConfig _consumerConfig;
        private IOptions<KafkaConfig> _kafkaConfig;
        private IConsumer<string, string>? _consumer; 

        public EnrichCommentConsumer(
            ILogger<EnrichCommentConsumer> logger,
            IServiceProvider serviceProvider,
            IOptions<KafkaConfig> kafkaConfig)
        {
            _logger = logger;
            _serviceProvider = serviceProvider;
            _kafkaConfig = kafkaConfig; 

            var settings = kafkaConfig.Value;

            _consumerConfig = new ConsumerConfig
            {
                BootstrapServers = settings.BootstrapServers,
                GroupId = settings.Consumer.GroupId,
                EnableAutoCommit = settings.Consumer.EnableAutoCommit,
                SessionTimeoutMs = settings.Consumer.SessionTimeoutMs,
                MaxPollIntervalMs = settings.Consumer.MaxPollIntervalMs,
                AutoOffsetReset = Enum.Parse<AutoOffsetReset>(settings.Consumer.AutoOffsetReset, true)
            };
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await Task.Yield();

            // Initialize consumer instance
            _consumer = new ConsumerBuilder<string, string>(_consumerConfig).Build();
            _consumer.Subscribe(_kafkaConfig.Value.Topics.CommentsTopic);

            _logger.LogInformation("Kafka Consumer started and subscribed.");

            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        var result = _consumer.Consume(TimeSpan.FromMilliseconds(100));
                        if (result == null) continue;

                        _logger.LogInformation($"Received message: {result.Message.Value}");

                        using (var scope = _serviceProvider.CreateScope())
                        {
                            var commentService = scope.ServiceProvider.GetRequiredService<ICommentService>();

                            await commentService.ProcessEnrichmentAsync(result.Message.Value);
                        }

                        if (_consumerConfig.EnableAutoCommit == false)
                        {
                            _consumer.Commit(result);
                        }
                    }
                    catch (ConsumeException ex)
                    {
                        _logger.LogError(ex, "Error occurred during Kafka consumption");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Business logic error processing Kafka message");
                        // Decide here if you want to skip or retry depending on your business rules
                    }
                }
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Kafka consumer stopping due to cancellation request.");
            }
            finally
            {
                StopConsumerGracefully();
            }
        }

        private void StopConsumerGracefully()
        {
            if (_consumer != null)
            {
                try
                {
                    _consumer.Close(); // Leaves the consumer group cleanly, triggers rebalance instantly
                    _logger.LogInformation("Kafka consumer connection closed cleanly.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error closing Kafka consumer.");
                }
            }
        }

        // Framework calls Dispose automatically when BackgroundService shuts down
        public override void Dispose()
        {
            StopConsumerGracefully();
            _consumer?.Dispose();
            base.Dispose();
        }
    }
}
