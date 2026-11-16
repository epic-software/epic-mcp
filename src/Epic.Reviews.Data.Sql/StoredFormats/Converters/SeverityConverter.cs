using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Reviews.Domain;

namespace Epic.Reviews.Data.Sql.StoredFormats.Converters;

/// <summary>
/// Stores a severity with its original label, including labels the current scale no longer knows.
/// </summary>
internal sealed class SeverityConverter : JsonConverter<Severity>
{
    /// <inheritdoc/>
    public override Severity Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(StoredDocumentContract.ValueName, out JsonElement value)
            || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new JsonException("Stored severity is missing.");
        }

        return Severity.FromRetained(value.GetString()!);
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, Severity value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        writer.WriteString(StoredDocumentContract.ValueName, value.Value);
        writer.WriteEndObject();
    }
}
