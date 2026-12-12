using System.Text.Json.Serialization;

namespace Enterprise.Shared.Contracts;

/// <summary>comments.enriched v1 — all raw fields plus enrichment (contracts/kafka/comments.enriched.v1.schema.json)</summary>
public sealed record EnrichedCommentV1 : RawCommentV1
{
    public static readonly string[] DegradableServices = ["spam", "language", "content"];

    [JsonPropertyName("is_spam"), JsonRequired] public bool IsSpam { get; init; }
    [JsonPropertyName("spam_score"), JsonRequired] public double SpamScore { get; init; }
    [JsonPropertyName("triggered_signals"), JsonRequired] public IReadOnlyList<string> TriggeredSignals { get; init; } = [];
    [JsonPropertyName("signal_scores"), JsonRequired] public IReadOnlyDictionary<string, double> SignalScores { get; init; } = new Dictionary<string, double>();
    [JsonPropertyName("language"), JsonRequired] public string Language { get; init; } = "unknown";
    [JsonPropertyName("language_confidence"), JsonRequired] public double LanguageConfidence { get; init; }
    [JsonPropertyName("content_label"), JsonRequired] public string ContentLabel { get; init; } = "unknown";
    [JsonPropertyName("content_confidence"), JsonRequired] public double ContentConfidence { get; init; }
    [JsonPropertyName("content_tier"), JsonRequired] public string ContentTier { get; init; } = "none";
    [JsonPropertyName("degraded_services"), JsonRequired] public IReadOnlyList<string> DegradedServices { get; init; } = [];
    [JsonPropertyName("enriched_at"), JsonRequired] public DateTimeOffset EnrichedAt { get; init; }
    [JsonPropertyName("processing_ms"), JsonRequired] public double ProcessingMs { get; init; }

    [JsonIgnore] public bool SpamCheckDegraded => DegradedServices.Contains("spam");

    public override IReadOnlyList<string> Validate()
    {
        var e = new List<string>(base.Validate());
        ContractJson.RequireRange(e, "spam_score", SpamScore);
        ContractJson.RequireRange(e, "language_confidence", LanguageConfidence);
        ContractJson.RequireRange(e, "content_confidence", ContentConfidence);
        foreach (var (k, v) in SignalScores) ContractJson.RequireRange(e, $"signal_scores.{k}", v);
        ContractJson.RequireLength(e, "language", Language, 1, 16);
        ContractJson.RequireLength(e, "content_label", ContentLabel, 1, 64);
        ContractJson.RequireLength(e, "content_tier", ContentTier, 1, 32);
        if (DegradedServices.Any(s => !DegradableServices.Contains(s))) e.Add("degraded_services contains unknown value");
        if (DegradedServices.Distinct().Count() != DegradedServices.Count) e.Add("degraded_services must be unique");
        ContractJson.RequireUtc(e, "enriched_at", EnrichedAt);
        if (double.IsNaN(ProcessingMs) || ProcessingMs < 0) e.Add("processing_ms must be >= 0");
        return e;
    }
}
