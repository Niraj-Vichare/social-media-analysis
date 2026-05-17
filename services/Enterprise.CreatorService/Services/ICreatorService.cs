using Enterprise.CreatorService.Models.DTOs;

namespace Enterprise.CreatorService.Services
{
    public interface ICreatorService
    {
        Task<CreatorDto> ConnectInstagramAsync(ConnectInstagramRequest request, CancellationToken ct = default);
        Task<bool> DisconnectAsync(int creatorId, CancellationToken ct = default);
        Task<CreatorDto?> GetCreatorAsync(int creatorId);
        Task<TokenStatusDto?> GetTokenStatusAsync(int creatorId);

        // Called by gRPC service — IngestionService validates before writing
        Task<bool> IsValidCreatorAsync(string instagramUserId);
        Task<bool> IsActiveCreatorAsync(int creatorId);
        Task<CreatorDto?> GetCreatorByInstagramUserIdAsync(string instagramUserId);
    }
}
