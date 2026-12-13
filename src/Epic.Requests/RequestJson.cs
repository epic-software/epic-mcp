using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Epic.Requests;

/// <summary>
/// Holds the JSON rules of the library: how an input is read and written, and how a receipt and a contract are
/// written as text.
/// </summary>
internal static class RequestJson
{
    /// <summary>
    /// Gets the rules for the input of a request type: camel-case names that match exactly, numbers only as
    /// numbers, no member the record does not declare, and no member written for a value that is absent.
    /// </summary>
    /// <remarks>
    /// The schema of a contract is generated with these rules and the input is read with them, so the two agree.
    /// </remarks>
    internal static JsonSerializerOptions Input { get; } = CreateInput();

    /// <summary>
    /// Writes one JSON document as compact text that a model reads.
    /// </summary>
    /// <remarks>
    /// The text is not placed in HTML, so only what JSON demands is escaped. An apostrophe or a letter outside ASCII
    /// stays as it is.
    /// </remarks>
    /// <param name="write">Writes the complete document once.</param>
    /// <returns>The JSON text.</returns>
    internal static string Write(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            write(writer);
            writer.Flush();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// Writes the effects of a request as the member <c>effects</c>, for a receipt and for what a store keeps of it.
    /// </summary>
    /// <param name="writer">The writer, inside an object.</param>
    /// <param name="effects">The effects.</param>
    internal static void WriteEffects(Utf8JsonWriter writer, IReadOnlyList<RequestEffect> effects)
    {
        writer.WriteStartArray("effects");
        foreach (RequestEffect effect in effects)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", effect.Kind);
            writer.WriteString("address", effect.Address);
            WriteOptional(writer, "previousRevision", effect.PreviousRevision);
            WriteOptional(writer, "revision", effect.Revision);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Writes a text member, or nothing when it has no value.
    /// </summary>
    /// <param name="writer">The writer, inside an object.</param>
    /// <param name="name">Name of the member.</param>
    /// <param name="value">The value, or <see langword="null"/> to leave the member out.</param>
    internal static void WriteOptional(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    private static JsonSerializerOptions CreateInput()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver()
        };
        options.MakeReadOnly();
        return options;
    }
}
