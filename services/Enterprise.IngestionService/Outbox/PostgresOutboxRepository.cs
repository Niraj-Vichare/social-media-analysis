using Npgsql;

namespace Enterprise.IngestionService.Outbox;

/// <summary>Postgres <see cref="IOutboxRepository"/> over <c>ingestion.outbox</c> (V001, partial index <c>ix_outbox_pending</c>).</summary>
public sealed class PostgresOutboxRepository(NpgsqlDataSource dataSource) : IOutboxRepository
{
    private const string ClaimSql = """
        SELECT outbox_id, topic, message_key, payload::text, attempts
        FROM ingestion.outbox
        WHERE published_at IS NULL AND next_attempt_at <= now()
        ORDER BY next_attempt_at, outbox_id
        LIMIT @limit
        FOR UPDATE SKIP LOCKED
        """;

    public async Task<IOutboxBatch> ClaimBatchAsync(int maxRows, CancellationToken ct)
    {
        var connection = await dataSource.OpenConnectionAsync(ct);
        NpgsqlTransaction? tx = null;
        try
        {
            tx = await connection.BeginTransactionAsync(ct);
            var messages = new List<OutboxMessage>();
            await using (var cmd = new NpgsqlCommand(ClaimSql, connection, tx))
            {
                cmd.Parameters.AddWithValue("limit", Math.Max(1, maxRows));
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    messages.Add(new OutboxMessage(
                        reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt32(4)));
                }
            }
            return new Batch(connection, tx, messages);
        }
        catch
        {
            // Release the connection before propagating; the caller never receives a batch to dispose.
            if (tx is not null) await tx.DisposeAsync();
            await connection.DisposeAsync();
            throw;
        }
    }

    private sealed class Batch(NpgsqlConnection connection, NpgsqlTransaction tx, IReadOnlyList<OutboxMessage> messages) : IOutboxBatch
    {
        private const string PublishedSql = """
            UPDATE ingestion.outbox SET published_at = now(), last_error = NULL WHERE outbox_id = @id
            """;

        private const string FailedSql = """
            UPDATE ingestion.outbox
            SET attempts = attempts + 1, last_error = @error, next_attempt_at = @next
            WHERE outbox_id = @id
            """;

        public IReadOnlyList<OutboxMessage> Messages { get; } = messages;

        public async Task MarkPublishedAsync(long outboxId, CancellationToken ct)
        {
            await using var cmd = new NpgsqlCommand(PublishedSql, connection, tx);
            cmd.Parameters.AddWithValue("id", outboxId);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        public async Task MarkFailedAsync(long outboxId, string error, DateTimeOffset nextAttemptAt, CancellationToken ct)
        {
            await using var cmd = new NpgsqlCommand(FailedSql, connection, tx);
            cmd.Parameters.AddWithValue("id", outboxId);
            cmd.Parameters.AddWithValue("error", error);
            cmd.Parameters.AddWithValue("next", nextAttemptAt.ToUniversalTime());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        public Task CommitAsync(CancellationToken ct) => tx.CommitAsync(ct);

        public async ValueTask DisposeAsync()
        {
            await tx.DisposeAsync(); // rolls back if not committed
            await connection.DisposeAsync();
        }
    }
}
