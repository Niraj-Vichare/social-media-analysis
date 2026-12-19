using Enterprise.CommentService.Persistence;
using Enterprise.Shared.Web.Api;
using Enterprise.Shared.Web.Auth;
using Microsoft.AspNetCore.Mvc;

using Enterprise.CommentService.Api;

namespace Enterprise.CommentService.Api.Controllers;

// Tenant = ICurrentCreator.CreatorId (JWT `sub`) only; authentication is enforced by the Shared.Web fallback policy.
// Errors are thrown as Shared.Web exceptions and rendered by ApiExceptionHandler.

/// <summary>GET <c>/api/analytics/overview</c> and GET <c>/api/analytics/timeseries</c> (window defaults to the last 30 days).</summary>
[ApiController]
[Route("api/analytics")]
[Produces("application/json")]
public sealed class AnalyticsController(ICommentReadRepository comments, ICurrentCreator creator, TimeProvider clock) : ControllerBase
{
    [HttpGet("overview")]
    public async Task<ActionResult<ApiResponse<AnalyticsOverviewDto>>> Overview(
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct)
    {
        var window = RequestValidation.ValidateWindow(from, to, clock.GetUtcNow());
        var overview = await comments.GetOverviewAsync(creator.CreatorId, window, ct);
        return Ok(ApiResponse<AnalyticsOverviewDto>.Ok(overview, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("timeseries")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TimeseriesPointDto>>>> Timeseries(
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] string? interval,
        [FromQuery] string? timeZone, CancellationToken ct)
    {
        RequestValidation.ValidateInterval(interval);
        var zone = RequestValidation.ValidateTimeZone(timeZone);
        var window = RequestValidation.ValidateWindow(from, to, clock.GetUtcNow());
        var points = await comments.GetTimeseriesAsync(creator.CreatorId, window, zone, ct);
        return Ok(ApiResponse<IReadOnlyList<TimeseriesPointDto>>.Ok(points, traceId: HttpContext.TraceIdentifier));
    }
}
