using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using Enterprise.Shared.Contracts;

namespace Enterprise.FakeMetaProducer.Csv;

/// <summary>The CSV file as a whole is unusable (e.g. wrong header). Message contains no row data.</summary>
public sealed class CsvFormatException(string message) : Exception(message);

/// <summary>A CSV data row that was rejected. <see cref="Reasons"/> name fields and rules only, never values (no PII in logs).</summary>
public sealed record CsvRowError(int RowNumber, IReadOnlyList<string> Reasons);

/// <summary>Outcome of reading the CSV: valid contract messages in file order, plus rejected rows.</summary>
public sealed record CsvReadResult(IReadOnlyList<RawCommentV1> Messages, IReadOnlyList<CsvRowError> Errors);

/// <summary>
/// Reads the synthetic dataset (header <c>CommentId,PostId,CreatorId,UserId,Username,Text,ParentId,Timestamp,ExpectedLabel</c>)
/// and maps each row to <see cref="RawCommentV1"/> with <c>source = "csv"</c>.
/// Strict: a wrong header throws <see cref="CsvFormatException"/>; malformed rows (bad quoting, missing fields, invalid
/// ids/timestamps, contract violations, duplicate comment ids) are collected in <see cref="CsvReadResult.Errors"/>
/// instead of being silently accepted. Text is never trimmed.
/// </summary>
public static class DemoCsvReader
{
    public static readonly string[] Header =
        ["CommentId", "PostId", "CreatorId", "UserId", "Username", "Text", "ParentId", "Timestamp", "ExpectedLabel"];

    private static readonly string[] ExpectedLabels = ["spam", "ham"];

    /// <summary>Read and validate the CSV.</summary>
    /// <param name="reader">CSV text including the header row.</param>
    /// <param name="ingestedAt">Value for <c>ingested_at</c> (UTC).</param>
    /// <param name="newEventId">Factory for <c>event_id</c> (injectable for deterministic tests).</param>
    public static CsvReadResult Read(TextReader reader, DateTimeOffset ingestedAt, Func<Guid> newEventId)
    {
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = true,
            TrimOptions = TrimOptions.None,
            DetectColumnCountChanges = true,
        };
        using var csv = new CsvReader(reader, config);
        if (!csv.Read() || !csv.ReadHeader() || csv.HeaderRecord is null || !csv.HeaderRecord.SequenceEqual(Header))
            throw new CsvFormatException("CSV header must be: " + string.Join(",", Header));

        var messages = new List<RawCommentV1>();
        var errors = new List<CsvRowError>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            int rowNumber = csv.Parser.Row;
            string[]? fields;
            try
            {
                if (!csv.Read()) break;
                rowNumber = csv.Parser.Row;
                fields = csv.Parser.Record;
            }
            catch (CsvHelperException)
            {
                // Bad quoting or a changed column count: the row is rejected, reading continues with the next one.
                errors.Add(new CsvRowError(rowNumber + 1, ["malformed CSV row"]));
                continue;
            }

            var reasons = new List<string>();
            var message = fields is { Length: 9 } ? Map(fields, ingestedAt, newEventId, reasons) : null;
            if (fields is not { Length: 9 }) reasons.Add("expected 9 columns");
            if (message is not null && !seenIds.Add(message.CommentId)) reasons.Add("duplicate CommentId");
            if (reasons.Count > 0 || message is null) errors.Add(new CsvRowError(rowNumber, reasons));
            else messages.Add(message);
        }
        return new CsvReadResult(messages, errors);
    }

    /// <summary>Map one row; adds reasons and returns null when the row cannot become a valid contract message.</summary>
    internal static RawCommentV1? Map(string[] f, DateTimeOffset ingestedAt, Func<Guid> newEventId, List<string> reasons)
    {
        if (!int.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out var creatorId))
            reasons.Add("CreatorId must be a positive integer");
        if (!DateTimeOffset.TryParseExact(f[7], "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var createdAt))
            reasons.Add("Timestamp must be ISO-8601 UTC (yyyy-MM-ddTHH:mm:ssZ)");
        if (!ExpectedLabels.Contains(f[8])) reasons.Add("ExpectedLabel must be spam|ham");
        if (reasons.Count > 0) return null;

        var message = new RawCommentV1
        {
            EventId = newEventId(),
            Source = "csv",
            CommentId = f[0],
            PostId = f[1],
            CreatorId = creatorId,
            UserId = f[3],
            Username = f[4],
            Text = f[5],
            ParentCommentId = string.IsNullOrEmpty(f[6]) ? null : f[6],
            CreatedAt = createdAt.ToUniversalTime(),
            IngestedAt = ingestedAt.ToUniversalTime(),
        };
        reasons.AddRange(message.Validate());
        if (message.ParentCommentId is { } parent && !IsId(parent)) reasons.Add("ParentId must match the id pattern");
        return reasons.Count > 0 ? null : message;
    }

    private static bool IsId(string value) =>
        value.Length is >= 1 and <= 64 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
}
