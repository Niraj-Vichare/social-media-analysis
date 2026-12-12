using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Protos;
using Enterprise.SpamFilterDetection.Scoring;
using Grpc.Core;

namespace Enterprise.SpamFilterDetection.Services;

/// <summary>
/// <c>SpamFilterDetectionService.CheckComment</c> (protos/spam/detector/v1/spam.proto, unchanged).
/// Status mapping: invalid request → INVALID_ARGUMENT; every signal failed → UNAVAILABLE (Flink marks
/// <c>spam</c> degraded); caller cancelled → CANCELLED; anything else → INTERNAL with a generic message.
/// Partial signal failures still return OK; failed signal names are sent in the <c>sma-failed-signals</c> trailer and
/// are absent from <c>signal_scores</c>. Logs carry the comment id only — never text or username (PII).
/// </summary>
public sealed class SpamDetectionGrpcService(ISpamScorer scorer, ILogger<SpamDetectionGrpcService> logger)
    : SpamFilterDetectionService.SpamFilterDetectionServiceBase
{
    public const string FailedSignalsTrailer = "sma-failed-signals";
    public const int MaxIdLength = 64;
    public const int MaxCommentLength = 5000;
    public const int MaxUsernameLength = 100;

    public override async Task<CheckCommentResponse> CheckComment(CheckCommentRequest request, ServerCallContext context)
    {
        var comment = Validate(request);

        SpamResult result;
        try
        {
            result = await scorer.ScoreAsync(comment, context.CancellationToken);
        }
        catch (AllSignalsFailedException ex)
        {
            logger.LogError("All spam signals failed for comment {CommentId}: {FailedSignals}", comment.CommentId, string.Join(",", ex.FailedSignals));
            throw new RpcException(new Status(StatusCode.Unavailable, "Spam signals unavailable."));
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            throw new RpcException(new Status(StatusCode.Cancelled, "Call cancelled."));
        }
        catch (Exception ex) when (ex is not RpcException)
        {
            logger.LogError(ex, "Spam check failed unexpectedly for comment {CommentId}", comment.CommentId);
            throw new RpcException(new Status(StatusCode.Internal, "Internal error."));
        }

        if (result.FailedSignals.Count > 0)
            context.ResponseTrailers.Add(FailedSignalsTrailer, string.Join(",", result.FailedSignals));

        var response = new CheckCommentResponse
        {
            CommentId = result.CommentId,
            IsSpam = result.IsSpam,
            SpamScore = (float)result.SpamScore,
        };
        response.TriggeredSignals.AddRange(result.TriggeredSignals);
        foreach (var (name, score) in result.SignalScores)
            response.SignalScores[name] = (float)score;

        logger.LogInformation("Spam check for comment {CommentId}: score={SpamScore:F3} spam={IsSpam} triggered={TriggeredSignals} failed={FailedSignalCount}",
            comment.CommentId, result.SpamScore, result.IsSpam, string.Join(",", result.TriggeredSignals), result.FailedSignals.Count);
        return response;
    }

    /// <summary>Boundary validation (lengths follow the comments.raw contract). Empty comment text is allowed.</summary>
    public static CommentContext Validate(CheckCommentRequest request)
    {
        static RpcException Invalid(string message) => new(new Status(StatusCode.InvalidArgument, message));

        if (string.IsNullOrWhiteSpace(request.CommentId) || request.CommentId.Length > MaxIdLength)
            throw Invalid($"comment_id is required (max {MaxIdLength} chars).");
        if (request.Comment.Length > MaxCommentLength)
            throw Invalid($"comment exceeds {MaxCommentLength} chars.");
        if (string.IsNullOrWhiteSpace(request.UserId) || request.UserId.Length > MaxIdLength)
            throw Invalid($"user_id is required (max {MaxIdLength} chars).");
        if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > MaxUsernameLength)
            throw Invalid($"username is required (max {MaxUsernameLength} chars).");

        return new CommentContext(request.CommentId, request.Comment, request.Username, request.UserId);
    }
}
