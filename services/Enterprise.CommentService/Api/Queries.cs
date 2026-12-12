using Enterprise.Shared.Web.Api;

namespace Enterprise.CommentService.Api;

/// <summary>Raw query string for GET <c>/api/comments</c>. Everything is optional; validated into <see cref="CommentFilter"/>.</summary>
public sealed class CommentListQuery
{
    public int? Page { get; set; }
    public int? PageSize { get; set; }
    public string? Search { get; set; }
    public bool? IsSpam { get; set; }
    public string? Status { get; set; }
    public string? Language { get; set; }
    public string? Label { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public string? Sort { get; set; }
    public string? Order { get; set; }
}

/// <summary>Sort columns allowed for the comment list (allow-list; never interpolated from input).</summary>
public enum CommentSort
{
    CreatedAt,
    SpamScore,
}

/// <summary>Validated comment-list filter. Times are UTC; <see cref="Search"/> is the raw search term (escaped by the repository).</summary>
public sealed record CommentFilter(
    Paging Paging,
    string? Search,
    bool? IsSpam,
    string? Status,
    string? Language,
    string? Label,
    DateTime? FromUtc,
    DateTime? ToUtc,
    CommentSort Sort,
    bool Descending);

/// <summary>A validated half-open UTC time window <c>[FromUtc, ToUtc)</c>.</summary>
public readonly record struct TimeWindow(DateTime FromUtc, DateTime ToUtc);
