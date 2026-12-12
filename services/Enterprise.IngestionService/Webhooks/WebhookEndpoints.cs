using System.Text.Json;
using Enterprise.IngestionService.Configuration;
using Enterprise.IngestionService.Creators;
using Enterprise.Shared.Web.Api;
using Microsoft.Extensions.Options;

namespace Enterprise.IngestionService.Webhooks;

/// <summary>
/// Meta Instagram webhook endpoints (TARGET_SPEC §3). No JWT auth: the HMAC signature is the authentication.
/// POST order of operations: bounded raw read (413) → signature over raw bytes (401) → JSON parse (400) →
/// process and commit (200) | creator-service unavailable (503) | database failure (500). Meta retries any 5xx.
/// </summary>
public static class WebhookEndpoints
{
    public const string Route = "/api/webhooks/instagram";
    public const string RateLimitPolicy = "webhook";
    private const int MaxChallengeLength = 256;
    private const int ReadBufferSize = 16 * 1024;

    public static IEndpointRouteBuilder MapInstagramWebhook(this IEndpointRouteBuilder app)
    {
        app.MapGet(Route, Verify).RequireRateLimiting(RateLimitPolicy);
        app.MapPost(Route, ReceiveAsync).RequireRateLimiting(RateLimitPolicy);
        return app;
    }

    /// <summary>Subscription handshake: echo <c>hub.challenge</c> when mode is subscribe and the token matches.</summary>
    private static IResult Verify(HttpContext http, IOptions<MetaOptions> meta)
    {
        var query = http.Request.Query;
        var mode = query["hub.mode"].ToString();
        var token = query["hub.verify_token"].ToString();
        var challenge = query["hub.challenge"].ToString();

        if (mode != "subscribe" || !MetaWebhookSecurity.IsValidVerifyToken(token, meta.Value.VerifyToken))
            return Fail(StatusCodes.Status403Forbidden, "Verification failed.", http);
        if (challenge.Length is 0 or > MaxChallengeLength)
            return Fail(StatusCodes.Status400BadRequest, "Invalid challenge.", http);

        return Results.Text(challenge, "text/plain");
    }

    private static async Task<IResult> ReceiveAsync(
        HttpContext http,
        IOptions<MetaOptions> meta,
        IOptions<WebhookOptions> webhook,
        WebhookProcessor processor,
        ILoggerFactory loggers)
    {
        var logger = loggers.CreateLogger(typeof(WebhookEndpoints).FullName!);
        var ct = http.RequestAborted;

        var body = await ReadBoundedAsync(http.Request, webhook.Value.MaxBodyBytes, ct);
        if (body is null)
        {
            logger.LogWarning("Webhook rejected: body exceeds {MaxBodyBytes} bytes", webhook.Value.MaxBodyBytes);
            return Fail(StatusCodes.Status413PayloadTooLarge, "Payload too large.", http);
        }

        var signature = http.Request.Headers[MetaWebhookSecurity.SignatureHeader].ToString();
        if (!MetaWebhookSecurity.IsValidSignature(body, signature, meta.Value.AppSecret))
        {
            logger.LogWarning("Webhook rejected: {Reason}", string.IsNullOrEmpty(signature) ? "missing_signature" : "invalid_signature");
            return Fail(StatusCodes.Status401Unauthorized, "Invalid signature.", http);
        }

        MetaWebhookPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<MetaWebhookPayload>(body, MetaWebhookPayload.SerializerOptions);
        }
        catch (JsonException)
        {
            payload = null;
        }
        if (payload is null)
        {
            logger.LogWarning("Webhook rejected: {Reason}", "malformed_json");
            return Fail(StatusCodes.Status400BadRequest, "Malformed webhook payload.", http);
        }

        if (!string.Equals(payload.Object, "instagram", StringComparison.Ordinal))
        {
            // Signed by Meta but not something we subscribe to: acknowledge so Meta does not retry forever.
            logger.LogInformation("Webhook ignored: unsupported object type");
            return Results.Ok(ApiResponse<WebhookProcessingSummary>.Ok(new WebhookProcessingSummary(0, 0, 0, 0), "Ignored.", traceId: http.TraceIdentifier));
        }

        try
        {
            var summary = await processor.ProcessAsync(payload, ct);
            return Results.Ok(ApiResponse<WebhookProcessingSummary>.Ok(summary, "Received.", traceId: http.TraceIdentifier));
        }
        catch (CreatorServiceUnavailableException)
        {
            // Logged by the validator. 503 → Meta redelivers; comments committed earlier are deduplicated then.
            return Fail(StatusCodes.Status503ServiceUnavailable, "Temporarily unavailable.", http);
        }
    }

    /// <summary>Reads the whole body once, or returns null as soon as it would exceed <paramref name="maxBytes"/>.</summary>
    private static async Task<byte[]?> ReadBoundedAsync(HttpRequest request, int maxBytes, CancellationToken ct)
    {
        if (request.ContentLength > maxBytes)
            return null;

        using var buffer = new MemoryStream(capacity: (int)Math.Min(request.ContentLength ?? ReadBufferSize, maxBytes));
        var chunk = new byte[ReadBufferSize];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static IResult Fail(int status, string message, HttpContext http) =>
        Results.Json(ApiResponse<object>.Fail(message, status, http.TraceIdentifier), statusCode: status);
}
