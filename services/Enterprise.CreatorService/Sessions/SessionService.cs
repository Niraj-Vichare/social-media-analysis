using System.Security.Cryptography;
using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Security;
using Microsoft.AspNetCore.DataProtection;

namespace Enterprise.CreatorService.Sessions;

/// <summary>Client metadata recorded with a refresh token (shown in the session list).</summary>
public sealed record ClientInfo(string? UserAgent, string? IpAddress)
{
    /// <summary>Stored user-agent length cap.</summary>
    public const int MaxUserAgentLength = 256;

    /// <summary>Extracts user agent (truncated) and remote IP from the request.</summary>
    public static ClientInfo From(HttpContext http)
    {
        var ua = http.Request.Headers.UserAgent.ToString();
        return new ClientInfo(
            string.IsNullOrWhiteSpace(ua) ? null : ua.Length > MaxUserAgentLength ? ua[..MaxUserAgentLength] : ua,
            http.Connection.RemoteIpAddress?.ToString());
    }
}

/// <summary>A refresh token handed to the client, with its session and absolute expiry.</summary>
public sealed record SessionTokens(Guid SessionId, int CreatorId, string RefreshToken, DateTime ExpiresAt);

/// <summary>Outcome of presenting a refresh token.</summary>
public enum RefreshStatus
{
    /// <summary>Token was current; a successor was issued.</summary>
    Rotated,
    /// <summary>Token was rotated &lt; grace ago and presented again once; the same successor was returned.</summary>
    GraceReplay,
    /// <summary>Unknown, malformed, revoked or expired token, or inactive account.</summary>
    Invalid,
    /// <summary>A rotated token was replayed outside the grace rule; the whole family was revoked.</summary>
    ReuseDetected,
}

/// <summary>Result of <see cref="SessionService.RefreshAsync"/>; <see cref="Tokens"/> is set only on success.</summary>
public sealed record RefreshResult(RefreshStatus Status, SessionTokens? Tokens)
{
    /// <summary>True for <see cref="RefreshStatus.Rotated"/> and <see cref="RefreshStatus.GraceReplay"/>.</summary>
    public bool Succeeded => Tokens is not null;
}

/// <summary>
/// Refresh-token sessions (TARGET_SPEC §2): a session is a token family with an absolute 14-day expiry. Every refresh
/// rotates the token. Replaying a rotated token revokes the family (theft detection), except a single replay within
/// <see cref="AuthPolicy.ConcurrentRefreshGrace"/>, which returns the same successor so that two tabs refreshing at
/// once do not log the user out. The presented row is locked for the whole decision, so concurrent refreshes serialise.
/// </summary>
public sealed class SessionService(IRefreshTokenStore store, IDataProtectionProvider dataProtection, TimeProvider time, ILogger<SessionService> logger)
{
    /// <summary>Data Protection purpose for the successor kept during the grace window.</summary>
    public const string GracePurpose = "auth.refresh-successor.v1";

    /// <summary>Extra ciphertext lifetime beyond the grace window, absorbing small clock differences between replicas.</summary>
    private static readonly TimeSpan GraceCiphertextSlack = TimeSpan.FromSeconds(5);

    private readonly ITimeLimitedDataProtector _graceProtector =
        dataProtection.CreateProtector(GracePurpose).ToTimeLimitedDataProtector();

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Starts a new session (login): new family, first refresh token.</summary>
    public async Task<SessionTokens> StartAsync(int creatorId, ClientInfo client, CancellationToken ct)
    {
        var now = Now;
        var raw = RefreshTokenCodec.Generate();
        var token = new NewRefreshToken(Guid.NewGuid(), Guid.NewGuid(), creatorId, RefreshTokenCodec.Hash(raw),
            now, now + AuthPolicy.SessionLifetime, client.UserAgent, client.IpAddress);
        await store.CreateAsync(token, ct);
        return new SessionTokens(token.FamilyId, creatorId, raw, token.ExpiresAt);
    }

    /// <summary>Exchanges a refresh token for its successor (see class remarks for the rules).</summary>
    public async Task<RefreshResult> RefreshAsync(string? rawToken, ClientInfo client, CancellationToken ct)
    {
        if (!RefreshTokenCodec.IsWellFormed(rawToken))
            return new RefreshResult(RefreshStatus.Invalid, null);

        var now = Now;
        await using var tx = await store.BeginAsync(ct);
        var current = await tx.LockByHashAsync(RefreshTokenCodec.Hash(rawToken!), ct);

        if (current is null || current.RevokedAt is not null || !current.AccountActive || current.ExpiresAt <= now)
            return new RefreshResult(RefreshStatus.Invalid, null); // rollback: nothing written

        if (current.RotatedAt is null)
        {
            var successorRaw = RefreshTokenCodec.Generate();
            var successor = new NewRefreshToken(Guid.NewGuid(), current.FamilyId, current.CreatorId,
                RefreshTokenCodec.Hash(successorRaw), now, current.ExpiresAt, client.UserAgent, client.IpAddress);
            var protectedSuccessor = _graceProtector.Protect(successorRaw, AuthPolicy.ConcurrentRefreshGrace + GraceCiphertextSlack);

            await tx.InsertSuccessorAsync(successor, ct);
            await tx.MarkRotatedAsync(current.TokenId, successor.TokenId, protectedSuccessor, now, ct);
            await tx.CommitAsync(ct);
            return new RefreshResult(RefreshStatus.Rotated,
                new SessionTokens(current.FamilyId, current.CreatorId, successorRaw, current.ExpiresAt));
        }

        if (now - current.RotatedAt.Value < AuthPolicy.ConcurrentRefreshGrace
            && current.SuccessorTokenProtected is not null
            && TryUnprotectSuccessor(current.SuccessorTokenProtected, out var sameSuccessor))
        {
            await tx.ConsumeGraceAsync(current.TokenId, now, ct);
            await tx.CommitAsync(ct);
            logger.LogInformation("Concurrent refresh within grace for session {SessionId} (creator {CreatorId})",
                current.FamilyId, current.CreatorId);
            return new RefreshResult(RefreshStatus.GraceReplay,
                new SessionTokens(current.FamilyId, current.CreatorId, sameSuccessor, current.ExpiresAt));
        }

        await tx.RevokeFamilyAsync(current.FamilyId, "reuse_detected", now, ct);
        await tx.CommitAsync(ct);
        logger.LogWarning("Refresh token reuse detected: revoked session {SessionId} of creator {CreatorId}",
            current.FamilyId, current.CreatorId);
        return new RefreshResult(RefreshStatus.ReuseDetected, null);
    }

    /// <summary>Revokes the session the token belongs to (logout). Unknown or malformed tokens are ignored.</summary>
    public Task EndAsync(string? rawToken, CancellationToken ct) =>
        RefreshTokenCodec.IsWellFormed(rawToken)
            ? store.RevokeFamilyByTokenHashAsync(RefreshTokenCodec.Hash(rawToken!), "logout", Now, ct)
            : Task.CompletedTask;

    /// <summary>Revokes all sessions of the creator (logout-all).</summary>
    public Task EndAllAsync(int creatorId, CancellationToken ct) => store.RevokeAllAsync(creatorId, null, "logout_all", Now, ct);

    private bool TryUnprotectSuccessor(string ciphertext, out string successor)
    {
        try
        {
            successor = _graceProtector.Unprotect(ciphertext, out _);
            return true;
        }
        catch (CryptographicException)
        {
            // Expired (time-limited) or unreadable: the grace is not available; the caller treats this as reuse.
            successor = string.Empty;
            return false;
        }
    }
}
