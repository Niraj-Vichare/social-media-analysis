using static Enterprise.CreatorService.Enums.CreatorEnums;

namespace Enterprise.CreatorService.Models.DTOs
{
    public class TokenStatusDto
    {
        public int CreatorId { get; set; }
        public TokenStatus Status { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
        public DateTimeOffset? RefreshedAt { get; set; }

        // How many hours until expiry — dashboard warning threshold
        public double HoursUntilExpiry =>
            (ExpiresAt - DateTimeOffset.UtcNow).TotalHours;

        public bool NeedsRefresh => HoursUntilExpiry < 24;
    }
}
