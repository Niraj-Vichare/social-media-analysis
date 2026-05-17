using Enterprise.CommentService.BusinessLogic.Interface;
using Enterprise.CommentService.Models;
using Enterprise.CommentService.Models.DTOs;
using Microsoft.AspNetCore.Mvc;

namespace Enterprise.CommentService.Controllers
{
    [ApiController]
    [Route("api/moderation")]
    public class ModerationController : ControllerBase
    {
        private readonly ILogger<ModerationController> _logger;
        private readonly ICommentService _commentService;

        public ModerationController(ICommentService commentService, ILogger<ModerationController> logger)
        {
            _commentService = commentService;
            _logger = logger;
        }

        [HttpGet("queue")]
        public async Task<ActionResult<ApiResponse<PagedResult<ModerationItemDto>>>> GetQueue(
            [FromQuery] int creatorId,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10,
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

                var result = await _commentService.GetModerationQueueAsync(parameters);
                return Ok(ApiResponse<PagedResult<ModerationItemDto>>.SuccessResponse(result));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while fetching moderation queue for CreatorId {CreatorId}", creatorId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<PagedResult<ModerationItemDto>>.FailResponse("Failed to fetch moderation queue."));
            }
        }

        [HttpPatch("queue/{queueId:int}")]
        public async Task<ActionResult<ApiResponse<object>>> ModerateComment(
            [FromRoute] int queueId,
            [FromBody] ModerationVerdictRequest action)
        {
            try
            {
                await _commentService.SubmitModerationVerdictAsync(queueId, action);
                return Ok(ApiResponse<object>.SuccessResponse(null));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while moderating queue item {QueueId}", queueId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<object>.FailResponse("Failed to update moderation verdict."));
            }
        }
    }
}