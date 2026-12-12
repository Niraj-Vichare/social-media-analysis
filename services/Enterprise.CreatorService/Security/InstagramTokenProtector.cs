using Microsoft.AspNetCore.DataProtection;

namespace Enterprise.CreatorService.Security;

/// <summary>
/// Encrypts Instagram access tokens at rest with ASP.NET Core Data Protection (purpose <see cref="Purpose"/>;
/// TARGET_SPEC §2). Plaintext tokens exist only in memory while connecting or refreshing; they are never logged
/// or returned by any API.
/// </summary>
public sealed class InstagramTokenProtector(IDataProtectionProvider provider)
{
    /// <summary>Data Protection purpose string (changing it makes existing ciphertexts unreadable).</summary>
    public const string Purpose = "creators.instagram-token.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    /// <summary>Encrypts a plaintext token.</summary>
    public string Protect(string plaintext) => _protector.Protect(plaintext);

    /// <summary>Decrypts a stored token. Throws <see cref="System.Security.Cryptography.CryptographicException"/> if keys are missing or data was tampered with.</summary>
    public string Unprotect(string ciphertext) => _protector.Unprotect(ciphertext);
}
