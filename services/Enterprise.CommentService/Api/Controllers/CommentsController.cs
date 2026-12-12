using Enterprise.CommentService.Persistence;
using Enterprise.Shared.Web.Api;
using Enterprise.Shared.Web.Auth;
using Microsoft.AspNetCore.Mvc;

using Enterprise.CommentService.Api;

namespace Enterprise.CommentService.Api.Controllers;

// Tenant = ICurrentCreator.CreatorId (JWT `sub`) only; authentication is enforced by the Shared.Web fallback policy.
// Errors are thrown as Shared.Web exceptions and rendered by ApiExceptionHandler.

/// <summary>GET <c>/api/comments</c>, GET <c>/api/comments/{commentId}</c> and PATCH <c>/api/comments/{commentId}/moderation</c>.</summary>
[ApiController]
[Route("api/comments")]
[Produces("application/json")]
public sealed class CommentsController(ICommentReadRepository comments, IModerationRepository moderation, ICurrentCreator creator) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<CommentDto>>>> List([FromQuery] CommentListQuery query, CancellationToken ct)
    {
        var filter = RequestValidation.ValidateCommentList(query);
        var page = await comments.GetCommentsAsync(creator.CreatorId, filter, ct);
        return Ok(ApiResponse<PagedResult<CommentDto>>.Ok(page, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>Returns 404 for unknown ids and for comments owned by another creator.</summary>
    [HttpGet("{commentId}")]
    public async Task<ActionResult<ApiResponse<CommentDetailDto>>> Get(string commentId, CancellationToken ct)
    {
        var id = RequestValidation.ValidateCommentId(commentId);
        var comment = await comments.GetCommentAsync(creator.CreatorId, id, ct)
                      ?? throw new ResourceNotFoundException("Comment not found.");
        return Ok(ApiResponse<CommentDetailDto>.Ok(comment, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>
    /// Records a human decision on any of the creator's comments, including spam-feed items (D5: reverse an automatic flag).
    /// Updates the comment and its queue row (if any) in one transaction; idempotent; 404 for unknown or foreign comments.
    /// Returns the updated comment.
    /// </summary>
    [HttpPatch("{commentId}/moderation")]
    public async Task<ActionResult<ApiResponse<CommentDetailDto>>> Decide(string commentId, [FromBody] ModerationDecisionRequest body, CancellationToken ct)
    {
        var id = RequestValidation.ValidateCommentId(commentId);
        var (status, note) = RequestValidation.ValidateDecision(body);
        if (!await moderation.DecideCommentAsync(creator.CreatorId, id, status, note, ct))
            throw new ResourceNotFoundException("Comment not found.");
        var comment = await comments.GetCommentAsync(creator.CreatorId, id, ct)
                      ?? throw new ResourceNotFoundException("Comment not found.");
        return Ok(ApiResponse<CommentDetailDto>.Ok(comment, traceId: HttpContext.TraceIdentifier));
    }
}
