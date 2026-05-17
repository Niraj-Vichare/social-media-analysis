namespace Enterprise.CreatorService.Enums
{
    public class CreatorEnums
    {
        public enum AccountType
        {
            Business,
            Creator
        }

        public enum TokenStatus
        {
            Valid,
            Expired,
            Revoked,
            RefreshFailed
        }

        public enum ConnectStatus
        {
            Connected,
            Disconnected,
            Pending
        }
    }
}
