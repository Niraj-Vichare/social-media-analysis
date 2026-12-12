using Enterprise.CommentService.Configuration;
using Enterprise.CommentService.Health;
using Enterprise.CommentService.Messaging;
using Enterprise.CommentService.Persistence;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Enterprise.CommentService.Infrastructure;

/// <summary>Registers comment-service infrastructure: options, PostgreSQL, Kafka consumer/DLQ, repositories, health checks.</summary>
public static class ServiceCollectionExtensions
{
    public const string ReadyTag = "ready";

    /// <summary>
    /// Requires <c>ConnectionStrings:Default</c> (secret; env only). Options are validated at startup.
    /// </summary>
    public static IServiceCollection AddCommentServiceInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<KafkaOptions>().Bind(config.GetSection(KafkaOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<ModerationOptions>().Bind(config.GetSection(ModerationOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();

        // Resolved on first use; the hosted consumer resolves it at startup, so a missing value still fails fast.
        services.AddSingleton(sp =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("ConnectionStrings:Default is required (set ConnectionStrings__Default).");
            return NpgsqlDataSource.Create(connectionString);
        });

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IEnrichedCommentWriter, EnrichedCommentWriter>();
        services.AddSingleton<ICommentReadRepository, CommentReadRepository>();
        services.AddSingleton<IModerationRepository, ModerationRepository>();

        services.AddSingleton<IDeadLetterPublisher, KafkaDeadLetterPublisher>();
        services.AddSingleton(sp => new EnrichedMessageHandler(
            sp.GetRequiredService<IEnrichedCommentWriter>(),
            sp.GetRequiredService<IDeadLetterPublisher>(),
            sp.GetRequiredService<IOptions<ModerationOptions>>(),
            sp.GetRequiredService<ILogger<EnrichedMessageHandler>>(),
            RetryBackoff.Default,
            Task.Delay));
        services.AddHostedService<EnrichedCommentConsumer>();

        services.AddSingleton<KafkaHealthCheck>();
        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", tags: [ReadyTag])
            .AddCheck<KafkaHealthCheck>("kafka", tags: [ReadyTag]);

        return services;
    }
}
