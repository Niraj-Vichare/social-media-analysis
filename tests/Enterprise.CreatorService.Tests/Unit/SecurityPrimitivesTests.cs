using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Security;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Enterprise.CreatorService.Tests.Unit;

public sealed class PasswordPolicyTests
{
    private static readonly PasswordPolicy Policy = new();

    [Theory]
    [InlineData("short1!")]                    // < 12
    [InlineData("elevenchars")]                // 11
    public void Rejects_too_short(string password) =>
        Assert.Contains(Policy.Validate(password), e => e.Contains("at least 12"));

    [Fact]
    public void Rejects_too_long() =>
        Assert.Contains(Policy.Validate(new string('a', 64) + new string('b', 65)), e => e.Contains("at most 128"));

    [Theory]
    [InlineData("password1234")]
    [InlineData("PASSWORD1234")]               // case-insensitive
    [InlineData("qwerty123456")]
    public void Rejects_common_passwords(string password) =>
        Assert.Contains("Password is too common.", Policy.Validate(password));

    [Fact]
    public void Rejects_repeated_character() =>
        Assert.Contains(Policy.Validate("zzzzzzzzzzzzzz"), e => e.Contains("repeated"));

    [Fact]
    public void Rejects_email_as_password() =>
        Assert.Contains(Policy.Validate("longlocalpart@example.com", "longlocalpart@example.com"), e => e.Contains("e-mail"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Requires_password(string? password) => Assert.Equal(["Password is required."], Policy.Validate(password));

    [Theory]
    [InlineData("Correct-Horse-42!")]
    [InlineData("a perfectly fine passphrase")]
    public void Accepts_reasonable_passwords(string password) => Assert.Empty(Policy.Validate(password, "me@example.com"));

    [Fact]
    public void Deny_list_is_embedded() => Assert.True(Policy.CommonPasswordCount > 50);
}

public sealed class PasswordHasherTests
{
    private static readonly CreatorPasswordHasher Hasher = new();

    [Fact]
    public void Hash_is_identity_v3_and_verifies()
    {
        var hash = Hasher.Hash("Correct-Horse-42!");
        Assert.Equal(0x01, Convert.FromBase64String(hash)[0]); // v3 format marker
        Assert.Equal(PasswordCheck.Success, Hasher.Verify(hash, "Correct-Horse-42!"));
        Assert.Equal(PasswordCheck.Failed, Hasher.Verify(hash, "Correct-Horse-43!"));
    }

    [Fact]
    public void Same_password_hashes_differently() => Assert.NotEqual(Hasher.Hash("Correct-Horse-42!"), Hasher.Hash("Correct-Horse-42!"));

    [Fact]
    public void Malformed_hash_fails_closed() => Assert.Equal(PasswordCheck.Failed, Hasher.Verify("not-a-hash", "whatever-password"));
}

public sealed class RefreshTokenCodecTests
{
    [Fact]
    public void Generates_256_bit_base64url_tokens()
    {
        var a = RefreshTokenCodec.Generate();
        Assert.Equal(43, a.Length);
        Assert.Equal(32, Base64UrlEncoder.DecodeBytes(a).Length);
        Assert.True(RefreshTokenCodec.IsWellFormed(a));
        Assert.NotEqual(a, RefreshTokenCodec.Generate());
        Assert.Equal(32, RefreshTokenCodec.Hash(a).Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")] // padding char
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'--")] // injection-ish
    public void Rejects_malformed(string? value) => Assert.False(RefreshTokenCodec.IsWellFormed(value));
}

public sealed class SigningKeyProviderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sma-key-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Missing_key_is_fatal_in_production() =>
        Assert.Throws<InvalidOperationException>(() => SigningKeyProvider.LoadOrCreate(Path.Combine(_dir, "k.pem"), "Production"));

    [Fact]
    public void Generates_once_then_reloads_same_key()
    {
        var path = Path.Combine(_dir, "k.pem");
        using var first = SigningKeyProvider.LoadOrCreate(path, "Development");
        using var second = SigningKeyProvider.LoadOrCreate(path, "Production"); // exists now → loads
        Assert.True(first.Generated);
        Assert.False(second.Generated);
        Assert.Equal(first.KeyId, second.KeyId);
        Assert.Equal("RS256", first.PublicJwk.Alg);
        Assert.Equal("AQAB", first.PublicJwk.E);
    }

    [Fact]
    public void Garbage_key_file_is_rejected_without_echoing_it()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "bad.pem");
        File.WriteAllText(path, "secret-garbage");
        var ex = Assert.Throws<InvalidOperationException>(() => SigningKeyProvider.LoadOrCreate(path, "Production"));
        Assert.DoesNotContain("secret-garbage", ex.Message);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }
}

public sealed class AccessTokenIssuerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sma-key-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Issues_rs256_token_with_spec_claims_and_15_minute_lifetime()
    {
        using var keys = SigningKeyProvider.LoadOrCreate(Path.Combine(_dir, "k.pem"), "Testing");
        var now = DateTimeOffset.UtcNow;
        var issuer = new AccessTokenIssuer(keys, new TokenSettings("social-media-analysis", "sma-api"), new FakeTimeProvider(now));
        var sid = Guid.NewGuid();

        var issued = issuer.Issue(1001, "me@example.com", "Me", sid);

        Assert.Equal(900, issued.ExpiresIn);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(issued.Token, new TokenValidationParameters
        {
            ValidIssuer = "social-media-analysis", ValidAudience = "sma-api", IssuerSigningKey = keys.ValidationKey,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256], ClockSkew = TimeSpan.FromSeconds(30),
        });
        Assert.True(result.IsValid, result.Exception?.Message);
        var jwt = (JsonWebToken)result.SecurityToken;
        Assert.Equal("RS256", jwt.Alg);
        Assert.Equal(keys.KeyId, jwt.Kid);
        Assert.Equal("1001", jwt.Subject);
        Assert.Equal("me@example.com", jwt.GetClaim("email").Value);
        Assert.Equal("Me", jwt.GetClaim("name").Value);
        Assert.Equal(sid.ToString(), jwt.GetClaim("sid").Value);
        Assert.False(string.IsNullOrEmpty(jwt.Id));
        Assert.Equal(AuthPolicy.AccessTokenLifetime, jwt.ValidTo - jwt.IssuedAt);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }
}
