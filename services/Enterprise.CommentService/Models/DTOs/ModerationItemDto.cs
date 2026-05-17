// Models/DTOs/ModerationVerdictRequest.cs
using Enterprise.CommentService.Models.Enums;

namespace Enterprise.CommentService.Models.DTOs
{
    public class ModerationVerdictRequest
    {
        public ModerationVerdict Verdict { get; set; }
        public int ReviewedBy { get; set; }
    }
}