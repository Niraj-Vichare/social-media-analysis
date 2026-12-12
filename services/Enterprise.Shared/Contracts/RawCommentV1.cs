using System.Text.Json.Serialization;

namespace Enterprise.Shared.Contracts;

/// <summary>comments.raw v1 — contracts/kafka/comments.raw.v1.schema.json</summary>
public record RawCommentV1 : IValidatableContract
{
    public const int CurrentSchemaVersion = 1;
    public static readonly string[] Sources = ["webhook", "csv"];

    [JsonPropertyName("schema_version"), JsonRequired] public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    [JsonPropertyName("event_id"), JsonRequired] public Guid EventId { get; init; }
    [JsonPropertyName("source"), JsonRequired] public string Source { get; init; } = string.Empty;
    [JsonPropertyName("comment_id"), JsonRequired] public string CommentId { get; init; } = string.Empty;
    [JsonPropertyName("post_id"), JsonRequired] public string PostId { get; init; } = string.Empty;
    [JsonPropertyName("creator_id"), JsonRequired] public int CreatorId { get; init; }
    [JsonPropertyName("user_id"), JsonRequired] public string UserId { get; init; } = string.Empty;
    [JsonPropertyName("username"), JsonRequired] public string Username { get; init; } = string.Empty;
    [JsonPropertyName("text"), JsonRequired] public string Text { get; init; } = string.Empty;
    [JsonPropertyName("parent_comment_id"), JsonRequired] public string? ParentCommentId { get; init; }
    [JsonPropertyName("created_at"), JsonRequired] public DateTimeOffset CreatedAt { get; init; }
    [JsonPropertyName("ingested_at"), JsonRequired] public DateTimeOffset IngestedAt { get; init; }

    public virtual IReadOnlyList<string> Validate()
    {
        var e = new List<string>();
        if (SchemaVersion != CurrentSchemaVersion) e.Add($"schema_version must be {CurrentSchemaVersion}");
        if (EventId == Guid.Empty) e.Add("event_id is required");
        if (!Sources.Contains(Source)) e.Add("source must be webhook|csv");
        ContractJson.RequireId(e, "comment_id", CommentId);
        ContractJson.RequireId(e, "post_id", PostId);
        if (CreatorId < 1) e.Add("creator_id must be >= 1");
        ContractJson.RequireLength(e, "user_id", UserId, 1, 64);
        ContractJson.RequireLength(e, "username", Username, 1, 100);
        ContractJson.RequireLength(e, "text", Text, 0, 5000);
        if (ParentCommentId is { Length: > 64 }) e.Add("parent_comment_id too long");
        ContractJson.RequireUtc(e, "created_at", CreatedAt);
        ContractJson.RequireUtc(e, "ingested_at", IngestedAt);
        return e;
    }
}
