using System.Net;
using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Instagram;
using Enterprise.CreatorService.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Enterprise.CreatorService.Tests.Unit;

/// <summary>The hosted refresh loop must survive failed passes and stop cleanly (regression: X-17, BE-S-21).</summary>
public sealed class TokenRefreshBackgroundServiceTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly IInstagramTokenRepository _repository = Substitute.For<IInstagramTokenRepository>();

    private TokenRefreshBackgroundService Create(TokenRefreshOptions options)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => new InstagramTokenRefresher(_repository,
            new InstagramTokenClient(new HttpClient(new StubHandler(_ => StubHandler.Json(HttpStatusCode.OK, "{}"))) { BaseAddress = new Uri("https://graph.instagram.com/") }),
            new InstagramTokenProtector(new EphemeralDataProtectionProvider()), Options.Create(options), _clock, NullLogger<InstagramTokenRefresher>.Instance));
        return new TokenRefreshBackgroundService(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            Options.Create(options), _clock, NullLogger<TokenRefreshBackgroundService>.Instance);
    }

    [Fact]
    public async Task Disabled_job_never_touches_the_database()
    {
        using var job = Create(new TokenRefreshOptions { Enabled = false });
        await job.StartAsync(default);
        await job.ExecuteTask!.WaitAsync(Patience);
        Assert.Empty(_repository.ReceivedCalls());
    }

    [Fact]
    public async Task Failed_pass_is_retried_on_the_next_tick_and_shutdown_is_clean()
    {
        using var passes = new SemaphoreSlim(0);
        _repository.MarkExpiredAsync(default, default).ReturnsForAnyArgs<int>(_ =>
        {
            passes.Release();
            throw new InvalidOperationException("database down (test)");
        });
        var options = new TokenRefreshOptions { Enabled = true };
        using var job = Create(options);

        await job.StartAsync(default);
        Assert.True(await passes.WaitAsync(Patience), "first pass did not run");
        // The timer tick can only be observed once the loop is waiting again, so advance until the second pass runs.
        var second = passes.WaitAsync(Patience);
        while (!second.IsCompleted)
        {
            _clock.Advance(TimeSpan.FromMinutes(options.IntervalMinutes));
            await Task.Delay(10);
        }
        Assert.True(await second, "the loop died after a failed pass");

        await job.StopAsync(default);
        Assert.True(job.ExecuteTask!.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Token_that_cannot_be_decrypted_is_marked_failed_without_calling_instagram()
    {
        _repository.ClaimDueAsync(default, default, default, default, default).ReturnsForAnyArgs(
            [new DueInstagramToken { CreatorId = 1001, AccessTokenProtected = "encrypted-with-lost-keys" }]);
        var handler = new StubHandler(_ => StubHandler.Json(HttpStatusCode.OK, "{}"));
        var refresher = new InstagramTokenRefresher(_repository, new InstagramTokenClient(new HttpClient(handler) { BaseAddress = new Uri("https://graph.instagram.com/") }),
            new InstagramTokenProtector(new EphemeralDataProtectionProvider()), Options.Create(new TokenRefreshOptions()), _clock, NullLogger<InstagramTokenRefresher>.Instance);

        Assert.Equal(1, await refresher.RunOnceAsync(default));

        await _repository.Received(1).MarkRefreshFailedAsync(1001, "encrypted-with-lost-keys", Arg.Any<CancellationToken>());
        Assert.Empty(handler.Requests);
    }
}
