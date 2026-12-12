using Enterprise.CommentService.Persistence;
using Npgsql;

namespace Enterprise.CommentService.Messaging;

/// <summary>
/// Decides whether a persistence failure is permanent (dead-letter now) or transient (retry with backoff).
/// Unknown failures are treated as transient: retries are bounded, so they still end in the DLQ.
/// </summary>
public static class FailureClassifier
{
    // PostgreSQL SQLSTATE classes that retrying can never fix: 22 = data exception, 23 = integrity constraint violation.
    private const string DataExceptionClass = "22";
    private const string IntegrityViolationClass = "23";

    public static bool IsPermanent(Exception error) => error switch
    {
        PermanentPersistenceException => true,
        PostgresException pg => pg.SqlState.StartsWith(DataExceptionClass, StringComparison.Ordinal)
                                || pg.SqlState.StartsWith(IntegrityViolationClass, StringComparison.Ordinal),
        _ => false,
    };
}
