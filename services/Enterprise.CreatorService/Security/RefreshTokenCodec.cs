using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Enterprise.CreatorService.Security;

/// <summary>
/// Refresh token values: 256 bits from <see cref="RandomNumberGenerator"/>, base64url (43 chars). Only the SHA-256 of
/// the value is stored. High-entropy random values do not need a slow hash or salt.
/// </summary>
public static class RefreshTokenCodec
{
    /// <summary>Random bytes per token.</summary>
    public const int TokenBytes = 32;

    /// <summary>Length of the base64url encoding without padding.</summary>
    public const int EncodedLength = 43;

    /// <summary>Creates a new raw token value.</summary>
    public static string Generate() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(TokenBytes));

    /// <summary>SHA-256 of the token's UTF-8 bytes, as stored in <c>auth.refresh_tokens.token_hash</c>.</summary>
    public static byte[] Hash(string rawToken) => SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));

    /// <summary>Cheap shape check before any database work: exact length and base64url alphabet only.</summary>
    public static bool IsWellFormed(string? rawToken) =>
        rawToken is { Length: EncodedLength } && rawToken.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
