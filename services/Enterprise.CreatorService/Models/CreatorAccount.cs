using static Enterprise.CreatorService.Enums.CreatorEnums;

namespace Enterprise.CreatorService.Models
{
    public class CreatorAccount
    {
        public int CreatorId { get; set; }
        public string InstagramUserId { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public AccountType AccountType { get; set; }
        public string AccountTypeInString => AccountType.ToString();
        public bool IsActive { get; set; } = true;
        public DateTimeOffset ConnectedAt { get; set; } = DateTimeOffset.UtcNow;
    }
}
