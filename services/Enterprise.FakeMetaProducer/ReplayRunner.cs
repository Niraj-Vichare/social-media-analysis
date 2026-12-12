using Confluent.Kafka;
using Enterprise.FakeMetaProducer.Csv;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Enterprise.FakeMetaProducer;

/// <summary>
/// One-shot replay of the demo CSV into <c>comments.raw</c>. Exit codes: 0 = every valid row published
/// (rejected rows are logged and counted, without their text); 1 = CSV unreadable or invalid header;
/// 2 = some messages could not be delivered; 130 = cancelled.
/// </summary>
public sealed class ReplayRunner
{
    public const int ExitOk = 0;
    public const int ExitCsvError = 1;
    public const int ExitDeliveryFailures = 2;
    public const int ExitCancelled = 130;

    private readonly IRawCommentPublisher _publisher;
    private readonly ProducerOptions _options;
    private readonly ILogger<ReplayRunner> _logger;
    private readonly TimeProvider _time;

    public ReplayRunner(IRawCommentPublisher publisher, IOptions<ProducerOptions> options, ILogger<ReplayRunner> logger, TimeProvider time)
    {
        _publisher = publisher;
        _options = options.Value;
        _logger = logger;
        _time = time;
    }

    /// <summary>Read, validate, optionally rebase and publish; returns the process exit code.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        CsvReadResult result;
        try
        {
            using var reader = new StreamReader(_options.CsvPath);
            result = DemoCsvReader.Read(reader, _time.GetUtcNow(), Guid.NewGuid);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CsvHelper.CsvHelperException or CsvFormatException)
        {
            _logger.LogError("Cannot read CSV {CsvPath}: {ErrorType}", _options.CsvPath, ex.GetType().Name);
            return ExitCsvError;
        }

        foreach (var error in result.Errors)
            _logger.LogWarning("Rejected CSV row {RowNumber}: {Reasons}", error.RowNumber, string.Join("; ", error.Reasons));

        var messages = _options.RebaseTimestamps ? TimestampRebaser.Rebase(result.Messages, _time.GetUtcNow()) : result.Messages;
        _logger.LogInformation("Publishing {Count} messages ({Rejected} rows rejected, rebase={Rebase})",
            messages.Count, result.Errors.Count, _options.RebaseTimestamps);

        int published = 0, failed = 0;
        try
        {
            foreach (var message in messages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await _publisher.PublishAsync(message, cancellationToken);
                    published++;
                }
                catch (ProduceException<string, string> ex)
                {
                    failed++;
                    _logger.LogError("Delivery failed for comment {CommentId}: {Reason}", message.CommentId, ex.Error.Code);
                }
                if (_options.DelayBetweenMessagesMs > 0)
                    await Task.Delay(_options.DelayBetweenMessagesMs, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Replay cancelled after {Published} messages", published);
            return ExitCancelled;
        }
        finally
        {
            _publisher.Flush(TimeSpan.FromSeconds(10));
        }

        _logger.LogInformation("Replay completed: {Published} published, {Failed} failed, {Rejected} rejected",
            published, failed, result.Errors.Count);
        return failed > 0 ? ExitDeliveryFailures : ExitOk;
    }
}
