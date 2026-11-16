using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Reviews.Domain.Base;

namespace Epic.Reviews.Data.Sql.StoredFormats.Converters;

/// <summary>
/// Stores a chain of events as the plain JSON array of its steps.
/// </summary>
internal sealed class ChainOfEventsConverter : JsonConverter<ChainOfEvents>
{
    /// <inheritdoc/>
    public override ChainOfEvents Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(JsonSerializer.Deserialize<ChainOfEventsStep[]>(ref reader, options) ?? throw new JsonException("Chain is missing."));

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ChainOfEvents value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        JsonSerializer.Serialize(writer, value.Steps.ToArray(), options);
    }
}
