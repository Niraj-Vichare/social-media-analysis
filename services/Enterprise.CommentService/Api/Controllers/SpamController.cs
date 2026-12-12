using Enterprise.CommentService.Persistence;
using Enterprise.Shared.Web.Api;
using Enterprise.Shared.Web.Auth;
using Microsoft.AspNetCore.Mvc;

using Enterprise.CommentService.Api;

namespace Enterprise.CommentService.Api.Controllers;

// Tenant = ICurrentCreator.CreatorId (JWT `sub`) only; authentication is enforced by the Shared.Web fallback policy.
// Errors are thrown as Shared.Web exceptions and rendered by ApiExceptionHandler.

/// <summary>GET <c>/api/spam/feed</c>: spam comments from PostgreSQL (X-12).</summary>
[ApiController]
[Route("api/spam")]
[Produces("application/json")]
public sealed class SpamController(ICommentReadRepository comments, ICurrentCreator creator) : ControllerBase
{
    [HttpGet("feed")]
    public async Task<ActionResult<ApiResponse<PagedResult<CommentDto>>>> Feed([FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct)
    {
        var paging = RequestValidation.ValidatePaging(page, pageSize);
        var result = await comments.GetSpamFeedAsync(creator.CreatorId, paging, ct);
        return Ok(ApiResponse<PagedResult<CommentDto>>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
