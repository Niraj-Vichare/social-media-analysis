using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.Redis
{
    public interface ICacheService
    {
        Task AddToSortedSetAsync(string key,string member, double score);
        Task RemoveRangeByScoreAsync(string key, double start, double stop);
        Task<long> GetSortedSetCountAsync(string key);
        Task SetExpiryAsync(string key, TimeSpan expiry);

        Task<List<SpamPattern>> GetPatternsAsync(string key);
        Task SetPatternsAsync(string key, List<SpamPattern> patterns, TimeSpan expiry);
        Task<bool> HasPatternsAsync(string key,string value);
    }
}
