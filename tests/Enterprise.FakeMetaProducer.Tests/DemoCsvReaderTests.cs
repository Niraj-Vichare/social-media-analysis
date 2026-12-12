using Enterprise.FakeMetaProducer.Csv;
using Enterprise.Shared.Contracts;

namespace Enterprise.FakeMetaProducer.Tests;

/// <summary>CSV parsing/mapping: the shipped dataset and malformed input.</summary>
public class DemoCsvReaderTests
{
    private static readonly DateTimeOffset IngestedAt = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private const string Header = "CommentId,PostId,CreatorId,UserId,Username,Text,ParentId,Timestamp,ExpectedLabel";

    private static CsvReadResult ReadText(string csv) =>
        DemoCsvReader.Read(new StringReader(csv), IngestedAt, Guid.NewGuid);

    private static CsvReadResult ReadDataset()
    {
        using var reader = new StreamReader(Path.Combine(AppContext.BaseDirectory, "Data", "demo_comments.csv"));
        return DemoCsvReader.Read(reader, IngestedAt, Guid.NewGuid);
    }

    [Fact]
    public void Dataset_AllRowsAreValidContractMessages()
    {
        var result = ReadDataset();

        Assert.Empty(result.Errors);
        Assert.True(result.Messages.Count >= 300);
        foreach (var message in result.Messages)
        {
            var json = ContractJson.Serialize(message);
            var roundTrip = ContractJson.Deserialize<RawCommentV1>(json); // throws on any contract violation
            Assert.Equal(message, roundTrip);
            Assert.Equal("csv", message.Source);
            Assert.Equal(IngestedAt, message.IngestedAt);
        }
    }

    [Fact]
    public void Dataset_HasDemoCreatorsUniqueIdsAndResolvableParents()
    {
        var messages = ReadDataset().Messages;

        Assert.Equal(new[] { 1001, 1002, 1003 }, messages.Select(m => m.CreatorId).Distinct().Order());
        Assert.Equal(messages.Count, messages.Select(m => m.CommentId).Distinct().Count());
        Assert.Equal(messages.Count, messages.Select(m => m.EventId).Distinct().Count());
        var byId = messages.ToDictionary(m => m.CommentId);
        var replies = messages.Where(m => m.ParentCommentId is not null).ToList();
        Assert.NotEmpty(replies);
        Assert.All(replies, r =>
        {
            var parent = byId[r.ParentCommentId!]; // dataset invariant: parents exist in the file
            Assert.Equal(parent.PostId, r.PostId);
            Assert.True(parent.CreatedAt < r.CreatedAt);
        });
    }

    [Fact]
    public void Dataset_SpamShareIsBetween25And35Percent()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Data", "demo_comments.csv")).Skip(1).ToList();
        var spam = lines.Count(l => l.EndsWith(",\"spam\"", StringComparison.Ordinal));
        var share = (double)spam / lines.Count;
        Assert.InRange(share, 0.25, 0.35);
    }

    [Fact]
    public void WrongHeader_Throws()
    {
        Assert.Throws<CsvFormatException>(() => ReadText("CommentId,UserId,Text\n\"1\",\"2\",\"x\"\n"));
    }

    [Theory]
    [InlineData("\"3.41E+16\",\"p1\",1001,\"u1\",\"demo_a\",\"hi\",\"\",\"2026-11-15T06:00:00Z\",\"ham\"")] // scientific-notation id
    [InlineData("\"c1\",\"p1\",abc,\"u1\",\"demo_a\",\"hi\",\"\",\"2026-11-15T06:00:00Z\",\"ham\"")]       // non-integer creator
    [InlineData("\"c1\",\"p1\",0,\"u1\",\"demo_a\",\"hi\",\"\",\"2026-11-15T06:00:00Z\",\"ham\"")]         // creator < 1
    [InlineData("\"c1\",\"p1\",1001,\"u1\",\"demo_a\",\"hi\",\"\",\"2026-11-15 06:00:00\",\"ham\"")]       // not ISO UTC
    [InlineData("\"c1\",\"p1\",1001,\"u1\",\"demo_a\",\"hi\",\"\",\"2026-11-15T06:00:00+05:30\",\"ham\"")] // not UTC
    [InlineData("\"c1\",\"p1\",1001,\"u1\",\"demo_a\",\"hi\",\"\",\"2026-11-15T06:00:00Z\",\"maybe\"")]    // bad label
    [InlineData("\"c1\",\"p1\",1001,\"\",\"demo_a\",\"hi\",\"\",\"2026-11-15T06:00:00Z\",\"ham\"")]        // empty user id
    [InlineData("\"c1\",\"p1\",1001,\"u1\",\"demo_a\",\"hi\",\"bad id!\",\"2026-11-15T06:00:00Z\",\"ham\"")] // bad parent id
    [InlineData("\"c1\",\"p1\",1001,\"u1\",\"demo_a\",\"hi\"")]                                             // missing columns
    public void InvalidRow_IsRejectedAndOthersStillRead(string badRow)
    {
        var good = "\"c2\",\"p1\",1001,\"u2\",\"demo_b\",\"fine\",\"\",\"2026-11-15T07:00:00Z\",\"ham\"";
        var result = ReadText($"{Header}\n{badRow}\n{good}\n");

        var error = Assert.Single(result.Errors);
        Assert.NotEmpty(error.Reasons);
        Assert.DoesNotContain(error.Reasons, r => r.Contains("demo_a") || r.Contains("hi\""));
        Assert.Equal("c2", Assert.Single(result.Messages).CommentId);
    }

    [Fact]
    public void DuplicateCommentId_SecondRowRejected()
    {
        var row = "\"c1\",\"p1\",1001,\"u1\",\"demo_a\",\"hi\",\"\",\"2026-11-15T06:00:00Z\",\"ham\"";
        var result = ReadText($"{Header}\n{row}\n{row}\n");

        Assert.Single(result.Messages);
        Assert.Contains("duplicate CommentId", Assert.Single(result.Errors).Reasons);
    }

    [Fact]
    public void Text_IsNotTrimmed_AndEmptyParentBecomesNull()
    {
        var result = ReadText($"{Header}\n\"c1\",\"p1\",1001,\"u1\",\"demo_a\",\"  spaced, \"\"quoted\"\" 😍 \",\"\",\"2026-11-15T06:00:00Z\",\"ham\"\n");

        var message = Assert.Single(result.Messages);
        Assert.Equal("  spaced, \"quoted\" 😍 ", message.Text);
        Assert.Null(message.ParentCommentId);
        Assert.Equal(new DateTimeOffset(2026, 11, 15, 6, 0, 0, TimeSpan.Zero), message.CreatedAt);
    }
}
