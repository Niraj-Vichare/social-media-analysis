using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Redis;

namespace Enterprise.SpamFilterDetection.Signals;

/// <summary>
/// Copy-paste detection (audit BE-S-30: the old signal only read a blocklist nothing ever wrote). Every comment's
/// normalized text hash is recorded for <see cref="Window"/>; the score depends on repeats:
/// same user repeating the text: 2 → 0.8, ≥3 → 1.0; different users posting it: ≥3 → 0.5, ≥10 → 0.8 (max of both).
/// Short/generic texts ("nice!", "😍") are skipped: identical praise from different fans is normal.
/// Scope is global, not per creator: <c>CheckCommentRequest</c> carries no creator id (proto unchanged).
/// </summary>
public sealed class DuplicateHashSignal(ISpamSignalStore store) : ISpamSignal
{
    public const string SignalName = "DuplicateHashSignal";
    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    /// <summary>Normalized texts shorter than this are too generic to fingerprint.</summary>
    public const int MinNormalizedLength = 15;

    /// <summary>Normalized texts with fewer words than this are too generic to fingerprint.</summary>
    public const int MinWords = 3;

    public string Name => SignalName;

    public async Task<double> EvaluateAsync(CommentContext context, CancellationToken ct)
    {
        var normalized = TextFingerprint.Normalize(context.Comment);
        if (!TextFingerprint.IsDistinctive(normalized))
            return 0;

        var counts = await store.RecordTextAsync(TextFingerprint.Hash(normalized), context.UserId, context.CommentId, Window);
        return ScoreForCounts(counts);
    }

    /// <summary>Maps duplicate counts to s_i.</summary>
    public static double ScoreForCounts(DuplicateCounts counts)
    {
        var sameUser = counts.SameUserCount switch { >= 3 => 1.0, 2 => 0.8, _ => 0.0 };
        var crossUser = counts.DistinctUsers switch { >= 10 => 0.8, >= 3 => 0.5, _ => 0.0 };
        return Math.Max(sameUser, crossUser);
    }
}

/// <summary>Text normalization and hashing for <see cref="DuplicateHashSignal"/>.</summary>
public static class TextFingerprint
{
    /// <summary>
    /// NFKC, lower-case (invariant), keeps only letters/digits, collapses whitespace — so "Follow ME!!!" and
    /// "follow   me" fingerprint identically.
    /// </summary>
    public static string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var folded = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var sb = new StringBuilder(folded.Length);
        var pendingSpace = false;
        foreach (var c in folded)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (pendingSpace && sb.Length > 0) sb.Append(' ');
                sb.Append(c);
                pendingSpace = false;
            }
            else if (char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) is UnicodeCategory.OtherPunctuation or UnicodeCategory.DashPunctuation)
            {
                pendingSpace = true;
            }
        }
        return sb.ToString();
    }

    /// <summary>True when the normalized text is long and wordy enough to be a meaningful fingerprint.</summary>
    public static bool IsDistinctive(string normalized) =>
        normalized.Length >= DuplicateHashSignal.MinNormalizedLength
        && normalized.Count(c => c == ' ') + 1 >= DuplicateHashSignal.MinWords;

    /// <summary>Lower-case hex SHA-256 of the normalized text (non-cryptographic use; avoids MD5).</summary>
    public static string Hash(string normalized) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
}
