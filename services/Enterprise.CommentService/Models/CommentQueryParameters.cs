// Models/CommentQueryParameters.cs
using Enterprise.CommentService.Models.Enums;

namespace Enterprise.CommentService.Models
{
    public class CommentQueryParameters
    {
        public int CreatorId { get; set; }
        public int PageNumber { get; set; } = 1;
        public int PageSize { get; set; } = 10;
        public SortBy SortBy { get; set; } = SortBy.CreatedAt;
        public bool IsDescending { get; set; } = true;
        public string? Filter { get; set; }   // searches text + username
        public bool? IsSpam { get; set; }   // null = all, true = spam only
        public ContentLabel? Label { get; set; }   // null = all labels

        public int Offset => (PageNumber - 1) * PageSize;
    }
}