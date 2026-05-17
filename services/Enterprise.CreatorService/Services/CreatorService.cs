using Enterprise.CreatorService.Models;
using Enterprise.CreatorService.Models.DTOs;
using Enterprise.CreatorService.Repositories;
using Enterprise.CreatorService.Services;
using static Enterprise.CreatorService.Enums.CreatorEnums;

namespace Enterprise.CreatorService.BusinessLogic
{
    public class CreatorService : ICreatorService
    {
        private readonly ICreatorRepository _repo;
        private readonly ILogger<CreatorService> _logger;

        public CreatorService(
            ICreatorRepository repo,
            ILogger<CreatorService> logger)
        {
            _repo = repo;
            _logger = logger;
        }

        public async Task<CreatorDto> ConnectInstagramAsync(
            ConnectInstagramRequest request, CancellationToken ct = default)
        {
            var account = new CreatorAccount
            {
                InstagramUserId = request.InstagramUserId,
                Username = request.Username,
                Email = request.Email,
                AccountType = (AccountType)request.AccountType,
                IsActive = true,
                ConnectedAt = DateTimeOffset.UtcNow
            };

            int creatorId = await _repo.InsertCreatorAsync(account, ct);

            var token = new CreatorToken
            {
                CreatorId = creatorId,
                AccessToken = request.AccessToken,
                ExpiresAt = request.TokenExpiresAt,
                IsValid = true
            };

            await _repo.InsertTokenAsync(token, ct);

            _logger.LogInformation(
                "Creator connected {CreatorId} {Username}",
                creatorId, request.Username);

            return await GetCreatorAsync(creatorId)
                ?? throw new InvalidOperationException(
                    "Creator not found after insert");
        }

        public async Task<bool> DisconnectAsync(
            int creatorId, CancellationToken ct = default)
        {
            await _repo.DeactivateCreatorAsync(creatorId, ct);
            await _repo.InvalidateTokenAsync(creatorId, ct);

            return true;    
        }

        public async Task<CreatorDto?> GetCreatorAsync(int creatorId)
        {
            var account = await _repo.GetByIdAsync(creatorId);
            if (account is null) return null;

            var token = await _repo.GetValidTokenAsync(creatorId);

            return new CreatorDto
            {
                CreatorId = account.CreatorId,
                InstagramUserId = account.InstagramUserId,
                Username = account.Username,
                Email = account.Email,
                AccountType = (AccountType)account.AccountType,
                IsActive = account.IsActive,
                ConnectedAt = account.ConnectedAt,
                TokenStatus = token is null ? TokenStatus.Revoked
                                : token.ExpiresAt < DateTimeOffset.UtcNow
                                                    ? TokenStatus.Expired
                                                    : TokenStatus.Valid,
                TokenExpiresAt = token?.ExpiresAt ?? DateTimeOffset.MinValue
            };
        }

        public async Task<CreatorDto?> GetCreatorByInstagramUserIdAsync(string instagramUserId)
        {
            var account = await _repo.GetByInstagramUserIdAsync(instagramUserId);
            if (account is null) return null;

            var token = await _repo.GetValidTokenAsync(account.CreatorId);

            return new CreatorDto
            {
                CreatorId = account.CreatorId,
                InstagramUserId = account.InstagramUserId,
                Username = account.Username,
                Email = account.Email,
                AccountType = (AccountType)account.AccountType,
                IsActive = account.IsActive,
                ConnectedAt = account.ConnectedAt,
                TokenStatus = token is null ? TokenStatus.Revoked
                                : token.ExpiresAt < DateTimeOffset.UtcNow
                                                    ? TokenStatus.Expired
                                                    : TokenStatus.Valid,
                TokenExpiresAt = token?.ExpiresAt ?? DateTimeOffset.MinValue
            };
        }
        public async Task<TokenStatusDto?> GetTokenStatusAsync(int creatorId)
        {
            var token = await _repo.GetValidTokenAsync(creatorId);
            if (token is null) return null;

            return new TokenStatusDto
            {
                CreatorId = creatorId,
                Status = token.ExpiresAt < DateTimeOffset.UtcNow
                                ? TokenStatus.Expired
                                : TokenStatus.Valid,
                ExpiresAt = token.ExpiresAt,
                RefreshedAt = token.RefreshedAt
            };
        }

        public async Task<bool> IsValidCreatorAsync(string instagramUserId)
            => await _repo.CreatorExistsAsync(instagramUserId);

        public async Task<bool> IsActiveCreatorAsync(int creatorId)
            => await _repo.IsActiveAsync(creatorId);
    }
}