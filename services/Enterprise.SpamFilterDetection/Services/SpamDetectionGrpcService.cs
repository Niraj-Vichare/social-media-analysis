using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Protos;
using Enterprise.SpamFilterDetection.Scoring;
using Grpc.Core;

namespace Enterprise.SpamFilterDetection.Services
{
    public class SpamDetectionGrpcService
        : SpamFilterDetectionService.SpamFilterDetectionServiceBase
    {
        private readonly ISpamScorer _scorer;
        private readonly ILogger<SpamDetectionGrpcService> _logger;

        public SpamDetectionGrpcService(
            ISpamScorer scorer,
            ILogger<SpamDetectionGrpcService> logger)
        {
            _scorer = scorer;
            _logger = logger;
        }

        public override async Task<CheckCommentResponse> CheckComment(
            CheckCommentRequest request,
            ServerCallContext callContext)
        {
            ValidateRequest(request);

            _logger.LogInformation(
                "SpamCheck requested for CommentId={CommentId} User={Username}",
                request.CommentId,
                request.Username);

            var context = new CommentContext
            {
                CommentId = request.CommentId,
                Comment = request.Comment,
                Username = request.Username,
                UserId = request.UserId
            };

            var result = await _scorer.ScoreAsync(context);

            var response = new CheckCommentResponse
            {
                CommentId = result.CommentId,
                IsSpam = result.IsSpam,
                SpamScore = result.SpamScore
            };

            response.TriggeredSignals.AddRange(result.TriggeredSignals);

            foreach (var (signalName, score) in result.SignalScores)
            {
                response.SignalScores[signalName] = score;
            }

            _logger.LogInformation(
                "SpamCheck completed for CommentId={CommentId} Score={Score}",
                result.CommentId,
                result.SpamScore);

            return response;
        }

        private static void ValidateRequest(CheckCommentRequest request)
        {
            if (request is null)
            {
                throw new RpcException(
                    new Status(StatusCode.InvalidArgument, "Request cannot be null."));
            }

            if (string.IsNullOrWhiteSpace(request.CommentId))
            {
                throw new RpcException(
                    new Status(StatusCode.InvalidArgument, "CommentId is required."));
            }

            if (string.IsNullOrWhiteSpace(request.Comment))
            {
                throw new RpcException(
                    new Status(StatusCode.InvalidArgument, "Comment is required."));
            }

            if (request.Comment.Length > 5000)
            {
                throw new RpcException(
                    new Status(StatusCode.InvalidArgument,
                    "Comment exceeds maximum allowed length."));
            }

            if (string.IsNullOrWhiteSpace(request.UserId))
            {
                throw new RpcException(
                    new Status(StatusCode.InvalidArgument, "UserId is required."));
            }

            if (string.IsNullOrWhiteSpace(request.Username))
            {
                throw new RpcException(
                    new Status(StatusCode.InvalidArgument, "Username is required."));
            }
        }
    }
}