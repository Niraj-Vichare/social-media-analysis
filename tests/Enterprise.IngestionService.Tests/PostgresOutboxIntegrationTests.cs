using Enterprise.IngestionService.Outbox;
using Enterprise.IngestionService.Persistence;
using Enterprise.Shared.Contracts;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Enterprise.IngestionService.Tests;

/// <summary>Postgres 16 with V001 applied (Testcontainers; requires a Docker daemon).</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    public NpgsqlDataSource DataSource { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        DataSource = NpgsqlDataSource.Create(_container.GetConnectionString());
        var v001 = await File.ReadAllTextAsync(RepoPaths.File("db", "migrations", "V001__initial_schema.sql"));
        await using var cmd = DataSource.CreateCommand(v001);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await DataSource.DisposeAsync();
        await _container.DisposeAsync();
    }
}

[Trait("Category", "Integration")]
public sealed class PostgresOutboxIntegrationTests(PostgresFixture db) : IClassFixture<PostgresFixture>
{
    private static RawCommentV1 Comment(string id) => new()
    {
        EventId = Guid.NewGuid(), Source = "webhook", CommentId = id, PostId = "p1", CreatorId = 1001,
        UserId = "u1", Username = "someone", Text = "hello", CreatedAt = DateTimeOffset.UtcNow, IngestedAt = DateTimeOffset.UtcNow,
    };

    private async Task<long> CountAsync(string sql, string id)
    {
        await using var cmd = db.DataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue("id", id);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task DuplicateEnqueue_WritesOneDedupeRowAndOneOutboxRow()
    {
        var store = new PostgresIngestionStore(db.DataSource);
        var id = "dup-" + Guid.NewGuid().ToString("N")[..12];

        Assert.True(await store.TryEnqueueAsync(Comment(id), KafkaTopics.Raw, CancellationToken.None));
        Assert.False(await store.TryEnqueueAsync(Comment(id), KafkaTopics.Raw, CancellationToken.None));

        Assert.Equal(1, await CountAsync("SELECT count(*) FROM ingestion.received_comments WHERE comment_id = @id", id));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM ingestion.outbox WHERE message_key = @id", id));
    }

    [Fact]
    public async Task ConcurrentDuplicateEnqueues_OnlyOneWins()
    {
        var store = new PostgresIngestionStore(db.DataSource);
        var id = "race-" + Guid.NewGuid().ToString("N")[..12];

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => store.TryEnqueueAsync(Comment(id), KafkaTopics.Raw, CancellationToken.None)));

        Assert.Single(results, r => r);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM ingestion.outbox WHERE message_key = @id", id));
    }

    [Fact]
    public async Task OutboxPayload_IsContractValid_AfterJsonbRoundTrip()
    {
        var store = new PostgresIngestionStore(db.DataSource);
        var id = "rt-" + Guid.NewGuid().ToString("N")[..12];
        await store.TryEnqueueAsync(Comment(id), KafkaTopics.Raw, CancellationToken.None);

        await using var cmd = db.DataSource.CreateCommand("SELECT payload::text FROM ingestion.outbox WHERE message_key = @id");
        cmd.Parameters.AddWithValue("id", id);
        var payload = (string)(await cmd.ExecuteScalarAsync())!;

        Assert.Equal(id, ContractJson.Deserialize<RawCommentV1>(payload).CommentId);
    }

    [Fact]
    public async Task ConcurrentClaims_SkipLockedRows_AndFailedRowsWaitForBackoff()
    {
        var store = new PostgresIngestionStore(db.DataSource);
        var repo = new PostgresOutboxRepository(db.DataSource);
        // Drain anything left by other tests so the assertions only see this test's rows.
        await using (var drain = db.DataSource.CreateCommand("UPDATE ingestion.outbox SET published_at = now() WHERE published_at IS NULL"))
            await drain.ExecuteNonQueryAsync();
        for (var i = 0; i < 4; i++)
            await store.TryEnqueueAsync(Comment($"lock-{Guid.NewGuid():N}"[..20]), KafkaTopics.Raw, CancellationToken.None);

        await using (var first = await repo.ClaimBatchAsync(2, CancellationToken.None))
        await using (var second = await repo.ClaimBatchAsync(10, CancellationToken.None))
        {
            Assert.Equal(2, first.Messages.Count);
            Assert.Equal(2, second.Messages.Count);
            Assert.Empty(first.Messages.Select(m => m.OutboxId).Intersect(second.Messages.Select(m => m.OutboxId)));

            foreach (var m in first.Messages) await first.MarkPublishedAsync(m.OutboxId, CancellationToken.None);
            foreach (var m in second.Messages) await second.MarkFailedAsync(m.OutboxId, "KafkaException: x", DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);
            await first.CommitAsync(CancellationToken.None);
            await second.CommitAsync(CancellationToken.None);
        }

        await using var third = await repo.ClaimBatchAsync(10, CancellationToken.None);
        Assert.Empty(third.Messages); // published rows are done; failed rows are not due for 5 minutes
    }

    [Fact]
    public async Task UncommittedBatch_ReleasesRows_OnDispose()
    {
        var store = new PostgresIngestionStore(db.DataSource);
        var repo = new PostgresOutboxRepository(db.DataSource);
        var id = $"rb-{Guid.NewGuid():N}"[..20];
        await store.TryEnqueueAsync(Comment(id), KafkaTopics.Raw, CancellationToken.None);

        await using (var abandoned = await repo.ClaimBatchAsync(1000, CancellationToken.None))
            Assert.Contains(abandoned.Messages, m => m.Key == id);

        await using var again = await repo.ClaimBatchAsync(1000, CancellationToken.None);
        Assert.Contains(again.Messages, m => m.Key == id && m.Attempts == 0);
    }
}
