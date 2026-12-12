using System.Threading.RateLimiting;
using Enterprise.IngestionService.Configuration;
using Enterprise.IngestionService.Creators;
using Enterprise.IngestionService.Health;
using Enterprise.IngestionService.Outbox;
using Enterprise.IngestionService.Persistence;
using Enterprise.IngestionService.Webhooks;
using Enterprise.Shared.Web.Auth;
using Microsoft.Extensions.Options;
using Npgsql;
using CreatorGrpcClient = Enterprise.CreatorService.Protos.CreatorService.CreatorServiceClient;

namespace Enterprise.IngestionService;

/// <summary>Composition root for the ingestion service (kept out of Program.cs so tests can reason about it).</summary>
public static class IngestionServiceCollectionExtensions
{
    /// <summary>Health-check tag for dependencies that gate <c>/health/ready</c>.</summary>
    public const string ReadyTag = "ready";

    /// <summary>
    /// Registers options (validated at startup — missing Meta secrets or connection string abort the host), the
    /// webhook pipeline, the creator gRPC client, the Postgres outbox and its Kafka publisher, health checks and the
    /// per-IP webhook rate limiter. Deliberately does NOT register JWT auth: Meta authenticates with the HMAC.
    /// </summary>
    public static IServiceCollection AddIngestionService(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<MetaOptions>().Bind(config.GetSection(MetaOptions.Section))
            .Validate(o => MetaOptions.IsUsable(o.AppSecret),
                $"Meta:AppSecret is missing, a placeholder or shorter than {MetaOptions.MinSecretLength} characters.")
            .Validate(o => MetaOptions.IsUsable(o.VerifyToken),
                $"Meta:VerifyToken is missing, a placeholder or shorter than {MetaOptions.MinSecretLength} characters.")
            .ValidateOnStart();

        services.AddOptions<WebhookOptions>().Bind(config.GetSection(WebhookOptions.Section))
            .Validate(o => o.MaxBodyBytes is > 0 and <= 10 * 1024 * 1024, "Webhook:MaxBodyBytes must be 1..10485760.")
            .Validate(o => o.RateLimitPerMinute > 0, "Webhook:RateLimitPerMinute must be > 0.")
            .ValidateOnStart();

        services.AddOptions<CreatorServiceOptions>().Bind(config.GetSection(CreatorServiceOptions.Section))
            .Validate(o => Uri.TryCreate(o.CreatorServiceUrl, UriKind.Absolute, out _), "Grpc:CreatorServiceUrl must be an absolute URL.")
            .Validate(o => o.CreatorDeadlineSeconds > 0 && o.CreatorMaxAttempts >= 1, "Grpc creator deadline/attempts must be positive.")
            .ValidateOnStart();

        services.AddOptions<KafkaOptions>().Bind(config.GetSection(KafkaOptions.Section))
            .Validate(o => !string.IsNullOrWhiteSpace(o.BootstrapServers) && !string.IsNullOrWhiteSpace(o.RawTopic),
                "Kafka:BootstrapServers and Kafka:RawTopic are required.")
            .ValidateOnStart();

        services.AddOptions<OutboxOptions>().Bind(config.GetSection(OutboxOptions.Section))
            .Validate(o => o.BatchSize > 0 && o.BaseBackoffMs > 0 && o.MaxBackoffMs >= o.BaseBackoffMs, "Outbox settings are invalid.")
            .ValidateOnStart();

        services.AddOptions<DatabaseOptions>()
            .Configure<IConfiguration>((o, c) => o.ConnectionString = c.GetConnectionString("Default") ?? string.Empty)
            .Validate(o => !string.IsNullOrWhiteSpace(o.ConnectionString), "ConnectionStrings:Default is required.")
            .ValidateOnStart();

        services.TryAddSingletonTimeProvider();
        services.AddSmaApiErrors();

        services.AddSingleton(sp => NpgsqlDataSource.Create(sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString));
        services.AddSingleton<IIngestionStore, PostgresIngestionStore>();
        services.AddSingleton<IOutboxRepository, PostgresOutboxRepository>();
        services.AddSingleton<IOutboxSender, KafkaOutboxSender>();
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<OutboxPublisherService>();

        services.AddGrpcClient<CreatorGrpcClient>((sp, o) =>
            o.Address = new Uri(sp.GetRequiredService<IOptions<CreatorServiceOptions>>().Value.CreatorServiceUrl));
        services.AddScoped<ICreatorValidator, GrpcCreatorValidator>();
        services.AddScoped<WebhookProcessor>();

        services.AddSingleton<KafkaHealthCheck>();
        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", tags: [ReadyTag])
            .AddCheck<KafkaHealthCheck>("kafka", tags: [ReadyTag]);

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(WebhookEndpoints.RateLimitPolicy, http =>
            {
                var limit = http.RequestServices.GetRequiredService<IOptions<WebhookOptions>>().Value.RateLimitPerMinute;
                // ingestion-service is exposed directly (no proxy in front), so RemoteIpAddress is the client.
                var key = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
        });

        return services;
    }

    private static void TryAddSingletonTimeProvider(this IServiceCollection services)
    {
        if (services.All(d => d.ServiceType != typeof(TimeProvider)))
            services.AddSingleton(TimeProvider.System);
    }
}
