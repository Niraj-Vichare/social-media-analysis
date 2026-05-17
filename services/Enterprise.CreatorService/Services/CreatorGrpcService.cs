using Grpc.Core;
using Enterprise.CreatorService.Protos;
using Enterprise.CreatorService.Models.DTOs;
using static Enterprise.CreatorService.Enums.CreatorEnums;
namespace Enterprise.CreatorService.Services
{
    public class CreatorGrpcService:Enterprise.CreatorService.Protos.CreatorService.CreatorServiceBase
    {
        private ICreatorService _creatorService;
        private ILogger<CreatorGrpcService> _logger;

        public CreatorGrpcService(ICreatorService creatorService,ILogger<CreatorGrpcService> logger)
        {
            _logger = logger;
            _creatorService = creatorService;
        }
        public override async Task<ConnectCreatorResponse> ConnectCreator(ConnectCreatorRequest request,ServerCallContext context)
        {
            try
            {
                // Validation
                if (string.IsNullOrWhiteSpace(request.InstagramUserId))
                {
                    throw new RpcException(new Status(StatusCode.InvalidArgument,"InstagramUserId is required."));
                }

                if (string.IsNullOrWhiteSpace(request.Username))
                {
                    throw new RpcException(new Status(StatusCode.InvalidArgument,"Username is required."));
                }

                if (string.IsNullOrWhiteSpace(request.AccessToken))
                {
                    throw new RpcException(new Status(StatusCode.InvalidArgument,"AccessToken is required."));
                }

                if (request.TokenExpiresAt <= 0)
                {
                    throw new RpcException(new Status(StatusCode.InvalidArgument,"TokenExpiresAt must be a valid unix timestamp."));
                }

                var connectInstagramRequest = new ConnectInstagramRequest
                {
                    InstagramUserId = request.InstagramUserId,
                    Username = request.Username,
                    Email = request.Email,
                    AccessToken = request.AccessToken,
                    AccountType = MapAccountType(request.AccountType),

                    // Unix timestamp in seconds
                    TokenExpiresAt = DateTimeOffset.FromUnixTimeSeconds(
                        request.TokenExpiresAt)
                };

                var connectorResponse = await _creatorService.ConnectInstagramAsync(
                    connectInstagramRequest,
                    context.CancellationToken);

                return new ConnectCreatorResponse
                {
                    CreatorId = connectorResponse.CreatorId.ToString(),
                    Message = "Creator connected successfully",
                    Success = true
                };
            }
            catch (RpcException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw new RpcException(new Status(StatusCode.Cancelled,"Request was cancelled."));
            }
            catch (ArgumentException ex)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument,ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,"Error while connecting creator for InstagramUserId: {InstagramUserId}",request.InstagramUserId);

                throw new RpcException(new Status(StatusCode.Internal,"An unexpected error occurred."));
            }
        }

        public override async Task<DisconnectCreatorResponse> DisconnectCreator(DisconnectCreatorRequest request, ServerCallContext context)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request.CreatorId))
                {
                    throw new RpcException(new Status(StatusCode.InvalidArgument, "Creator Id is required."));
                }
                if (!int.TryParse(request.CreatorId, out var creatorId))
                {
                    throw new RpcException(
                        new Status(
                            StatusCode.InvalidArgument,
                            "CreatorId must be a valid long value."));
                }

                var isDisconnected = await _creatorService.DisconnectAsync(creatorId, context.CancellationToken);
                if (!isDisconnected)
                {
                    throw new RpcException(new Status(StatusCode.Internal, "Failed to disconnect creator."));
                }

                return new DisconnectCreatorResponse
                {
                    Message = "Creator disconnected successfully",
                    Success = true
                };
            }
            catch (RpcException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw new RpcException(new Status(StatusCode.Cancelled, "Request was cancelled."));
            }
            catch (ArgumentException ex)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while connecting creator for CreatorId: {CreatorId}", request.CreatorId);

                throw new RpcException(new Status(StatusCode.Internal, "An unexpected error occurred."));
            }
        }

        public override async Task<GetCreatorResponse> GetCreator(GetCreatorRequest request, ServerCallContext context)
        {
            try
            {
                if(string.IsNullOrWhiteSpace(request.CreatorId))
                {
                    throw new RpcException(new Status(StatusCode.InvalidArgument, "Creator Id is required."));
                }
                if (!int.TryParse(request.CreatorId, out var creatorId))
                {
                    throw new RpcException(
                        new Status(
                            StatusCode.InvalidArgument,
                            "CreatorId must be a valid long value."));
                }

                var creatorDto = await _creatorService.GetCreatorAsync(creatorId);
                if(creatorDto == null)
                {
                    throw new RpcException(new Status(StatusCode.NotFound, "Creator not found."));
                }
                return new GetCreatorResponse
                {
                    AccountType = creatorDto.AccountType.ToString(),
                    ConnectedAt = creatorDto.ConnectedAt.ToUnixTimeSeconds(),
                    CreatorId = creatorDto.CreatorId.ToString(),
                    Email = creatorDto.Email,
                    InstagramUserId = creatorDto.InstagramUserId,
                    IsActive = creatorDto.IsActive,
                    TokenExpiresAt = creatorDto.TokenExpiresAt.ToUnixTimeSeconds(),
                    TokenStatus = creatorDto.TokenStatus.ToString(),
                    Username = creatorDto.Username
                };

            }
            catch (RpcException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw new RpcException(new Status(StatusCode.Cancelled, "Request was cancelled."));
            }
            catch (ArgumentException ex)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while connecting creator for CreatorId: {CreatorId}", request.CreatorId);

                throw new RpcException(new Status(StatusCode.Internal, "An unexpected error occurred."));
            }
        }

        public override async Task<GetTokenStatusResponse> GetTokenStatus(GetTokenStatusRequest request,ServerCallContext context)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request.CreatorId))
                {
                    throw new RpcException(
                        new Status(
                            StatusCode.InvalidArgument,
                            "CreatorId is required."));
                }

                if (!int.TryParse(request.CreatorId, out var creatorId))
                {
                    throw new RpcException(
                        new Status(
                            StatusCode.InvalidArgument,
                            "CreatorId must be a valid long value."));
                }

                var tokenStatus = await _creatorService.GetTokenStatusAsync(creatorId);

                if (tokenStatus == null)
                {
                    throw new RpcException(
                        new Status(
                            StatusCode.NotFound,
                            "Token status not found for the creator."));
                }

                return new GetTokenStatusResponse
                {
                    CreatorId = tokenStatus.CreatorId.ToString(),
                    ExpiresAt = tokenStatus.ExpiresAt.ToUnixTimeSeconds(),
                    NeedsRefresh = tokenStatus.Status == TokenStatus.Expired,

                    // nullable-safe
                    RefreshedAt = tokenStatus.RefreshedAt?.ToUnixTimeSeconds() ?? 0,

                    Status = tokenStatus.Status.ToString()
                };
            }
            catch (RpcException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw new RpcException(
                    new Status(
                        StatusCode.Cancelled,
                        "Request was cancelled."));
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error while getting token status for CreatorId: {CreatorId}",
                    request.CreatorId);

                throw new RpcException(
                    new Status(
                        StatusCode.Internal,
                        "An unexpected error occurred."));
            }
        }
        public override async Task<ValidateCreatorResponse> ValidateCreator(ValidateCreatorRequest request,ServerCallContext context)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request.InstagramUserId))
                {
                    throw new RpcException(
                        new Status(
                            StatusCode.InvalidArgument,
                            "InstagramUserId is required."));
                }

                var isValidate = await _creatorService.IsValidCreatorAsync(request.InstagramUserId).ConfigureAwait(false);

                if(!isValidate)
                {
                    throw new RpcException(
                        new Status(
                            StatusCode.Unauthenticated,
                            "Creator is not active or token is invalid."));
                }
                var creatorDto = await _creatorService.GetCreatorByInstagramUserIdAsync(request.InstagramUserId);

                return new ValidateCreatorResponse
                {
                    CreatorId = creatorDto.CreatorId.ToString(),
                    Username = creatorDto.Username,
                    IsValid = isValidate,
                    IsActive = creatorDto.IsActive
                };
            }
            catch (RpcException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw new RpcException(
                    new Status(
                        StatusCode.Cancelled,
                        "Request was cancelled."));
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error while validating creator for InstagramUserId: {InstagramUserId}",
                    request.InstagramUserId);

                throw new RpcException(
                    new Status(
                        StatusCode.Internal,
                        "An unexpected error occurred."));
            }
        }

        #region Private Methods

        private static AccountType MapAccountType(string accountType)
        {
            return accountType.ToLowerInvariant() switch
            {
                "business" => AccountType.Business,
                "creator" => AccountType.Creator,
                _ => throw new ArgumentException($"Invalid account type: {accountType}")
            };
        }
        #endregion
    }
}
