namespace Enterprise.SpamFilterDetection.Models
{
    public class SpamPattern
    {
        public int Id { get; set; }
        public string Pattern { get; set; }
        public string Description { get; set; }
        public bool IsActive { get; set; }
    }
}
