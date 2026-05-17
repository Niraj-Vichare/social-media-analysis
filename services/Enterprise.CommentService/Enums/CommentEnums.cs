// Models/Enums/CommentEnums.cs
namespace Enterprise.CommentService.Models.Enums
{
    public enum ModerationStatus
    {
        Pending,
        Approved,
        Rejected
    }

    public enum ModerationVerdict
    {
        ConfirmedSpam,
        FalsePositive
    }

    public enum SortBy
    {
        CreatedAt,
        SpamScore,
        Username,
        Language
    }

    public enum ContentLabel
    {
        Question,
        Positive,
        Negative,
        Abusive,
        Suggestion,
        Neutral
    }

    public enum TierUsed
    {
        Tier1,
        Tier2,
        Tier3,
        Failed
    }
}