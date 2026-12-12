using System.Text.Json.Serialization;
using Enterprise.CreatorService.Security;
using Microsoft.IdentityModel.Tokens;

namespace Enterprise.CreatorService.Endpoints;

/// <summary>OIDC discovery document (only the members JWT validators need).</summary>
public sealed record OpenIdConfiguration(
    [property: JsonPropertyName("issuer")] string Issuer,
    [property: JsonPropertyName("jwks_uri")] string JwksUri,
    [property: JsonPropertyName("id_token_signing_alg_values_supported")] string[] SigningAlgorithms,
    [property: JsonPropertyName("token_endpoint_auth_methods_supported")] string[] TokenEndpointAuthMethods,
    [property: JsonPropertyName("subject_types_supported")] string[] SubjectTypes,
    [property: JsonPropertyName("response_types_supported")] string[] ResponseTypes);

/// <summary>JWK set document.</summary>
public sealed record JsonWebKeySetDocument([property: JsonPropertyName("keys")] IReadOnlyList<PublicJsonWebKey> Keys);

/// <summary>
/// <c>/.well-known/openid-configuration</c> and <c>/.well-known/jwks.json</c> (anonymous, standard formats, not
/// wrapped in the API envelope). <c>jwks_uri</c> is built from <c>Auth:Authority</c>, never from the request Host header.
/// </summary>
public static class WellKnownEndpoints
{
    /// <summary>Default internal authority (TARGET_SPEC §10).</summary>
    public const string DefaultAuthority = "http://creator-service:8080";

    /// <summary>Maps both documents.</summary>
    public static IEndpointRouteBuilder MapWellKnownEndpoints(this IEndpointRouteBuilder app, IConfiguration config)
    {
        var authority = (config["Auth:Authority"] ?? DefaultAuthority).TrimEnd('/');

        app.MapGet("/.well-known/openid-configuration", (TokenSettings settings) => Results.Json(new OpenIdConfiguration(
            settings.Issuer,
            $"{authority}/.well-known/jwks.json",
            [SecurityAlgorithms.RsaSha256],
            ["none"],
            ["public"],
            ["token"]))).AllowAnonymous();

        app.MapGet("/.well-known/jwks.json", (SigningKeyProvider keys) =>
            Results.Json(new JsonWebKeySetDocument([keys.PublicJwk]))).AllowAnonymous();

        return app;
    }
}
