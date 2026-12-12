using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Enterprise.CreatorService.Instagram;

/// <summary>How a refresh attempt ended.</summary>
public enum RefreshAttemptOutcome
{
    /// <summary>New token received.</summary>
    Success,
    /// <summary>Instagram says the token is invalid (HTTP 401, or 400 with OAuth error code 190). The creator must reconnect.</summary>
    InvalidToken,
    /// <summary>Rate limit, server error, timeout, network failure or unexpected response: retry later with back-off.</summary>
    Transient,
}

/// <summary>Result of <see cref="InstagramTokenClient.RefreshAsync"/>. <see cref="AccessToken"/> is set only on success.</summary>
/// <param name="Outcome">Classification.</param>
/// <param name="AccessToken">New long-lived token.</param>
/// <param name="ExpiresInSeconds">Lifetime of the new token.</param>
/// <param name="Reason">Short machine-readable reason for logs (never contains the token).</param>
public sealed record RefreshAttempt(RefreshAttemptOutcome Outcome, string? AccessToken, long ExpiresInSeconds, string Reason);

/// <summary>Instagram refresh response: <c>{"access_token":"…","token_type":"bearer","expires_in":5183944}</c>.</summary>
public sealed class InstagramRefreshResponse
{
    /// <summary>New long-lived token.</summary>
    [JsonPropertyName("access_token")] public string? AccessToken { get; init; }
    /// <summary>Token type (<c>bearer</c>).</summary>
    [JsonPropertyName("token_type")] public string? TokenType { get; init; }
    /// <summary>Seconds until expiry.</summary>
    [JsonPropertyName("expires_in")] public long? ExpiresIn { get; init; }
}

/// <summary>Graph API error envelope: <c>{"error":{"message":"…","type":"OAuthException","code":190,"fbtrace_id":"…"}}</c>.</summary>
public sealed class InstagramErrorResponse
{
    /// <summary>Error body.</summary>
    [JsonPropertyName("error")] public InstagramError? Error { get; init; }
}

/// <summary>Graph API error body.</summary>
public sealed class InstagramError
{
    /// <summary>Error type, e.g. <c>OAuthException</c>.</summary>
    [JsonPropertyName("type")] public string? Type { get; init; }
    /// <summary>Error code; 190 = invalid/expired access token.</summary>
    [JsonPropertyName("code")] public int? Code { get; init; }
}

/// <summary>
/// Adapter for <c>GET /refresh_access_token?grant_type=ig_refresh_token&amp;access_token=…</c>. Instagram only accepts
/// the token as a query parameter, so this client is registered with HTTP logging removed (no URL logging), and its
/// own logs never include the URL or exception messages (BE-S-19). Classification follows BE-S-20: only invalid-token
/// answers are permanent.
/// </summary>
public sealed class InstagramTokenClient(HttpClient http)
{
    /// <summary>Graph API error code for an invalid or expired OAuth access token.</summary>
    public const int InvalidTokenErrorCode = 190;

    /// <summary>Requests a refreshed token. Never throws for HTTP/network failures; rethrows only caller cancellation.</summary>
    public async Task<RefreshAttempt> RefreshAsync(string accessToken, CancellationToken ct)
    {
        var relative = $"refresh_access_token?grant_type=ig_refresh_token&access_token={Uri.EscapeDataString(accessToken)}";
        try
        {
            using var response = await http.GetAsync(relative, HttpCompletionOption.ResponseHeadersRead, ct);
            return await ClassifyAsync(response, ct);
        }
        catch (HttpRequestException)
        {
            return new RefreshAttempt(RefreshAttemptOutcome.Transient, null, 0, "network_error");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new RefreshAttempt(RefreshAttemptOutcome.Transient, null, 0, "timeout");
        }
    }

    /// <summary>Maps an HTTP response to an outcome (exposed for tests).</summary>
    internal static async Task<RefreshAttempt> ClassifyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var status = response.StatusCode;
        if (response.IsSuccessStatusCode)
        {
            var body = await ReadAsync<InstagramRefreshResponse>(response, ct);
            return body is { AccessToken.Length: > 0, ExpiresIn: > 0 }
                ? new RefreshAttempt(RefreshAttemptOutcome.Success, body.AccessToken, body.ExpiresIn.Value, "ok")
                : new RefreshAttempt(RefreshAttemptOutcome.Transient, null, 0, "malformed_response");
        }

        if (status == HttpStatusCode.Unauthorized)
            return new RefreshAttempt(RefreshAttemptOutcome.InvalidToken, null, 0, "http_401");

        if (status == HttpStatusCode.BadRequest)
        {
            var error = (await ReadAsync<InstagramErrorResponse>(response, ct))?.Error;
            return error?.Code == InvalidTokenErrorCode
                ? new RefreshAttempt(RefreshAttemptOutcome.InvalidToken, null, 0, "oauth_190")
                : new RefreshAttempt(RefreshAttemptOutcome.Transient, null, 0, $"http_400_code_{error?.Code?.ToString() ?? "none"}");
        }

        // 408/429/5xx and anything unexpected: keep the token and retry later.
        return new RefreshAttempt(RefreshAttemptOutcome.Transient, null, 0, $"http_{(int)status}");
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) where T : class
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
        }
        catch (JsonException)
        {
            return null; // defined outcome: treated as malformed by the caller
        }
        catch (NotSupportedException)
        {
            return null; // unexpected content type
        }
    }
}
