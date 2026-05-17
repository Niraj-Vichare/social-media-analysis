// Repositories/ICommentRepository.cs
using Enterprise.CommentService.Models;
using Enterprise.CommentService.Models.DTOs;
using Enterprise.CommentService.Models.Entities;

namespace Enterprise.CommentService.Repositories
{
    public interface ICommentRepository
    {
        // Writes 
        Task InsertRawCommentAsync(RawComment comment, CancellationToken ct = default);
        Task InsertEnrichedCommentAsync(EnrichedComment comment, CancellationToken ct = default);
        Task InsertContentClassificationAsync(ContentClassification classification, CancellationToken ct = default);
        Task InsertModerationQueueEntryAsync(ModerationQueueEntry entry, CancellationToken ct = default);
        Task UpdateModerationVerdictAsync(int queueId, ModerationVerdictRequest request, CancellationToken ct = default);

        // Reads 
        Task<bool> CommentExistsAsync(string instagramCommentId);
        Task<(List<CommentDto> Items, int Total)> GetCommentsAsync(CommentQueryParameters parameters);
        Task<(List<SpamCommentDto> Items, int Total)> GetSpamCommentsAsync(CommentQueryParameters parameters);
        Task<(List<ModerationItemDto> Items, int Total)> GetModerationQueueAsync(CommentQueryParameters parameters);
        Task<Dictionary<string, float>> GetSignalBreakdownAsync(int creatorId, int commentId);
    }
}