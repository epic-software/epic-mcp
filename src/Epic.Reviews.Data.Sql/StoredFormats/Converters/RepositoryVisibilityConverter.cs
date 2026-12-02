using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Reviews.Contracts.Issues;

namespace Epic.Reviews.Data.Sql.StoredFormats.Converters;

/// <summary>
/// Stores the confirmed visibility inside an issue receipt under frozen names.
/// </summary>
/// <remarks>
/// Without this converter the receipt would take its names from the members of the enum, and a rename there
/// would change what is stored.
/// </remarks>
internal sealed class RepositoryVisibilityConverter : JsonConverter<RepositoryVisibility>
{
    /// <inheritdoc/>
    public override RepositoryVisibility Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Stored repository visibility is not text.");
        }

        try
        {
            return StoredRepositoryVisibility.Read(reader.GetString()!);
        }
        catch (InvalidDataException error)
        {
            throw new JsonException(error.Message, error);
        }
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, RepositoryVisibility value, JsonSerializerOptions options) =>
        writer.WriteStringValue(StoredRepositoryVisibility.Write(value));
}
