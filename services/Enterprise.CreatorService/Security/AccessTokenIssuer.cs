using System.Globalization;
using Enterprise.CreatorService.Configuration;
using Enterprise.Shared.Web.Auth;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Enterprise.CreatorService.Security;

/// <summary>An issued access token and its lifetime in seconds.</summary>
public sealed record IssuedAccessToken(string Token, int ExpiresIn);

/// <summary>Issuer/audience used in every token (from <c>Auth:Issuer</c> / <c>Auth:Audience</c>).</summary>
public sealed record TokenSettings(string Issuer, string Audience)
{
    /// <summary>Reads the shared <c>Auth:*</c> keys with the spec defaults.</summary>
    public static TokenSettings From(IConfiguration config) =>
        new(config["Auth:Issuer"] ?? AuthPolicy.DefaultIssuer, config["Auth:Audience"] ?? AuthPolicy.DefaultAudience);
}

/// <summary>
/// Issues RS256 access tokens (TARGET_SPEC §2): <c>iss</c>, <c>aud</c>, <c>sub</c>=creator id, <c>email</c>, <c>name</c>,
/// <c>sid</c>=session (refresh family) id, <c>jti</c>, <c>iat/nbf/exp</c>; lifetime <see cref="AuthPolicy.AccessTokenLifetime"/>.
/// </summary>
public sealed class AccessTokenIssuer(SigningKeyProvider keys, TokenSettings settings, TimeProvider time)
{
    private readonly JsonWebTokenHandler _handler = new();

    /// <summary>Creates a signed JWT for <paramref name="creatorId"/> bound to session <paramref name="sessionId"/>.</summary>
    public IssuedAccessToken Issue(int creatorId, string email, string displayName, Guid sessionId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + AuthPolicy.AccessTokenLifetime,
            SigningCredentials = keys.SigningCredentials,
            Claims = new Dictionary<string, object>
            {
                [SmaClaims.Subject] = creatorId.ToString(CultureInfo.InvariantCulture),
                [SmaClaims.Email] = email,
                [SmaClaims.Name] = displayName,
                [SmaClaims.SessionId] = sessionId.ToString(),
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
            },
        };
        return new IssuedAccessToken(_handler.CreateToken(descriptor), (int)AuthPolicy.AccessTokenLifetime.TotalSeconds);
    }
}
