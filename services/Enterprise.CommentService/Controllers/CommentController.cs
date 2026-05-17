using Enterprise.CommentService.BusinessLogic.Interface;
using Enterprise.CommentService.Models;
using Enterprise.CommentService.Models.DTOs;
using Microsoft.AspNetCore.Mvc;

namespace Enterprise.CommentService.Controllers
{
    [ApiController]
    [Route("api/comments")]
    public class CommentController : ControllerBase
    {
        private readonly ILogger<CommentController> _logger;
        private readonly ICommentService _commentService;

        public CommentController(ILogger<CommentController> logger, ICommentService commentService)
        {
            _logger = logger;
            _commentService = commentService;
        }

        [HttpGet]
        public async Task<ActionResult<ApiResponse<PagedResult<CommentDto>>>> GetCommentsAsync(
            [FromQuery] CommentQueryParameters request)
        {
            try
            {

                var result = await _commentService.GetCommentsAsync(request);
                return Ok(ApiResponse<PagedResult<CommentDto>>.SuccessResponse(result));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while fetching comments for CreatorId {CreatorId}", request.CreatorId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponse<PagedResult<CommentDto>>.FailResponse("Failed to fetch comments."));
            }
        }
    }
}