using Enterprise.CommentService.Models;
using Enterprise.CommentService.Models.DTOs;

namespace Enterprise.CommentService.BusinessLogic.Interface
{
    public interface ICommentService
    {
        Task<PagedResult<CommentDto>> GetCommentsAsync(CommentQueryParameters parameters);
        Task ProcessEnrichmentAsync(string rawJson, CancellationToken ct = default);
        Task<PagedResult<SpamCommentDto>> GetSpamFeedAsync(CommentQueryParameters parameters);
        Task<PagedResult<ModerationItemDto>> GetModerationQueueAsync(CommentQueryParameters parameters);
        //Task ModerateCommentAsync(int queueId, ModerationVerdictRequest request);
        Task<Dictionary<string, float>> GetSignalBreakdownAsync(int creatorId,int commentId);
        Task SubmitModerationVerdictAsync(int queueId, ModerationVerdictRequest request);
    }
}
