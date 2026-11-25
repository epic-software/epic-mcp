using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Reviews.Domain;

namespace Epic.Reviews.Data.Sql.StoredFormats.Converters;

/// <summary>
/// Stores every evidence list as a plain JSON array, whatever its element type.
/// </summary>
internal sealed class EvidenceListConverterFactory : JsonConverterFactory
{
    /// <inheritdoc/>
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(EvidenceList<>);

    /// <inheritdoc/>
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        Type converter = typeof(EvidenceListConverter<>).MakeGenericType(typeToConvert.GetGenericArguments());
        return (JsonConverter)Activator.CreateInstance(converter)!;
    }

    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "CreateConverter creates it by reflection, once per element type.")]
    private sealed class EvidenceListConverter<T> : JsonConverter<EvidenceList<T>>
        where T : notnull
    {
        /// <inheritdoc/>
        public override EvidenceList<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<T[]>(ref reader, options) ?? throw new JsonException("Evidence is missing."));

        /// <inheritdoc/>
        public override void Write(Utf8JsonWriter writer, EvidenceList<T> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ToArray(), options);
    }
}
