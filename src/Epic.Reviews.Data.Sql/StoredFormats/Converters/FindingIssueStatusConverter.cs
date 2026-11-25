using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Reviews.Contracts;

namespace Epic.Reviews.Data.Sql.StoredFormats.Converters;

/// <summary>
/// Stores the status inside an issue receipt under the same frozen names as the status column.
/// </summary>
/// <remarks>
/// Without this converter the receipt would take its names from the members of the enum, and a rename there
/// would change what is stored.
/// </remarks>
internal sealed class FindingIssueStatusConverter : JsonConverter<FindingIssueStatus>
{
    /// <inheritdoc/>
    public override FindingIssueStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Stored issue status is not text.");
        }

        try
        {
            return StoredIssueStatus.Read(reader.GetString()!);
        }
        catch (InvalidDataException error)
        {
            throw new JsonException(error.Message, error);
        }
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, FindingIssueStatus value, JsonSerializerOptions options) =>
        writer.WriteStringValue(StoredIssueStatus.Write(value));
}
