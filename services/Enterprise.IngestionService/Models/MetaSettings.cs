namespace Enterprise.IngestionService.Models
{
    public class MetaSettings
    {
        public string AppSecret { get; set; } = string.Empty;  // from Meta Developer Portal
        public string VerifyToken { get; set; } = string.Empty;  // you define this
    }

}
