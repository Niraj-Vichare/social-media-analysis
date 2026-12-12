using Enterprise.CommentService.Persistence;
using Enterprise.Shared.Web.Api;
using Enterprise.Shared.Web.Auth;
using Microsoft.AspNetCore.Mvc;

using Enterprise.CommentService.Api;

namespace Enterprise.CommentService.Api.Controllers;

// Tenant = ICurrentCreator.CreatorId (JWT `sub`) only; authentication is enforced by the Shared.Web fallback policy.
// Errors are thrown as Shared.Web exceptions and rendered by ApiExceptionHandler.

/// <summary>GET <c>/api/moderation/queue</c> and PATCH <c>/api/moderation/queue/{queueId}</c>.</summary>
[ApiController]
[Route("api/moderation")]
[Produces("application/json")]
public sealed class ModerationController(IModerationRepository moderation, ICurrentCreator creator) : ControllerBase
{
    [HttpGet("queue")]
    public async Task<ActionResult<ApiResponse<PagedResult<ModerationItemDto>>>> Queue(
        [FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string? status, CancellationToken ct)
    {
        var (paging, effectiveStatus) = RequestValidation.ValidateQueueQuery(page, pageSize, status);
        var result = await moderation.GetQueueAsync(creator.CreatorId, paging, effectiveStatus, ct);
        return Ok(ApiResponse<PagedResult<ModerationItemDto>>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>
    /// Records a human decision; the reviewer is the authenticated creator. Re-sending the same decision returns 200 without
    /// changes. Returns 404 for unknown items and items owned by another creator.
    /// </summary>
    [HttpPatch("queue/{queueId:long}")]
    public async Task<ActionResult<ApiResponse<ModerationItemDto>>> Decide(long queueId, [FromBody] ModerationDecisionRequest body, CancellationToken ct)
    {
        var id = RequestValidation.ValidateQueueId(queueId);
        var (status, note) = RequestValidation.ValidateDecision(body);
        var item = await moderation.ApplyDecisionAsync(creator.CreatorId, id, status, note, ct)
                   ?? throw new ResourceNotFoundException("Moderation item not found.");
        return Ok(ApiResponse<ModerationItemDto>.Ok(item, traceId: HttpContext.TraceIdentifier));
    }
}
