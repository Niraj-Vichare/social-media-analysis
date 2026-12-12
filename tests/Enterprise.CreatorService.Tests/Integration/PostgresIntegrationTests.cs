using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Security;
using Enterprise.CreatorService.Sessions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Enterprise.CreatorService.Tests.Integration;

/// <summary>Postgres 16 container with every db/migrations/*.sql applied in lexical order (as DbUp does).</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    public NpgsqlDataSource DataSource { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        DataSource = NpgsqlDataSource.Create(_container.GetConnectionString());
        var dir = Path.Combine(AppContext.BaseDirectory, "migrations");
        foreach (var file in Directory.GetFiles(dir, "V*.sql").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal))
        {
            await using var cmd = DataSource.CreateCommand(await File.ReadAllTextAsync(file));
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        await DataSource.DisposeAsync();
        await _container.DisposeAsync();
    }
}

[Trait("Category", "Integration")]
public sealed class PostgresIntegrationTests(PostgresFixture db) : IClassFixture<PostgresFixture>
{
    private static readonly DateTime Now = DateTime.UtcNow;
    private CreatorAccountRepository Accounts => new(db.DataSource);
    private RefreshTokenStore Tokens => new(db.DataSource);

    private async Task<int> NewCreatorAsync(string? email = null) =>
        (await Accounts.CreateAsync(email ?? $"c{Guid.NewGuid():N}@example.com", "hash", "Creator", Now, default))!.Value;

    [Fact]
    public async Task Ids_start_at_1001_and_email_is_unique_case_insensitively()
    {
        var email = $"Mixed{Guid.NewGuid():N}@Example.com";
        var id = await NewCreatorAsync(email);
        Assert.True(id >= 1001);
        Assert.Null(await Accounts.CreateAsync(email.ToLowerInvariant(), "hash", "Dup", Now, default));
        Assert.Equal(id, (await Accounts.GetByEmailAsync(email.ToUpperInvariant(), default))!.CreatorId);
    }

    [Fact]
    public async Task Failed_logins_lock_on_fifth_and_reset()
    {
        var id = await NewCreatorAsync();
        for (var i = 0; i < 4; i++)
            await Accounts.RecordFailedLoginAsync(id, 5, Now.AddMinutes(15), Now, default);
        Assert.Equal(4, (await Accounts.GetByIdAsync(id, default))!.FailedLoginCount);

        await Accounts.RecordFailedLoginAsync(id, 5, Now.AddMinutes(15), Now, default);
        var locked = (await Accounts.GetByIdAsync(id, default))!;
        Assert.Equal(0, locked.FailedLoginCount);
        Assert.NotNull(locked.LockedUntil);

        await Accounts.RecordSuccessfulLoginAsync(id, "new-hash", Now, default);
        var reset = (await Accounts.GetByIdAsync(id, default))!;
        Assert.Null(reset.LockedUntil);
        Assert.Equal("new-hash", reset.PasswordHash);
    }

    [Fact]
    public async Task Instagram_connect_is_transactional_and_unique()
    {
        var a = await NewCreatorAsync();
        var b = await NewCreatorAsync();
        var igId = Random.Shared.NextInt64(1, long.MaxValue).ToString();
        var conn = new InstagramConnection(igId, "handle", "business", "ciphertext", Now.AddDays(30), Now);

        Assert.Equal(ConnectInstagramResult.Connected, await Accounts.ConnectInstagramAsync(a, conn, default));
        Assert.Equal(ConnectInstagramResult.InstagramAccountTaken, await Accounts.ConnectInstagramAsync(b, conn, default));
        Assert.Equal(ConnectInstagramResult.CreatorNotFound, await Accounts.ConnectInstagramAsync(int.MaxValue, conn with { InstagramUserId = "1" }, default));

        var byIg = (await Accounts.GetByInstagramUserIdAsync(igId, default))!;
        Assert.Equal(a, byIg.CreatorId);
        Assert.Equal("valid", byIg.InstagramTokenStatus);

        Assert.True(await Accounts.DisconnectInstagramAsync(a, Now, default));
        Assert.Null(await Accounts.GetByInstagramUserIdAsync(igId, default));
        Assert.Null((await Accounts.GetByIdAsync(a, default))!.InstagramTokenStatus);
    }

    [Fact]
    public async Task Refresh_job_claims_with_lease_and_guards_updates()
    {
        var id = await NewCreatorAsync();
        var conn = new InstagramConnection(Random.Shared.NextInt64(1, long.MaxValue).ToString(), "h", null, "old-cipher", Now.AddHours(10), Now);
        await Accounts.ConnectInstagramAsync(id, conn, default);
        var repo = new InstagramTokenRepository(db.DataSource);

        var claimed = await repo.ClaimDueAsync(Now, Now.AddHours(72), Now.AddMinutes(5), 1000, default);
        Assert.Contains(claimed, t => t.CreatorId == id);
        Assert.DoesNotContain(await repo.ClaimDueAsync(Now, Now.AddHours(72), Now.AddMinutes(5), 1000, default), t => t.CreatorId == id);

        await repo.RecordTransientFailureAsync(id, "old-cipher", Now.AddMinutes(30), default);
        Assert.False(await repo.SaveRefreshedAsync(id, "stale-cipher", "x", Now.AddDays(60), Now, default));
        Assert.True(await repo.SaveRefreshedAsync(id, "old-cipher", "new-cipher", Now.AddDays(60), Now, default));
        Assert.Equal("valid", (await Accounts.GetByIdAsync(id, default))!.InstagramTokenStatus);
    }

    [Fact]
    public async Task Concurrent_refresh_race_yields_single_successor_then_reuse_revokes_family()
    {
        var id = await NewCreatorAsync();
        var sessions = new SessionService(Tokens, new EphemeralDataProtectionProvider(), TimeProvider.System, NullLogger<SessionService>.Instance);
        var start = await sessions.StartAsync(id, new ClientInfo("it", "10.0.0.1"), default);

        var results = await Task.WhenAll(Enumerable.Range(0, 2)
            .Select(_ => Task.Run(() => sessions.RefreshAsync(start.RefreshToken, new ClientInfo("it", "10.0.0.1"), default))));
        Assert.All(results, r => Assert.True(r.Succeeded));
        Assert.Equal(results[0].Tokens!.RefreshToken, results[1].Tokens!.RefreshToken);

        await using (var cmd = db.DataSource.CreateCommand("SELECT count(*) FROM auth.refresh_tokens WHERE family_id = $1"))
        {
            cmd.Parameters.AddWithValue(start.SessionId);
            Assert.Equal(2L, (long)(await cmd.ExecuteScalarAsync())!); // original + exactly one successor
        }

        var third = await sessions.RefreshAsync(start.RefreshToken, new ClientInfo("it", null), default);
        Assert.Equal(RefreshStatus.ReuseDetected, third.Status);
        Assert.False(await Tokens.IsSessionActiveAsync(id, start.SessionId, DateTime.UtcNow, default));
    }

    [Fact]
    public async Task Sessions_list_revoke_and_tenant_scoping()
    {
        var alice = await NewCreatorAsync();
        var bob = await NewCreatorAsync();
        var sessions = new SessionService(Tokens, new EphemeralDataProtectionProvider(), TimeProvider.System, NullLogger<SessionService>.Instance);
        var a1 = await sessions.StartAsync(alice, new ClientInfo("ua-1", "::1"), default);
        await sessions.StartAsync(alice, new ClientInfo("ua-2", null), default);

        Assert.Equal(2, (await Tokens.ListActiveSessionsAsync(alice, DateTime.UtcNow, default)).Count);
        Assert.False(await Tokens.RevokeSessionAsync(bob, a1.SessionId, "x", DateTime.UtcNow, default));
        Assert.True(await Tokens.RevokeSessionAsync(alice, a1.SessionId, "x", DateTime.UtcNow, default));
        Assert.Single(await Tokens.ListActiveSessionsAsync(alice, DateTime.UtcNow, default));

        await Accounts.ChangePasswordAsync(alice, "h2", keepSessionId: null, DateTime.UtcNow, default);
        Assert.Empty(await Tokens.ListActiveSessionsAsync(alice, DateTime.UtcNow, default));
    }
}
