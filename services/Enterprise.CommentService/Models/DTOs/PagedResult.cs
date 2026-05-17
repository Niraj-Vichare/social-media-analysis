// Models/DTOs/PagedResult.cs
namespace Enterprise.CommentService.Models.DTOs
{
    /// <summary>
    /// Generic pagination wrapper used by all list endpoints.
    /// </summary>
    public class PagedResult<T>
    {
        public IEnumerable<T> Items { get; set; } = Enumerable.Empty<T>();
        public int PageNumber { get; set; }
        public int PageSize { get; set; }
        public int Total { get; set; }
        public bool HasMore => (PageNumber * PageSize) < Total;
    }
}