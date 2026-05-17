// BusinessLogic/RedisService.cs
using Enterprise.CommentService.BusinessLogic.Interface;
using StackExchange.Redis;

namespace Enterprise.CommentService.BusinessLogic
{
    public class RedisCacheService : IRedisCacheService
    {
        private readonly IConnectionMultiplexer _redis;
        private readonly IDatabase _db;

        // Key patterns
        // spam:feed:{creatorId}  → sorted set, score = spam_score
        // stats:cache:{creatorId} → string, JSON, expires 
        private static string SpamFeedKey(int creatorId) => $"spam:feed:{creatorId}";
        private static string StatsCacheKey(int creatorId) => $"stats:cache:{creatorId}";

        // Keep last 500 spam comments per creator in Redis
        // Anything older falls back to Postgres
        private const int MaxSpamFeedSize = 500;

        public RedisCacheService(IConnectionMultiplexer redis)
        {
            _redis = redis;
            _db = redis.GetDatabase();
        }

        // Spam Feed 

        public async Task AddToSpamFeedAsync(
            int creatorId, string commentJson, double spamScore)
        {
            var key = SpamFeedKey(creatorId);

            // ZADD key spamScore commentJson
            // Sorted set — higher spam score = higher rank
            await _db.SortedSetAddAsync(key, commentJson, spamScore);

            // Keep only top 500 — remove lowest scoring beyond limit
            // ZREMRANGEBYRANK key 0 -(MaxSpamFeedSize+1)
            await _db.SortedSetRemoveRangeByRankAsync(
                key, 0, -(MaxSpamFeedSize + 1));
        }

        public async Task<List<string>> GetSpamFeedAsync(
            int creatorId, int page, int pageSize)
        {
            var key = SpamFeedKey(creatorId);
            var offset = (page - 1) * pageSize;

            // ZREVRANGE — highest spam score first
            var results = await _db.SortedSetRangeByRankAsync(
                key,
                start: offset,
                stop: offset + pageSize - 1,
                order: Order.Descending);

            return results
                .Where(r => r.HasValue)
                .Select(r => r.ToString())
                .ToList();
        }

        public async Task RemoveFromSpamFeedAsync(
            int creatorId, string commentJson)
        {
            var key = SpamFeedKey(creatorId);
            await _db.SortedSetRemoveAsync(key, commentJson);
        }

        // Stats Cache

        public async Task SetStatsAsync(
            int creatorId, string statsJson, TimeSpan? expiry = null)
        {
            var key = StatsCacheKey(creatorId);
            var expiration = expiry ?? TimeSpan.FromSeconds(60);

            await _db.StringSetAsync(key, statsJson, expiration);
        }

        public async Task<string?> GetStatsAsync(int creatorId)
        {
            var key = StatsCacheKey(creatorId);
            var cached = await _db.StringGetAsync(key);

            return cached.HasValue ? cached.ToString() : null;
        }

        public async Task InvalidateStatsAsync(int creatorId)
        {
            var key = StatsCacheKey(creatorId);
            await _db.KeyDeleteAsync(key);
        }

        // Health

        public async Task<bool> PingAsync()
        {
            var result = await _db.PingAsync();
            return result.TotalMilliseconds > 0;
        }
    }
}