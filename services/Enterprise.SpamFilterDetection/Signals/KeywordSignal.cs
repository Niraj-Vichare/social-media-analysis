using System.Text.RegularExpressions;
using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.Signals;

/// <summary>A named regex with its evidence weight.</summary>
public sealed record KeywordPattern(string Name, Regex Regex, double Weight);

/// <summary>
/// Static, code-reviewed pattern catalogue (audit BE-S-33: replaces the in-memory "repository" + Redis/memory caches,
/// which pretended to be database-backed). Changing patterns is a code change with tests, not runtime data.
/// Case-insensitive and case-sensitive patterns are separate (audit X-19/BE-S-28): text is never lower-cased, so the
/// shouting rule only matches real upper case. Every regex has a match timeout.
/// </summary>
public static class KeywordPatternCatalog
{
    /// <summary>Weight of an explicit spam/scam phrase: one phrase alone lands in review, two make spam.</summary>
    public const double StrongWeight = 0.6;

    /// <summary>Weight of a commercial cue that is common in legitimate comments too.</summary>
    public const double MediumWeight = 0.35;

    /// <summary>Weight of a stylistic cue; only corroborates other evidence.</summary>
    public const double WeakWeight = 0.2;

    /// <summary>Per-pattern regex time budget (ReDoS guard).</summary>
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    private const RegexOptions Insensitive = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
    private const RegexOptions Sensitive = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    public static readonly IReadOnlyList<KeywordPattern> Patterns =
    [
        Strong("follow_solicitation", @"\b(follow\s*(4|for)\s*follow|f4f|follow\s+(me|back|us)|follow\s+my\s+(page|account|profile))\b"),
        Strong("dm_solicitation", @"\b(dm\s+(me|us|for|to|now)|check\s+(my\s+|your\s+)?dms?|inbox\s+me)\b"),
        Strong("link_in_bio", @"\b(link\s+in\s+(my\s+)?bio|click\s+(the\s+|my\s+)?(link|bio)|(visit|check)\s+(out\s+)?my\s+(bio|profile|page))\b"),
        Strong("free_offer", @"\bfree\s+(followers|likes|views|gifts?|iphone|money|crypto|giveaway)\b"),
        Strong("prize_bait", @"\bwin\s+(a\s+)?(free\s+)?(iphone|prize|cash|money|gift\s*card)\b"),
        Strong("growth_offer", @"\b(for\s+(growth|promotion|shout\s*outs?)|(grow|boost)\s+your\s+(account|followers|page|reach))\b"),
        Strong("money_scam", @"(\$\d[\d,]*\s*k?\s*(a|per|/)\s*(day|week|hour)\b|\b(earn|make)\s+(\$\d|money\s+fast))"),
        Strong("crypto_scam", @"\b(crypto\s*(giveaway|airdrop|signals?)|(bitcoin|btc|usdt)\s+(giveaway|investment|doubling))\b"),
        Medium("promotion", @"\bpromo(tion|s)?(\s*code)?\b"),
        Medium("url", @"(https?://|\bwww\.|\b[a-z0-9-]+\.(ly|link|xyz|top|click)\b)"),
        Weak("excessive_punctuation", @"[!?]{3,}", Insensitive),
        Weak("repeated_character", @"(.)\1{4,}", Insensitive),
        Weak("shouting", @"\b[A-Z]{8,}\b", Sensitive),
    ];

    private static KeywordPattern Strong(string name, string pattern) => new(name, new Regex(pattern, Insensitive, MatchTimeout), StrongWeight);
    private static KeywordPattern Medium(string name, string pattern) => new(name, new Regex(pattern, Insensitive, MatchTimeout), MediumWeight);
    private static KeywordPattern Weak(string name, string pattern, RegexOptions options) => new(name, new Regex(pattern, options, MatchTimeout), WeakWeight);
}

/// <summary>
/// Text evidence: s = min(1, Σ weights of matched patterns) over <see cref="KeywordPatternCatalog"/>.
/// A pattern that times out is skipped and logged (it cannot fail the whole check).
/// </summary>
public sealed class KeywordSignal(ILogger<KeywordSignal> logger) : ISpamSignal
{
    public const string SignalName = "KeywordSignal";
    public string Name => SignalName;

    public Task<double> EvaluateAsync(CommentContext context, CancellationToken ct) =>
        Task.FromResult(Score(context.Comment, context.CommentId));

    /// <summary>Names of patterns matching <paramref name="text"/> (exposed for tests and calibration).</summary>
    public IReadOnlyList<string> MatchedPatterns(string text, string commentId = "")
    {
        var matched = new List<string>();
        foreach (var pattern in KeywordPatternCatalog.Patterns)
        {
            try
            {
                if (pattern.Regex.IsMatch(text)) matched.Add(pattern.Name);
            }
            catch (RegexMatchTimeoutException)
            {
                logger.LogWarning("Keyword pattern {Pattern} timed out for comment {CommentId}; skipped", pattern.Name, commentId);
            }
        }
        return matched;
    }

    private double Score(string text, string commentId)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var matched = MatchedPatterns(text, commentId);
        var sum = KeywordPatternCatalog.Patterns.Where(p => matched.Contains(p.Name)).Sum(p => p.Weight);
        return Math.Min(1, sum);
    }
}
