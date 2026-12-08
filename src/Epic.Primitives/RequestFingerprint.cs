using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Epic.Primitives;

/// <summary>
/// Creates stable SHA-256 fingerprints of UTF-8 requests across persistence boundaries.
/// </summary>
public static class RequestFingerprint
{
    /// <summary>
    /// Encodes a SHA-256 digest in the retained uppercase hexadecimal form.
    /// </summary>
    public static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>
    /// Hashes a layout whose writer owns field names, order and version.
    /// </summary>
    public static string Write(Action<Utf8JsonWriter> write) => Convert.ToHexString(HashJson(write));

    /// <summary>
    /// Returns the 32-byte SHA-256 digest of a caller-owned JSON layout.
    /// </summary>
    public static byte[] HashJson(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
            writer.Flush();
        }

        return SHA256.HashData(buffer.WrittenSpan);
    }

    /// <summary>
    /// Hashes a versioned JSON shape with ordinal object keys and unchanged array order.
    /// </summary>
    public static string CanonicalJson(string version, JsonElement value) =>
        version + "/" + Write(writer => WriteCanonical(writer, value));

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in value.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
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
            default:
                value.WriteTo(writer);
                break;
        }
    }
}
