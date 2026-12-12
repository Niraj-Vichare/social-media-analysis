using Enterprise.CreatorService.Data;

namespace Enterprise.CreatorService.Tests.TestSupport;

/// <summary>
/// In-memory stand-in for the Postgres repositories (unit/API tests). A single semaphore models the row lock taken by
/// <see cref="IRefreshTokenStore.BeginAsync"/>; transaction writes are buffered and applied on commit only.
/// SQL semantics themselves are covered by the Testcontainers integration tests.
/// </summary>
public sealed class InMemoryCreatorStore : ICreatorAccountRepository, IRefreshTokenStore
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _rowLock = new(1, 1);
    private int _nextId = 1001;

    public Dictionary<int, AccountRow> Accounts { get; } = new();
    public List<TokenRow> Tokens { get; } = new();

    public sealed class AccountRow
    {
        public int CreatorId; public string Email = ""; public string PasswordHash = ""; public string DisplayName = "";
        public bool IsActive = true; public int FailedLoginCount; public DateTime? LockedUntil; public DateTime CreatedAt;
        public string? InstagramUserId; public string? InstagramUsername; public string? InstagramAccountType; public DateTime? InstagramConnectedAt;
        public string? TokenProtected; public string? TokenStatus; public DateTime? TokenExpiresAt;
    }

    public sealed class TokenRow
    {
        public Guid TokenId; public Guid FamilyId; public int CreatorId; public byte[] Hash = [];
        public DateTime CreatedAt; public DateTime ExpiresAt; public DateTime? LastUsedAt; public DateTime? RotatedAt;
        public Guid? ReplacedBy; public DateTime? RevokedAt; public string? RevokeReason; public string? SuccessorProtected; public string? UserAgent;
    }

    private CreatorAccount? Map(AccountRow? a) => a is null ? null : new CreatorAccount
    {
        CreatorId = a.CreatorId, Email = a.Email, PasswordHash = a.PasswordHash, DisplayName = a.DisplayName, IsActive = a.IsActive,
        FailedLoginCount = a.FailedLoginCount, LockedUntil = a.LockedUntil, CreatedAt = a.CreatedAt,
        InstagramUserId = a.InstagramUserId, InstagramUsername = a.InstagramUsername, InstagramAccountType = a.InstagramAccountType,
        InstagramConnectedAt = a.InstagramConnectedAt, InstagramTokenStatus = a.TokenStatus, InstagramTokenExpiresAt = a.TokenExpiresAt,
    };

    // ───────────── ICreatorAccountRepository ─────────────
    public Task<int?> CreateAsync(string email, string passwordHash, string displayName, DateTime now, CancellationToken ct)
    {
        lock (_gate)
        {
            if (Accounts.Values.Any(a => string.Equals(a.Email, email, StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult<int?>(null);
            var id = _nextId++;
            Accounts[id] = new AccountRow { CreatorId = id, Email = email, PasswordHash = passwordHash, DisplayName = displayName, CreatedAt = now };
            return Task.FromResult<int?>(id);
        }
    }

    public Task<CreatorAccount?> GetByIdAsync(int creatorId, CancellationToken ct)
    {
        lock (_gate) return Task.FromResult(Map(Accounts.GetValueOrDefault(creatorId)));
    }

    public Task<CreatorAccount?> GetByEmailAsync(string email, CancellationToken ct)
    {
        lock (_gate) return Task.FromResult(Map(Accounts.Values.FirstOrDefault(a => string.Equals(a.Email, email, StringComparison.OrdinalIgnoreCase))));
    }

    public Task<CreatorAccount?> GetByInstagramUserIdAsync(string instagramUserId, CancellationToken ct)
    {
        lock (_gate) return Task.FromResult(Map(Accounts.Values.FirstOrDefault(a => a.InstagramUserId == instagramUserId)));
    }

    public Task RecordFailedLoginAsync(int creatorId, int maxFailures, DateTime lockUntil, DateTime now, CancellationToken ct)
    {
        lock (_gate)
        {
            var a = Accounts[creatorId];
            if (a.FailedLoginCount + 1 >= maxFailures) { a.FailedLoginCount = 0; a.LockedUntil = lockUntil; }
            else a.FailedLoginCount++;
        }
        return Task.CompletedTask;
    }

    public Task RecordSuccessfulLoginAsync(int creatorId, string? rehashedPassword, DateTime now, CancellationToken ct)
    {
        lock (_gate)
        {
            var a = Accounts[creatorId];
            a.FailedLoginCount = 0; a.LockedUntil = null;
            if (rehashedPassword is not null) a.PasswordHash = rehashedPassword;
        }
        return Task.CompletedTask;
    }

    public Task<bool> UpdateDisplayNameAsync(int creatorId, string displayName, DateTime now, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!Accounts.TryGetValue(creatorId, out var a)) return Task.FromResult(false);
            a.DisplayName = displayName;
            return Task.FromResult(true);
        }
    }

    public async Task ChangePasswordAsync(int creatorId, string passwordHash, Guid? keepSessionId, DateTime now, CancellationToken ct)
    {
        lock (_gate)
        {
            var a = Accounts[creatorId];
            a.PasswordHash = passwordHash; a.FailedLoginCount = 0; a.LockedUntil = null;
        }
        await RevokeAllAsync(creatorId, keepSessionId, "password_changed", now, ct);
    }

    public Task<ConnectInstagramResult> ConnectInstagramAsync(int creatorId, InstagramConnection c, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!Accounts.TryGetValue(creatorId, out var a)) return Task.FromResult(ConnectInstagramResult.CreatorNotFound);
            if (Accounts.Values.Any(o => o.CreatorId != creatorId && o.InstagramUserId == c.InstagramUserId))
                return Task.FromResult(ConnectInstagramResult.InstagramAccountTaken);
            a.InstagramUserId = c.InstagramUserId; a.InstagramUsername = c.Username; a.InstagramAccountType = c.AccountType;
            a.InstagramConnectedAt = c.Now; a.TokenProtected = c.AccessTokenProtected; a.TokenStatus = "valid"; a.TokenExpiresAt = c.ExpiresAt;
            return Task.FromResult(ConnectInstagramResult.Connected);
        }
    }

    public Task<bool> DisconnectInstagramAsync(int creatorId, DateTime now, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!Accounts.TryGetValue(creatorId, out var a)) return Task.FromResult(false);
            a.InstagramUserId = a.InstagramUsername = a.InstagramAccountType = a.TokenProtected = a.TokenStatus = null;
            a.InstagramConnectedAt = a.TokenExpiresAt = null;
            return Task.FromResult(true);
        }
    }

    // ───────────── IRefreshTokenStore ─────────────
    private static TokenRow ToRow(NewRefreshToken t) => new()
    {
        TokenId = t.TokenId, FamilyId = t.FamilyId, CreatorId = t.CreatorId, Hash = t.TokenHash,
        CreatedAt = t.CreatedAt, ExpiresAt = t.ExpiresAt, UserAgent = t.UserAgent,
    };

    public Task CreateAsync(NewRefreshToken token, CancellationToken ct)
    {
        lock (_gate) Tokens.Add(ToRow(token));
        return Task.CompletedTask;
    }

    public async Task<IRefreshTokenTransaction> BeginAsync(CancellationToken ct)
    {
        await _rowLock.WaitAsync(ct);
        return new Tx(this);
    }

    private void RevokeWhere(Func<TokenRow, bool> predicate, string reason, DateTime now)
    {
        foreach (var t in Tokens.Where(t => t.RevokedAt is null && predicate(t)))
        {
            t.RevokedAt = now; t.RevokeReason = reason; t.SuccessorProtected = null;
        }
    }

    public Task RevokeFamilyByTokenHashAsync(byte[] tokenHash, string reason, DateTime now, CancellationToken ct)
    {
        lock (_gate)
        {
            var family = Tokens.FirstOrDefault(t => t.Hash.SequenceEqual(tokenHash))?.FamilyId;
            if (family is not null) RevokeWhere(t => t.FamilyId == family, reason, now);
        }
        return Task.CompletedTask;
    }

    public Task<bool> RevokeSessionAsync(int creatorId, Guid sessionId, string reason, DateTime now, CancellationToken ct)
    {
        lock (_gate)
        {
            var match = Tokens.Any(t => t.FamilyId == sessionId && t.CreatorId == creatorId && t.RevokedAt is null && t.ExpiresAt > now);
            if (match) RevokeWhere(t => t.FamilyId == sessionId && t.CreatorId == creatorId, reason, now);
            return Task.FromResult(match);
        }
    }

    public Task RevokeAllAsync(int creatorId, Guid? exceptSessionId, string reason, DateTime now, CancellationToken ct)
    {
        lock (_gate) RevokeWhere(t => t.CreatorId == creatorId && t.FamilyId != exceptSessionId, reason, now);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SessionSummary>> ListActiveSessionsAsync(int creatorId, DateTime now, CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyList<SessionSummary> result = Tokens.Where(t => t.CreatorId == creatorId).GroupBy(t => t.FamilyId)
                .Where(g => g.Any(t => t.RevokedAt is null && t.RotatedAt is null && t.ExpiresAt > now))
                .Select(g => new SessionSummary
                {
                    SessionId = g.Key, CreatedAt = g.Min(t => t.CreatedAt), LastUsedAt = g.Max(t => t.LastUsedAt ?? t.CreatedAt),
                    UserAgent = g.OrderByDescending(t => t.CreatedAt).First().UserAgent,
                }).OrderByDescending(s => s.LastUsedAt).ToList();
            return Task.FromResult(result);
        }
    }

    public Task<bool> IsSessionActiveAsync(int creatorId, Guid sessionId, DateTime now, CancellationToken ct)
    {
        lock (_gate)
            return Task.FromResult(Tokens.Any(t => t.FamilyId == sessionId && t.CreatorId == creatorId && t.RevokedAt is null && t.ExpiresAt > now));
    }

    private sealed class Tx(InMemoryCreatorStore store) : IRefreshTokenTransaction
    {
        private readonly List<Action> _pending = new();
        private bool _released;

        public Task<LockedRefreshToken?> LockByHashAsync(byte[] tokenHash, CancellationToken ct)
        {
            lock (store._gate)
            {
                var t = store.Tokens.FirstOrDefault(x => x.Hash.SequenceEqual(tokenHash));
                return Task.FromResult(t is null ? null : new LockedRefreshToken
                {
                    TokenId = t.TokenId, FamilyId = t.FamilyId, CreatorId = t.CreatorId, ExpiresAt = t.ExpiresAt,
                    RotatedAt = t.RotatedAt, ReplacedBy = t.ReplacedBy, RevokedAt = t.RevokedAt,
                    SuccessorTokenProtected = t.SuccessorProtected,
                    AccountActive = store.Accounts.TryGetValue(t.CreatorId, out var a) && a.IsActive,
                });
            }
        }

        public Task InsertSuccessorAsync(NewRefreshToken successor, CancellationToken ct)
        {
            _pending.Add(() => store.Tokens.Add(ToRow(successor)));
            return Task.CompletedTask;
        }

        public Task MarkRotatedAsync(Guid tokenId, Guid successorId, string successorProtected, DateTime now, CancellationToken ct)
        {
            _pending.Add(() =>
            {
                var t = store.Tokens.Single(x => x.TokenId == tokenId);
                t.RotatedAt = now; t.LastUsedAt = now; t.ReplacedBy = successorId; t.SuccessorProtected = successorProtected;
                foreach (var p in store.Tokens.Where(x => x.ReplacedBy == tokenId)) p.SuccessorProtected = null;
            });
            return Task.CompletedTask;
        }

        public Task ConsumeGraceAsync(Guid tokenId, DateTime now, CancellationToken ct)
        {
            _pending.Add(() =>
            {
                var t = store.Tokens.Single(x => x.TokenId == tokenId);
                t.SuccessorProtected = null; t.LastUsedAt = now;
            });
            return Task.CompletedTask;
        }

        public Task RevokeFamilyAsync(Guid familyId, string reason, DateTime now, CancellationToken ct)
        {
            _pending.Add(() => store.RevokeWhere(t => t.FamilyId == familyId, reason, now));
            return Task.CompletedTask;
        }

        public Task CommitAsync(CancellationToken ct)
        {
            lock (store._gate)
                foreach (var a in _pending) a();
            _pending.Clear();
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            if (!_released) { _released = true; store._rowLock.Release(); }
            return ValueTask.CompletedTask;
        }
    }
}
