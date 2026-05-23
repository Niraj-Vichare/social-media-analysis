using CsvHelper.Configuration.Attributes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Enterprise.FakeMetaProducer.Models.Message
{
    public class RawComments
    {
        [Name("CommentId")]
        public string CommentId { get; set; } = string.Empty;

        [Name("UserId")]
        public string UserId { get; set; } = string.Empty;

        [Name("Username")]
        public string Username { get; set; } = string.Empty;

        [Name("MediaId")]
        public string MediaId { get; set; } = string.Empty;

        [Name("Text")]
        public string Text { get; set; } = string.Empty;

        [Name("ParentId")]
        public string? ParentId { get; set; }

        [Name("Timestamp")]
        public string Timestamp { get; set; } = string.Empty;
    }
}
