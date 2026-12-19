using System.Globalization;
using Enterprise.CreatorService.Accounts;
using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Instagram;
using Enterprise.CreatorService.Protos;
using Enterprise.Shared.Web.Api;
using Grpc.Core;

namespace Enterprise.CreatorService.GrpcApi;

/// <summary>
/// Internal gRPC API <c>creator.validation.v1.CreatorService</c> (proto unchanged), served only on the h2c port 8081,
/// which is not published by compose nor routed by the gateway. It has no caller authentication: network isolation is
/// the control (documented residual risk). Unexpected errors map to <c>INTERNAL</c> with a generic message.
/// </summary>
public sealed class CreatorGrpcService(
    ICreatorAccountRepository accounts,
    InstagramConnectionService instagram,
    TimeProvider time,
    ILogger<CreatorGrpcService> logger) : Protos.CreatorService.CreatorServiceBase
{
    /// <summary>Tokens expiring within this window report <c>needs_refresh=true</c>.</summary>
    public static readonly TimeSpan NeedsRefreshWindow = TimeSpan.FromHours(24);

    /// <summary>
    /// Resolves the creator owning an Instagram account. Unknown or inactive creators return <c>is_valid=false</c>
    /// (not an RPC error, BE-S-23); one database round trip.
    /// </summary>
    public override Task<ValidateCreatorResponse> ValidateCreator(ValidateCreatorRequest request, ServerCallContext context) =>
        Guard(nameof(ValidateCreator), async () =>
        {
            if (string.IsNullOrWhiteSpace(request.InstagramUserId))
                throw new RpcException(new Status(StatusCode.InvalidArgument, "instagram_user_id is required."));

            var account = await accounts.GetByInstagramUserIdAsync(request.InstagramUserId.Trim(), context.CancellationToken);
            if (account is null)
                return new ValidateCreatorResponse { IsValid = false, IsActive = false };

            return new ValidateCreatorResponse
            {
                CreatorId = account.CreatorId.ToString(CultureInfo.InvariantCulture),
                IsValid = account.IsActive,
                IsActive = account.IsActive,
                Username = account.InstagramUsername ?? string.Empty,
            };
        });

    /// <summary>
    /// Connects an Instagram account to the existing creator identified by <c>email</c> (accounts are created only via
    /// REST registration now). Returns <c>NOT_FOUND</c> for an unknown e-mail and <c>ALREADY_EXISTS</c> if the Instagram
    /// account belongs to another creator.
    /// </summary>
    public override Task<ConnectCreatorResponse> ConnectCreator(ConnectCreatorRequest request, ServerCallContext context) =>
        Guard(nameof(ConnectCreator), async () =>
        {
            var errors = new Dictionary<string, string[]>();
            var email = InputRules.Email(request.Email, errors);
            if (email is null)
                throw new RpcException(new Status(StatusCode.InvalidArgument, "A valid email is required."));
            if (request.TokenExpiresAt <= 0 || request.TokenExpiresAt > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
                throw new RpcException(new Status(StatusCode.InvalidArgument, "token_expires_at must be a unix timestamp in seconds."));

            var account = await accounts.GetByEmailAsync(email, context.CancellationToken)
                ?? throw new RpcException(new Status(StatusCode.NotFound, "Creator not found."));

            var command = new InstagramConnectCommand(request.InstagramUserId, request.Username, request.AccessToken,
                DateTimeOffset.FromUnixTimeSeconds(request.TokenExpiresAt), request.AccountType);
            await instagram.ConnectAsync(account.CreatorId, command, context.CancellationToken);

            return new ConnectCreatorResponse
            {
                CreatorId = account.CreatorId.ToString(CultureInfo.InvariantCulture),
                Success = true,
                Message = "Creator connected.",
            };
        });

    /// <summary>Disconnects the creator's Instagram account. <c>NOT_FOUND</c> for an unknown creator id.</summary>
    public override Task<DisconnectCreatorResponse> DisconnectCreator(DisconnectCreatorRequest request, ServerCallContext context) =>
        Guard(nameof(DisconnectCreator), async () =>
        {
            var creatorId = ParseCreatorId(request.CreatorId);
            if (!await instagram.DisconnectAsync(creatorId, context.CancellationToken))
                throw new RpcException(new Status(StatusCode.NotFound, "Creator not found."));
            return new DisconnectCreatorResponse { Success = true, Message = "Creator disconnected." };
        });

    /// <summary>Returns the creator with Instagram and token state (never the token).</summary>
    public override Task<GetCreatorResponse> GetCreator(GetCreatorRequest request, ServerCallContext context) =>
        Guard(nameof(GetCreator), async () =>
        {
            var account = await accounts.GetByIdAsync(ParseCreatorId(request.CreatorId), context.CancellationToken)
                ?? throw new RpcException(new Status(StatusCode.NotFound, "Creator not found."));
            var now = time.GetUtcNow().UtcDateTime;
            return new GetCreatorResponse
            {
                CreatorId = account.CreatorId.ToString(CultureInfo.InvariantCulture),
                InstagramUserId = account.InstagramUserId ?? string.Empty,
                Username = account.InstagramUsername ?? string.Empty,
                Email = account.Email,
                AccountType = account.InstagramAccountType ?? string.Empty,
                IsActive = account.IsActive,
                ConnectedAt = ToUnix(account.InstagramConnectedAt),
                TokenStatus = ProfileMapper.EffectiveTokenStatus(account, now) ?? string.Empty,
                TokenExpiresAt = ToUnix(account.InstagramTokenExpiresAt),
            };
        });

    /// <summary>
    /// Returns the Instagram token state. <c>NOT_FOUND</c> when the creator has no token. <c>needs_refresh</c> is true
    /// when the token is expired/failed or expires within <see cref="NeedsRefreshWindow"/> (BE-S-24).
    /// </summary>
    public override Task<GetTokenStatusResponse> GetTokenStatus(GetTokenStatusRequest request, ServerCallContext context) =>
        Guard(nameof(GetTokenStatus), async () =>
        {
            var account = await accounts.GetByIdAsync(ParseCreatorId(request.CreatorId), context.CancellationToken);
            if (account?.InstagramTokenStatus is null || account.InstagramTokenExpiresAt is null)
                throw new RpcException(new Status(StatusCode.NotFound, "Token not found for the creator."));

            var now = time.GetUtcNow().UtcDateTime;
            var status = ProfileMapper.EffectiveTokenStatus(account, now)!;
            return new GetTokenStatusResponse
            {
                CreatorId = account.CreatorId.ToString(CultureInfo.InvariantCulture),
                Status = status,
                ExpiresAt = ToUnix(account.InstagramTokenExpiresAt),
                RefreshedAt = ToUnix(account.InstagramTokenRefreshedAt),
                NeedsRefresh = status != InstagramTokenStatus.Valid || account.InstagramTokenExpiresAt.Value - now < NeedsRefreshWindow,
            };
        });

    private static int ParseCreatorId(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id
            : throw new RpcException(new Status(StatusCode.InvalidArgument, "creator_id must be a positive integer."));

    private static long ToUnix(DateTime? value) =>
        value is null ? 0 : ProfileMapper.AsUtc(value.Value).ToUnixTimeSeconds();

    /// <summary>Maps shared exception types to gRPC status codes; never leaks exception text for unexpected errors.</summary>
    private async Task<T> Guard<T>(string method, Func<Task<T>> body)
    {
        try
        {
            return await body();
        }
        catch (RpcException)
        {
            throw;
        }
        catch (RequestValidationException ex)
        {
            var fields = string.Join(", ", ex.Errors.Keys);
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"Invalid fields: {fields}."));
        }
        catch (ResourceNotFoundException)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Creator not found."));
        }
        catch (ResourceConflictException ex)
        {
            throw new RpcException(new Status(StatusCode.AlreadyExists, ex.Message));
        }
        catch (OperationCanceledException)
        {
            throw new RpcException(new Status(StatusCode.Cancelled, "Request was cancelled."));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "gRPC {Method} failed", method);
            throw new RpcException(new Status(StatusCode.Internal, "An unexpected error occurred."));
        }
    }
}
