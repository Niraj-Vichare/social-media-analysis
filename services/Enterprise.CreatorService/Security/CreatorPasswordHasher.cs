using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Enterprise.CreatorService.Security;

/// <summary>Result of a password check.</summary>
public enum PasswordCheck
{
    /// <summary>Wrong password (or malformed hash).</summary>
    Failed,
    /// <summary>Correct password.</summary>
    Success,
    /// <summary>Correct password, but the hash uses weaker parameters and should be replaced.</summary>
    SuccessRehashNeeded,
}

/// <summary>
/// Wraps ASP.NET Core Identity's <see cref="PasswordHasher{TUser}"/> (PBKDF2-HMAC-SHA512, v3 format). Also offers a
/// dummy verification so that "unknown e-mail" costs the same time as "wrong password" (account enumeration by timing).
/// </summary>
public sealed class CreatorPasswordHasher
{
    /// <summary>
    /// PBKDF2 iterations for new hashes (OWASP 2023 guidance for PBKDF2-HMAC-SHA512). Older hashes with fewer
    /// iterations verify and are upgraded on the next successful login.
    /// </summary>
    public const int IterationCount = 210_000;

    private static readonly PasswordSubject Subject = new();
    private readonly PasswordHasher<PasswordSubject> _hasher = new(Options.Create(new PasswordHasherOptions
    {
        CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
        IterationCount = IterationCount,
    }));
    private readonly string _dummyHash;

    /// <summary>Creates the hasher and a dummy hash of a random value.</summary>
    public CreatorPasswordHasher()
    {
        _dummyHash = _hasher.HashPassword(Subject, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    }

    /// <summary>Hashes a password that already passed <see cref="PasswordPolicy"/>.</summary>
    public string Hash(string password) => _hasher.HashPassword(Subject, password);

    /// <summary>Verifies <paramref name="password"/> against <paramref name="hash"/> in constant time (library behaviour).</summary>
    public PasswordCheck Verify(string hash, string password)
    {
        try
        {
            return _hasher.VerifyHashedPassword(Subject, hash, password) switch
            {
                PasswordVerificationResult.Success => PasswordCheck.Success,
                PasswordVerificationResult.SuccessRehashNeeded => PasswordCheck.SuccessRehashNeeded,
                _ => PasswordCheck.Failed,
            };
        }
        catch (FormatException)
        {
            // Corrupt stored hash (not base64): fail closed instead of surfacing a 500.
            return PasswordCheck.Failed;
        }
    }

    /// <summary>Performs a full verification against a dummy hash and discards the result (timing equalisation).</summary>
    public void VerifyDummy(string password) => _hasher.VerifyHashedPassword(Subject, _dummyHash, password);

    /// <summary>The hasher API requires a user object; the default implementation ignores it.</summary>
    private sealed class PasswordSubject;
}
