using Enterprise.CreatorService.Models;

namespace Enterprise.CreatorService.Repositories
{
    public interface ICreatorRepository
    {
        // Writes
        Task<int> InsertCreatorAsync(CreatorAccount creator, CancellationToken ct = default);
        Task InsertTokenAsync(CreatorToken token, CancellationToken ct = default);
        Task UpdateTokenAsync(CreatorToken token, CancellationToken ct = default);
        Task DeactivateCreatorAsync(int creatorId, CancellationToken ct = default);
        Task InvalidateTokenAsync(int creatorId, CancellationToken ct = default);

        // Reads 
        Task<CreatorAccount?> GetByIdAsync(int creatorId);
        Task<CreatorAccount?> GetByInstagramUserIdAsync(string instagramUserId);
        Task<CreatorToken?> GetValidTokenAsync(int creatorId);
        Task<bool> CreatorExistsAsync(string instagramUserId);
        Task<bool> IsActiveAsync(int creatorId);
        Task<List<CreatorToken>> GetExpiringTokensAsync(int withinHours = 24, CancellationToken ct = default);
    }
}
