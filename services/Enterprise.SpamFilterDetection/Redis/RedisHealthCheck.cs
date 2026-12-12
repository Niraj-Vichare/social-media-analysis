using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace Enterprise.SpamFilterDetection.Redis;

/// <summary>
/// Pings Redis. Unreachable Redis reports <b>Degraded</b>, not Unhealthy: the service still answers (keyword and
/// username signals need no Redis), so grpc.health.v1 keeps reporting SERVING; the degradation is visible in logs.
/// </summary>
public sealed class RedisHealthCheck(IConnectionMultiplexer redis) : IHealthCheck
{
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(2);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await redis.GetDatabase().PingAsync().WaitAsync(PingTimeout, ct);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            return HealthCheckResult.Degraded($"redis unreachable ({ex.GetType().Name})");
        }
    }
}
