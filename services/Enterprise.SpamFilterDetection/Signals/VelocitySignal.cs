using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Redis;
using StackExchange.Redis;

namespace Enterprise.SpamFilterDetection.Signals
{
    public class VelocitySignal : ISpamSignal
    {
        private const string VELOCITY_REDIS_KEY = "spam-scorer:velocity:{0}"; 
        public ICacheService _cacheService;
        public VelocitySignal(ICacheService cacheService)
        {
            _cacheService = cacheService;
        }
        public string Name => "VelocitySignal";

        public async Task<float> EvaluateScore(CommentContext context)
        {
            // Placeholder implementation: In a real implementation, this would check the user's comment history and calculate the velocity of comments.
            // For example, it could check how many comments the user has made in the last hour and assign a score based on that.
            var redisKey = string.Format(context.Username, VELOCITY_REDIS_KEY);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // 60s interval window.
            var windowStart = now - 60;

            // STEP 1 — add current comment
            await _cacheService.AddToSortedSetAsync(redisKey, context.CommentId, now);

            // STEP 2 — remove comments older than 60s
            await _cacheService.RemoveRangeByScoreAsync(redisKey, 0, windowStart);

            // STEP 3 — count remaining in window
            var count = await _cacheService.GetSortedSetCountAsync(redisKey);

            // STEP 4 — cleanup inactive users
            await _cacheService.SetExpiryAsync(redisKey, TimeSpan.FromMinutes(5));

            if (count <= 2)
            {
                return 0.1f;
            }else if(count <= 5)
            {
                return 0.3f;
            }
            else if(count <= 10)
            {
                return 0.7f;
            }
            else
            {
                return 1.0f;
            }
        }

    }
}
