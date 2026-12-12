using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Security;
using Enterprise.CreatorService.Sessions;
using Enterprise.Shared.Web.Api;

namespace Enterprise.CreatorService.Accounts;

/// <summary>A successful login or refresh: access token, profile and the refresh token for the cookie.</summary>
public sealed record AuthOutcome(IssuedAccessToken Access, CreatorProfileDto Creator, SessionTokens Session);

/// <summary>
/// Registration, login, refresh and logout (TARGET_SPEC §2/§3). Login failures of every kind (unknown e-mail, wrong
/// password, locked, inactive, malformed input) return <c>null</c>, which the endpoint maps to one generic 401
/// message. Unknown e-mails and locked accounts still pay for one PBKDF2 verification, so response time does not
/// reveal which case applied. Neither e-mails nor passwords are logged.
/// </summary>
public sealed class AuthService(
    ICreatorAccountRepository accounts,
    SessionService sessions,
    CreatorPasswordHasher hasher,
    PasswordPolicy passwordPolicy,
    AccessTokenIssuer issuer,
    TimeProvider time,
    ILogger<AuthService> logger)
{
    /// <summary>The single message for every login failure.</summary>
    public const string GenericLoginFailure = "Invalid email or password.";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Creates an account (does not log in). Throws 400 on invalid input, 409 if the e-mail is taken.</summary>
    public async Task<CreatorProfileDto> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var email = InputRules.Email(request.Email, errors);
        var displayName = InputRules.DisplayName(request.DisplayName, errors);
        var passwordErrors = passwordPolicy.Validate(request.Password, email);
        if (passwordErrors.Count > 0)
            errors["password"] = [.. passwordErrors];
        if (errors.Count > 0)
            throw new RequestValidationException(errors);

        var now = Now;
        var creatorId = await accounts.CreateAsync(email!, hasher.Hash(request.Password!), displayName!, now, ct)
            ?? throw new ResourceConflictException("An account with this email already exists.");
        logger.LogInformation("Registered creator {CreatorId}", creatorId);

        var account = await accounts.GetByIdAsync(creatorId, ct)
            ?? throw new InvalidOperationException("Account missing immediately after insert.");
        return ProfileMapper.ToDto(account, now);
    }

    /// <summary>Verifies credentials and starts a session. Returns null on any failure (see class remarks).</summary>
    public async Task<AuthOutcome?> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken ct)
    {
        var email = request.Email?.Trim();
        var password = request.Password;
        if (string.IsNullOrEmpty(password) || password.Length > PasswordPolicy.MaxLength)
            return null; // no PBKDF2 on oversized input (CPU DoS); length is not secret
        if (string.IsNullOrEmpty(email) || email.Length > InputRules.MaxEmailLength)
        {
            hasher.VerifyDummy(password);
            return null;
        }

        var account = await accounts.GetByEmailAsync(email, ct);
        var now = Now;
        if (account is null)
        {
            hasher.VerifyDummy(password);
            logger.LogInformation("Login failed: unknown account");
            return null;
        }

        if (account.LockedUntil > now)
        {
            hasher.VerifyDummy(password);
            logger.LogInformation("Login refused: creator {CreatorId} is locked out", account.CreatorId);
            return null;
        }

        var check = hasher.Verify(account.PasswordHash, password);
        if (check == PasswordCheck.Failed)
        {
            await accounts.RecordFailedLoginAsync(account.CreatorId, AuthPolicy.MaxFailedLogins, now + AuthPolicy.LockoutDuration, now, ct);
            logger.LogInformation("Login failed: wrong password for creator {CreatorId}", account.CreatorId);
            return null;
        }

        if (!account.IsActive)
        {
            logger.LogInformation("Login refused: creator {CreatorId} is inactive", account.CreatorId);
            return null;
        }

        var rehash = check == PasswordCheck.SuccessRehashNeeded ? hasher.Hash(password) : null;
        await accounts.RecordSuccessfulLoginAsync(account.CreatorId, rehash, now, ct);

        var session = await sessions.StartAsync(account.CreatorId, client, ct);
        logger.LogInformation("Creator {CreatorId} logged in (session {SessionId})", account.CreatorId, session.SessionId);
        return Issue(account, session, now);
    }

    /// <summary>Rotates the refresh token and issues a new access token. Returns the refresh status and, on success, the outcome.</summary>
    public async Task<(RefreshStatus Status, AuthOutcome? Outcome)> RefreshAsync(string? refreshToken, ClientInfo client, CancellationToken ct)
    {
        var result = await sessions.RefreshAsync(refreshToken, client, ct);
        if (!result.Succeeded)
            return (result.Status, null);

        var session = result.Tokens!;
        var account = await accounts.GetByIdAsync(session.CreatorId, ct);
        if (account is null || !account.IsActive)
            return (RefreshStatus.Invalid, null);
        return (result.Status, Issue(account, session, Now));
    }

    /// <summary>Revokes the session of the presented refresh token (idempotent).</summary>
    public Task LogoutAsync(string? refreshToken, CancellationToken ct) => sessions.EndAsync(refreshToken, ct);

    /// <summary>Revokes every session of the creator.</summary>
    public async Task LogoutAllAsync(int creatorId, CancellationToken ct)
    {
        await sessions.EndAllAsync(creatorId, ct);
        logger.LogInformation("Creator {CreatorId} logged out of all sessions", creatorId);
    }

    private AuthOutcome Issue(CreatorAccount account, SessionTokens session, DateTime now) => new(
        issuer.Issue(account.CreatorId, account.Email, account.DisplayName, session.SessionId),
        ProfileMapper.ToDto(account, now),
        session);
}
