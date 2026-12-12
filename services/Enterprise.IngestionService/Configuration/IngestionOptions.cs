using Enterprise.Shared.Contracts;

namespace Enterprise.IngestionService.Configuration;

/// <summary>
/// Meta webhook secrets (<c>Meta:AppSecret</c>, <c>Meta:VerifyToken</c>; env <c>Meta__AppSecret</c>, <c>Meta__VerifyToken</c>).
/// Both are required: the service refuses to start without them (audit BE-S-09/BE-S-10), because an empty HMAC key
/// or verify token would let anyone forge webhooks.
/// </summary>
public sealed class MetaOptions
{
    public const string Section = "Meta";

    /// <summary>Meta app secret used as the HMAC-SHA256 key for <c>X-Hub-Signature-256</c>. Never logged.</summary>
    public string AppSecret { get; set; } = string.Empty;

    /// <summary>Token Meta echoes during the subscription handshake. Never logged.</summary>
    public string VerifyToken { get; set; } = string.Empty;

    /// <summary>Placeholder values that shipped in old config files; treated like "missing".</summary>
    internal static readonly string[] KnownPlaceholders =
        ["your_meta_app_secret_here", "your_custom_verify_token_here", "changeme", "change-me", "secret"];

    /// <summary>Minimum accepted length for either secret, so a trivially guessable value is rejected at startup.</summary>
    public const int MinSecretLength = 16;

    internal static bool IsUsable(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length >= MinSecretLength
        && !KnownPlaceholders.Contains(value, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Webhook endpoint limits (<c>Webhook:*</c>). Non-secret, operator-tunable.</summary>
public sealed class WebhookOptions
{
    public const string Section = "Webhook";

    /// <summary>Largest accepted request body; larger bodies get 413 before any parsing. Meta batches are a few KB.</summary>
    public int MaxBodyBytes { get; set; } = 256 * 1024;

    /// <summary>Per-client-IP fixed-window limit on the webhook endpoints (requests per minute).</summary>
    public int RateLimitPerMinute { get; set; } = 600;
}

/// <summary>CreatorService gRPC client settings (<c>Grpc:*</c>).</summary>
public sealed class CreatorServiceOptions
{
    public const string Section = "Grpc";

    /// <summary>h2c address of creator-service's gRPC listener (TARGET_SPEC §1: port 8081).</summary>
    public string CreatorServiceUrl { get; set; } = "http://creator-service:8081";

    /// <summary>Deadline applied to every ValidateCreator attempt.</summary>
    public double CreatorDeadlineSeconds { get; set; } = 3;

    /// <summary>Total attempts (first call + retries) for UNAVAILABLE / DEADLINE_EXCEEDED.</summary>
    public int CreatorMaxAttempts { get; set; } = 3;

    /// <summary>First retry delay; doubles per retry with ±20 % jitter (TARGET_SPEC §6).</summary>
    public int CreatorRetryBaseDelayMs { get; set; } = 200;
}

/// <summary>Kafka producer settings (<c>Kafka:*</c>).</summary>
public sealed class KafkaOptions
{
    public const string Section = "Kafka";

    public string BootstrapServers { get; set; } = "kafka:29092";

    /// <summary>Topic for <see cref="RawCommentV1"/> messages.</summary>
    public string RawTopic { get; set; } = KafkaTopics.Raw;

    /// <summary>How long librdkafka keeps retrying one message before reporting failure to the outbox publisher.</summary>
    public int MessageTimeoutMs { get; set; } = 15_000;
}

/// <summary>Transactional-outbox publisher settings (<c>Outbox:*</c>).</summary>
public sealed class OutboxOptions
{
    public const string Section = "Outbox";

    /// <summary>Rows claimed per <c>FOR UPDATE SKIP LOCKED</c> batch.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>Idle wait between polls when no rows are due.</summary>
    public int PollIntervalMs { get; set; } = 1000;

    /// <summary>Backoff after the first failed delivery of a row; doubles per attempt.</summary>
    public int BaseBackoffMs { get; set; } = 2000;

    /// <summary>Upper bound for the per-row backoff.</summary>
    public int MaxBackoffMs { get; set; } = 300_000;

    /// <summary>After this many failed attempts each further failure is logged as an error (rows are never dropped).</summary>
    public int AlertAfterAttempts { get; set; } = 10;
}

/// <summary>Postgres connection (<c>ConnectionStrings:Default</c>, env only — it contains a password).</summary>
public sealed class DatabaseOptions
{
    public string ConnectionString { get; set; } = string.Empty;
}
