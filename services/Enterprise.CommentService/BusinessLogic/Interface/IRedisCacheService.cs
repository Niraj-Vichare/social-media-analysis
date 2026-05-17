namespace Enterprise.CommentService.BusinessLogic.Interface
{
    public interface IRedisCacheService
    {
        Task AddToSpamFeedAsync(int creatorId, string commentJson, double spamScore);
        Task<List<string>> GetSpamFeedAsync(int creatorId, int page, int pageSize);
        Task RemoveFromSpamFeedAsync(int creatorId, string commentJson);
        Task SetStatsAsync(int creatorId, string statsJson, TimeSpan? expiry = null);
        Task<string?> GetStatsAsync(int creatorId);
        Task InvalidateStatsAsync(int creatorId);
    }
}
