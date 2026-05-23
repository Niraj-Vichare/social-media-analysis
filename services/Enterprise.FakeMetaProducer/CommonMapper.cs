using Enterprise.FakeMetaProducer.Models;
using Enterprise.FakeMetaProducer.Models.Message;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Enterprise.FakeMetaProducer
{
    public static class CommentMapper
    {
        public static RawComments ToRawMessage(RawComments row)
        {
            return new RawComments
            {
                CommentId = row.CommentId,
                UserId = row.UserId,
                Username = row.Username,
                MediaId = row.MediaId,
                Text = row.Text,
                ParentId = string.IsNullOrWhiteSpace(row.ParentId) ? null : row.ParentId,
                Timestamp = DateTime.Now.ToString("o") // ISO 8601 format   
            };
        }
    }
}
