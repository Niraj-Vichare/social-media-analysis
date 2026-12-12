using System.Text.Json;
using System.Text.Json.Serialization;

namespace Enterprise.IngestionService.Webhooks;

/// <summary>
/// Instagram webhook envelope as Meta sends it (Graph API "instagram" object). Only the fields ingestion needs are
/// modelled; unknown fields are ignored. Ids are JSON strings in Meta payloads.
/// </summary>
public sealed class MetaWebhookPayload
{
    [JsonPropertyName("object")] public string? Object { get; init; }
    [JsonPropertyName("entry")] public List<MetaWebhookEntry>? Entry { get; init; }

    /// <summary>Lenient reader settings for Meta's JSON (exact snake_case names, comments/trailing commas rejected).</summary>
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        MaxDepth = 16,
    };
}

/// <summary>One entry per Instagram professional account that received changes.</summary>
public sealed class MetaWebhookEntry
{
    /// <summary>Instagram account id of the <b>account owner</b> (the creator), not the commenter (audit BE-S-03).</summary>
    [JsonPropertyName("id")] public string? Id { get; init; }

    /// <summary>Unix time of the change batch. Seconds per Meta docs; milliseconds are tolerated.</summary>
    [JsonPropertyName("time")] public long? Time { get; init; }

    [JsonPropertyName("changes")] public List<MetaWebhookChange>? Changes { get; init; }
}

/// <summary>A single change; ingestion handles <c>field == "comments"</c> and ignores the rest.</summary>
public sealed class MetaWebhookChange
{
    [JsonPropertyName("field")] public string? Field { get; init; }
    [JsonPropertyName("value")] public MetaCommentValue? Value { get; init; }
}

/// <summary>Value of an Instagram <c>comments</c> change.</summary>
public sealed class MetaCommentValue
{
    [JsonPropertyName("id")] public string? Id { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("parent_id")] public string? ParentId { get; init; }
    [JsonPropertyName("from")] public MetaCommentAuthor? From { get; init; }
    [JsonPropertyName("media")] public MetaCommentMedia? Media { get; init; }

    /// <summary>
    /// Not part of Meta's comments payload; tolerated because test producers send it (ISO-8601 string or unix seconds).
    /// When absent, <see cref="MetaWebhookEntry.Time"/> is used (audit BE-S-04).
    /// </summary>
    [JsonPropertyName("timestamp")] public JsonElement? Timestamp { get; init; }
}

/// <summary>The commenting user.</summary>
public sealed class MetaCommentAuthor
{
    [JsonPropertyName("id")] public string? Id { get; init; }
    [JsonPropertyName("username")] public string? Username { get; init; }
}

/// <summary>The media (post) the comment belongs to.</summary>
public sealed class MetaCommentMedia
{
    [JsonPropertyName("id")] public string? Id { get; init; }
    [JsonPropertyName("media_product_type")] public string? MediaProductType { get; init; }
}
