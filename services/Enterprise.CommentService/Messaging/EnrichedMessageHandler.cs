using System.Text.Json;
using Enterprise.CommentService.Configuration;
using Enterprise.CommentService.Domain;
using Enterprise.CommentService.Persistence;
using Enterprise.Shared.Contracts;
using Microsoft.Extensions.Options;

namespace Enterprise.CommentService.Messaging;

/// <summary>A consumed Kafka record, decoupled from Confluent types so the handler is unit-testable.</summary>
public sealed record ConsumedMessage(string Topic, int Partition, long Offset, string? Key, string? Value);

/// <summary>What happened to a message. Either way the offset may be committed.</summary>
public sealed record HandleResult(PersistOutcome? Outcome, string? DeadLetterStage, int Attempts)
{
    public bool DeadLettered => DeadLetterStage is not null;
    public static HandleResult Persisted(PersistOutcome outcome, int attempts) => new(outcome, null, attempts);
    public static HandleResult DeadLetter(string stage, int attempts) => new(null, stage, attempts);
}

/// <summary>
/// Processes one <c>comments.enriched</c> record (TARGET_SPEC §6):
/// parse/validate via <see cref="ContractJson"/> → on <see cref="ContractViolationException"/> dead-letter immediately
/// (stage <c>parse</c> for malformed JSON, <c>validate</c> for schema violations);
/// route (D5) and persist in one transaction → on a permanent DB error dead-letter (stage <c>persist</c>);
/// on a transient error retry <see cref="RetryBackoff.MaxRetries"/> times with backoff, then dead-letter (stage <c>persist</c>).
/// Returns only when the message is persisted or dead-lettered; throws if the DLQ publish fails or on cancellation,
/// in which case the caller must not commit the offset.
/// Never logs comment text or usernames (PII).
/// </summary>
public sealed class EnrichedMessageHandler(
    IEnrichedCommentWriter writer,
    IDeadLetterPublisher deadLetters,
    IOptions<ModerationOptions> moderation,
    ILogger<EnrichedMessageHandler> logger,
    RetryBackoff backoff,
    Func<TimeSpan, CancellationToken, Task> delay)
{
    public const string StageParse = "parse";
    public const string StageValidate = "validate";
    public const string StagePersist = "persist";

    private readonly double _reviewThreshold = moderation.Value.ReviewThreshold;

    public async Task<HandleResult> HandleAsync(ConsumedMessage record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);

        EnrichedCommentV1 message;
        try
        {
            if (string.IsNullOrEmpty(record.Value))
                throw new ContractViolationException("Empty EnrichedCommentV1 payload");
            message = ContractJson.Deserialize<EnrichedCommentV1>(record.Value);
        }
        catch (ContractViolationException ex)
        {
            var stage = ex.InnerException is JsonException || string.IsNullOrEmpty(record.Value) ? StageParse : StageValidate;
            return await DeadLetterAsync(record, stage, ex, attempts: 1, ct);
        }

        var routing = ModerationRouter.Route(message, _reviewThreshold);
        var batch = EnrichedCommentMapper.Map(message, routing);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var outcome = await writer.PersistAsync(batch, ct);
                logger.LogInformation(
                    "Persisted enriched comment {CommentId} (event {EventId}, creator {CreatorId}): {Outcome}, route {Route}, attempt {Attempt}",
                    message.CommentId, message.EventId, message.CreatorId, outcome, routing.Route, attempt);
                return HandleResult.Persisted(outcome, attempt);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (FailureClassifier.IsPermanent(ex))
            {
                return await DeadLetterAsync(record, StagePersist, ex, attempt, ct);
            }
            catch (Exception ex) when (attempt >= RetryBackoff.MaxAttempts)
            {
                return await DeadLetterAsync(record, StagePersist, ex, attempt, ct);
            }
            catch (Exception ex)
            {
                var wait = backoff.DelayFor(attempt);
                logger.LogWarning(ex,
                    "Transient failure persisting comment {CommentId} (event {EventId}), attempt {Attempt}/{MaxAttempts}; retrying in {DelayMs} ms",
                    message.CommentId, message.EventId, attempt, RetryBackoff.MaxAttempts, (int)wait.TotalMilliseconds);
                await delay(wait, ct);
            }
        }
    }

    private async Task<HandleResult> DeadLetterAsync(ConsumedMessage record, string stage, Exception error, int attempts, CancellationToken ct)
    {
        var dlq = DlqMessageV1.Create(stage, error, record.Topic, record.Partition, record.Offset, attempts, record.Value ?? string.Empty);
        await deadLetters.PublishAsync(dlq, record.Key, ct);
        // Error type and position only: exception messages of contract violations are field-level, but we keep logs minimal.
        logger.LogError(
            "Dead-lettered {Topic}[{Partition}]@{Offset} key {Key}: stage {Stage}, {ErrorType}, attempts {Attempts}",
            record.Topic, record.Partition, record.Offset, record.Key, stage, error.GetType().Name, attempts);
        return HandleResult.DeadLetter(stage, attempts);
    }
}
