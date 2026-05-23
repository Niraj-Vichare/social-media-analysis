using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Enterprise.FakeMetaProducer.Models.Config
{
    public class KafkaConfig
    {
        public string BootstrapServers { get; set; }
        public KafkaConsumerSettings Consumer { get; set; } = new();
        public TopicConfig Topics { get; set; } = new();
    }

    public class KafkaConsumerSettings
    {
        public string GroupId { get; set; } = string.Empty;

        public bool EnableAutoCommit { get; set; }

        public string AutoOffsetReset { get; set; } = "Earliest";

        public int SessionTimeoutMs { get; set; }

        public int MaxPollIntervalMs { get; set; }
    }

    public class TopicConfig
    {
        public string CommentsTopic { get; set; } = string.Empty;

        public string DeadLetterTopic { get; set; } = string.Empty;
    }
}
