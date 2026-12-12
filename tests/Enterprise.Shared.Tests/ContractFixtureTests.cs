using System.Text.Json;
using Enterprise.Shared.Contracts;
using Xunit;

namespace Enterprise.Shared.Tests;

/// <summary>
/// Contract tests for Enterprise.Shared against the golden fixtures in <c>contracts/fixtures</c> (TARGET_SPEC §4):
/// every <c>*.valid.*</c> deserializes and validates; every <c>*.invalid.*</c> is rejected with <see cref="ContractViolationException"/>;
/// round-trips keep ids as JSON strings and preserve every field.
/// </summary>
public sealed class ContractFixtureTests
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static TheoryData<string> ValidFixtures() => Fixtures(".valid.");
    public static TheoryData<string> InvalidFixtures() => Fixtures(".invalid.");

    [Fact]
    public void Fixture_directory_contains_valid_and_invalid_fixtures_for_every_topic()
    {
        var names = Directory.GetFiles(FixtureDir, "*.json").Select(Path.GetFileName).OfType<string>().ToList();
        Assert.Contains(names, n => n.StartsWith("raw.valid.", StringComparison.Ordinal));
        Assert.Contains(names, n => n.StartsWith("enriched.valid.", StringComparison.Ordinal));
        Assert.Contains(names, n => n.StartsWith("dlq.valid.", StringComparison.Ordinal));
        Assert.Contains(names, n => n.Contains(".invalid.", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(ValidFixtures))]
    public void Valid_fixture_deserializes_and_validates(string file)
    {
        var json = Read(file);
        var message = Deserialize(file, json);
        Assert.Empty(message.Validate());
    }

    [Theory]
    [MemberData(nameof(InvalidFixtures))]
    public void Invalid_fixture_is_rejected(string file)
    {
        var json = Read(file);
        Assert.Throws<ContractViolationException>(() => Deserialize(file, json));
    }

    [Theory]
    [MemberData(nameof(ValidFixtures))]
    public void Round_trip_preserves_every_field_and_keeps_ids_as_strings(string file)
    {
        var original = Read(file);
        var message = Deserialize(file, original);
        var serialized = SerializeAs(file, message);

        using var expected = JsonDocument.Parse(original);
        using var actual = JsonDocument.Parse(serialized);
        foreach (var property in expected.RootElement.EnumerateObject())
        {
            Assert.True(actual.RootElement.TryGetProperty(property.Name, out var value), $"{file}: missing {property.Name}");
            AssertJsonEquivalent(property.Value, value, $"{file}:{property.Name}");
        }

        foreach (var idField in new[] { "comment_id", "post_id", "user_id" })
        {
            if (actual.RootElement.TryGetProperty(idField, out var id))
                Assert.Equal(JsonValueKind.String, id.ValueKind);
        }
        if (actual.RootElement.TryGetProperty("creator_id", out var creator))
            Assert.Equal(JsonValueKind.Number, creator.ValueKind);

        // Re-deserializing the serialized form must also validate.
        Assert.Empty(Deserialize(file, serialized).Validate());
    }

    [Fact]
    public void Enriched_degraded_fixture_flags_spam_check_as_degraded()
    {
        var message = ContractJson.Deserialize<EnrichedCommentV1>(Read("enriched.valid.degraded.json"));
        Assert.True(message.SpamCheckDegraded);
        Assert.False(message.IsSpam);
    }

    [Fact]
    public void Seventeen_digit_ids_survive_without_precision_loss()
    {
        var message = ContractJson.Deserialize<EnrichedCommentV1>(Read("enriched.valid.json"));
        Assert.Equal("17841400455970147", message.CommentId);
        Assert.Contains("\"comment_id\":\"17841400455970147\"", ContractJson.Serialize(message), StringComparison.Ordinal);
    }

    [Fact]
    public void Non_utc_timestamp_is_rejected()
    {
        var json = Read("enriched.valid.json").Replace("2024-01-15T08:23:11Z", "2024-01-15T08:23:11+02:00", StringComparison.Ordinal);
        Assert.Throws<ContractViolationException>(() => ContractJson.Deserialize<EnrichedCommentV1>(json));
    }

    [Fact]
    public void Unknown_degraded_service_is_rejected()
    {
        var json = Read("enriched.valid.degraded.json").Replace("\"content\"]", "\"bogus\"]", StringComparison.Ordinal);
        Assert.Throws<ContractViolationException>(() => ContractJson.Deserialize<EnrichedCommentV1>(json));
    }

    [Fact]
    public void Malformed_json_is_rejected_with_json_inner_exception()
    {
        var ex = Assert.Throws<ContractViolationException>(() => ContractJson.Deserialize<EnrichedCommentV1>("{not json"));
        Assert.IsAssignableFrom<JsonException>(ex.InnerException);
    }

    [Fact]
    public void Dlq_create_truncates_error_message_and_keeps_payload_out_of_it()
    {
        var error = new InvalidOperationException(new string('x', 2000));
        var dlq = DlqMessageV1.Create("persist", error, KafkaTopics.Enriched, 1, 7, 4, "{\"text\":\"secret comment\"}");
        Assert.Equal(DlqMessageV1.MaxErrorMessageLength, dlq.ErrorMessage.Length);
        Assert.DoesNotContain("secret comment", dlq.ErrorMessage, StringComparison.Ordinal);
        Assert.Empty(dlq.Validate());
    }

    [Fact]
    public void Message_missing_a_required_field_is_rejected()
    {
        // A missing is_spam must never default to "not spam" (D5 safety rule).
        var json = Read("enriched.valid.json").Replace("\"is_spam\":false,", "", StringComparison.Ordinal);
        Assert.DoesNotContain("is_spam", json, StringComparison.Ordinal);
        Assert.Throws<ContractViolationException>(() => ContractJson.Deserialize<EnrichedCommentV1>(json));
    }

    [Fact]
    public void Message_with_an_unknown_field_is_rejected()
    {
        var json = Read("enriched.valid.json").Replace("{\"schema_version\"", "{\"unexpected\":1,\"schema_version\"", StringComparison.Ordinal);
        Assert.Throws<ContractViolationException>(() => ContractJson.Deserialize<EnrichedCommentV1>(json));
    }

    private static TheoryData<string> Fixtures(string marker)
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.GetFiles(FixtureDir, "*.json").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (name.Contains(marker, StringComparison.Ordinal)) data.Add(name);
        }
        return data;
    }

    private static string Read(string file) => File.ReadAllText(Path.Combine(FixtureDir, file));

    private static IValidatableContract Deserialize(string file, string json) => TopicOf(file) switch
    {
        "raw" => ContractJson.Deserialize<RawCommentV1>(json),
        "enriched" => ContractJson.Deserialize<EnrichedCommentV1>(json),
        "dlq" => ContractJson.Deserialize<DlqMessageV1>(json),
        var other => throw new InvalidOperationException($"No contract type for fixture prefix '{other}'"),
    };

    private static string SerializeAs(string file, IValidatableContract message) => TopicOf(file) switch
    {
        "raw" => ContractJson.Serialize((RawCommentV1)message),
        "enriched" => ContractJson.Serialize((EnrichedCommentV1)message),
        "dlq" => ContractJson.Serialize((DlqMessageV1)message),
        var other => throw new InvalidOperationException($"No contract type for fixture prefix '{other}'"),
    };

    private static string TopicOf(string file) => file[..file.IndexOf('.', StringComparison.Ordinal)];

    private static void AssertJsonEquivalent(JsonElement expected, JsonElement actual, string path)
    {
        switch (expected.ValueKind)
        {
            case JsonValueKind.Number:
                Assert.Equal(JsonValueKind.Number, actual.ValueKind);
                Assert.Equal(expected.GetDouble(), actual.GetDouble(), 9);
                break;
            case JsonValueKind.String when expected.TryGetDateTimeOffset(out var expectedTime) && LooksLikeTimestamp(expected.GetString()):
                Assert.True(actual.TryGetDateTimeOffset(out var actualTime), path);
                Assert.Equal(expectedTime, actualTime);
                break;
            case JsonValueKind.Array:
                Assert.Equal(JsonValueKind.Array, actual.ValueKind);
                Assert.Equal(expected.GetArrayLength(), actual.GetArrayLength());
                foreach (var (e, a) in expected.EnumerateArray().Zip(actual.EnumerateArray()))
                    AssertJsonEquivalent(e, a, path + "[]");
                break;
            case JsonValueKind.Object:
                Assert.Equal(JsonValueKind.Object, actual.ValueKind);
                foreach (var p in expected.EnumerateObject())
                {
                    Assert.True(actual.TryGetProperty(p.Name, out var v), $"{path}.{p.Name} missing");
                    AssertJsonEquivalent(p.Value, v, $"{path}.{p.Name}");
                }
                break;
            default:
                Assert.Equal(expected.ValueKind, actual.ValueKind);
                Assert.Equal(expected.ToString(), actual.ToString());
                break;
        }
    }

    private static bool LooksLikeTimestamp(string? value) => value is { Length: >= 20 } && value[4] == '-' && value.Contains('T', StringComparison.Ordinal);
}
