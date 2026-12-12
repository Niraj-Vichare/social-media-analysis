using System.Net;
using System.Text;
using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Instagram;
using Enterprise.CreatorService.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Enterprise.CreatorService.Tests.Unit;

internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<Uri> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request.RequestUri!);
        return Task.FromResult(respond(request));
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

public sealed class InstagramTokenClientTests
{
    // Real response shapes from the Instagram Graph API refresh endpoint.
    private const string SuccessBody = """{"access_token":"IGQVJ-new-token","token_type":"bearer","expires_in":5183944,"permissions":"instagram_business_basic"}""";
    private const string InvalidTokenBody = """{"error":{"message":"Error validating access token: Session has expired","type":"OAuthException","code":190,"error_subcode":463,"fbtrace_id":"AbCdEf"}}""";
    private const string RateLimitBody = """{"error":{"message":"Application request limit reached","type":"OAuthException","code":4,"fbtrace_id":"AbCdEf"}}""";

    private static async Task<RefreshAttempt> RunAsync(HttpStatusCode status, string body)
    {
        var handler = new StubHandler(_ => StubHandler.Json(status, body));
        var client = new InstagramTokenClient(new HttpClient(handler) { BaseAddress = new Uri("https://graph.instagram.com/") });
        var result = await client.RefreshAsync("old token/+", default);
        var uri = handler.Requests.Single();
        Assert.Equal("/refresh_access_token", uri.AbsolutePath);
        Assert.Contains("grant_type=ig_refresh_token", uri.Query);
        Assert.Contains("access_token=old%20token%2F%2B", uri.Query); // escaped
        return result;
    }

    [Fact]
    public async Task Deserialises_snake_case_success_response()
    {
        var r = await RunAsync(HttpStatusCode.OK, SuccessBody);
        Assert.Equal(RefreshAttemptOutcome.Success, r.Outcome);
        Assert.Equal("IGQVJ-new-token", r.AccessToken);
        Assert.Equal(5183944, r.ExpiresInSeconds);
    }

    [Theory]
    [InlineData("""{"accessToken":"x","expiresIn":100}""")] // camelCase (the old bug) must not be accepted as success
    [InlineData("""{"access_token":"","expires_in":100}""")]
    [InlineData("""{"access_token":"x","expires_in":0}""")]
    [InlineData("not json")]
    public async Task Malformed_success_is_transient_not_destructive(string body) =>
        Assert.Equal(RefreshAttemptOutcome.Transient, (await RunAsync(HttpStatusCode.OK, body)).Outcome);

    [Fact]
    public async Task Oauth_190_is_invalid_token() =>
        Assert.Equal(RefreshAttemptOutcome.InvalidToken, (await RunAsync(HttpStatusCode.BadRequest, InvalidTokenBody)).Outcome);

    [Fact]
    public async Task Http_401_is_invalid_token() =>
        Assert.Equal(RefreshAttemptOutcome.InvalidToken, (await RunAsync(HttpStatusCode.Unauthorized, "{}")).Outcome);

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Server_and_rate_limit_errors_are_transient(HttpStatusCode status) =>
        Assert.Equal(RefreshAttemptOutcome.Transient, (await RunAsync(status, "{}")).Outcome);

    [Fact]
    public async Task Oauth_rate_limit_code_on_400_is_transient() =>
        Assert.Equal(RefreshAttemptOutcome.Transient, (await RunAsync(HttpStatusCode.BadRequest, RateLimitBody)).Outcome);

    [Fact]
    public async Task Network_failure_and_timeout_are_transient()
    {
        var network = new InstagramTokenClient(new HttpClient(new StubHandler(_ => throw new HttpRequestException("boom")))
            { BaseAddress = new Uri("https://graph.instagram.com/") });
        Assert.Equal("network_error", (await network.RefreshAsync("t", default)).Reason);

        var timeout = new InstagramTokenClient(new HttpClient(new StubHandler(_ => throw new TaskCanceledException()))
            { BaseAddress = new Uri("https://graph.instagram.com/") });
        Assert.Equal("timeout", (await timeout.RefreshAsync("t", default)).Reason);
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var client = new InstagramTokenClient(new HttpClient(new StubHandler(_ => StubHandler.Json(HttpStatusCode.OK, SuccessBody)))
            { BaseAddress = new Uri("https://graph.instagram.com/") });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.RefreshAsync("t", cts.Token));
    }
}

public sealed class InstagramTokenRefresherTests
{
    private readonly IInstagramTokenRepository _repo = Substitute.For<IInstagramTokenRepository>();
    private readonly InstagramTokenProtector _protector = new(new EphemeralDataProtectionProvider());
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));

    private InstagramTokenRefresher Create(HttpStatusCode status, string body, out string protectedToken, int failures = 0)
    {
        protectedToken = _protector.Protect("plain-old-token");
        var due = new DueInstagramToken { CreatorId = 1001, AccessTokenProtected = protectedToken, ExpiresAt = _clock.GetUtcNow().UtcDateTime.AddHours(10), RefreshFailures = failures };
        _repo.ClaimDueAsync(default, default, default, default, default).ReturnsForAnyArgs([due]);
        var http = new HttpClient(new StubHandler(_ => StubHandler.Json(status, body))) { BaseAddress = new Uri("https://graph.instagram.com/") };
        return new InstagramTokenRefresher(_repo, new InstagramTokenClient(http), _protector, Options.Create(new TokenRefreshOptions()),
            _clock, NullLogger<InstagramTokenRefresher>.Instance);
    }

    [Fact]
    public async Task Success_stores_new_encrypted_token_with_new_expiry()
    {
        var sut = Create(HttpStatusCode.OK, """{"access_token":"brand-new","token_type":"bearer","expires_in":5184000}""", out var old);
        Assert.Equal(1, await sut.RunOnceAsync(default));

        var call = _repo.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IInstagramTokenRepository.SaveRefreshedAsync));
        var args = call.GetArguments();
        Assert.Equal(old, args[1]);
        Assert.NotEqual("brand-new", args[2]); // ciphertext, not plaintext
        Assert.Equal("brand-new", _protector.Unprotect((string)args[2]!));
        Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddSeconds(5184000), args[3]);
        await _repo.DidNotReceiveWithAnyArgs().MarkRefreshFailedAsync(default, default!, default);
    }

    [Fact]
    public async Task Invalid_token_marks_refresh_failed()
    {
        var sut = Create(HttpStatusCode.BadRequest, """{"error":{"type":"OAuthException","code":190}}""", out var old);
        await sut.RunOnceAsync(default);
        await _repo.Received(1).MarkRefreshFailedAsync(1001, old, Arg.Any<CancellationToken>());
        await _repo.DidNotReceiveWithAnyArgs().RecordTransientFailureAsync(default, default!, default, default);
    }

    [Fact]
    public async Task Transient_failure_backs_off_and_keeps_token()
    {
        var sut = Create(HttpStatusCode.ServiceUnavailable, "{}", out var old, failures: 2);
        await sut.RunOnceAsync(default);
        var call = _repo.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IInstagramTokenRepository.RecordTransientFailureAsync));
        var next = (DateTime)call.GetArguments()[2]!;
        var delay = next - _clock.GetUtcNow().UtcDateTime;
        // 3rd failure: 15 min × 2² = 60 min ± 20 %.
        Assert.InRange(delay, TimeSpan.FromMinutes(48), TimeSpan.FromMinutes(72));
        await _repo.DidNotReceiveWithAnyArgs().MarkRefreshFailedAsync(default, default!, default);
        await _repo.DidNotReceiveWithAnyArgs().SaveRefreshedAsync(default, default!, default!, default, default, default);
    }

    [Fact]
    public void Backoff_is_capped()
    {
        var sut = Create(HttpStatusCode.OK, "{}", out _);
        Assert.True(sut.BackoffDelay(30) <= TimeSpan.FromHours(12 * 1.2));
    }
}
