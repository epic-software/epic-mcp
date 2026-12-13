using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Epic.Requests;

/// <summary>
/// Computes the one fingerprint of a request, which tells a repeat from a request ID that is used again for
/// another request.
/// </summary>
/// <remarks>
/// <para>
/// The fingerprint is the version of its layout, a colon and the SHA-256 digest of the canonical form of the type,
/// the version, the target, the preconditions and the input. In the canonical form the members of an object are
/// ordered by name and an array keeps its order, so two requests that differ only in the order of their members
/// have one fingerprint. Absent preconditions count as none. The request ID is not part of it.
/// </para>
/// <para>
/// A stored fingerprint keeps the version of its layout, and a stored value is never computed again. A change of
/// the layout raises <see cref="Version"/>, and a request whose first send was stored under an older layout is then
/// refused as another request. A number is hashed as it was written, so <c>1</c> and <c>1.0</c> are two requests.
/// </para>
/// <para>
/// The layout names its members itself and does not take the names from <see cref="RequestEnvelope.Names"/>: a
/// member of a request that gets another name must not change the fingerprint of a request that is stored.
/// </para>
/// </remarks>
public static class RequestFingerprint
{
    /// <summary>
    /// The version of the layout that <see cref="Of"/> hashes.
    /// </summary>
    public const int Version = 1;

    /// <summary>
    /// Computes the fingerprint of a request.
    /// </summary>
    /// <param name="request">
    /// The request. The pipeline hands it over with the type as it is registered and the target as the request
    /// type writes it, so two spellings of one target have one fingerprint.
    /// </param>
    /// <returns>The version of the layout, a colon and the digest in uppercase hexadecimal, such as <c>v1:9F2C</c> followed by 60 more digits.</returns>
    public static string Of(RequestEnvelope request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", request.Type);
            writer.WriteNumber("version", request.Version);
            writer.WriteString("target", request.Target);
            writer.WritePropertyName("preconditions");
            if (request.Preconditions is { ValueKind: JsonValueKind.Object } preconditions)
            {
                WriteCanonical(writer, preconditions);
            }
            else
            {
                writer.WriteStartObject();
                writer.WriteEndObject();
            }

            writer.WritePropertyName("input");
            WriteCanonical(writer, request.Input);
            writer.WriteEndObject();
            writer.Flush();
        }

        return $"v{Version}:{Convert.ToHexString(SHA256.HashData(buffer.WrittenSpan))}";
    }

    // Object members are written in ordinal name order and arrays keep their order, so equal requests hash equally.
    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty member in value.EnumerateObject().OrderBy(member => member.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(member.Name);
                    WriteCanonical(writer, member.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in value.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }
}
