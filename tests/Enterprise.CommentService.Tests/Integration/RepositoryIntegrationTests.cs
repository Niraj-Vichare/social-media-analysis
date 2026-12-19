using Enterprise.CommentService.Api;
using Enterprise.CommentService.Domain;
using Enterprise.CommentService.Persistence;
using Enterprise.CommentService.Tests.TestSupport;
using Enterprise.Shared.Contracts;
using Enterprise.Shared.Web.Api;
using Npgsql;
using Xunit;

namespace Enterprise.CommentService.Tests.Integration;

/// <summary>
/// Repository SQL against real PostgreSQL with the V001+ migrations: idempotent upserts, verdict preservation on redelivery,
/// one-transaction persistence, tenant scoping, bigint counts and the moderation transaction.
/// Each test uses its own creator id so tests are independent within the shared database.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RepositoryIntegrationTests(PostgresFixture db)
{
    private static int _nextCreator = 50_000;
    private readonly int _creator = Interlocked.Increment(ref _nextCreator);

    private EnrichedCommentWriter Writer => new(db.DataSource);
    private CommentReadRepository Reads => new(db.DataSource);
    private ModerationRepository Moderation => new(db.DataSource);

    private string Id(string suffix) => $"{_creator}_{suffix}";

    private static EnrichedCommentBatch Batch(EnrichedCommentV1 m) => EnrichedCommentMapper.Map(m, ModerationRouter.Route(m, 0.40));

    [Fact]
    public async Task Persists_all_rows_with_text_ids()
    {
        var m = TestMessages.For(_creator, Id("17841400455970147"), spamScore: 0.5);

        var outcome = await Writer.PersistAsync(Batch(m), CancellationToken.None);

        Assert.Equal(PersistOutcome.Inserted, outcome);
        Assert.Equal(m.CommentId, await db.ScalarAsync<string>("SELECT comment_id FROM comments.raw_comments WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal("pending", await db.ScalarAsync<string>("SELECT moderation_status FROM comments.enriched_comments WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal("positive", await db.ScalarAsync<string>("SELECT label FROM comments.content_classifications WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal(QueueReasons.SpamScoreUncertain, await db.ScalarAsync<string>("SELECT reason FROM moderation.queue WHERE comment_id = @id", ("id", m.CommentId)));
    }

    [Fact]
    public async Task Redelivery_is_a_no_op_and_preserves_the_human_verdict()
    {
        var m = TestMessages.For(_creator, Id("redeliver"), spamScore: 0.5);
        await Writer.PersistAsync(Batch(m), CancellationToken.None);
        var queueId = await db.ScalarAsync<long>("SELECT queue_id FROM moderation.queue WHERE comment_id = @id", ("id", m.CommentId));
        await Moderation.ApplyDecisionAsync(_creator, queueId, ModerationStatuses.Rejected, "spammy", CancellationToken.None);

        var same = await Writer.PersistAsync(Batch(m), CancellationToken.None);
        var newer = await Writer.PersistAsync(Batch(m with { EnrichedAt = m.EnrichedAt.AddMinutes(5), SpamScore = 0.9, IsSpam = true }), CancellationToken.None);
        var older = await Writer.PersistAsync(Batch(m with { EnrichedAt = m.EnrichedAt.AddMinutes(-5), SpamScore = 0.0 }), CancellationToken.None);

        Assert.Equal(PersistOutcome.Stale, same);
        Assert.Equal(PersistOutcome.Updated, newer);
        Assert.Equal(PersistOutcome.Stale, older);
        Assert.Equal("rejected", await db.ScalarAsync<string>("SELECT moderation_status FROM comments.enriched_comments WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal(_creator, await db.ScalarAsync<int>("SELECT moderated_by FROM comments.enriched_comments WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal(0.9m, await db.ScalarAsync<decimal>("SELECT spam_score FROM comments.enriched_comments WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM moderation.queue WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal("rejected", await db.ScalarAsync<string>("SELECT status FROM moderation.queue WHERE comment_id = @id", ("id", m.CommentId)));
    }

    [Fact]
    public async Task Degraded_spam_check_creates_one_queue_entry_even_when_redelivered()
    {
        var m = TestMessages.For(_creator, Id("degraded"), degraded: ["spam"]);

        await Writer.PersistAsync(Batch(m), CancellationToken.None);
        await Writer.PersistAsync(Batch(m with { EnrichedAt = m.EnrichedAt.AddSeconds(1) }), CancellationToken.None);

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM moderation.queue WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal(QueueReasons.SpamCheckUnavailable, await db.ScalarAsync<string>("SELECT reason FROM moderation.queue WHERE comment_id = @id", ("id", m.CommentId)));
    }

    [Fact]
    public async Task Comment_id_owned_by_another_creator_is_rejected_permanently()
    {
        var m = TestMessages.For(_creator, Id("owned"));
        await Writer.PersistAsync(Batch(m), CancellationToken.None);

        var hijack = m with { CreatorId = _creator + 100_000, EnrichedAt = m.EnrichedAt.AddHours(1), Text = "changed" };
        await Assert.ThrowsAsync<PermanentPersistenceException>(() => Writer.PersistAsync(Batch(hijack), CancellationToken.None));

        Assert.Equal(_creator, await db.ScalarAsync<int>("SELECT creator_id FROM comments.enriched_comments WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal(m.Text, await db.ScalarAsync<string>("SELECT text FROM comments.raw_comments WHERE comment_id = @id", ("id", m.CommentId)));
    }

    [Fact]
    public async Task Failure_inside_the_transaction_rolls_back_every_write()
    {
        var m = TestMessages.For(_creator, Id("atomic"), spamScore: 0.5);
        var batch = Batch(m);
        // Queue row pointing at a non-existent comment → FK violation (23503) after raw/enriched/classification were written.
        var broken = batch with { Queue = batch.Queue! with { CommentId = Id("missing") } };

        var ex = await Assert.ThrowsAsync<PostgresException>(() => Writer.PersistAsync(broken, CancellationToken.None));

        Assert.Equal("23503", ex.SqlState);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM comments.raw_comments WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM comments.enriched_comments WHERE comment_id = @id", ("id", m.CommentId)));
    }

    [Fact]
    public async Task Comment_list_is_tenant_scoped_paged_and_counts_are_long()
    {
        for (var i = 0; i < 25; i++)
            await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id($"list{i:D2}"), createdAt: new DateTimeOffset(2026, 12, 1, 0, i, 0, TimeSpan.Zero))), CancellationToken.None);
        var other = _creator + 200_000;
        await Writer.PersistAsync(Batch(TestMessages.For(other, $"{other}_x")), CancellationToken.None);

        var page2 = await Reads.GetCommentsAsync(_creator, RequestValidation.ValidateCommentList(new CommentListQuery { Page = 2, PageSize = 10 }), CancellationToken.None);
        var beyond = await Reads.GetCommentsAsync(_creator, RequestValidation.ValidateCommentList(new CommentListQuery { Page = 9, PageSize = 10 }), CancellationToken.None);

        Assert.Equal(25L, page2.TotalCount);
        Assert.Equal(3, page2.TotalPages);
        Assert.Equal(10, page2.Items.Count);
        Assert.Equal(Id("list14"), page2.Items[0].CommentId); // newest first
        Assert.All(page2.Items, c => Assert.StartsWith($"{_creator}_", c.CommentId, StringComparison.Ordinal));
        Assert.Empty(beyond.Items);
        Assert.Equal(25L, beyond.TotalCount); // out-of-range page still reports the real total (BE-C-10)
        Assert.Null(await Reads.GetCommentAsync(_creator, $"{other}_x", CancellationToken.None));
    }

    [Fact]
    public async Task Filters_search_escaping_and_sort_work()
    {
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("pct"), text: "100% legit", spamScore: 0.2)), CancellationToken.None);
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("plain"), text: "1000 legit", spamScore: 0.3, language: "fr", label: "question")), CancellationToken.None);
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("spam"), text: "buy now", isSpam: true, spamScore: 0.95)), CancellationToken.None);

        async Task<List<string>> Ids(CommentListQuery q) =>
            (await Reads.GetCommentsAsync(_creator, RequestValidation.ValidateCommentList(q), CancellationToken.None)).Items.Select(i => i.CommentId).ToList();

        Assert.Equal([Id("pct")], await Ids(new CommentListQuery { Search = "0%" }));
        Assert.Equal([Id("spam")], await Ids(new CommentListQuery { IsSpam = true }));
        Assert.Equal([Id("plain")], await Ids(new CommentListQuery { Language = "fr" }));
        Assert.Equal([Id("plain")], await Ids(new CommentListQuery { Label = "question" }));
        Assert.Equal([Id("pct"), Id("plain"), Id("spam")], await Ids(new CommentListQuery { Sort = "spamScore", Order = "asc" }));

        var detail = await Reads.GetCommentAsync(_creator, Id("spam"), CancellationToken.None);
        Assert.NotNull(detail);
        Assert.Equal(0.2, detail.SignalScores["VelocitySignal"]);
    }

    [Fact]
    public async Task Spam_feed_comes_from_postgres_and_hides_approved_items()
    {
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("s1"), isSpam: true, spamScore: 0.9)), CancellationToken.None);
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("s2"), isSpam: true, spamScore: 0.8)), CancellationToken.None);
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("ham"))), CancellationToken.None);
        await using (var cmd = db.DataSource.CreateCommand("UPDATE comments.enriched_comments SET moderation_status = 'approved' WHERE comment_id = @id"))
        {
            cmd.Parameters.AddWithValue("id", Id("s2"));
            await cmd.ExecuteNonQueryAsync();
        }

        var feed = await Reads.GetSpamFeedAsync(_creator, new Paging(1, 20), CancellationToken.None);

        Assert.Equal(1L, feed.TotalCount);
        Assert.Equal(Id("s1"), feed.Items.Single().CommentId);
        Assert.Equal(0.9, feed.Items.Single().SpamScore);
    }

    [Fact]
    public async Task Analytics_overview_and_timeseries()
    {
        var day1 = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("a1"), createdAt: day1)), CancellationToken.None);
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("a2"), isSpam: true, spamScore: 0.9, createdAt: day1.AddHours(1))), CancellationToken.None);
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("a3"), degraded: ["spam"], createdAt: day1.AddDays(2), language: "fr")), CancellationToken.None);
        var window = new TimeWindow(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 11, 4, 0, 0, 0, DateTimeKind.Utc));

        var overview = await Reads.GetOverviewAsync(_creator, window, CancellationToken.None);
        var series = await Reads.GetTimeseriesAsync(_creator, window, "UTC", CancellationToken.None);

        Assert.Equal(3L, overview.TotalComments);
        Assert.Equal(1L, overview.SpamComments);
        Assert.Equal(0.3333, overview.SpamRate);
        Assert.Equal(1L, overview.PendingModeration);
        Assert.Equal(1L, overview.DegradedCount);
        Assert.Contains(overview.Languages, l => l is { Code: "en", Count: 2 });
        Assert.Equal(3, series.Count);
        Assert.Equal(new TimeseriesPointDto(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), 2, 1), series[0]);
        Assert.Equal(0L, series[1].Total);
        Assert.Equal(1L, series[2].Total);
    }

    /// <summary>Regression TD-MOD-01: without a queue row the note used to be dropped silently.</summary>
    [Fact]
    public async Task Note_on_a_comment_without_a_queue_row_is_kept()
    {
        var m = TestMessages.For(_creator, Id("note"), isSpam: true, spamScore: 0.95);
        await Writer.PersistAsync(Batch(m), CancellationToken.None);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM moderation.queue WHERE comment_id = @id", ("id", m.CommentId)));
        async Task<string?> NoteAsync() => (await Reads.GetCommentAsync(_creator, m.CommentId, CancellationToken.None))!.ModerationNote;

        Assert.Null(await NoteAsync());
        await Moderation.DecideCommentAsync(_creator, m.CommentId, ModerationStatuses.Approved, "regular customer", CancellationToken.None);
        Assert.Equal("regular customer", await NoteAsync());

        await Moderation.DecideCommentAsync(_creator, m.CommentId, ModerationStatuses.Rejected, null, CancellationToken.None);
        Assert.Equal("regular customer", await NoteAsync()); // an omitted note keeps the existing one
        await Moderation.DecideCommentAsync(_creator, m.CommentId, ModerationStatuses.Rejected, "changed my mind", CancellationToken.None);
        Assert.Equal("changed my mind", await NoteAsync());
    }

    /// <summary>1-7 December chosen in India: seven days, none of them 30 November, and a 01:00 comment counts on its own day.</summary>
    [Theory]
    [InlineData("Asia/Kolkata")]
    [InlineData("Asia/Calcutta")] // the name Chrome reports in India
    public async Task Timeseries_days_follow_the_requested_time_zone(string timeZone)
    {
        var india = TimeSpan.FromHours(5.5);
        var first = new DateTimeOffset(2026, 12, 1, 0, 0, 0, india);
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("tz1"), createdAt: first.AddHours(1))), CancellationToken.None);
        await Writer.PersistAsync(Batch(TestMessages.For(_creator, Id("tz7"), createdAt: first.AddDays(7).AddMinutes(-1))), CancellationToken.None);

        var series = await Reads.GetTimeseriesAsync(_creator, new TimeWindow(first.UtcDateTime, first.AddDays(7).UtcDateTime), timeZone, CancellationToken.None);

        Assert.Equal(Enumerable.Range(0, 7).Select(d => first.AddDays(d)), series.Select(p => p.Bucket));
        Assert.Equal([1L, 0, 0, 0, 0, 0, 1], series.Select(p => p.Total));
    }

    /// <summary>The clocks change on 8 March 2026 in New York: a 23-hour day is still exactly one bucket.</summary>
    [Fact]
    public async Task Timeseries_handles_daylight_saving_changes()
    {
        var window = new TimeWindow(new DateTime(2026, 3, 7, 5, 0, 0, DateTimeKind.Utc), new DateTime(2026, 3, 10, 4, 0, 0, DateTimeKind.Utc));
        var series = await Reads.GetTimeseriesAsync(_creator, window, "America/New_York", CancellationToken.None);
        Assert.Equal([5, 5, 4], series.Select(p => p.Bucket.Hour));
    }

    [Fact]
    public async Task Unknown_time_zone_is_a_validation_error()
    {
        var window = new TimeWindow(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc));
        var ex = await Assert.ThrowsAsync<RequestValidationException>(() => Reads.GetTimeseriesAsync(_creator, window, "Mars/Olympus", CancellationToken.None));
        Assert.Contains("timeZone", ex.Errors.Keys);
    }

    [Fact]
    public async Task Moderation_decision_updates_queue_and_comment_atomically_and_is_idempotent()
    {
        var m = TestMessages.For(_creator, Id("mod"), spamScore: 0.5);
        await Writer.PersistAsync(Batch(m), CancellationToken.None);
        var queue = await Moderation.GetQueueAsync(_creator, new Paging(1, 20), ModerationStatuses.Pending, CancellationToken.None);
        var queueId = queue.Items.Single().QueueId;

        var first = await Moderation.ApplyDecisionAsync(_creator, queueId, ModerationStatuses.Approved, "legit", CancellationToken.None);
        var repeat = await Moderation.ApplyDecisionAsync(_creator, queueId, ModerationStatuses.Approved, null, CancellationToken.None);
        var foreign = await Moderation.ApplyDecisionAsync(_creator + 300_000, queueId, ModerationStatuses.Rejected, null, CancellationToken.None);

        Assert.NotNull(first);
        Assert.NotNull(repeat);
        Assert.Null(foreign);
        Assert.Equal("approved", repeat.Status);
        Assert.Equal("legit", repeat.Note);
        Assert.Equal(_creator, repeat.ReviewedBy);
        Assert.Equal(first.ReviewedAt, repeat.ReviewedAt);
        Assert.Equal("approved", await db.ScalarAsync<string>("SELECT moderation_status FROM comments.enriched_comments WHERE comment_id = @id", ("id", m.CommentId)));

        var changed = await Moderation.ApplyDecisionAsync(_creator, queueId, ModerationStatuses.Rejected, null, CancellationToken.None);
        Assert.Equal("rejected", changed!.Status);
        Assert.Equal("rejected", await db.ScalarAsync<string>("SELECT moderation_status FROM comments.enriched_comments WHERE comment_id = @id", ("id", m.CommentId)));
        Assert.Empty((await Moderation.GetQueueAsync(_creator, new Paging(1, 20), ModerationStatuses.Pending, CancellationToken.None)).Items);
    }

    [Fact]
    public async Task Comment_level_decision_reverses_spam_flag_and_syncs_queue_row()
    {
        var spam = TestMessages.For(_creator, Id("cspam"), isSpam: true, spamScore: 0.9);      // spam feed, no queue row
        var queued = TestMessages.For(_creator, Id("cqueued"), spamScore: 0.5);               // queue row exists
        await Writer.PersistAsync(Batch(spam), CancellationToken.None);
        await Writer.PersistAsync(Batch(queued), CancellationToken.None);

        Assert.True(await Moderation.DecideCommentAsync(_creator, spam.CommentId, ModerationStatuses.Approved, null, CancellationToken.None));
        Assert.True(await Moderation.DecideCommentAsync(_creator, spam.CommentId, ModerationStatuses.Approved, null, CancellationToken.None));
        Assert.True(await Moderation.DecideCommentAsync(_creator, queued.CommentId, ModerationStatuses.Rejected, "bot", CancellationToken.None));
        Assert.False(await Moderation.DecideCommentAsync(_creator + 400_000, queued.CommentId, ModerationStatuses.Approved, null, CancellationToken.None));

        Assert.Empty((await Reads.GetSpamFeedAsync(_creator, new Paging(1, 20), CancellationToken.None)).Items);
        Assert.Equal("approved", await db.ScalarAsync<string>("SELECT moderation_status FROM comments.enriched_comments WHERE comment_id = @id", ("id", spam.CommentId)));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM moderation.queue WHERE comment_id = @id", ("id", spam.CommentId)));
        Assert.Equal("rejected", await db.ScalarAsync<string>("SELECT moderation_status FROM comments.enriched_comments WHERE comment_id = @id", ("id", queued.CommentId)));
        Assert.Equal("rejected", await db.ScalarAsync<string>("SELECT status FROM moderation.queue WHERE comment_id = @id", ("id", queued.CommentId)));
        Assert.Equal("bot", await db.ScalarAsync<string>("SELECT note FROM moderation.queue WHERE comment_id = @id", ("id", queued.CommentId)));
        Assert.Equal(_creator, await db.ScalarAsync<int>("SELECT reviewed_by FROM moderation.queue WHERE comment_id = @id", ("id", queued.CommentId)));
    }
}
