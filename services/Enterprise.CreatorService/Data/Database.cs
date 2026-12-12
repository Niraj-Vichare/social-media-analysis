using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Enterprise.CreatorService.Data;

/// <summary>Registers the PostgreSQL data source from <c>ConnectionStrings:Default</c> (audit X-03/BE-S-14).</summary>
public static class DatabaseRegistration
{
    /// <summary>Configuration key of the connection string (env: <c>ConnectionStrings__Default</c>).</summary>
    public const string ConnectionStringName = "Default";

    /// <summary>
    /// Registers a singleton <see cref="NpgsqlDataSource"/> and the repositories. Throws at startup when the
    /// connection string is missing, instead of failing at the first query.
    /// </summary>
    public static IServiceCollection AddCreatorDatabase(this IServiceCollection services, IConfiguration config)
    {
        var connectionString = config.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                $"ConnectionStrings:{ConnectionStringName} is required (set ConnectionStrings__{ConnectionStringName}).");

        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<ICreatorAccountRepository, CreatorAccountRepository>();
        services.AddSingleton<IRefreshTokenStore, RefreshTokenStore>();
        services.AddSingleton<IInstagramTokenRepository, InstagramTokenRepository>();
        return services;
    }

    /// <summary>
    /// Converts a UTC <see cref="DateTime"/> into a <see cref="DateTimeOffset"/> parameter. Dapper sends DateTime as
    /// <c>DbType.DateTime</c>, which Npgsql maps to <c>timestamp without time zone</c>; DateTimeOffset maps to <c>timestamptz</c>.
    /// </summary>
    internal static DateTimeOffset Ts(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    /// <inheritdoc cref="Ts(DateTime)"/>
    internal static DateTimeOffset? Ts(DateTime? utc) => utc is null ? null : Ts(utc.Value);
}

/// <summary>Readiness probe: the database answers <c>SELECT 1</c>.</summary>
public sealed class PostgresHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var cmd = dataSource.CreateCommand("SELECT 1");
            await cmd.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            // Defined outcome: report unhealthy (503). The exception is not echoed to the caller.
            return HealthCheckResult.Unhealthy("Database unavailable.", ex);
        }
    }
}
