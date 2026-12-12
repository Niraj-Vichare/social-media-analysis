using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Enterprise.CommentService.Tests.Integration;

/// <summary>
/// Starts PostgreSQL 16 in Docker and applies <c>db/migrations/V*.sql</c> in lexical order (as DbUp does).
/// Requires a running Docker daemon.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();

    public NpgsqlDataSource DataSource { get; private set; } = null!; // assigned in InitializeAsync before any test runs

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        DataSource = NpgsqlDataSource.Create(_container.GetConnectionString());

        var dir = Path.Combine(AppContext.BaseDirectory, "migrations");
        foreach (var file in Directory.GetFiles(dir, "V*.sql").Order(StringComparer.Ordinal))
        {
            await using var cmd = DataSource.CreateCommand(await File.ReadAllTextAsync(file));
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        await DataSource.DisposeAsync();
        await _container.DisposeAsync();
    }

    /// <summary>Runs a scalar query (test assertions).</summary>
    public async Task<T?> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var cmd = DataSource.CreateCommand(sql);
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        var result = await cmd.ExecuteScalarAsync();
        return result is null or DBNull ? default : (T)result;
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
