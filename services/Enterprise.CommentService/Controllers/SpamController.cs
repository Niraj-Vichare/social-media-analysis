using Enterprise.CommentService.BusinessLogic.Interface;
using Enterprise.CommentService.Models;
using Enterprise.CommentService.Models.DTOs;
using Microsoft.AspNetCore.Mvc;

namespace Enterprise.CommentService.Controllers
{
    [ApiController]
    [Route("api/spam")]
    public class SpamController : ControllerBase
    {
        private readonly ILogger<SpamController> _logger;
        private readonly ICommentService _commentService;

        public SpamController(ICommentService commentService, ILogger<SpamController> logger)
        {
            _commentService = commentService;
            _logger = logger;
        }

        [HttpGet("feed")]
        public async Task<ActionResult<ApiResponse<PagedResult<SpamCommentDto>>>> GetSpamFeed(
            [FromQuery] int creatorId,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? filter = null,
            [FromQuery] bool isDescending = true)
        {
            try
            {
                var parameters = new CommentQueryParameters
                {
                    CreatorId = creatorId,
                    PageNumber = page,
                    PageSize = pageSize,
                    Filter = filter,
                    IsDescending = isDescending
                };

                var result = await _commentService.GetSpamFeedAsync(parameters);
                return Ok(ApiResponse<PagedResult<SpamCommentDto>>.SuccessResponse(result));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while fetching spam feed for CreatorId {CreatorId}", creatorId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<PagedResult<SpamCommentDto>>.FailResponse("Failed to fetch spam feed."));
            }
        }
    }
}