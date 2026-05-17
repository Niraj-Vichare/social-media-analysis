using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Redis;
using System.Security.Cryptography;
using System.Text;

namespace Enterprise.SpamFilterDetection.Signals
{
    public class DuplicateHashSignal : ISpamSignal
    {
        private ICacheService _cacheService;
        private const string BLOCKED_HASHES_SET = "spam-scorer:hashes:blocked";
        public DuplicateHashSignal(ICacheService cacheService)
        {
            _cacheService = cacheService;
        }
        public string Name => "DuplicateHashSignal";

        public async Task<float> EvaluateScore(CommentContext context)
        {
            var text = context.Comment.ToLower().Trim();
            var bytes = MD5.HashData(Encoding.UTF8.GetBytes(text));
            var hash = Convert.ToHexString(bytes).ToLower();

            var isBlocked = await _cacheService.HasPatternsAsync(BLOCKED_HASHES_SET, hash);

            return isBlocked ? 1.0f : 0.0f;
        }
    }
}
