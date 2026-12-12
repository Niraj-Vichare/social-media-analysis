using System.Text.RegularExpressions;
using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.Signals;

/// <summary>
/// Weak evidence from the username. Counts: each distinct spam keyword appearing as a whole token (letter
/// boundaries, so "darwin"/"edwin" do not contain "win" — audit BE-S-34), a run of ≥4 trailing digits, and a length
/// outside Instagram's 3–30. 0 hits → 0, 1 → 0.3, 2 → 0.6, ≥3 → 1.0. Pure function; never touches Redis.
/// </summary>
public sealed class UsernamePatternSignal : ISpamSignal
{
    public const string SignalName = "UsernamePatternSignal";
    public const int MinUsernameLength = 3;
    public const int MaxUsernameLength = 30;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(50);

    // Keyword must not be preceded or followed by a letter: "win_free_iphone" hits win+free; "darwin" does not.
    private static readonly Regex KeywordToken = new(
        @"(?<![a-z])(follow|followers|likes|promo|free|giveaway|win|winner|crypto|airdrop|cash|bonus)(?![a-z])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, MatchTimeout);

    private static readonly Regex TrailingDigits = new(@"\d{4,}$", RegexOptions.CultureInvariant | RegexOptions.Compiled, MatchTimeout);

    public string Name => SignalName;

    public Task<double> EvaluateAsync(CommentContext context, CancellationToken ct) =>
        Task.FromResult(Score(context.Username));

    /// <summary>Scores a username (exposed for tests).</summary>
    public static double Score(string? username)
    {
        var name = username?.Trim() ?? string.Empty;
        var hits = KeywordToken.Matches(name).Select(m => m.Value.ToLowerInvariant()).Distinct().Count();
        if (TrailingDigits.IsMatch(name)) hits++;
        if (name.Length is < MinUsernameLength or > MaxUsernameLength) hits++;

        return hits switch
        {
            0 => 0.0,
            1 => 0.3,
            2 => 0.6,
            _ => 1.0,
        };
    }
}
