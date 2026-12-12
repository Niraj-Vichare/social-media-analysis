using System.Security.Cryptography;
using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Security;
using Microsoft.Extensions.Options;

namespace Enterprise.CreatorService.Instagram;

/// <summary>
/// One pass of the Instagram token refresh job (X-17, BE-S-18..21): expire stale tokens, claim due tokens (lease, so
/// replicas don't collide), refresh each, and apply the outcome — success stores the new encrypted token; transient
/// failures increment <c>refresh_failures</c> and back off exponentially with jitter; only an invalid-token answer
/// marks the token <c>refresh_failed</c>. Updates are guarded by the old ciphertext so a reconnect in the meantime wins.
/// </summary>
public sealed class InstagramTokenRefresher(
    IInstagramTokenRepository repository,
    InstagramTokenClient client,
    InstagramTokenProtector protector,
    IOptions<TokenRefreshOptions> options,
    TimeProvider time,
    ILogger<InstagramTokenRefresher> logger)
{
    private readonly TokenRefreshOptions _options = options.Value;

    /// <summary>Runs one pass. Returns the number of tokens processed. Propagates only cancellation and database errors.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var expired = await repository.MarkExpiredAsync(now, ct);
        if (expired > 0)
            logger.LogWarning("Marked {Count} Instagram token(s) expired; creators must reconnect", expired);

        var due = await repository.ClaimDueAsync(now, now.AddHours(_options.RefreshWindowHours),
            now.AddMinutes(_options.LeaseMinutes), _options.BatchSize, ct);

        foreach (var token in due)
        {
            ct.ThrowIfCancellationRequested();
            await RefreshOneAsync(token, ct);
        }
        return due.Count;
    }

    private async Task RefreshOneAsync(DueInstagramToken token, CancellationToken ct)
    {
        string plaintext;
        try
        {
            plaintext = protector.Unprotect(token.AccessTokenProtected);
        }
        catch (CryptographicException)
        {
            // Data Protection keys lost/rotated away: the token can never be used again.
            logger.LogError("Instagram token of creator {CreatorId} cannot be decrypted; marking refresh_failed", token.CreatorId);
            await repository.MarkRefreshFailedAsync(token.CreatorId, token.AccessTokenProtected, ct);
            return;
        }

        var attempt = await client.RefreshAsync(plaintext, ct);
        var now = time.GetUtcNow().UtcDateTime;
        switch (attempt.Outcome)
        {
            case RefreshAttemptOutcome.Success:
                var saved = await repository.SaveRefreshedAsync(token.CreatorId, token.AccessTokenProtected,
                    protector.Protect(attempt.AccessToken!), now.AddSeconds(attempt.ExpiresInSeconds), now, ct);
                logger.LogInformation(saved
                    ? "Instagram token refreshed for creator {CreatorId}"
                    : "Instagram token of creator {CreatorId} changed during refresh; kept the newer token", token.CreatorId);
                break;

            case RefreshAttemptOutcome.InvalidToken:
                await repository.MarkRefreshFailedAsync(token.CreatorId, token.AccessTokenProtected, ct);
                logger.LogWarning("Instagram rejected the token of creator {CreatorId} ({Reason}); marked refresh_failed",
                    token.CreatorId, attempt.Reason);
                break;

            default:
                var next = now + BackoffDelay(token.RefreshFailures + 1);
                await repository.RecordTransientFailureAsync(token.CreatorId, token.AccessTokenProtected, next, ct);
                logger.LogWarning("Instagram token refresh for creator {CreatorId} failed transiently ({Reason}); attempt {Attempt}, retry after {NextAttempt:o}",
                    token.CreatorId, attempt.Reason, token.RefreshFailures + 1, next);
                break;
        }
    }

    /// <summary>base × 2^(failures−1), capped, ±20 % jitter.</summary>
    internal TimeSpan BackoffDelay(int failures)
    {
        var baseDelay = TimeSpan.FromMinutes(_options.BackoffBaseMinutes);
        var cap = TimeSpan.FromHours(_options.BackoffMaxHours);
        var exponent = Math.Clamp(failures - 1, 0, 20);
        var raw = TimeSpan.FromTicks(Math.Min(cap.Ticks, baseDelay.Ticks * (1L << exponent)));
        var jitter = 0.8 + Random.Shared.NextDouble() * 0.4;
        return TimeSpan.FromTicks((long)(raw.Ticks * jitter));
    }
}

/// <summary>Hosted loop around <see cref="InstagramTokenRefresher"/>; a failed pass is logged and retried next tick.</summary>
public sealed class TokenRefreshBackgroundService(
    IServiceScopeFactory scopes,
    IOptions<TokenRefreshOptions> options,
    TimeProvider time,
    ILogger<TokenRefreshBackgroundService> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.LogInformation("Instagram token refresh job disabled (TokenRefresh:Enabled=false)");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.IntervalMinutes), time);
        try
        {
            do
            {
                await RunPassAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown (BE-S-21).
        }
    }

    private async Task RunPassAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var processed = await scope.ServiceProvider.GetRequiredService<InstagramTokenRefresher>().RunOnceAsync(ct);
            if (processed > 0)
                logger.LogInformation("Instagram token refresh pass processed {Count} token(s)", processed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Defined outcome: log and retry on the next tick; the job must not die.
            logger.LogError(ex, "Instagram token refresh pass failed; retrying next interval");
        }
    }
}
