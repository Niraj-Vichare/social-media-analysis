using DbUp;
using DbUp.Engine;
using Npgsql;

namespace Enterprise.DbMigrator;

/// <summary>
/// Applies the forward-only SQL migrations in <c>db/migrations</c> to PostgreSQL with DbUp.
/// Scripts run in ordinal (lexical) file-name order, each in its own transaction, and are journaled
/// in <c>public.schema_versions</c> so a script is applied at most once.
/// Inputs: env <c>ConnectionStrings__Default</c> (required, secret, never logged); optional
/// <c>--scripts &lt;dir&gt;</c> argument or env <c>Migrator__ScriptsPath</c>.
/// Returns a process exit code (see <see cref="ExitCodes"/>); it never throws to the caller.
/// </summary>
public static class MigratorApp
{
    private const string ConnectionStringVariable = "ConnectionStrings__Default";
    private const string ScriptsPathVariable = "Migrator__ScriptsPath";
    private const string JournalSchema = "public";
    private const string JournalTable = "schema_versions";
    private const int MaxConnectAttempts = 10;
    private static readonly TimeSpan InitialConnectDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxConnectDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ScriptExecutionTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Runs the migrator end to end and maps every outcome to an exit code.</summary>
    public static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.Error.WriteLine($"[migrator] {ConnectionStringVariable} is not set.");
            return ExitCodes.ConfigurationError;
        }

        if (!IsValidConnectionString(connectionString))
        {
            // The parser's message can quote parts of the value (including the password), so it is not printed.
            Console.Error.WriteLine($"[migrator] {ConnectionStringVariable} is not a valid PostgreSQL connection string.");
            return ExitCodes.ConfigurationError;
        }

        var scriptsPath = ResolveScriptsPath(args);
        IReadOnlyList<SqlScript> scripts;
        try
        {
            scripts = MigrationScriptLoader.Load(scriptsPath);
        }
        catch (MigrationScriptException ex)
        {
            Console.Error.WriteLine($"[migrator] Invalid migrations in '{scriptsPath}': {ex.Message}");
            return ExitCodes.ConfigurationError;
        }

        Console.WriteLine($"[migrator] Found {scripts.Count} migration script(s) in '{scriptsPath}'.");

        if (!await WaitForDatabaseAsync(connectionString, cancellationToken))
        {
            return ExitCodes.DatabaseUnreachable;
        }

        var engine = DeployChanges.To
            .PostgresqlDatabase(connectionString)
            .WithScripts(scripts)
            .WithTransactionPerScript()
            // Migrations are plain SQL; DbUp's $variable$ substitution would corrupt $$-quoted bodies.
            .WithVariablesDisabled()
            .WithExecutionTimeout(ScriptExecutionTimeout)
            .JournalToPostgresqlTable(JournalSchema, JournalTable)
            .LogToConsole()
            .Build();

        var pending = engine.GetScriptsToExecute();
        if (pending.Count == 0)
        {
            Console.WriteLine("[migrator] Database is up to date.");
            return ExitCodes.Success;
        }

        Console.WriteLine($"[migrator] Applying {pending.Count} script(s): {string.Join(", ", pending.Select(s => s.Name))}");
        var result = engine.PerformUpgrade();
        if (!result.Successful)
        {
            Console.Error.WriteLine(
                $"[migrator] FAILED on '{result.ErrorScript?.Name ?? "<unknown>"}': {DescribeError(result.Error)}. " +
                "That script's transaction was rolled back; earlier scripts in this run stay applied.");
            return ExitCodes.MigrationFailed;
        }

        Console.WriteLine($"[migrator] Applied {result.Scripts.Count()} script(s) successfully.");
        return ExitCodes.Success;
    }

    private static bool IsValidConnectionString(string value)
    {
        try
        {
            _ = new NpgsqlConnectionStringBuilder(value);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string ResolveScriptsPath(string[] args)
    {
        var argIndex = Array.IndexOf(args, "--scripts");
        if (argIndex >= 0 && argIndex + 1 < args.Length)
        {
            return Path.GetFullPath(args[argIndex + 1]);
        }

        var fromEnv = Environment.GetEnvironmentVariable(ScriptsPathVariable);
        return Path.GetFullPath(string.IsNullOrWhiteSpace(fromEnv)
            ? Path.Combine(AppContext.BaseDirectory, "migrations")
            : fromEnv);
    }

    /// <summary>
    /// Opens a probe connection with bounded exponential backoff. Compose already waits for
    /// postgres to be healthy; this covers restarts and manual runs.
    /// </summary>
    private static async Task<bool> WaitForDatabaseAsync(string connectionString, CancellationToken cancellationToken)
    {
        var delay = InitialConnectDelay;
        for (var attempt = 1; attempt <= MaxConnectAttempts; attempt++)
        {
            try
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync(cancellationToken);
                return true;
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException or System.Net.Sockets.SocketException)
            {
                Console.Error.WriteLine(
                    $"[migrator] Database not reachable (attempt {attempt}/{MaxConnectAttempts}): {DescribeError(ex)}");
                if (attempt == MaxConnectAttempts)
                {
                    break;
                }

                await Task.Delay(delay, cancellationToken);
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxConnectDelay.Ticks));
            }
        }

        Console.Error.WriteLine("[migrator] Giving up: database unreachable.");
        return false;
    }

    /// <summary>
    /// Builds a log-safe error description. Postgres errors are reduced to SQLSTATE + message text
    /// (no connection string, no row data from <c>Detail</c>).
    /// </summary>
    private static string DescribeError(Exception? error) => error switch
    {
        null => "unknown error",
        PostgresException pg => $"{pg.SqlState} {pg.MessageText}",
        _ => $"{error.GetType().Name}: {error.Message}",
    };
}

/// <summary>Process exit codes of the migrator.</summary>
public static class ExitCodes
{
    /// <summary>All scripts applied, or nothing to do.</summary>
    public const int Success = 0;

    /// <summary>A script failed; its transaction was rolled back.</summary>
    public const int MigrationFailed = 1;

    /// <summary>Missing or malformed connection string, or invalid migration files.</summary>
    public const int ConfigurationError = 2;

    /// <summary>The database could not be reached within the retry budget.</summary>
    public const int DatabaseUnreachable = 3;
}
