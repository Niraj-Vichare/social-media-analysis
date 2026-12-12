using System.Text.Json;
using Enterprise.IngestionService.Webhooks;
using Enterprise.Shared.Contracts;
using Xunit;

namespace Enterprise.IngestionService.Tests;

/// <summary>Meta payload → RawCommentV1 mapping (BE-S-03/BE-S-04) and contract conformance (TARGET_SPEC §4).</summary>
public sealed class NormalizationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private static MetaWebhookPayload Parse(string json) =>
        JsonSerializer.Deserialize<MetaWebhookPayload>(json, MetaWebhookPayload.SerializerOptions)!;

    [Fact]
    public void RealisticMetaPayload_MapsCreatorFromEntryId_AndTimestampFromEntryTime()
    {
        var payload = Parse(RepoPaths.Fixture("meta-comments-webhook.json"));
        var entry = payload.Entry![0];

        var result = InstagramCommentNormalizer.Normalize(entry, entry.Changes![0].Value, Now);

        Assert.True(result.Success);
        var c = result.Comment!;
        Assert.Equal("17841405309211844", c.CreatorInstagramId); // entry.id, not the commenter
        Assert.Equal("17999999999999999", c.CommentId);
        Assert.Equal("17846368219941196", c.PostId);
        Assert.Equal("55512345678", c.UserId);
        Assert.Equal("win_free_iphone_now", c.Username);
        Assert.Equal("17841400455970147", c.ParentCommentId);
        Assert.Equal(DateTimeOffset.Parse("2026-12-12T09:59:58Z"), c.CreatedAt);
    }

    [Fact]
    public void NormalizedMessage_PassesContractValidation_AndMatchesGoldenFixtureShape()
    {
        var payload = Parse(RepoPaths.Fixture("meta-comments-webhook.json"));
        var entry = payload.Entry![0];
        var comment = InstagramCommentNormalizer.Normalize(entry, entry.Changes![0].Value, Now).Comment!;
        var eventId = Guid.Parse("0b8e9a52-6c1d-4f0e-8a7b-9c8d7e6f5a4b");

        var json = ContractJson.Serialize(comment.ToRawComment(1002, eventId, Now));

        var roundTripped = ContractJson.Deserialize<RawCommentV1>(json); // throws on any contract violation
        var golden = ContractJson.Deserialize<RawCommentV1>(File.ReadAllText(RepoPaths.File("contracts", "fixtures", "raw.valid.webhook-reply.json")));
        Assert.Equal(golden, roundTripped); // same values as the golden webhook fixture

        using var ours = JsonDocument.Parse(json);
        using var theirs = JsonDocument.Parse(File.ReadAllText(RepoPaths.File("contracts", "fixtures", "raw.valid.webhook-reply.json")));
        Assert.Equal(
            theirs.RootElement.EnumerateObject().Select(p => p.Name).Order(),
            ours.RootElement.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(JsonValueKind.String, ours.RootElement.GetProperty("comment_id").ValueKind);
        Assert.Equal(JsonValueKind.Number, ours.RootElement.GetProperty("creator_id").ValueKind);
    }

    [Fact]
    public void ValueTimestamp_WhenPresent_TakesPrecedence_AndIsUtc()
    {
        var payload = Parse("""
            {"object":"instagram","entry":[{"id":"1","time":1797069598,"changes":[{"field":"comments","value":
            {"id":"c1","text":"hi","from":{"id":"u1","username":"a_user"},"media":{"id":"m1"},"timestamp":"2024-01-15T10:23:11+02:00"}}]}]}
            """);
        var entry = payload.Entry![0];

        var c = InstagramCommentNormalizer.Normalize(entry, entry.Changes![0].Value, Now).Comment!;

        Assert.Equal(new DateTimeOffset(2024, 1, 15, 8, 23, 11, TimeSpan.Zero), c.CreatedAt);
        Assert.Equal(TimeSpan.Zero, c.CreatedAt.Offset);
        Assert.Null(c.ParentCommentId);
    }

    [Fact]
    public void EntryTimeInMilliseconds_IsTolerated()
    {
        var entry = new MetaWebhookEntry { Id = "1", Time = 1797069598000 };
        var value = new MetaCommentValue { Id = "c1", Text = "x", From = new() { Id = "u", Username = "n" }, Media = new() { Id = "m" } };

        var c = InstagramCommentNormalizer.Normalize(entry, value, Now).Comment!;

        Assert.Equal(DateTimeOffset.Parse("2026-12-12T09:59:58Z"), c.CreatedAt);
    }

    [Fact]
    public void MissingTimes_FallBackToIngestionTime()
    {
        var entry = new MetaWebhookEntry { Id = "1" };
        var value = new MetaCommentValue { Id = "c1", Text = "x", From = new() { Id = "u", Username = "n" }, Media = new() { Id = "m" } };

        var c = InstagramCommentNormalizer.Normalize(entry, value, Now).Comment!;

        Assert.Equal(Now, c.CreatedAt);
    }

    [Theory]
    [InlineData(null, "u", "n", "m", "missing_comment_id")]
    [InlineData("c", null, "n", "m", "missing_from_id")]
    [InlineData("c", "u", "", "m", "missing_from_username")]
    [InlineData("c", "u", "n", null, "missing_media_id")]
    public void IncompleteChange_IsDropped_WithReason(string? id, string? fromId, string? username, string? mediaId, string reason)
    {
        var entry = new MetaWebhookEntry { Id = "1", Time = 1797069598 };
        var value = new MetaCommentValue
        {
            Id = id, Text = "t",
            From = new() { Id = fromId, Username = username },
            Media = mediaId is null ? null : new() { Id = mediaId },
        };

        var result = InstagramCommentNormalizer.Normalize(entry, value, Now);

        Assert.False(result.Success);
        Assert.Equal(reason, result.DropReason);
    }

    [Fact]
    public void GoldenRawFixtures_RoundTrip_AndInvalidFixtureIsRejected()
    {
        foreach (var name in new[] { "raw.valid.webhook-reply.json", "raw.valid.csv-source.json" })
        {
            var json = File.ReadAllText(RepoPaths.File("contracts", "fixtures", name));
            var message = ContractJson.Deserialize<RawCommentV1>(json);
            Assert.Equal(message, ContractJson.Deserialize<RawCommentV1>(ContractJson.Serialize(message)));
        }

        var invalid = File.ReadAllText(RepoPaths.File("contracts", "fixtures", "raw.invalid.numeric-id.json"));
        Assert.Throws<ContractViolationException>(() => ContractJson.Deserialize<RawCommentV1>(invalid));
    }
}
