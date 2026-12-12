using Confluent.Kafka;
using Enterprise.IngestionService.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Enterprise.IngestionService.Health;

/// <summary>Readiness: Postgres answers <c>SELECT 1</c>. Reports only the exception type (no connection details).</summary>
public sealed class PostgresHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await using var cmd = dataSource.CreateCommand("SELECT 1");
            await cmd.ExecuteScalarAsync(ct);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            return HealthCheckResult.Unhealthy($"postgres unreachable ({ex.GetType().Name})");
        }
    }
}

/// <summary>Readiness: the Kafka cluster returns metadata within 3 s.</summary>
public sealed class KafkaHealthCheck(IOptions<KafkaOptions> options) : IHealthCheck, IDisposable
{
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(3);
    private readonly Lazy<IAdminClient> _admin = new(() =>
        new AdminClientBuilder(new AdminClientConfig { BootstrapServers = options.Value.BootstrapServers, ClientId = "ingestion-health" }).Build());

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            // GetMetadata is synchronous in Confluent.Kafka; keep it off the request thread.
            var metadata = await Task.Run(() => _admin.Value.GetMetadata(MetadataTimeout), ct);
            return metadata.Brokers.Count > 0
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("kafka returned no brokers");
        }
        catch (KafkaException ex)
        {
            return HealthCheckResult.Unhealthy($"kafka unreachable ({ex.Error.Code})");
        }
    }

    public void Dispose()
    {
        if (_admin.IsValueCreated) _admin.Value.Dispose();
    }
}
