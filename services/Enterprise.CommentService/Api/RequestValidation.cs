using System.Text.RegularExpressions;
using Enterprise.CommentService.Domain;
using Enterprise.Shared.Web.Api;

namespace Enterprise.CommentService.Api;

/// <summary>
/// Boundary validation for every comment-service endpoint (ENGINEERING_STANDARDS §5): allow-lists and length limits.
/// Each method either returns a validated value or throws <see cref="RequestValidationException"/> (→ 400 with all field errors).
/// </summary>
public static partial class RequestValidation
{
    public const int MaxSearchLength = 200;
    public static readonly TimeSpan DefaultAnalyticsWindow = TimeSpan.FromDays(30);
    public static readonly TimeSpan MaxAnalyticsWindow = TimeSpan.FromDays(366);
    public const string DayInterval = "day";

    [GeneratedRegex("^[0-9A-Za-z_-]{1,64}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[A-Za-z0-9-]{1,16}$")]
    private static partial Regex LanguagePattern();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex LabelPattern();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_+/-]{0,63}$")]
    private static partial Regex TimeZonePattern();

    /// <summary>Validates the GET <c>/api/comments</c> query.</summary>
    public static CommentFilter ValidateCommentList(CommentListQuery q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var errors = new Dictionary<string, string[]>();
        var paging = TryPaging(q.Page, q.PageSize, errors);

        var search = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim();
        if (search is { Length: > MaxSearchLength }) errors["search"] = [$"search must be at most {MaxSearchLength} characters"];

        if (q.Status is not null && !ModerationStatuses.IsValid(q.Status))
            errors["status"] = ["status must be one of pending, approved, rejected"];
        if (q.Language is not null && !LanguagePattern().IsMatch(q.Language))
            errors["language"] = ["language must match ^[A-Za-z0-9-]{1,16}$"];
        if (q.Label is not null && !LabelPattern().IsMatch(q.Label))
            errors["label"] = ["label must match ^[A-Za-z0-9_-]{1,64}$"];

        var sort = q.Sort switch
        {
            null or "createdAt" => CommentSort.CreatedAt,
            "spamScore" => CommentSort.SpamScore,
            _ => (CommentSort?)null,
        };
        if (sort is null) errors["sort"] = ["sort must be createdAt or spamScore"];

        var descending = q.Order switch
        {
            null or "desc" => true,
            "asc" => false,
            _ => (bool?)null,
        };
        if (descending is null) errors["order"] = ["order must be asc or desc"];

        var from = q.From?.UtcDateTime;
        var to = q.To?.UtcDateTime;
        if (from is not null && to is not null && from >= to) errors["from"] = ["from must be earlier than to"];

        ThrowIfAny(errors);
        return new CommentFilter(paging, search, q.IsSpam, q.Status, q.Language, q.Label, from, to,
            sort.GetValueOrDefault(), descending.GetValueOrDefault(true));
    }

    /// <summary>Validates <c>page</c>/<c>pageSize</c> only (spam feed).</summary>
    public static Paging ValidatePaging(int? page, int? pageSize)
    {
        var errors = new Dictionary<string, string[]>();
        var paging = TryPaging(page, pageSize, errors);
        ThrowIfAny(errors);
        return paging;
    }

    /// <summary>Validates the moderation queue query; <paramref name="status"/> defaults to <c>pending</c>.</summary>
    public static (Paging Paging, string Status) ValidateQueueQuery(int? page, int? pageSize, string? status)
    {
        var errors = new Dictionary<string, string[]>();
        var paging = TryPaging(page, pageSize, errors);
        var effective = status ?? ModerationStatuses.Pending;
        if (!ModerationStatuses.IsValid(effective)) errors["status"] = ["status must be one of pending, approved, rejected"];
        ThrowIfAny(errors);
        return (paging, effective);
    }

    /// <summary>Validates a comment id route value (same pattern as the Kafka contract).</summary>
    public static string ValidateCommentId(string? commentId)
    {
        if (commentId is null || !IdPattern().IsMatch(commentId))
            throw new RequestValidationException("commentId", "commentId must match ^[0-9A-Za-z_-]{1,64}$");
        return commentId;
    }

    /// <summary>Validates a queue id route value.</summary>
    public static long ValidateQueueId(long queueId)
    {
        if (queueId < 1) throw new RequestValidationException("queueId", "queueId must be >= 1");
        return queueId;
    }

    /// <summary>Validates a moderation decision body and returns the target status and note.</summary>
    public static (string Status, string? Note) ValidateDecision(ModerationDecisionRequest? body)
    {
        var errors = new Dictionary<string, string[]>();
        var status = ModerationDecisions.ToStatus(body?.Decision);
        if (status is null) errors["decision"] = ["decision must be approve or reject"];
        if (body?.Note is { Length: > ModerationDecisions.MaxNoteLength })
            errors["note"] = [$"note must be at most {ModerationDecisions.MaxNoteLength} characters"];
        ThrowIfAny(errors);
        return (status ?? throw new InvalidOperationException("unreachable: validated above"), body?.Note);
    }

    /// <summary>
    /// Validates an analytics window. Defaults: <c>to</c> = now, <c>from</c> = <c>to</c> − 30 days.
    /// The window must be non-empty and at most 366 days.
    /// </summary>
    public static TimeWindow ValidateWindow(DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now)
    {
        var toUtc = (to ?? now).UtcDateTime;
        var fromUtc = (from?.UtcDateTime) ?? toUtc - DefaultAnalyticsWindow;
        var errors = new Dictionary<string, string[]>();
        if (fromUtc >= toUtc) errors["from"] = ["from must be earlier than to"];
        else if (toUtc - fromUtc > MaxAnalyticsWindow) errors["from"] = ["the window must be at most 366 days"];
        ThrowIfAny(errors);
        return new TimeWindow(fromUtc, toUtc);
    }

    /// <summary>Validates the timeseries interval; only <c>day</c> is supported.</summary>
    public static string ValidateInterval(string? interval)
    {
        var effective = interval ?? DayInterval;
        if (effective != DayInterval) throw new RequestValidationException("interval", "interval must be day");
        return effective;
    }

    /// <summary>Validates the shape of an IANA time zone name (default <c>UTC</c>); PostgreSQL decides whether it exists.</summary>
    public static string ValidateTimeZone(string? timeZone)
    {
        var effective = timeZone ?? "UTC";
        if (!TimeZonePattern().IsMatch(effective))
            throw new RequestValidationException("timeZone", "timeZone must be a known IANA time zone name");
        return effective;
    }

    private static Paging TryPaging(int? page, int? pageSize, Dictionary<string, string[]> errors)
    {
        try
        {
            return Paging.From(page, pageSize);
        }
        catch (RequestValidationException ex)
        {
            foreach (var (field, messages) in ex.Errors) errors[field] = messages;
            return default;
        }
    }

    private static void ThrowIfAny(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0) throw new RequestValidationException(errors);
    }
}
