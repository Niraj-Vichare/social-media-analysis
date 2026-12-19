using Dapper;
using Enterprise.CommentService.Api;
using Enterprise.CommentService.Domain;
using Enterprise.Shared.Web.Api;
using Npgsql;

namespace Enterprise.CommentService.Persistence;

/// <summary>Tenant-scoped moderation queue reads and human decisions.</summary>
public interface IModerationRepository
{
    Task<PagedResult<ModerationItemDto>> GetQueueAsync(int creatorId, Paging paging, string status, CancellationToken ct);

    /// <summary>
    /// Applies a decision to a queue item owned by <paramref name="creatorId"/>, updating <c>moderation.queue</c> and
    /// <c>comments.enriched_comments.moderation_status</c> in one transaction (TARGET_SPEC §5). The reviewer is the creator.
    /// Idempotent per <see cref="ModerationDecisionPolicy"/>. Returns null when the item is missing or owned by another creator.
    /// </summary>
    Task<ModerationItemDto?> ApplyDecisionAsync(int creatorId, long queueId, string status, string? note, CancellationToken ct);

    /// <summary>
    /// Applies a decision to any comment of <paramref name="creatorId"/> (including spam-feed items): updates
    /// <c>enriched_comments</c> and, if one exists, its queue row in one transaction, with the same idempotency rules as
    /// <see cref="ApplyDecisionAsync"/>. Returns false when the comment is missing or owned by another creator.
    /// </summary>
    Task<bool> DecideCommentAsync(int creatorId, string commentId, string status, string? note, CancellationToken ct);
}

/// <summary>Dapper implementation of <see cref="IModerationRepository"/>.</summary>
public sealed class ModerationRepository(NpgsqlDataSource dataSource) : IModerationRepository
{
    private const string ItemSelect = """
        SELECT q.queue_id AS QueueId, q.comment_id AS CommentId, r.post_id AS PostId, r.username AS Username, r.text AS Text,
               r.created_at AS CommentCreatedAt, q.spam_score AS SpamScore, COALESCE(e.is_spam, false) AS IsSpam,
               q.reason AS Reason, q.status AS Status, q.reviewed_by AS ReviewedBy, q.reviewed_at AS ReviewedAt,
               q.note AS Note, q.created_at AS CreatedAt
        FROM moderation.queue q
        JOIN comments.raw_comments r ON r.comment_id = q.comment_id
        LEFT JOIN comments.enriched_comments e ON e.comment_id = q.comment_id
        WHERE q.creator_id = @CreatorId
        """;

    private const string QueueCommentSql = """
        SELECT comment_id FROM moderation.queue WHERE queue_id = @QueueId AND creator_id = @CreatorId;
        """;

    // Lock order is always enriched row, then queue row (both decision paths), so concurrent PATCHes cannot deadlock.
    private const string LockCommentSql = """
        SELECT moderation_status AS Status, moderation_note AS Note FROM comments.enriched_comments
        WHERE comment_id = @CommentId AND creator_id = @CreatorId
        FOR UPDATE;
        """;

    private const string LockQueueSql = """
        SELECT queue_id AS QueueId, status AS Status, note AS Note FROM moderation.queue
        WHERE comment_id = @CommentId AND creator_id = @CreatorId
        FOR UPDATE;
        """;

    private const string UpdateCommentSql = """
        UPDATE comments.enriched_comments
        SET moderation_status = @Status, moderation_note = @Note, moderated_by = @CreatorId, moderated_at = now(), updated_at = now()
        WHERE comment_id = @CommentId AND creator_id = @CreatorId;
        """;

    private const string UpdateQueueSql = """
        UPDATE moderation.queue
        SET status = @Status, note = @Note, reviewed_by = @CreatorId, reviewed_at = now()
        WHERE queue_id = @QueueId AND creator_id = @CreatorId;
        """;

    public async Task<PagedResult<ModerationItemDto>> GetQueueAsync(int creatorId, Paging paging, string status, CancellationToken ct)
    {
        const string sql = $"""
            SELECT COUNT(*) FROM moderation.queue q WHERE q.creator_id = @CreatorId AND q.status = @Status;
            {ItemSelect} AND q.status = @Status
            ORDER BY q.created_at DESC, q.queue_id DESC
            LIMIT @Limit OFFSET @Offset;
            """;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var grid = await connection.QueryMultipleAsync(Command(sql,
            new { CreatorId = creatorId, Status = status, Limit = paging.PageSize, Offset = paging.Offset }, null, ct));
        var total = await grid.ReadSingleAsync<long>();
        var items = (await grid.ReadAsync<ModerationRow>()).Select(r => r.ToDto()).ToList();
        return new PagedResult<ModerationItemDto> { Items = items, Page = paging.Page, PageSize = paging.PageSize, TotalCount = total };
    }

    public async Task<ModerationItemDto?> ApplyDecisionAsync(int creatorId, long queueId, string status, string? note, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        var commentId = await connection.QuerySingleOrDefaultAsync<string>(
            Command(QueueCommentSql, new { QueueId = queueId, CreatorId = creatorId }, tx, ct));
        if (commentId is null || !await DecideLockedAsync(connection, tx, creatorId, commentId, status, note, ct))
        {
            await tx.RollbackAsync(ct);
            return null;
        }

        var item = await connection.QuerySingleAsync<ModerationRow>(
            Command(ItemSelect + " AND q.queue_id = @QueueId;", new { QueueId = queueId, CreatorId = creatorId }, tx, ct));
        await tx.CommitAsync(ct);
        return item.ToDto();
    }

    public async Task<bool> DecideCommentAsync(int creatorId, string commentId, string status, string? note, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        if (!await DecideLockedAsync(connection, tx, creatorId, commentId, status, note, ct))
        {
            await tx.RollbackAsync(ct);
            return false;
        }
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// Shared decision core for both PATCH endpoints, inside the caller's transaction: locks the comment (and its queue row,
    /// if any), evaluates <see cref="ModerationDecisionPolicy"/> and writes comment + queue together.
    /// The note is stored on both rows; an existing queue row is the source of the current status and note.
    /// Returns false when the comment is missing or owned by another creator.
    /// </summary>
    private static async Task<bool> DecideLockedAsync(NpgsqlConnection connection, NpgsqlTransaction tx, int creatorId, string commentId,
        string status, string? note, CancellationToken ct)
    {
        var key = new { CommentId = commentId, CreatorId = creatorId };
        var comment = await connection.QuerySingleOrDefaultAsync<LockedCommentRow>(Command(LockCommentSql, key, tx, ct));
        if (comment is null) return false;
        var queue = await connection.QuerySingleOrDefaultAsync<LockedQueueRow>(Command(LockQueueSql, key, tx, ct));

        var outcome = ModerationDecisionPolicy.Evaluate(queue?.Status ?? comment.Status, queue?.Note ?? comment.Note, status, note);
        // Also repair drift between the two tables (e.g. a queue row created after an earlier comment-level decision).
        if (outcome.IsNoOp && comment.Status == status) return true;

        await connection.ExecuteAsync(Command(UpdateCommentSql,
            new { CommentId = commentId, CreatorId = creatorId, outcome.Status, outcome.Note }, tx, ct));
        if (queue is not null)
        {
            await connection.ExecuteAsync(Command(UpdateQueueSql,
                new { queue.QueueId, CreatorId = creatorId, outcome.Status, outcome.Note }, tx, ct));
        }
        return true;
    }

    private static CommandDefinition Command(string sql, object parameters, NpgsqlTransaction? tx, CancellationToken ct) =>
        new(sql, parameters, tx, commandTimeout: SqlDefaults.CommandTimeoutSeconds, cancellationToken: ct);

    private sealed class LockedCommentRow
    {
        public string Status { get; set; } = string.Empty;
        public string? Note { get; set; }
    }

    private sealed class LockedQueueRow
    {
        public long QueueId { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? Note { get; set; }
    }
}
