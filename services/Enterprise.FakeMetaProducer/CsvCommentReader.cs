using CsvHelper.Configuration;
using CsvHelper;
using Enterprise.FakeMetaProducer.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Enterprise.FakeMetaProducer.Models.Message;

namespace Enterprise.FakeMetaProducer
{
    public class CsvCommentReader
    {
        private readonly string _csvPath;

        public CsvCommentReader(string csvPath)
        {
            _csvPath = csvPath;
        }

        public List<RawComments> ReadAll()
            {
            if (!File.Exists(_csvPath))
                throw new FileNotFoundException($"CSV file not found: {_csvPath}");

            var config = new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true,
                MissingFieldFound = null,
                BadDataFound = null,
                HeaderValidated = null,
                TrimOptions = TrimOptions.Trim
            };

            using var reader = new StreamReader(_csvPath);
            using var csv = new CsvReader(reader, config);

            return csv.GetRecords<RawComments>().ToList();
        }
    }
}
