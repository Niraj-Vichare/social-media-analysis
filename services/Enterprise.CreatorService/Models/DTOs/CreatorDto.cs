using static Enterprise.CreatorService.Enums.CreatorEnums;

namespace Enterprise.CreatorService.Models.DTOs
{
    public class CreatorDto
    {
        public int CreatorId { get; set; }
        public string InstagramUserId { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public AccountType AccountType { get; set; }
        public bool IsActive { get; set; }
        public DateTimeOffset ConnectedAt { get; set; }
        public DateTimeOffset TokenExpiresAt { get; set; }
        public TokenStatus TokenStatus { get; set; }
        

    }
}
