using Confluent.Kafka;
using Enterprise.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Enterprise.FakeMetaProducer.Tests;

/// <summary>Timestamp rebasing and the run-once replay flow with a fake publisher.</summary>
public class ReplayRunnerTests
{
    private sealed class FakePublisher : IRawCommentPublisher
    {
        public List<RawCommentV1> Published { get; } = [];
        public Func<RawCommentV1, bool> Fail { get; init; } = _ => false;
        public int Flushes { get; private set; }

        public Task PublishAsync(RawCommentV1 message, CancellationToken cancellationToken)
        {
            if (Fail(message))
                throw new ProduceException<string, string>(new Error(ErrorCode.Local_MsgTimedOut), new DeliveryResult<string, string>());
            Published.Add(message);
            return Task.CompletedTask;
        }

        public void Flush(TimeSpan timeout) => Flushes++;
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private static ReplayRunner Runner(FakePublisher publisher, bool rebase, string? csvPath = null) =>
        new(publisher,
            Options.Create(new ProducerOptions
            {
                CsvPath = csvPath ?? Path.Combine(AppContext.BaseDirectory, "Data", "demo_comments.csv"),
                DelayBetweenMessagesMs = 0,
                RebaseTimestamps = rebase,
            }),
            NullLogger<ReplayRunner>.Instance,
            new FixedTime(Now));

    [Fact]
    public void Rebase_NewestBecomesNow_SpacingPreserved()
    {
        var a = new RawCommentV1 { CommentId = "a", CreatedAt = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        var b = a with { CommentId = "b", CreatedAt = a.CreatedAt.AddMinutes(90) };

        var rebased = TimestampRebaser.Rebase([a, b], Now);

        Assert.Equal(Now, rebased[1].CreatedAt);
        Assert.Equal(TimeSpan.FromMinutes(90), rebased[1].CreatedAt - rebased[0].CreatedAt);
        Assert.Equal(TimeSpan.Zero, rebased[0].CreatedAt.Offset);
        Assert.Empty(TimestampRebaser.Rebase([], Now));
    }

    [Fact]
    public async Task Run_PublishesEveryRow_WithRebasedTimestamps()
    {
        var publisher = new FakePublisher();

        var exit = await Runner(publisher, rebase: true).RunAsync(CancellationToken.None);

        Assert.Equal(ReplayRunner.ExitOk, exit);
        Assert.True(publisher.Published.Count >= 300);
        Assert.Equal(Now, publisher.Published.Max(m => m.CreatedAt));
        Assert.All(publisher.Published, m => Assert.Empty(m.Validate()));
        Assert.Equal(1, publisher.Flushes);
    }

    [Fact]
    public async Task Run_WithoutRebase_KeepsCsvTimestamps()
    {
        var publisher = new FakePublisher();

        await Runner(publisher, rebase: false).RunAsync(CancellationToken.None);

        Assert.True(publisher.Published.Max(m => m.CreatedAt) < Now);
    }

    [Fact]
    public async Task Run_DeliveryFailure_ContinuesAndReturnsExit2()
    {
        var publisher = new FakePublisher { Fail = m => m.CommentId.EndsWith('7') };

        var exit = await Runner(publisher, rebase: false).RunAsync(CancellationToken.None);

        Assert.Equal(ReplayRunner.ExitDeliveryFailures, exit);
        Assert.NotEmpty(publisher.Published);
    }

    [Fact]
    public async Task Run_MissingCsv_ReturnsExit1()
    {
        var exit = await Runner(new FakePublisher(), rebase: false, csvPath: "does-not-exist.csv").RunAsync(CancellationToken.None);

        Assert.Equal(ReplayRunner.ExitCsvError, exit);
    }

    [Fact]
    public async Task Run_Cancelled_ReturnsExit130()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var exit = await Runner(new FakePublisher(), rebase: false).RunAsync(cts.Token);

        Assert.Equal(ReplayRunner.ExitCancelled, exit);
    }
}
