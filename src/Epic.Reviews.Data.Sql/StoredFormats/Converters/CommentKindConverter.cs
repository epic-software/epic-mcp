using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Reviews.Contracts.Comments;

namespace Epic.Reviews.Data.Sql.StoredFormats.Converters;

/// <summary>
/// Stores the kind of a provider comment as a fixed number.
/// </summary>
/// <remarks>The stored numbers are fixed here, so reordering the enum cannot change what a stored receipt means.</remarks>
internal sealed class CommentKindConverter : JsonConverter<CommentKind>
{
    /// <inheritdoc/>
    public override CommentKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int stored)
            ? stored switch
            {
                0 => CommentKind.General,
                1 => CommentKind.File,
                _ => throw new JsonException("Stored comment kind is not defined.")
            }
            : throw new JsonException("Stored comment kind is not a number.");

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, CommentKind value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value switch
        {
            CommentKind.General => 0,
            CommentKind.File => 1,
            _ => throw new JsonException("The comment kind is not defined.")
        });
    }
}
