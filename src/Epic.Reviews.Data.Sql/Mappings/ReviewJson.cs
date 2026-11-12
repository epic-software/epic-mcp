using Epic.Reviews;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Restores immutable evidence through its validating constructors.
/// </summary>
internal static class ReviewJson
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    /// <summary>
    /// Retains the domain value without coupling storage to a transport payload.
    /// </summary>
    internal static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    /// <summary>
    /// Rejects missing stored values before aggregate materialization.
    /// </summary>
    internal static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options)
        ?? throw new InvalidDataException("Stored review evidence is missing.");

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new EvidenceListConverterFactory());
        options.Converters.Add(new ChainConverter());
        options.Converters.Add(new SeverityConverter());
        return options;
    }

    private sealed class EvidenceListConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(EvidenceList<>);
        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(EvidenceConverter<>).MakeGenericType(type.GetGenericArguments()))!;
    }

    private sealed class EvidenceConverter<T> : JsonConverter<EvidenceList<T>> where T : notnull
    {
        public override EvidenceList<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<T[]>(ref reader, options) ?? throw new JsonException("Evidence is missing."));
        public override void Write(Utf8JsonWriter writer, EvidenceList<T> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ToArray(), options);
    }

    private sealed class SeverityConverter : JsonConverter<Severity>
    {
        public override Severity Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            if (!document.RootElement.TryGetProperty(nameof(Severity.Value), out var value) ||
                value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
                throw new JsonException("Stored severity is missing.");
            return Severity.FromRetained(value.GetString()!);
        }

        public override void Write(Utf8JsonWriter writer, Severity value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString(nameof(Severity.Value), value.Value);
            writer.WriteEndObject();
        }
    }

    private sealed class ChainConverter : JsonConverter<ChainOfEvents>
    {
        public override ChainOfEvents Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<ChainOfEventsStep[]>(ref reader, options) ?? throw new JsonException("Chain is missing."));
        public override void Write(Utf8JsonWriter writer, ChainOfEvents value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.Steps.ToArray(), options);
    }
}
