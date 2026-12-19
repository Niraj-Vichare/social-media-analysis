using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.GrpcApi;
using Enterprise.CreatorService.Instagram;
using Enterprise.CreatorService.Protos;
using Enterprise.CreatorService.Security;
using Enterprise.CreatorService.Tests.TestSupport;
using Grpc.Core;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Enterprise.CreatorService.Tests.Unit;

/// <summary>
/// Internal gRPC API used by ingestion (regression: X-03, BE-S-15, BE-S-23, BE-S-24): "no such creator" is an answer, not an error;
/// status codes are stable; unexpected errors leak nothing.
/// </summary>
public sealed class CreatorGrpcServiceTests
{
    private const string InstagramId = "17841400000001001";
    private readonly InMemoryCreatorStore _store = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly ServerCallContext _context = new FakeServerCallContext();

    private CreatorGrpcService Service(ICreatorAccountRepository? accounts = null)
    {
        var connections = new InstagramConnectionService(accounts ?? _store, new InstagramTokenProtector(new EphemeralDataProtectionProvider()),
            _clock, NullLogger<InstagramConnectionService>.Instance);
        return new CreatorGrpcService(accounts ?? _store, connections, _clock, NullLogger<CreatorGrpcService>.Instance);
    }

    private async Task<string> CreatorAsync(string email = "a@example.com") =>
        (await _store.CreateAsync(email, "hash", "Creator", _clock.GetUtcNow().UtcDateTime, default))!.Value.ToString();

    private ConnectCreatorRequest ConnectRequest(string email = "a@example.com", TimeSpan? lifetime = null) => new()
    {
        Email = email, InstagramUserId = InstagramId, Username = "demo_creator", AccessToken = "plain-token", AccountType = "creator",
        TokenExpiresAt = _clock.GetUtcNow().Add(lifetime ?? TimeSpan.FromDays(60)).ToUnixTimeSeconds(),
    };

    private static async Task<RpcException> FailsWithAsync(StatusCode code, Func<Task> call)
    {
        var ex = await Assert.ThrowsAsync<RpcException>(call);
        Assert.Equal(code, ex.StatusCode);
        return ex;
    }

    [Fact]
    public async Task Validate_returns_the_creator_that_owns_the_instagram_account()
    {
        var id = await CreatorAsync();
        await Service().ConnectCreator(ConnectRequest(), _context);

        var response = await Service().ValidateCreator(new ValidateCreatorRequest { InstagramUserId = $" {InstagramId} " }, _context);

        Assert.Equal((id, true, true, "demo_creator"), (response.CreatorId, response.IsValid, response.IsActive, response.Username));
    }

    [Fact]
    public async Task Validate_unknown_account_is_a_negative_answer_not_an_rpc_error()
    {
        var response = await Service().ValidateCreator(new ValidateCreatorRequest { InstagramUserId = "999" }, _context);
        Assert.False(response.IsValid);
        Assert.False(response.IsActive);
        Assert.Empty(response.CreatorId);
    }

    [Fact]
    public async Task Validate_inactive_creator_is_not_valid()
    {
        var id = await CreatorAsync();
        await Service().ConnectCreator(ConnectRequest(), _context);
        _store.Accounts[int.Parse(id)].IsActive = false;

        Assert.False((await Service().ValidateCreator(new ValidateCreatorRequest { InstagramUserId = InstagramId }, _context)).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public Task Validate_requires_an_instagram_id(string id) =>
        FailsWithAsync(StatusCode.InvalidArgument, () => Service().ValidateCreator(new ValidateCreatorRequest { InstagramUserId = id }, _context));

    [Fact]
    public async Task Connect_stores_the_token_encrypted()
    {
        var id = await CreatorAsync();

        var response = await Service().ConnectCreator(ConnectRequest(), _context);

        Assert.True(response.Success);
        Assert.Equal(id, response.CreatorId);
        var stored = _store.Accounts[int.Parse(id)].TokenProtected;
        Assert.NotNull(stored);
        Assert.DoesNotContain("plain-token", stored);
    }

    [Fact]
    public Task Connect_never_creates_accounts() =>
        FailsWithAsync(StatusCode.NotFound, () => Service().ConnectCreator(ConnectRequest("nobody@example.com"), _context));

    [Fact]
    public async Task Connect_rejects_an_account_owned_by_another_creator()
    {
        await CreatorAsync();
        await CreatorAsync("b@example.com");
        await Service().ConnectCreator(ConnectRequest(), _context);

        await FailsWithAsync(StatusCode.AlreadyExists, () => Service().ConnectCreator(ConnectRequest("b@example.com"), _context));
    }

    [Fact]
    public async Task Connect_reports_invalid_field_names_but_never_their_values()
    {
        await CreatorAsync();
        var request = ConnectRequest();
        request.AccessToken = "secret with space";
        request.Username = "bad name!";

        var ex = await FailsWithAsync(StatusCode.InvalidArgument, () => Service().ConnectCreator(request, _context));

        Assert.Contains("accessToken", ex.Status.Detail);
        Assert.Contains("username", ex.Status.Detail);
        Assert.DoesNotContain("secret", ex.Status.Detail);
        Assert.DoesNotContain("bad name", ex.Status.Detail);
    }

    [Theory]
    [InlineData("not-an-email", 1)]
    [InlineData("a@example.com", 0)]
    [InlineData("a@example.com", -5)]
    public Task Connect_requires_a_valid_email_and_expiry(string email, long expiresAt) =>
        FailsWithAsync(StatusCode.InvalidArgument, () =>
        {
            var request = ConnectRequest(email);
            request.TokenExpiresAt = expiresAt;
            return Service().ConnectCreator(request, _context);
        });

    [Fact]
    public async Task Disconnect_removes_the_connection_and_unknown_creator_is_not_found()
    {
        var id = await CreatorAsync();
        await Service().ConnectCreator(ConnectRequest(), _context);

        Assert.True((await Service().DisconnectCreator(new DisconnectCreatorRequest { CreatorId = id }, _context)).Success);

        Assert.False((await Service().ValidateCreator(new ValidateCreatorRequest { InstagramUserId = InstagramId }, _context)).IsValid);
        await FailsWithAsync(StatusCode.NotFound, () => Service().DisconnectCreator(new DisconnectCreatorRequest { CreatorId = "4242" }, _context));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("99999999999999999999")]
    public async Task Creator_id_must_be_a_positive_integer(string id)
    {
        await FailsWithAsync(StatusCode.InvalidArgument, () => Service().GetCreator(new GetCreatorRequest { CreatorId = id }, _context));
        await FailsWithAsync(StatusCode.InvalidArgument, () => Service().GetTokenStatus(new GetTokenStatusRequest { CreatorId = id }, _context));
        await FailsWithAsync(StatusCode.InvalidArgument, () => Service().DisconnectCreator(new DisconnectCreatorRequest { CreatorId = id }, _context));
    }

    [Fact]
    public async Task Get_creator_returns_connection_state_without_the_token()
    {
        var id = await CreatorAsync();
        await Service().ConnectCreator(ConnectRequest(), _context);

        var response = await Service().GetCreator(new GetCreatorRequest { CreatorId = id }, _context);

        Assert.Equal((InstagramId, "demo_creator", "a@example.com", "creator", "valid"),
            (response.InstagramUserId, response.Username, response.Email, response.AccountType, response.TokenStatus));
        Assert.Equal(_clock.GetUtcNow().ToUnixTimeSeconds(), response.ConnectedAt);
        Assert.DoesNotContain("plain-token", response.ToString());
    }

    [Fact]
    public async Task Get_creator_without_a_connection_has_empty_fields()
    {
        var id = await CreatorAsync();
        var response = await Service().GetCreator(new GetCreatorRequest { CreatorId = id }, _context);
        Assert.Equal(("", "", 0L, 0L), (response.InstagramUserId, response.TokenStatus, response.ConnectedAt, response.TokenExpiresAt));
        await FailsWithAsync(StatusCode.NotFound, () => Service().GetCreator(new GetCreatorRequest { CreatorId = "4242" }, _context));
    }

    [Theory]
    [InlineData(48, 0, "valid", false)]   // far from expiry
    [InlineData(48, 30, "valid", true)]   // inside the 24 h window
    [InlineData(48, 49, "expired", true)] // stored as valid, but past its expiry
    public async Task Token_status_is_derived_from_the_clock(int lifetimeHours, int elapsedHours, string status, bool needsRefresh)
    {
        var id = await CreatorAsync();
        await Service().ConnectCreator(ConnectRequest(lifetime: TimeSpan.FromHours(lifetimeHours)), _context);
        _clock.Advance(TimeSpan.FromHours(elapsedHours));

        var response = await Service().GetTokenStatus(new GetTokenStatusRequest { CreatorId = id }, _context);

        Assert.Equal((status, needsRefresh), (response.Status, response.NeedsRefresh));
    }

    [Fact]
    public async Task Token_status_without_a_token_is_not_found()
    {
        var id = await CreatorAsync();
        await FailsWithAsync(StatusCode.NotFound, () => Service().GetTokenStatus(new GetTokenStatusRequest { CreatorId = id }, _context));
    }

    [Fact]
    public async Task Unexpected_errors_are_internal_with_a_generic_message()
    {
        var broken = Substitute.For<ICreatorAccountRepository>();
        broken.GetByInstagramUserIdAsync(default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("Host=db;Password=hunter2"));

        var ex = await FailsWithAsync(StatusCode.Internal,
            () => Service(broken).ValidateCreator(new ValidateCreatorRequest { InstagramUserId = InstagramId }, _context));

        Assert.Equal("An unexpected error occurred.", ex.Status.Detail);
    }

    [Fact]
    public async Task Cancellation_maps_to_cancelled()
    {
        var cancelled = Substitute.For<ICreatorAccountRepository>();
        cancelled.GetByInstagramUserIdAsync(default!, default).ThrowsAsyncForAnyArgs(new OperationCanceledException());
        await FailsWithAsync(StatusCode.Cancelled,
            () => Service(cancelled).ValidateCreator(new ValidateCreatorRequest { InstagramUserId = InstagramId }, _context));
    }

    [Fact]
    public async Task Expiry_outside_the_representable_range_is_invalid_argument()
    {
        await CreatorAsync();
        var request = ConnectRequest();
        request.TokenExpiresAt = long.MaxValue; // e.g. a caller sending ticks or microseconds instead of seconds
        await FailsWithAsync(StatusCode.InvalidArgument, () => Service().ConnectCreator(request, _context));
    }
}
