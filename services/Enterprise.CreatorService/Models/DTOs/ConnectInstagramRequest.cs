using static Enterprise.CreatorService.Enums.CreatorEnums;

namespace Enterprise.CreatorService.Models.DTOs
{
    public class ConnectInstagramRequest
    {
        public string InstagramUserId { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string AccessToken { get; set; } = string.Empty;
        public AccountType AccountType { get; set; }
        public DateTimeOffset TokenExpiresAt { get; set; }
    }
}
