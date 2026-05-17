namespace Enterprise.CreatorService.Models
{
    public class CreatorToken
    {
        public int TokenId { get; set; }
        public int CreatorId { get; set; }
        public string AccessToken { get; set; } = string.Empty;
        public DateTimeOffset ExpiresAt { get; set; }
        public DateTimeOffset? RefreshedAt { get; set; }
        public bool IsValid { get; set; } = true;
    }

}
