using System.Security.Cryptography;
using System.Text;

namespace Enterprise.IngestionService.Webhooks;

/// <summary>
/// Constant-time checks for Meta's webhook authentication. The HMAC is computed over the exact raw request bytes
/// (audit BE-S-01) — never over a re-serialized or re-encoded body.
/// </summary>
public static class MetaWebhookSecurity
{
    /// <summary>Header carrying <c>sha256=&lt;hex HMAC-SHA256(app secret, raw body)&gt;</c>.</summary>
    public const string SignatureHeader = "X-Hub-Signature-256";

    private const string SignaturePrefix = "sha256=";
    private const int Sha256HexLength = 64;

    /// <summary>
    /// Returns true only if <paramref name="signatureHeader"/> is a well-formed <c>sha256=</c> signature that matches
    /// HMAC-SHA256(<paramref name="appSecret"/>, <paramref name="rawBody"/>). Missing/malformed headers return false.
    /// </summary>
    public static bool IsValidSignature(ReadOnlySpan<byte> rawBody, string? signatureHeader, string appSecret)
    {
        if (string.IsNullOrEmpty(appSecret) || string.IsNullOrEmpty(signatureHeader))
            return false;
        if (!signatureHeader.StartsWith(SignaturePrefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var hex = signatureHeader.AsSpan(SignaturePrefix.Length).Trim();
        if (hex.Length != Sha256HexLength)
            return false;
        foreach (var c in hex)
        {
            if (!char.IsAsciiHexDigit(c))
                return false;
        }

        // Safe: length and alphabet were checked above, so this cannot throw.
        var received = Convert.FromHexString(hex);

        Span<byte> expected = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), rawBody, expected);
        return CryptographicOperations.FixedTimeEquals(expected, received);
    }

    /// <summary>Computes the header value Meta would send for <paramref name="rawBody"/> (used by tests and tools).</summary>
    public static string ComputeSignatureHeader(ReadOnlySpan<byte> rawBody, string appSecret) =>
        SignaturePrefix + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), rawBody)).ToLowerInvariant();

    /// <summary>
    /// Constant-time verify-token comparison (audit BE-S-10). Both sides are hashed first so neither the content nor
    /// the length of the configured token leaks through timing. An empty configured token never matches.
    /// </summary>
    public static bool IsValidVerifyToken(string? presented, string configured)
    {
        if (string.IsNullOrEmpty(configured) || presented is null)
            return false;
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(configured));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}
