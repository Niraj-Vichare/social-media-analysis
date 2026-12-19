using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Enterprise.DbMigrator.Tests;

/// <summary>
/// The migrator reads its connection string from a process-wide environment variable and writes to the console, so
/// every test that runs it belongs to this collection and runs one at a time.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MigratorProcessCollection
{
    public const string Name = "migrator-process";
}

internal static class MigratorRunner
{
    /// <summary>Runs the migrator as Program.cs does and returns the exit code with everything it printed.</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(string? connectionString, params string[] args)
    {
        const string variable = "ConnectionStrings__Default";
        var previous = Environment.GetEnvironmentVariable(variable);
        var (stdout, stderr) = (Console.Out, Console.Error);
        var buffer = new StringWriter();
        var output = TextWriter.Synchronized(buffer);
        try
        {
            Environment.SetEnvironmentVariable(variable, connectionString);
            Console.SetOut(output);
            Console.SetError(output);
            var code = await MigratorApp.RunAsync(args, CancellationToken.None);
            return (code, buffer.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }
    }
}

/// <summary>Configuration errors end with exit code 2 and a message that never contains the connection string.</summary>
[Collection(MigratorProcessCollection.Name)]
public sealed class MigratorConfigurationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Missing_connection_string(string? value)
    {
        var (code, output) = await MigratorRunner.RunAsync(value);
        Assert.Equal(ExitCodes.ConfigurationError, code);
        Assert.Contains("ConnectionStrings__Default is not set", output);
    }

    [Fact]
    public async Task Invalid_scripts_directory()
    {
        using var dir = new ScriptDirectory().Add("oops.sql");
        var (code, output) = await MigratorRunner.RunAsync("Host=db;Password=hunter2", "--scripts", dir.Path);
        Assert.Equal(ExitCodes.ConfigurationError, code);
        Assert.Contains("oops.sql", output);
        Assert.DoesNotContain("hunter2", output);
    }

    [Theory]
    [InlineData("hunter2")]
    [InlineData("Host=db;Port=hunter2")]
    [InlineData("Host=db;hunter2=x")]
    public async Task Malformed_connection_string(string value)
    {
        using var dir = new ScriptDirectory().Add("V001__a.sql");
        var (code, output) = await MigratorRunner.RunAsync(value, "--scripts", dir.Path);
        Assert.Equal(ExitCodes.ConfigurationError, code);
        Assert.DoesNotContain("hunter2", output);
    }
}

/// <summary>Migrations against a real Postgres 16 (regression: ADR-0003, X-21). Requires Docker.</summary>
[Trait("Category", "Integration")]
[Collection(MigratorProcessCollection.Name)]
public sealed class MigratorPostgresTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, connection);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Repository_migrations_build_the_schema_and_a_second_run_changes_nothing()
    {
        var expected = MigrationScriptLoader.Load(Path.Combine(AppContext.BaseDirectory, "migrations")).Count;

        var first = await MigratorRunner.RunAsync(_postgres.GetConnectionString());
        Assert.True(first.ExitCode == ExitCodes.Success, first.Output);
        Assert.Equal(expected, await ScalarAsync<long>("SELECT count(*) FROM public.schema_versions"));
        Assert.Equal("ingestion.outbox", await ScalarAsync<string>("SELECT to_regclass('ingestion.outbox')::text"));

        var second = await MigratorRunner.RunAsync(_postgres.GetConnectionString());
        Assert.Equal(ExitCodes.Success, second.ExitCode);
        Assert.Contains("up to date", second.Output);
        Assert.Equal(expected, await ScalarAsync<long>("SELECT count(*) FROM public.schema_versions"));
    }

    [Fact]
    public async Task Failed_script_is_rolled_back_earlier_scripts_stay_and_a_fixed_script_can_be_rerun()
    {
        using var dir = new ScriptDirectory()
            .Add("V001__ok.sql", "CREATE TABLE a (id int);")
            .Add("V002__broken.sql", "CREATE TABLE b (id int); INSERT INTO missing_table VALUES (1);");

        var failed = await MigratorRunner.RunAsync(_postgres.GetConnectionString(), "--scripts", dir.Path);

        Assert.Equal(ExitCodes.MigrationFailed, failed.ExitCode);
        Assert.Contains("V002__broken.sql", failed.Output);
        Assert.Equal((true, false), (await ScalarAsync<bool>("SELECT to_regclass('a') IS NOT NULL"), await ScalarAsync<bool>("SELECT to_regclass('b') IS NOT NULL")));

        dir.Add("V002__broken.sql", "CREATE TABLE b (id int);");
        Assert.Equal(ExitCodes.Success, (await MigratorRunner.RunAsync(_postgres.GetConnectionString(), "--scripts", dir.Path)).ExitCode);
        Assert.Equal(2, await ScalarAsync<long>("SELECT count(*) FROM public.schema_versions"));
    }

    /// <summary>DbUp variable substitution must stay off: it would corrupt function bodies quoted with $name$.</summary>
    [Fact]
    public async Task Dollar_quoted_bodies_are_applied_unchanged()
    {
        using var dir = new ScriptDirectory().Add("V001__fn.sql",
            "CREATE FUNCTION f() RETURNS text LANGUAGE plpgsql AS $body$ BEGIN RETURN '$x$'; END $body$;");
        var run = await MigratorRunner.RunAsync(_postgres.GetConnectionString(), "--scripts", dir.Path);
        Assert.True(run.ExitCode == ExitCodes.Success, run.Output);
        Assert.Equal("$x$", await ScalarAsync<string>("SELECT f()"));
    }

    [Fact]
    public async Task Wrong_password_is_database_unreachable_and_never_printed()
    {
        var wrong = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Password = "hunter2" }.ConnectionString;
        using var dir = new ScriptDirectory().Add("V001__a.sql");
        // Runs the full retry budget (about 65 s), the documented behaviour while a database starts.
        var (code, output) = await MigratorRunner.RunAsync(wrong, "--scripts", dir.Path);
        Assert.Equal(ExitCodes.DatabaseUnreachable, code);
        Assert.Contains("attempt 10/10", output);
        Assert.DoesNotContain("hunter2", output);
    }
}
