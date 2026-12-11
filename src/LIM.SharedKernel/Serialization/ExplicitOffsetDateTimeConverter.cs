using System.Text.Json;
using System.Text.Json.Serialization;

namespace LIM.SharedKernel.Serialization;

/// <summary>Принимает дату и время только с явно указанным UTC или смещением.</summary>
public sealed class ExplicitOffsetDateTimeConverter : JsonConverter<DateTimeOffset?>
{
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.String) throw new JsonException("Дата забора должна быть строкой ISO 8601.");
        var text = reader.GetString();
        var hasOffset = text is not null && (text.EndsWith('Z') ||
            text.Length >= 6 && (text[^6] is '+' or '-') && text[^3] == ':' &&
            char.IsAsciiDigit(text[^5]) && char.IsAsciiDigit(text[^4]) &&
            char.IsAsciiDigit(text[^2]) && char.IsAsciiDigit(text[^1]));
        if (!hasOffset || text is null || !text.Contains('T') || !reader.TryGetDateTimeOffset(out var value))
            throw new JsonException("Дата забора должна содержать время и явное UTC-смещение.");
        return value;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteStringValue(value.Value);
        else writer.WriteNullValue();
    }
}
