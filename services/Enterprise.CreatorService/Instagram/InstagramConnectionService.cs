using Enterprise.CreatorService.Accounts;
using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Security;
using Enterprise.Shared.Web.Api;

namespace Enterprise.CreatorService.Instagram;

/// <summary>Input for connecting an Instagram account (REST and gRPC share it).</summary>
public sealed record InstagramConnectCommand(
    string? InstagramUserId, string? Username, string? AccessToken, DateTimeOffset? ExpiresAt, string? AccountType = null);

/// <summary>
/// Connects/disconnects a creator's Instagram account. The access token is encrypted with
/// <see cref="InstagramTokenProtector"/> before it reaches the repository; account update and token upsert are one
/// transaction (BE-S-16/17). Failures surface as the shared exception types (400/404/409).
/// </summary>
public sealed class InstagramConnectionService(
    ICreatorAccountRepository accounts,
    InstagramTokenProtector protector,
    TimeProvider time,
    ILogger<InstagramConnectionService> logger)
{
    /// <summary>Validates and stores the connection; returns the updated profile.</summary>
    public async Task<CreatorProfileDto> ConnectAsync(int creatorId, InstagramConnectCommand command, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var errors = new Dictionary<string, string[]>();
        var (userId, username, token, expiresAt, accountType) = InputRules.Instagram(
            command.InstagramUserId, command.Username, command.AccessToken, command.ExpiresAt, command.AccountType, now, errors);
        if (errors.Count > 0)
            throw new RequestValidationException(errors);

        var connection = new InstagramConnection(userId!, username!, accountType, protector.Protect(token!), expiresAt!.Value, now);
        switch (await accounts.ConnectInstagramAsync(creatorId, connection, ct))
        {
            case ConnectInstagramResult.CreatorNotFound:
                throw new ResourceNotFoundException();
            case ConnectInstagramResult.InstagramAccountTaken:
                throw new ResourceConflictException("This Instagram account is already connected to another creator.");
        }

        logger.LogInformation("Creator {CreatorId} connected Instagram account {InstagramUserId}", creatorId, userId);
        var account = await accounts.GetByIdAsync(creatorId, ct) ?? throw new ResourceNotFoundException();
        return ProfileMapper.ToDto(account, now);
    }

    /// <summary>Removes the connection and deletes the stored token. Returns false if the creator does not exist.</summary>
    public async Task<bool> DisconnectAsync(int creatorId, CancellationToken ct)
    {
        var done = await accounts.DisconnectInstagramAsync(creatorId, time.GetUtcNow().UtcDateTime, ct);
        if (done)
            logger.LogInformation("Creator {CreatorId} disconnected Instagram", creatorId);
        return done;
    }
}
