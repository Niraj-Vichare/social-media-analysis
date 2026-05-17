using System.Text.RegularExpressions;
using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.Signals
{
    public sealed class UsernamePatternSignal : ISpamSignal
    {
        // ── Constants ────────────────────────────────────────────
        public string Name => "UsernamePatternSignal";

        private const int MinUsernameLength = 3;
        private const int MaxUsernameLength = 30;

        private static readonly Regex TrailingDigitsPattern = new(@"\d{4,}$", RegexOptions.Compiled);

        private static readonly string[] SpamKeywords =
        {
            "follow", "promo", "free",
            "official", "giveaway", "win"
        };

        // ── Scoring ──────────────────────────────────────────────
        public Task<float> EvaluateScore(CommentContext context)
        {
            var username = context.Username?.ToLower() ?? string.Empty;

            var matchCount = CountSignals(username);

            var score = matchCount switch
            {
                0 => 0.0f,
                1 => 0.3f,
                _ => 1.0f
            };

            return Task.FromResult(score);
        }

        // ── Private helpers ──────────────────────────────────────
        private static int CountSignals(string username)
        {
            var count = 0;

            if (HasTrailingDigits(username)) count++;
            if (ContainsSpamKeyword(username)) count++;
            if (HasSuspiciousLength(username)) count++;

            return count;
        }

        private static bool HasTrailingDigits(string username) =>
            TrailingDigitsPattern.IsMatch(username);

        private static bool ContainsSpamKeyword(string username) =>
            SpamKeywords.Any(keyword => username.Contains(keyword));

        private static bool HasSuspiciousLength(string username) =>
            username.Length < MinUsernameLength ||
            username.Length > MaxUsernameLength;
    }
}