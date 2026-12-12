using System.Net;
using System.Net.Http.Json;
using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Tests.TestSupport;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using static Enterprise.CreatorService.Tests.TestSupport.AuthClient;

namespace Enterprise.CreatorService.Tests.Api;

public sealed class AuthApiTests(CreatorServiceFactory factory) : IClassFixture<CreatorServiceFactory>
{
    private readonly HttpClient _c = factory.NewClient();

    [Fact]
    public async Task Register_login_me_refresh_logout_flow()
    {
        var email = $"flow{Guid.NewGuid():N}@example.com";
        var reg = await RegisterAsync(_c, email);
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);
        Assert.Null(RefreshCookieValue(reg)); // register does not log in
        var regData = await DataAsync(reg);
        Assert.Equal(email, regData.GetProperty("creator").GetProperty("email").GetString());

        var login = await LoginAsync(_c, email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var setCookie = string.Join(";", login.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.Contains("httponly", setCookie);
        Assert.Contains("samesite=strict", setCookie);
        Assert.Contains("path=/api/auth", setCookie);
        var session = await LoginResult.FromAsync(login, email);
        var loginData = await DataAsync(login);
        Assert.Equal(900, loginData.GetProperty("expiresIn").GetInt32());
        Assert.False(loginData.TryGetProperty("refreshToken", out _)); // refresh token only in the cookie

        var me = await SendBearerAsync(_c, HttpMethod.Get, "/api/me", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var meData = await DataAsync(me);
        Assert.Equal(session.CreatorId, meData.GetProperty("creatorId").GetInt32());
        Assert.False(meData.GetProperty("instagram").GetProperty("connected").GetBoolean());

        var refresh = await PostWithCookieAsync(_c, "/api/auth/refresh", session.RefreshCookie);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var rotated = RefreshCookieValue(refresh);
        Assert.NotNull(rotated);
        Assert.NotEqual(session.RefreshCookie, rotated);

        var logout = await PostWithCookieAsync(_c, "/api/auth/logout", rotated);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Null(RefreshCookieValue(logout)); // cleared

        var afterLogout = await PostWithCookieAsync(_c, "/api/auth/refresh", rotated);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
        // Access token bound to the revoked session is rejected immediately by this service.
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendBearerAsync(_c, HttpMethod.Get, "/api/me", session.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Login_failures_share_one_generic_message()
    {
        var s = await RegisterAndLoginAsync(_c);
        var wrongPassword = await LoginAsync(_c, s.Email, "Wrong-password-123");
        var unknownEmail = await LoginAsync(_c, $"nobody{Guid.NewGuid():N}@example.com");
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        Assert.Equal((await BodyAsync(wrongPassword)).GetProperty("message").GetString(),
            (await BodyAsync(unknownEmail)).GetProperty("message").GetString());
    }

    [Fact]
    public async Task Refresh_requires_csrf_header()
    {
        var s = await RegisterAndLoginAsync(_c);
        var r = await PostWithCookieAsync(_c, "/api/auth/refresh", s.RefreshCookie, csrf: false);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.False((await BodyAsync(r)).GetProperty("success").GetBoolean());
        // The token was not consumed.
        Assert.Equal(HttpStatusCode.OK, (await PostWithCookieAsync(_c, "/api/auth/refresh", s.RefreshCookie)).StatusCode);
    }

    [Fact]
    public async Task Logout_and_logout_all_require_csrf_header()
    {
        var s = await RegisterAndLoginAsync(_c);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostWithCookieAsync(_c, "/api/auth/logout", s.RefreshCookie, csrf: false)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostWithCookieAsync(_c, "/api/auth/logout-all", null, csrf: false, bearer: s.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_without_cookie_is_401()
    {
        var r = await PostWithCookieAsync(_c, "/api/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Reused_rotated_token_after_grace_revokes_session()
    {
        var s = await RegisterAndLoginAsync(_c);
        var first = await PostWithCookieAsync(_c, "/api/auth/refresh", s.RefreshCookie);
        var successor = RefreshCookieValue(first);

        factory.Clock.Advance(AuthPolicy.ConcurrentRefreshGrace + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostWithCookieAsync(_c, "/api/auth/refresh", s.RefreshCookie)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostWithCookieAsync(_c, "/api/auth/refresh", successor)).StatusCode);
    }

    [Fact]
    public async Task Concurrent_refresh_within_grace_gets_same_successor()
    {
        var s = await RegisterAndLoginAsync(_c);
        var a = await PostWithCookieAsync(_c, "/api/auth/refresh", s.RefreshCookie);
        var b = await PostWithCookieAsync(_c, "/api/auth/refresh", s.RefreshCookie);
        Assert.Equal(HttpStatusCode.OK, a.StatusCode);
        Assert.Equal(HttpStatusCode.OK, b.StatusCode);
        Assert.Equal(RefreshCookieValue(a), RefreshCookieValue(b));
    }

    [Fact]
    public async Task Logout_all_revokes_every_session()
    {
        var s1 = await RegisterAndLoginAsync(_c);
        var s2 = await LoginResult.FromAsync(await LoginAsync(_c, s1.Email), s1.Email);

        var r = await PostWithCookieAsync(_c, "/api/auth/logout-all", null, bearer: s1.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostWithCookieAsync(_c, "/api/auth/refresh", s1.RefreshCookie)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostWithCookieAsync(_c, "/api/auth/refresh", s2.RefreshCookie)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendBearerAsync(_c, HttpMethod.Get, "/api/me", s2.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_all_requires_bearer()
    {
        var r = await PostWithCookieAsync(_c, "/api/auth/logout-all", null);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Me_requires_authentication_and_uses_envelope()
    {
        var r = await _c.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        var body = await BodyAsync(r);
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Equal(401, body.GetProperty("statusCode").GetInt32());

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendBearerAsync(_c, HttpMethod.Get, "/api/me", "not.a.jwt")).StatusCode);
    }

    [Fact]
    public async Task Cannot_delete_another_creators_session()
    {
        var alice = await RegisterAndLoginAsync(_c);
        var bob = await RegisterAndLoginAsync(_c);
        var bobSessions = await DataAsync(await SendBearerAsync(_c, HttpMethod.Get, "/api/me/sessions", bob.AccessToken));
        var bobSessionId = bobSessions[0].GetProperty("sessionId").GetString();

        var r = await SendBearerAsync(_c, HttpMethod.Delete, $"/api/me/sessions/{bobSessionId}", alice.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostWithCookieAsync(_c, "/api/auth/refresh", bob.RefreshCookie)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await SendBearerAsync(_c, HttpMethod.Delete, "/api/me/sessions/not-a-guid", alice.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Can_list_and_delete_own_other_session()
    {
        var s1 = await RegisterAndLoginAsync(_c);
        var s2 = await LoginResult.FromAsync(await LoginAsync(_c, s1.Email), s1.Email);

        var sessions = await DataAsync(await SendBearerAsync(_c, HttpMethod.Get, "/api/me/sessions", s1.AccessToken));
        Assert.Equal(2, sessions.GetArrayLength());
        var other = sessions.EnumerateArray().Single(x => !x.GetProperty("current").GetBoolean()).GetProperty("sessionId").GetString();

        Assert.Equal(HttpStatusCode.NoContent, (await SendBearerAsync(_c, HttpMethod.Delete, $"/api/me/sessions/{other}", s1.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostWithCookieAsync(_c, "/api/auth/refresh", s2.RefreshCookie)).StatusCode);
    }

    [Fact]
    public async Task Password_change_keeps_current_session_and_revokes_others()
    {
        var s1 = await RegisterAndLoginAsync(_c);
        var s2 = await LoginResult.FromAsync(await LoginAsync(_c, s1.Email), s1.Email);

        var r = await SendBearerAsync(_c, HttpMethod.Post, "/api/me/password", s1.AccessToken,
            new { currentPassword = Password, newPassword = "Another-strong-pass-9" });
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendBearerAsync(_c, HttpMethod.Get, "/api/me", s1.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostWithCookieAsync(_c, "/api/auth/refresh", s2.RefreshCookie)).StatusCode);
    }

    [Fact]
    public async Task Patch_me_validates_and_updates()
    {
        var s = await RegisterAndLoginAsync(_c);
        var bad = await SendBearerAsync(_c, HttpMethod.Patch, "/api/me", s.AccessToken, new { displayName = new string('x', 101) });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.True((await BodyAsync(bad)).GetProperty("errors").TryGetProperty("displayName", out _));

        var ok = await SendBearerAsync(_c, HttpMethod.Patch, "/api/me", s.AccessToken, new { displayName = "  New Name " });
        Assert.Equal("New Name", (await DataAsync(ok)).GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Instagram_connect_never_returns_token_and_disconnects()
    {
        var s = await RegisterAndLoginAsync(_c);
        var body = new { instagramUserId = Random.Shared.NextInt64(1, long.MaxValue).ToString(), username = "travel_vibes",
            accessToken = "IGQVJ-secret-value", expiresAt = DateTimeOffset.UtcNow.AddDays(50) };
        var r = await SendBearerAsync(_c, HttpMethod.Post, "/api/creator/instagram", s.AccessToken, body);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var raw = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain("IGQVJ-secret-value", raw);
        Assert.Equal("valid", (await DataAsync(r)).GetProperty("instagram").GetProperty("tokenStatus").GetString());
        // Stored ciphertext only.
        Assert.DoesNotContain("IGQVJ-secret-value", factory.Store.Accounts[s.CreatorId].TokenProtected);

        var other = await RegisterAndLoginAsync(_c);
        Assert.Equal(HttpStatusCode.Conflict, (await SendBearerAsync(_c, HttpMethod.Post, "/api/creator/instagram", other.AccessToken, body)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await SendBearerAsync(_c, HttpMethod.Delete, "/api/creator/instagram", s.AccessToken)).StatusCode);
        Assert.False((await DataAsync(await SendBearerAsync(_c, HttpMethod.Get, "/api/me", s.AccessToken)))
            .GetProperty("instagram").GetProperty("connected").GetBoolean());
    }

    [Fact]
    public async Task Register_rejects_weak_password_and_duplicate()
    {
        var weak = await RegisterAsync(_c, $"weak{Guid.NewGuid():N}@example.com", "password1234");
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.True((await BodyAsync(weak)).GetProperty("errors").TryGetProperty("password", out _));

        var email = $"dup{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(_c, email)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(_c, email.ToUpperInvariant())).StatusCode);
    }

    [Fact]
    public async Task Malformed_json_is_400_envelope()
    {
        var r = await _c.PostAsync("/api/auth/login", new StringContent("{not json", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.False((await BodyAsync(r)).GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task Jwks_validates_issued_token()
    {
        var s = await RegisterAndLoginAsync(_c);
        var discovery = await BodyAsync(await _c.GetAsync("/.well-known/openid-configuration"));
        Assert.Equal("social-media-analysis", discovery.GetProperty("issuer").GetString());
        Assert.EndsWith("/.well-known/jwks.json", discovery.GetProperty("jwks_uri").GetString());

        var jwksJson = await _c.GetStringAsync("/.well-known/jwks.json");
        Assert.DoesNotContain("\"d\"", jwksJson); // no private members
        var jwks = new JsonWebKeySet(jwksJson);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(s.AccessToken, new TokenValidationParameters
        {
            ValidIssuer = "social-media-analysis", ValidAudience = "sma-api", IssuerSigningKeys = jwks.GetSigningKeys(),
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
        });
        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal(s.CreatorId.ToString(), ((JsonWebToken)result.SecurityToken).Subject);
    }

    [Fact]
    public async Task Health_live_is_anonymous()
    {
        Assert.Equal(HttpStatusCode.OK, (await _c.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task Security_headers_present()
    {
        var r = await _c.GetAsync("/health/live");
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
    }
}

public sealed class RateLimitApiTests(LowRateLimitFactory factory) : IClassFixture<LowRateLimitFactory>
{
    [Fact]
    public async Task Login_is_rate_limited_per_ip()
    {
        var c = factory.NewClient();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
            statuses.Add((await c.PostAsJsonAsync("/api/auth/login", new { email = "x@example.com", password = "Wrong-password-123" })).StatusCode);

        Assert.Equal(3, statuses.Count(s => s == HttpStatusCode.Unauthorized));
        Assert.Equal(2, statuses.Count(s => s == HttpStatusCode.TooManyRequests));

        var limited = await c.PostAsJsonAsync("/api/auth/login", new { email = "x@example.com", password = "Wrong-password-123" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(429, (await AuthClient.BodyAsync(limited)).GetProperty("statusCode").GetInt32());
        // Authenticated non-auth endpoints are not throttled by this policy.
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/health/live")).StatusCode);
    }
}
