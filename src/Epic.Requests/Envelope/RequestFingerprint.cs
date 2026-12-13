using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Unicode;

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
/// <para>
/// Text that is not valid Unicode has no canonical form. JSON takes half of a surrogate pair as an escape inside a
/// string or a name, and the parser lets that and bytes that are not UTF-8 pass until the text is read. A request
/// with such text in its preconditions or its input has no fingerprint: <see cref="TryOf"/> says which member holds
/// it, and <see cref="Of"/> throws.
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
    /// <exception cref="JsonException">
    /// A string or a name in the preconditions or the input is not valid Unicode, so the request has no fingerprint.
    /// </exception>
    public static string Of(RequestEnvelope request) => TryOf(request, out string? fingerprint, out string? unreadable)
        ? fingerprint
        : throw new JsonException($"The request has no fingerprint, because its {unreadable} holds text that is not valid Unicode.");

    /// <summary>
    /// Computes the fingerprint of a request, or names the member of the request whose text has no canonical form.
    /// </summary>
    /// <param name="request">The request, as <see cref="Of"/> takes it.</param>
    /// <param name="fingerprint">The fingerprint, as <see cref="Of"/> returns it, or <see langword="null"/> for a request that has none.</param>
    /// <param name="unreadable">
    /// The member that holds text that is not valid Unicode, by its name in <see cref="RequestEnvelope.Names"/>:
    /// the preconditions or the input. <see langword="null"/> for a request that has a fingerprint.
    /// </param>
    /// <returns>
    /// True when the request has a fingerprint. False when a string or a name in its preconditions or its input
    /// holds half of a surrogate pair or bytes that are not UTF-8.
    /// </returns>
    public static bool TryOf(RequestEnvelope request, [NotNullWhen(true)] out string? fingerprint, [NotNullWhen(false)] out string? unreadable)
    {
        ArgumentNullException.ThrowIfNull(request);
        fingerprint = null;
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
                if (!TryWriteCanonical(writer, preconditions))
                {
                    unreadable = RequestEnvelope.Names.Preconditions;
                    return false;
                }
            }
            else
            {
                writer.WriteStartObject();
                writer.WriteEndObject();
            }

            writer.WritePropertyName("input");
            if (!TryWriteCanonical(writer, request.Input))
            {
                unreadable = RequestEnvelope.Names.Input;
                return false;
            }

            writer.WriteEndObject();
            writer.Flush();
        }

        fingerprint = $"v{Version}:{Convert.ToHexString(SHA256.HashData(buffer.WrittenSpan))}";
        unreadable = null;
        return true;
    }

    // Object members are written in ordinal name order and arrays keep their order, so equal requests hash equally.
    // False when a string or a name below the value is not valid Unicode. What was written until then is dropped by the caller.
    private static bool TryWriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var members = new List<(string Name, JsonElement Value)>();
                foreach (JsonProperty member in value.EnumerateObject())
                {
                    if (!TryReadName(member, out string? name))
                    {
                        return false;
                    }

                    members.Add((name, member.Value));
                }

                writer.WriteStartObject();
                foreach ((string name, JsonElement member) in members.OrderBy(member => member.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(name);
                    if (!TryWriteCanonical(writer, member))
                    {
                        return false;
                    }
                }

                writer.WriteEndObject();
                return true;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in value.EnumerateArray())
                {
                    if (!TryWriteCanonical(writer, item))
                    {
                        return false;
                    }
                }

                writer.WriteEndArray();
                return true;
            case JsonValueKind.String:
                return TryWriteText(writer, value);
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                return true;
            default:
                value.WriteTo(writer);
                return true;
        }
    }

    // System.Text.Json decodes the name of a member when it is read, and refuses text that is not valid Unicode only then.
    private static bool TryReadName(JsonProperty member, [NotNullWhen(true)] out string? name)
    {
        try
        {
            name = member.Name;
            return true;
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            name = null;
            return false;
        }
    }

    // The element writes the string itself, as it did in every fingerprint that is stored, so the bytes that are
    // hashed stay the same. Writing decodes the escapes of the string, and half of a surrogate pair is refused there.
    // Bytes that are not UTF-8 would be written as a replacement character and fail later, where the text is read.
    private static bool TryWriteText(Utf8JsonWriter writer, JsonElement text)
    {
        if (!Utf8.IsValid(JsonMarshal.GetRawUtf8Value(text)))
        {
            return false;
        }

        try
        {
            text.WriteTo(writer);
            return true;
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            return false;
        }
    }
}
