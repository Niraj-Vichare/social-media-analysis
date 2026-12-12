using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Security;
using Enterprise.Shared.Web.Api;

namespace Enterprise.CreatorService.Accounts;

/// <summary>
/// Self-service operations of the authenticated creator (<c>/api/me*</c>). Every method takes the creator id from the
/// validated token (<c>sub</c>) and only touches that creator's rows; another creator's session id is a 404.
/// </summary>
public sealed class AccountService(
    ICreatorAccountRepository accounts,
    IRefreshTokenStore sessions,
    CreatorPasswordHasher hasher,
    PasswordPolicy passwordPolicy,
    TimeProvider time,
    ILogger<AccountService> logger)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Returns the profile. 404 if the account vanished.</summary>
    public async Task<CreatorProfileDto> GetProfileAsync(int creatorId, CancellationToken ct)
    {
        var account = await accounts.GetByIdAsync(creatorId, ct) ?? throw new ResourceNotFoundException();
        return ProfileMapper.ToDto(account, Now);
    }

    /// <summary>Updates the display name and returns the new profile.</summary>
    public async Task<CreatorProfileDto> UpdateProfileAsync(int creatorId, UpdateProfileRequest request, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var displayName = InputRules.DisplayName(request.DisplayName, errors);
        if (errors.Count > 0)
            throw new RequestValidationException(errors);

        if (!await accounts.UpdateDisplayNameAsync(creatorId, displayName!, Now, ct))
            throw new ResourceNotFoundException();
        return await GetProfileAsync(creatorId, ct);
    }

    /// <summary>
    /// Changes the password after verifying the current one, then revokes every other session (the caller's session
    /// <paramref name="currentSessionId"/> survives). A wrong current password counts towards the login lockout, so a
    /// stolen access token cannot be used to brute-force the password.
    /// </summary>
    public async Task ChangePasswordAsync(int creatorId, Guid? currentSessionId, ChangePasswordRequest request, CancellationToken ct)
    {
        var current = request.CurrentPassword;
        if (string.IsNullOrEmpty(current) || current.Length > PasswordPolicy.MaxLength)
            throw new RequestValidationException("currentPassword", "Current password is incorrect.");

        var account = await accounts.GetByIdAsync(creatorId, ct) ?? throw new ResourceNotFoundException();
        var now = Now;
        if (account.LockedUntil > now)
            throw new RequestValidationException("currentPassword", "Too many failed attempts. Try again later.");

        if (hasher.Verify(account.PasswordHash, current) == PasswordCheck.Failed)
        {
            await accounts.RecordFailedLoginAsync(creatorId, AuthPolicy.MaxFailedLogins, now + AuthPolicy.LockoutDuration, now, ct);
            throw new RequestValidationException("currentPassword", "Current password is incorrect.");
        }

        var errors = passwordPolicy.Validate(request.NewPassword, account.Email).ToList();
        if (errors.Count == 0 && string.Equals(request.NewPassword, current, StringComparison.Ordinal))
            errors.Add("New password must differ from the current password.");
        if (errors.Count > 0)
            throw new RequestValidationException("newPassword", string.Join(" ", errors));

        await accounts.ChangePasswordAsync(creatorId, hasher.Hash(request.NewPassword!), currentSessionId, now, ct);
        logger.LogInformation("Creator {CreatorId} changed password; other sessions revoked", creatorId);
    }

    /// <summary>Lists the caller's active sessions, flagging the one the access token belongs to.</summary>
    public async Task<IReadOnlyList<SessionDto>> ListSessionsAsync(int creatorId, Guid? currentSessionId, CancellationToken ct)
    {
        var rows = await sessions.ListActiveSessionsAsync(creatorId, Now, ct);
        return rows.Select(s => new SessionDto(s.SessionId, ProfileMapper.AsUtc(s.CreatedAt), ProfileMapper.AsUtc(s.LastUsedAt),
            s.UserAgent, s.SessionId == currentSessionId)).ToList();
    }

    /// <summary>Revokes one of the caller's sessions. 404 if it is not theirs, unknown, or already ended.</summary>
    public async Task RevokeSessionAsync(int creatorId, Guid sessionId, CancellationToken ct)
    {
        if (!await sessions.RevokeSessionAsync(creatorId, sessionId, "user_revoked", Now, ct))
            throw new ResourceNotFoundException("Session not found.");
        logger.LogInformation("Creator {CreatorId} revoked session {SessionId}", creatorId, sessionId);
    }
}
