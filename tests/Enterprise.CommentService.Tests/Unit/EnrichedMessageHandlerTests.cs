using Enterprise.CommentService.Configuration;
using Enterprise.CommentService.Domain;
using Enterprise.CommentService.Messaging;
using Enterprise.CommentService.Persistence;
using Enterprise.CommentService.Tests.TestSupport;
using Enterprise.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Enterprise.CommentService.Tests.Unit;

/// <summary>Consumer decision logic: parse/validate → DLQ, transient retry with backoff → DLQ, permanent → DLQ (X-08, BE-C-06).</summary>
public sealed class EnrichedMessageHandlerTests
{
    private readonly IEnrichedCommentWriter _writer = Substitute.For<IEnrichedCommentWriter>();
    private readonly IDeadLetterPublisher _dlq = Substitute.For<IDeadLetterPublisher>();
    private readonly List<TimeSpan> _delays = [];
    private readonly EnrichedMessageHandler _handler;

    public EnrichedMessageHandlerTests()
    {
        _handler = new EnrichedMessageHandler(
            _writer, _dlq,
            Options.Create(new ModerationOptions { ReviewThreshold = 0.40 }),
            NullLogger<EnrichedMessageHandler>.Instance,
            new RetryBackoff(() => 0.5), // no jitter → deterministic delays
            (delay, _) => { _delays.Add(delay); return Task.CompletedTask; });
    }

    private static ConsumedMessage Record(string? value, string? key = "17841400455970147") =>
        new(KafkaTopics.Enriched, 2, 42, key, value);

    [Fact]
    public async Task Valid_message_is_persisted_without_dead_lettering()
    {
        _writer.PersistAsync(default!, default).ReturnsForAnyArgs(PersistOutcome.Inserted);

        var result = await _handler.HandleAsync(Record(TestMessages.ValidJson), CancellationToken.None);

        Assert.False(result.DeadLettered);
        Assert.Equal(PersistOutcome.Inserted, result.Outcome);
        Assert.Equal(1, result.Attempts);
        await _dlq.DidNotReceiveWithAnyArgs().PublishAsync(default!, default, default);
        Assert.Empty(_delays);
    }

    [Fact]
    public async Task Degraded_message_is_persisted_with_queue_row_spam_check_unavailable()
    {
        EnrichedCommentBatch? captured = null;
        _writer.PersistAsync(Arg.Do<EnrichedCommentBatch>(b => captured = b), Arg.Any<CancellationToken>()).Returns(PersistOutcome.Inserted);

        await _handler.HandleAsync(Record(TestMessages.DegradedJson), CancellationToken.None);

        Assert.NotNull(captured?.Queue);
        Assert.Equal(QueueReasons.SpamCheckUnavailable, captured.Queue.Reason);
    }

    [Theory]
    [InlineData("{not json", EnrichedMessageHandler.StageParse)]
    [InlineData("", EnrichedMessageHandler.StageParse)]
    [InlineData(null, EnrichedMessageHandler.StageParse)]
    [InlineData("""{"schema_version":1,"comment_id":3.41e16}""", EnrichedMessageHandler.StageParse)]
    public async Task Malformed_payload_goes_straight_to_dlq_as_parse(string? payload, string expectedStage)
    {
        var result = await _handler.HandleAsync(Record(payload), CancellationToken.None);

        Assert.Equal(expectedStage, result.DeadLetterStage);
        await _writer.DidNotReceiveWithAnyArgs().PersistAsync(default!, default);
        await _dlq.Received(1).PublishAsync(Arg.Is<DlqMessageV1>(d => d.Stage == expectedStage && d.Attempts == 1), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Schema_violation_goes_straight_to_dlq_as_validate_with_source_coordinates()
    {
        var invalid = TestMessages.ValidJson.Replace("\"creator_id\":1001", "\"creator_id\":0", StringComparison.Ordinal);
        DlqMessageV1? sent = null;
        string? sentKey = null;
        await _dlq.PublishAsync(Arg.Do<DlqMessageV1>(d => sent = d), Arg.Do<string?>(k => sentKey = k), Arg.Any<CancellationToken>());

        var result = await _handler.HandleAsync(Record(invalid), CancellationToken.None);

        Assert.Equal(EnrichedMessageHandler.StageValidate, result.DeadLetterStage);
        Assert.NotNull(sent);
        Assert.Equal(KafkaTopics.Enriched, sent.SourceTopic);
        Assert.Equal(2, sent.SourcePartition);
        Assert.Equal(42, sent.SourceOffset);
        Assert.Equal(invalid, sent.Payload);
        Assert.Equal(nameof(ContractViolationException), sent.ErrorType);
        Assert.Equal("17841400455970147", sentKey);
        Assert.Empty(sent.Validate());
        await _writer.DidNotReceiveWithAnyArgs().PersistAsync(default!, default);
    }

    [Fact]
    public async Task Transient_failure_is_retried_with_exponential_backoff_then_succeeds()
    {
        _writer.PersistAsync(default!, default).ReturnsForAnyArgs(
            _ => throw new TimeoutException("db slow"),
            _ => throw new NpgsqlException("connection reset"),
            _ => Task.FromResult(PersistOutcome.Inserted));

        var result = await _handler.HandleAsync(Record(TestMessages.ValidJson), CancellationToken.None);

        Assert.False(result.DeadLettered);
        Assert.Equal(3, result.Attempts);
        Assert.Equal(new[] { TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(400) }, _delays);
        await _dlq.DidNotReceiveWithAnyArgs().PublishAsync(default!, default, default);
    }

    [Fact]
    public async Task Transient_failure_exhausting_three_retries_goes_to_dlq_as_persist()
    {
        _writer.PersistAsync(default!, default).ThrowsAsyncForAnyArgs(new TimeoutException("db down"));

        var result = await _handler.HandleAsync(Record(TestMessages.ValidJson), CancellationToken.None);

        Assert.Equal(EnrichedMessageHandler.StagePersist, result.DeadLetterStage);
        Assert.Equal(RetryBackoff.MaxAttempts, result.Attempts);
        await _writer.ReceivedWithAnyArgs(4).PersistAsync(default!, default);
        Assert.Equal(new[] { 200d, 400d, 800d }, _delays.Select(d => d.TotalMilliseconds));
        await _dlq.Received(1).PublishAsync(
            Arg.Is<DlqMessageV1>(d => d.Stage == "persist" && d.Attempts == 4 && d.ErrorType == nameof(TimeoutException)),
            Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Permanent_db_error_goes_to_dlq_without_retry()
    {
        _writer.PersistAsync(default!, default).ThrowsAsyncForAnyArgs(
            new PostgresException("value violates check constraint", "ERROR", "ERROR", "23514"));

        var result = await _handler.HandleAsync(Record(TestMessages.ValidJson), CancellationToken.None);

        Assert.Equal(EnrichedMessageHandler.StagePersist, result.DeadLetterStage);
        Assert.Equal(1, result.Attempts);
        Assert.Empty(_delays);
    }

    [Fact]
    public async Task Tenant_mismatch_goes_to_dlq_without_retry()
    {
        _writer.PersistAsync(default!, default).ThrowsAsyncForAnyArgs(new PermanentPersistenceException("other creator"));

        var result = await _handler.HandleAsync(Record(TestMessages.ValidJson), CancellationToken.None);

        Assert.Equal(EnrichedMessageHandler.StagePersist, result.DeadLetterStage);
        Assert.Empty(_delays);
    }

    [Fact]
    public async Task Dlq_publish_failure_propagates_so_the_offset_is_not_committed()
    {
        _dlq.PublishAsync(default!, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("broker down"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.HandleAsync(Record("{not json"), CancellationToken.None));
    }

    [Fact]
    public async Task Cancellation_during_persist_propagates_and_does_not_dead_letter()
    {
        using var cts = new CancellationTokenSource();
        _writer.PersistAsync(default!, default).ReturnsForAnyArgs<Task<PersistOutcome>>(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _handler.HandleAsync(Record(TestMessages.ValidJson), cts.Token));
        await _dlq.DidNotReceiveWithAnyArgs().PublishAsync(default!, default, default);
    }
}
