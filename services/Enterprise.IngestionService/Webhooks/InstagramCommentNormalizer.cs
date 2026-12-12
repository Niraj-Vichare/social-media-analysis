using System.Globalization;
using System.Text.Json;
using Enterprise.Shared.Contracts;

namespace Enterprise.IngestionService.Webhooks;

/// <summary>
/// A comment extracted from a Meta <c>comments</c> change, before the creator is resolved.
/// <c>CreatorInstagramId</c> is entry.id — the Instagram account that received the comment.
/// </summary>
public sealed record NormalizedComment(
    string CreatorInstagramId,
    string CommentId,
    string PostId,
    string UserId,
    string Username,
    string Text,
    string? ParentCommentId,
    DateTimeOffset CreatedAt)
{
    /// <summary>Builds the <c>comments.raw</c> v1 message (source <c>webhook</c>) for a validated creator.</summary>
    public RawCommentV1 ToRawComment(int creatorId, Guid eventId, DateTimeOffset ingestedAt) => new()
    {
        EventId = eventId,
        Source = "webhook",
        CommentId = CommentId,
        PostId = PostId,
        CreatorId = creatorId,
        UserId = UserId,
        Username = Username,
        Text = Text,
        ParentCommentId = ParentCommentId,
        CreatedAt = CreatedAt,
        IngestedAt = ingestedAt.ToUniversalTime(),
    };
}

/// <summary>Outcome of normalizing one change: either a comment or a machine-readable drop reason (no PII).</summary>
public readonly record struct NormalizationResult(NormalizedComment? Comment, string? DropReason)
{
    public bool Success => Comment is not null;
    public static NormalizationResult Ok(NormalizedComment c) => new(c, null);
    public static NormalizationResult Drop(string reason) => new(null, reason);
}

/// <summary>
/// Maps Meta's Instagram <c>comments</c> change to the internal comment shape (audit BE-S-03/BE-S-04):
/// creator = <c>entry.id</c>; <c>value.id</c> → comment_id; <c>media.id</c> → post_id; <c>from.id/username</c> →
/// user_id/username; <c>parent_id</c> → parent_comment_id; created_at = <c>value.timestamp</c> if present, else
/// <c>entry.time</c>, else ingestion time. Never throws for bad input — returns a drop reason instead.
/// </summary>
public static class InstagramCommentNormalizer
{
    /// <summary>Unix values above this are treated as milliseconds (≈ year 5138 in seconds).</summary>
    private const long MaxUnixSeconds = 99_999_999_999;

    public static NormalizationResult Normalize(MetaWebhookEntry entry, MetaCommentValue? value, DateTimeOffset now)
    {
        if (value is null) return NormalizationResult.Drop("missing_value");
        if (string.IsNullOrWhiteSpace(entry.Id)) return NormalizationResult.Drop("missing_entry_id");
        if (string.IsNullOrWhiteSpace(value.Id)) return NormalizationResult.Drop("missing_comment_id");
        if (string.IsNullOrWhiteSpace(value.Media?.Id)) return NormalizationResult.Drop("missing_media_id");
        if (string.IsNullOrWhiteSpace(value.From?.Id)) return NormalizationResult.Drop("missing_from_id");
        if (string.IsNullOrWhiteSpace(value.From.Username)) return NormalizationResult.Drop("missing_from_username");

        var createdAt = ResolveCreatedAt(value.Timestamp, entry.Time) ?? now.ToUniversalTime();

        return NormalizationResult.Ok(new NormalizedComment(
            CreatorInstagramId: entry.Id.Trim(),
            CommentId: value.Id.Trim(),
            PostId: value.Media.Id.Trim(),
            UserId: value.From.Id.Trim(),
            Username: value.From.Username.Trim(),
            Text: value.Text ?? string.Empty,
            ParentCommentId: string.IsNullOrWhiteSpace(value.ParentId) ? null : value.ParentId.Trim(),
            CreatedAt: TruncateToSeconds(createdAt)));
    }

    private static DateTimeOffset? ResolveCreatedAt(JsonElement? timestamp, long? entryTime)
    {
        if (timestamp is { } ts)
        {
            if (ts.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(ts.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
                return parsed.ToUniversalTime();
            if (ts.ValueKind == JsonValueKind.Number && ts.TryGetInt64(out var unix) && FromUnix(unix) is { } fromNumber)
                return fromNumber;
        }
        return entryTime is { } t ? FromUnix(t) : null;
    }

    private static DateTimeOffset? FromUnix(long value)
    {
        if (value <= 0) return null;
        try
        {
            return value > MaxUnixSeconds
                ? DateTimeOffset.FromUnixTimeMilliseconds(value)
                : DateTimeOffset.FromUnixTimeSeconds(value);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // out-of-range clock value: caller falls back to ingestion time
        }
    }

    private static DateTimeOffset TruncateToSeconds(DateTimeOffset value) =>
        new(value.UtcTicks - value.UtcTicks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
}
