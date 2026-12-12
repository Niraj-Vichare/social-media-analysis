using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Enterprise.Shared.Contracts;

/// <summary>
/// Writes timestamps as ISO-8601 UTC with a trailing <c>Z</c> (TARGET_SPEC §4), e.g. <c>2026-12-12T10:00:01.25Z</c>.
/// Reading accepts any ISO-8601 offset; <see cref="ContractJson.RequireUtc"/> then rejects non-UTC values.
/// </summary>
public sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'";

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetDateTimeOffset();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.UtcDateTime.ToString(Format, CultureInfo.InvariantCulture));
}
