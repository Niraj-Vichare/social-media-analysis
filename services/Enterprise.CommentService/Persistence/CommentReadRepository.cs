using System.Text;
using Dapper;
using Enterprise.CommentService.Api;
using Enterprise.Shared.Web.Api;
using Npgsql;

namespace Enterprise.CommentService.Persistence;

/// <summary>
/// Tenant-scoped reads of comments, the spam feed and analytics. Every method filters by <c>creatorId</c>,
/// which callers must take from <c>ICurrentCreator</c> only. Missing or foreign rows are indistinguishable (null).
/// </summary>
public interface ICommentReadRepository
{
    Task<PagedResult<CommentDto>> GetCommentsAsync(int creatorId, CommentFilter filter, CancellationToken ct);

    /// <summary>Returns null when the comment does not exist or belongs to another creator.</summary>
    Task<CommentDetailDto?> GetCommentAsync(int creatorId, string commentId, CancellationToken ct);

    /// <summary>Spam feed: <c>is_spam</c> comments not yet approved by a human, newest first (served from Postgres).</summary>
    Task<PagedResult<CommentDto>> GetSpamFeedAsync(int creatorId, Paging paging, CancellationToken ct);

    Task<AnalyticsOverviewDto> GetOverviewAsync(int creatorId, TimeWindow window, CancellationToken ct);

    /// <summary>
    /// Daily buckets covering the window, including empty days. A day starts at midnight in <paramref name="timeZone"/>
    /// (IANA name). Throws <see cref="RequestValidationException"/> when PostgreSQL does not know the zone.
    /// </summary>
    Task<IReadOnlyList<TimeseriesPointDto>> GetTimeseriesAsync(int creatorId, TimeWindow window, string timeZone, CancellationToken ct);
}

/// <summary>Dapper implementation of <see cref="ICommentReadRepository"/>. All SQL is parameterised; ORDER BY comes from an allow-list.</summary>
public sealed class CommentReadRepository(NpgsqlDataSource dataSource) : ICommentReadRepository
{
    private const int TopBreakdownRows = 20;

    private const string CommentColumns = """
        r.comment_id AS CommentId, r.post_id AS PostId, r.username AS Username, r.text AS Text, r.created_at AS CreatedAt,
        e.is_spam AS IsSpam, e.spam_score AS SpamScore, e.language AS Language, e.language_confidence AS LanguageConfidence,
        COALESCE(c.label, 'unknown') AS ContentLabel, COALESCE(c.confidence, 0) AS ContentConfidence,
        COALESCE(c.tier, 'none') AS ContentTier, e.moderation_status AS ModerationStatus, e.degraded_services AS DegradedServices
        """;

    private const string CommentFrom = """
        FROM comments.enriched_comments e
        JOIN comments.raw_comments r ON r.comment_id = e.comment_id
        LEFT JOIN comments.content_classifications c ON c.comment_id = e.comment_id
        WHERE e.creator_id = @CreatorId
        """;

    public async Task<PagedResult<CommentDto>> GetCommentsAsync(int creatorId, CommentFilter filter, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var p = new DynamicParameters();
        p.Add("CreatorId", creatorId);
        var where = new StringBuilder();

        if (filter.Search is not null)
        {
            where.Append(@" AND (r.text ILIKE @Search ESCAPE '\' OR r.username ILIKE @Search ESCAPE '\')");
            p.Add("Search", "%" + EscapeLike(filter.Search) + "%");
        }
        if (filter.IsSpam is { } isSpam) { where.Append(" AND e.is_spam = @IsSpam"); p.Add("IsSpam", isSpam); }
        if (filter.Status is not null) { where.Append(" AND e.moderation_status = @Status"); p.Add("Status", filter.Status); }
        if (filter.Language is not null) { where.Append(" AND e.language = @Language"); p.Add("Language", filter.Language); }
        if (filter.Label is not null) { where.Append(" AND c.label = @Label"); p.Add("Label", filter.Label); }
        if (filter.FromUtc is { } from) { where.Append(" AND r.created_at >= @From"); p.Add("From", from); }
        if (filter.ToUtc is { } to) { where.Append(" AND r.created_at < @To"); p.Add("To", to); }

        // Allow-listed ORDER BY with a unique tiebreaker so OFFSET paging is stable (BE-C-13).
        var direction = filter.Descending ? "DESC" : "ASC";
        var orderColumn = filter.Sort switch
        {
            CommentSort.SpamScore => "e.spam_score",
            _ => "r.created_at",
        };

        var sql = $"""
            SELECT COUNT(*) {CommentFrom}{where};
            SELECT {CommentColumns} {CommentFrom}{where}
            ORDER BY {orderColumn} {direction}, r.comment_id {direction}
            LIMIT @Limit OFFSET @Offset;
            """;
        return await QueryPageAsync(sql, p, filter.Paging, ct);
    }

    public async Task<CommentDetailDto?> GetCommentAsync(int creatorId, string commentId, CancellationToken ct)
    {
        var sql = $"""
            SELECT {CommentColumns}, e.triggered_signals AS TriggeredSignals, e.signal_scores::text AS SignalScores,
                   e.moderation_note AS ModerationNote
            {CommentFrom} AND e.comment_id = @CommentId;
            """;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var row = await connection.QuerySingleOrDefaultAsync<CommentDetailRow>(
            Command(sql, new { CreatorId = creatorId, CommentId = commentId }, ct));
        return row?.ToDetailDto();
    }

    public Task<PagedResult<CommentDto>> GetSpamFeedAsync(int creatorId, Paging paging, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("CreatorId", creatorId);
        const string where = " AND e.is_spam AND e.moderation_status <> 'approved'";
        var sql = $"""
            SELECT COUNT(*) {CommentFrom}{where};
            SELECT {CommentColumns} {CommentFrom}{where}
            ORDER BY r.created_at DESC, r.comment_id DESC
            LIMIT @Limit OFFSET @Offset;
            """;
        return QueryPageAsync(sql, p, paging, ct);
    }

    public async Task<AnalyticsOverviewDto> GetOverviewAsync(int creatorId, TimeWindow window, CancellationToken ct)
    {
        const string windowFilter = """
            FROM comments.raw_comments r
            JOIN comments.enriched_comments e ON e.comment_id = r.comment_id AND e.creator_id = r.creator_id
            WHERE r.creator_id = @CreatorId AND r.created_at >= @From AND r.created_at < @To
            """;
        var sql = $"""
            SELECT COUNT(*) AS TotalComments,
                   COUNT(*) FILTER (WHERE e.is_spam) AS SpamComments,
                   COUNT(*) FILTER (WHERE e.moderation_status = 'approved') AS Approved,
                   COUNT(*) FILTER (WHERE e.moderation_status = 'rejected') AS Rejected,
                   COUNT(*) FILTER (WHERE cardinality(e.degraded_services) > 0) AS DegradedCount
            {windowFilter};

            SELECT COUNT(*)
            FROM moderation.queue q
            JOIN comments.raw_comments r ON r.comment_id = q.comment_id AND r.creator_id = q.creator_id
            WHERE q.creator_id = @CreatorId AND q.status = 'pending' AND r.created_at >= @From AND r.created_at < @To;

            SELECT e.language AS Code, COUNT(*) AS Count
            {windowFilter}
            GROUP BY e.language ORDER BY Count DESC, Code LIMIT {TopBreakdownRows};

            SELECT COALESCE(c.label, 'unknown') AS Label, COUNT(*) AS Count
            FROM comments.raw_comments r
            JOIN comments.enriched_comments e ON e.comment_id = r.comment_id AND e.creator_id = r.creator_id
            LEFT JOIN comments.content_classifications c ON c.comment_id = r.comment_id
            WHERE r.creator_id = @CreatorId AND r.created_at >= @From AND r.created_at < @To
            GROUP BY COALESCE(c.label, 'unknown') ORDER BY Count DESC, Label LIMIT {TopBreakdownRows};
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var grid = await connection.QueryMultipleAsync(
            Command(sql, new { CreatorId = creatorId, From = window.FromUtc, To = window.ToUtc }, ct));
        var counts = await grid.ReadSingleAsync<OverviewCountsRow>();
        var pending = await grid.ReadSingleAsync<long>();
        var languages = (await grid.ReadAsync<(string Code, long Count)>()).Select(x => new LanguageCountDto(x.Code, x.Count)).ToList();
        var labels = (await grid.ReadAsync<(string Label, long Count)>()).Select(x => new LabelCountDto(x.Label, x.Count)).ToList();

        return new AnalyticsOverviewDto
        {
            TotalComments = counts.TotalComments,
            SpamComments = counts.SpamComments,
            SpamRate = counts.TotalComments == 0 ? 0 : Math.Round(counts.SpamComments / (double)counts.TotalComments, 4),
            PendingModeration = pending,
            Approved = counts.Approved,
            Rejected = counts.Rejected,
            Languages = languages,
            Labels = labels,
            DegradedCount = counts.DegradedCount,
        };
    }

    public async Task<IReadOnlyList<TimeseriesPointDto>> GetTimeseriesAsync(int creatorId, TimeWindow window, string timeZone, CancellationToken ct)
    {
        // Buckets are days in @TimeZone from day(from) to day(to - 1µs) inclusive; empty days are returned with zeros.
        const string sql = """
            WITH buckets AS (
                SELECT generate_series(
                    date_trunc('day', @From AT TIME ZONE @TimeZone),
                    date_trunc('day', (@To - interval '1 microsecond') AT TIME ZONE @TimeZone),
                    interval '1 day') AS day
            ),
            hits AS (
                SELECT date_trunc('day', r.created_at AT TIME ZONE @TimeZone) AS day, e.is_spam
                FROM comments.raw_comments r
                JOIN comments.enriched_comments e ON e.comment_id = r.comment_id AND e.creator_id = r.creator_id
                WHERE r.creator_id = @CreatorId AND r.created_at >= @From AND r.created_at < @To
            )
            SELECT (b.day AT TIME ZONE @TimeZone) AS Bucket,
                   COUNT(h.day) AS Total,
                   COUNT(h.day) FILTER (WHERE h.is_spam) AS Spam
            FROM buckets b
            LEFT JOIN hits h ON h.day = b.day
            GROUP BY b.day
            ORDER BY b.day;
            """;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        IEnumerable<TimeseriesRow> rows;
        try
        {
            rows = await connection.QueryAsync<TimeseriesRow>(
                Command(sql, new { CreatorId = creatorId, From = window.FromUtc, To = window.ToUtc, TimeZone = timeZone }, ct));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidParameterValue)
        {
            // PostgreSQL's own zone list decides; a second list in .NET could disagree (e.g. old names such as Asia/Calcutta).
            throw new RequestValidationException("timeZone", "timeZone must be a known IANA time zone name");
        }
        return rows.Select(r => new TimeseriesPointDto(RowTime.ToUtc(r.Bucket), r.Total, r.Spam)).ToList();
    }

    private async Task<PagedResult<CommentDto>> QueryPageAsync(string sql, DynamicParameters p, Paging paging, CancellationToken ct)
    {
        p.Add("Limit", paging.PageSize);
        p.Add("Offset", paging.Offset);
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var grid = await connection.QueryMultipleAsync(Command(sql, p, ct));
        var total = await grid.ReadSingleAsync<long>();
        var items = (await grid.ReadAsync<CommentRow>()).Select(r => r.ToDto()).ToList();
        return new PagedResult<CommentDto> { Items = items, Page = paging.Page, PageSize = paging.PageSize, TotalCount = total };
    }

    /// <summary>Escapes LIKE metacharacters so user input matches literally (BE-C-13).</summary>
    public static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal)
             .Replace("%", @"\%", StringComparison.Ordinal)
             .Replace("_", @"\_", StringComparison.Ordinal);

    private static CommandDefinition Command(string sql, object parameters, CancellationToken ct) =>
        new(sql, parameters, commandTimeout: SqlDefaults.CommandTimeoutSeconds, cancellationToken: ct);
}
