using Enterprise.Shared.Contracts;
using Npgsql;
using NpgsqlTypes;

namespace Enterprise.IngestionService.Persistence;

/// <summary>
/// Postgres implementation of <see cref="IIngestionStore"/>. Writes only the <c>ingestion</c> schema (TARGET_SPEC §1);
/// <c>comments.*</c> belongs to comment-service and is populated from Kafka.
/// </summary>
public sealed class PostgresIngestionStore(NpgsqlDataSource dataSource) : IIngestionStore
{
    private const string InsertReceivedSql = """
        INSERT INTO ingestion.received_comments (comment_id, creator_id)
        VALUES (@comment_id, @creator_id)
        ON CONFLICT (comment_id) DO NOTHING
        """;

    private const string InsertOutboxSql = """
        INSERT INTO ingestion.outbox (topic, message_key, payload)
        VALUES (@topic, @message_key, @payload)
        """;

    public async Task<bool> TryEnqueueAsync(RawCommentV1 message, string topic, CancellationToken ct)
    {
        var payload = ContractJson.Serialize(message);

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        int inserted;
        await using (var cmd = new NpgsqlCommand(InsertReceivedSql, connection, tx))
        {
            cmd.Parameters.AddWithValue("comment_id", message.CommentId);
            cmd.Parameters.AddWithValue("creator_id", message.CreatorId);
            inserted = await cmd.ExecuteNonQueryAsync(ct);
        }

        if (inserted == 0)
        {
            // Duplicate delivery (Meta retry or replay): already durably queued by an earlier request.
            await tx.RollbackAsync(ct);
            return false;
        }

        await using (var cmd = new NpgsqlCommand(InsertOutboxSql, connection, tx))
        {
            cmd.Parameters.AddWithValue("topic", topic);
            cmd.Parameters.AddWithValue("message_key", message.CommentId);
            cmd.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = payload });
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return true;
    }
}
