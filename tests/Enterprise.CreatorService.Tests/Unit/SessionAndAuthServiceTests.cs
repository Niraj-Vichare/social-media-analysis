using Enterprise.CreatorService.Accounts;
using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Security;
using Enterprise.CreatorService.Sessions;
using Enterprise.CreatorService.Tests.TestSupport;
using Enterprise.Shared.Web.Api;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Enterprise.CreatorService.Tests.Unit;

/// <summary>Shared wiring of the real services over the in-memory store and a fake clock.</summary>
internal sealed class Harness : IDisposable
{
    public static readonly CreatorPasswordHasher Hasher = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sma-unit", Guid.NewGuid().ToString("N"));

    public InMemoryCreatorStore Store { get; } = new();
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    public SessionService Sessions { get; }
    public AuthService Auth { get; }
    public AccountService Accounts { get; }
    public SigningKeyProvider Keys { get; }

    public Harness()
    {
        Keys = SigningKeyProvider.LoadOrCreate(Path.Combine(_dir, "k.pem"), "Testing");
        Sessions = new SessionService(Store, new EphemeralDataProtectionProvider(), Clock, NullLogger<SessionService>.Instance);
        var issuer = new AccessTokenIssuer(Keys, new TokenSettings("social-media-analysis", "sma-api"), Clock);
        Auth = new AuthService(Store, Sessions, Hasher, new PasswordPolicy(), issuer, Clock, NullLogger<AuthService>.Instance);
        Accounts = new AccountService(Store, Store, Hasher, new PasswordPolicy(), Clock, NullLogger<AccountService>.Instance);
    }

    public static readonly ClientInfo Client = new("unit-test", "127.0.0.1");

    public async Task<int> RegisterAsync(string email = "creator@example.com", string password = AuthClient.Password) =>
        (await Auth.RegisterAsync(new RegisterRequest(email, password, "Creator"), default)).CreatorId;

    public void Dispose()
    {
        Keys.Dispose();
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }
}

public sealed class SessionServiceTests : IDisposable
{
    private readonly Harness _h = new();

    [Fact]
    public async Task Refresh_rotates_and_carries_absolute_expiry()
    {
        var id = await _h.RegisterAsync();
        var start = await _h.Sessions.StartAsync(id, Harness.Client, default);
        Assert.Equal(_h.Clock.GetUtcNow().UtcDateTime + AuthPolicy.SessionLifetime, start.ExpiresAt);

        _h.Clock.Advance(TimeSpan.FromMinutes(20));
        var r = await _h.Sessions.RefreshAsync(start.RefreshToken, Harness.Client, default);

        Assert.Equal(RefreshStatus.Rotated, r.Status);
        Assert.NotEqual(start.RefreshToken, r.Tokens!.RefreshToken);
        Assert.Equal(start.SessionId, r.Tokens.SessionId);
        Assert.Equal(start.ExpiresAt, r.Tokens.ExpiresAt); // absolute, not sliding
        Assert.Equal(2, _h.Store.Tokens.Count);
    }

    [Fact]
    public async Task Reuse_of_rotated_token_after_grace_revokes_whole_family()
    {
        var id = await _h.RegisterAsync();
        var start = await _h.Sessions.StartAsync(id, Harness.Client, default);
        var rotated = await _h.Sessions.RefreshAsync(start.RefreshToken, Harness.Client, default);

        _h.Clock.Advance(AuthPolicy.ConcurrentRefreshGrace + TimeSpan.FromSeconds(1));
        var replay = await _h.Sessions.RefreshAsync(start.RefreshToken, Harness.Client, default);

        Assert.Equal(RefreshStatus.ReuseDetected, replay.Status);
        Assert.All(_h.Store.Tokens, t => Assert.Equal("reuse_detected", t.RevokeReason));
        // The legitimate successor is dead too.
        Assert.Equal(RefreshStatus.Invalid, (await _h.Sessions.RefreshAsync(rotated.Tokens!.RefreshToken, Harness.Client, default)).Status);
    }

    [Fact]
    public async Task Replay_within_grace_returns_same_successor_once()
    {
        var id = await _h.RegisterAsync();
        var start = await _h.Sessions.StartAsync(id, Harness.Client, default);
        var first = await _h.Sessions.RefreshAsync(start.RefreshToken, Harness.Client, default);

        _h.Clock.Advance(TimeSpan.FromSeconds(3));
        var second = await _h.Sessions.RefreshAsync(start.RefreshToken, Harness.Client, default);
        Assert.Equal(RefreshStatus.GraceReplay, second.Status);
        Assert.Equal(first.Tokens!.RefreshToken, second.Tokens!.RefreshToken);
        Assert.Equal(2, _h.Store.Tokens.Count); // no extra successor minted

        var third = await _h.Sessions.RefreshAsync(start.RefreshToken, Harness.Client, default);
        Assert.Equal(RefreshStatus.ReuseDetected, third.Status);
    }

    [Fact]
    public async Task Concurrent_refreshes_of_same_token_both_succeed_with_same_successor()
    {
        var id = await _h.RegisterAsync();
        var start = await _h.Sessions.StartAsync(id, Harness.Client, default);

        var results = await Task.WhenAll(
            _h.Sessions.RefreshAsync(start.RefreshToken, Harness.Client, default),
            _h.Sessions.RefreshAsync(start.RefreshToken, Harness.Client, default));

        Assert.All(results, r => Assert.True(r.Succeeded));
        Assert.Equal(results[0].Tokens!.RefreshToken, results[1].Tokens!.RefreshToken);
        Assert.Contains(results, r => r.Status == RefreshStatus.Rotated);
        Assert.Contains(results, r => r.Status == RefreshStatus.GraceReplay);
    }

    [Fact]
    public async Task Expired_session_is_invalid()
    {
        var id = await _h.RegisterAsync();
        var start = await _h.Sessions.StartAsync(id, Harness.Client, default);
        _h.Clock.Advance(AuthPolicy.SessionLifetime + TimeSpan.FromSeconds(1));
        Assert.Equal(RefreshStatus.Invalid, (await _h.Sessions.RefreshAsync(start.RefreshToken, Harness.Client, default)).Status);
    }

    [Fact]
    public async Task Logged_out_and_unknown_and_inactive_are_invalid()
    {
        var id = await _h.RegisterAsync();
        var a = await _h.Sessions.StartAsync(id, Harness.Client, default);
        await _h.Sessions.EndAsync(a.RefreshToken, default);
        Assert.Equal(RefreshStatus.Invalid, (await _h.Sessions.RefreshAsync(a.RefreshToken, Harness.Client, default)).Status);
        Assert.Equal(RefreshStatus.Invalid, (await _h.Sessions.RefreshAsync(RefreshTokenCodec.Generate(), Harness.Client, default)).Status);
        Assert.Equal(RefreshStatus.Invalid, (await _h.Sessions.RefreshAsync("garbage", Harness.Client, default)).Status);

        var b = await _h.Sessions.StartAsync(id, Harness.Client, default);
        _h.Store.Accounts[id].IsActive = false;
        Assert.Equal(RefreshStatus.Invalid, (await _h.Sessions.RefreshAsync(b.RefreshToken, Harness.Client, default)).Status);
    }

    [Fact]
    public async Task Only_hashes_are_stored()
    {
        var id = await _h.RegisterAsync();
        var s = await _h.Sessions.StartAsync(id, Harness.Client, default);
        Assert.Equal(RefreshTokenCodec.Hash(s.RefreshToken), _h.Store.Tokens.Single().Hash);
    }

    public void Dispose() => _h.Dispose();
}

public sealed class AuthServiceTests : IDisposable
{
    private readonly Harness _h = new();

    [Fact]
    public async Task Login_success_issues_tokens_and_session()
    {
        await _h.RegisterAsync("a@example.com");
        var outcome = await _h.Auth.LoginAsync(new LoginRequest("A@Example.com ", AuthClient.Password), Harness.Client, default);
        Assert.NotNull(outcome);
        Assert.Equal(900, outcome.Access.ExpiresIn);
        Assert.Single(_h.Store.Tokens);
    }

    [Fact]
    public async Task Lockout_after_five_failures_for_fifteen_minutes()
    {
        var id = await _h.RegisterAsync();
        for (var i = 0; i < AuthPolicy.MaxFailedLogins; i++)
            Assert.Null(await _h.Auth.LoginAsync(new LoginRequest("creator@example.com", "Wrong-password-123"), Harness.Client, default));

        Assert.NotNull(_h.Store.Accounts[id].LockedUntil);
        // Correct password is refused while locked.
        Assert.Null(await _h.Auth.LoginAsync(new LoginRequest("creator@example.com", AuthClient.Password), Harness.Client, default));

        _h.Clock.Advance(AuthPolicy.LockoutDuration + TimeSpan.FromSeconds(1));
        Assert.NotNull(await _h.Auth.LoginAsync(new LoginRequest("creator@example.com", AuthClient.Password), Harness.Client, default));
        Assert.Equal(0, _h.Store.Accounts[id].FailedLoginCount);
        Assert.Null(_h.Store.Accounts[id].LockedUntil);
    }

    [Fact]
    public async Task Success_resets_failure_counter()
    {
        var id = await _h.RegisterAsync();
        await _h.Auth.LoginAsync(new LoginRequest("creator@example.com", "Wrong-password-123"), Harness.Client, default);
        Assert.Equal(1, _h.Store.Accounts[id].FailedLoginCount);
        await _h.Auth.LoginAsync(new LoginRequest("creator@example.com", AuthClient.Password), Harness.Client, default);
        Assert.Equal(0, _h.Store.Accounts[id].FailedLoginCount);
    }

    [Theory]
    [InlineData("nobody@example.com", AuthClient.Password)]
    [InlineData("", AuthClient.Password)]
    [InlineData("creator@example.com", "")]
    public async Task Failures_return_null_without_detail(string email, string password)
    {
        await _h.RegisterAsync();
        Assert.Null(await _h.Auth.LoginAsync(new LoginRequest(email, password), Harness.Client, default));
    }

    [Fact]
    public async Task Inactive_account_cannot_login()
    {
        var id = await _h.RegisterAsync();
        _h.Store.Accounts[id].IsActive = false;
        Assert.Null(await _h.Auth.LoginAsync(new LoginRequest("creator@example.com", AuthClient.Password), Harness.Client, default));
    }

    [Fact]
    public async Task Register_validates_and_rejects_duplicates_case_insensitively()
    {
        await _h.RegisterAsync("dup@example.com");
        await Assert.ThrowsAsync<ResourceConflictException>(() => _h.RegisterAsync("DUP@example.com"));
        var ex = await Assert.ThrowsAsync<RequestValidationException>(() =>
            _h.Auth.RegisterAsync(new RegisterRequest("not-an-email", "password1234", ""), default));
        Assert.Contains("email", ex.Errors.Keys);
        Assert.Contains("password", ex.Errors.Keys);
        Assert.Contains("displayName", ex.Errors.Keys);
    }

    [Fact]
    public async Task Password_change_revokes_other_sessions_only()
    {
        var id = await _h.RegisterAsync();
        var current = await _h.Sessions.StartAsync(id, Harness.Client, default);
        var other = await _h.Sessions.StartAsync(id, Harness.Client, default);

        await _h.Accounts.ChangePasswordAsync(id, current.SessionId, new ChangePasswordRequest(AuthClient.Password, "A-brand-new-passphrase"), default);

        Assert.Equal(RefreshStatus.Invalid, (await _h.Sessions.RefreshAsync(other.RefreshToken, Harness.Client, default)).Status);
        Assert.Equal(RefreshStatus.Rotated, (await _h.Sessions.RefreshAsync(current.RefreshToken, Harness.Client, default)).Status);
        Assert.NotNull(await _h.Auth.LoginAsync(new LoginRequest("creator@example.com", "A-brand-new-passphrase"), Harness.Client, default));
    }

    [Fact]
    public async Task Password_change_with_wrong_current_counts_towards_lockout()
    {
        var id = await _h.RegisterAsync();
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            _h.Accounts.ChangePasswordAsync(id, null, new ChangePasswordRequest("Wrong-password-123", "A-brand-new-passphrase"), default));
        Assert.Equal(1, _h.Store.Accounts[id].FailedLoginCount);
    }

    public void Dispose() => _h.Dispose();
}

public sealed class CsrfHeaderFilterTests
{
    private static async Task<bool> PassesAsync(params string[] values)
    {
        var http = new DefaultHttpContext();
        foreach (var v in values) http.Request.Headers.Append(CsrfHeaderFilter.HeaderName, v);
        var ctx = Substitute.For<EndpointFilterInvocationContext>();
        ctx.HttpContext.Returns(http);
        var called = false;
        await new CsrfHeaderFilter().InvokeAsync(ctx, _ => { called = true; return ValueTask.FromResult<object?>(null); });
        return called;
    }

    [Fact] public async Task Allows_exact_header() => Assert.True(await PassesAsync("sma-web"));
    [Fact] public async Task Blocks_missing_header() => Assert.False(await PassesAsync());
    [Fact] public async Task Blocks_wrong_value() => Assert.False(await PassesAsync("XMLHttpRequest"));
    [Fact] public async Task Blocks_wrong_case() => Assert.False(await PassesAsync("SMA-WEB"));
    [Fact] public async Task Blocks_duplicate_header() => Assert.False(await PassesAsync("sma-web", "sma-web"));
}

public sealed class RefreshCookieTests
{
    private static string SetCookieFor(string environment, bool https)
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns(environment);
        var http = new DefaultHttpContext();
        http.Request.IsHttps = https;
        new RefreshCookie(env).Write(http, "value", DateTime.UtcNow.AddDays(14));
        return http.Response.Headers.SetCookie.ToString().ToLowerInvariant();
    }

    [Fact]
    public void Production_cookie_is_secure_httponly_strict_scoped()
    {
        var c = SetCookieFor("Production", https: false);
        Assert.Contains("sma_refresh=value", c);
        Assert.Contains("secure", c);
        Assert.Contains("httponly", c);
        Assert.Contains("samesite=strict", c);
        Assert.Contains("path=/api/auth", c);
    }

    [Fact]
    public void Demo_over_plain_http_omits_secure() => Assert.DoesNotContain("secure", SetCookieFor("Demo", https: false));

    [Fact]
    public void Demo_over_https_is_secure() => Assert.Contains("secure", SetCookieFor("Demo", https: true));
}
