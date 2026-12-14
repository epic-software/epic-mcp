using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Defines the persisted identities used to recognize repeated Index requests.
/// </summary>
/// <remarks>
/// Every layout here is retained in the database. Changing a field name, the field order, the hash or its
/// hexadecimal form breaks the replay of requests that were stored before the change.
/// </remarks>
public static class IndexRequestFingerprint
{
    private const string DossierVersion = "index-dossier-v1";

    /// <summary>
    /// Encodes the SHA-256 digest of retained bytes in uppercase hexadecimal.
    /// </summary>
    /// <param name="bytes">The bytes of an upload or of a request layout.</param>
    /// <returns>Sixty-four uppercase hexadecimal characters.</returns>
    public static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>
    /// Hashes the normalized composition with the current version and stable field order.
    /// </summary>
    internal static string Dossier(DossierRevision revision)
    {
        JsonElement draft = JsonSerializer.SerializeToElement(PersistedDraft(revision), JsonSerializerOptions.Web);
        return DossierVersion + "/" + Write(writer => WriteCanonical(writer, draft));
    }

    /// <summary>
    /// Binds approval to the complete draft going to the host, including source order and authored text.
    /// </summary>
    internal static string OutgoingDraft(DossierDraft draft)
    {
        JsonElement outgoing = JsonSerializer.SerializeToElement(draft, JsonSerializerOptions.Web);
        return Write(writer => WriteCanonical(writer, outgoing));
    }

    /// <summary>
    /// Matches a retained draft from before the canonical layout was introduced.
    /// </summary>
    public static bool MatchesUnversionedDossier(string retainedHash, DossierRevision revision) =>
        retainedHash.Length == 64 && string.Equals(retainedHash, Digest(JsonSerializer.SerializeToUtf8Bytes(
            PersistedDraft(revision), JsonSerializerOptions.Web)), StringComparison.Ordinal);

    /// <summary>
    /// Writes the retained upload layout including the optional executive-summary suffix.
    /// </summary>
    public static string DossierSource(Guid? folderId, MarkdownDocument document, string digest, string? executiveSummary)
    {
        string requestHash = "upload/" + Write(writer =>
        {
            writer.WriteStartObject();
            if (folderId is { } folder)
            {
                writer.WriteString("folderId", folder);
            }
            else
            {
                writer.WriteNull("folderId");
            }

            writer.WriteString("originalFileName", document.OriginalFileName);
            writer.WriteString("title", document.Title);
            writer.WriteString("digest", digest);
            writer.WriteEndObject();
        });

        return executiveSummary is null
            ? requestHash
            : requestHash + "/" + Digest(Encoding.UTF8.GetBytes(executiveSummary));
    }

    /// <summary>
    /// Hashes a layout whose writer owns the field names, their order and the version.
    /// </summary>
    /// <param name="write">Writes the complete JSON layout once.</param>
    /// <returns>The digest of the written UTF-8 JSON in uppercase hexadecimal.</returns>
    internal static string Write(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
            writer.Flush();
        }

        return Digest(buffer.WrittenSpan);
    }

    // The order here is also the original unversioned byte layout. Never serialize a wire DTO
    // into a receipt. A display-only field added to a draft must not invalidate earlier retries.
    private static object PersistedDraft(DossierRevision revision) => new
    {
        DossierId = revision.Dossier.Id,
        revision.RevisionId,
        revision.ExpectedRevisionId,
        revision.Dossier.Title,
        revision.Dossier.Description,
        revision.Dossier.ExecutiveSummary,
        MainPage = Page(revision.MainPage),
        Subpages = revision.Subpages.Select(link => new RetainedLink(Page(link.Page), link.WhenToRead, link.ParentPageId)),
        SourceIds = revision.SourceIds.Select(id => id.Value),
        Statements = revision.Statements.Select(statement => new
        {
            Id = statement.StatementId,
            statement.RevisionId,
            Markdown = statement.Content,
            Sources = statement.SourceReferences.Select(source => new
            {
                source.Title,
                source.Publication,
                source.PublishedOn,
                source.Locator,
                DocumentId = source.DocumentId?.Value,
                source.PassageLocation,
                source.ExactPassage,
                source.RetrievedAt
            })
        })
    };

    private static object Page(DossierPage page) => new
    {
        page.Id,
        page.Title,
        Markdown = page.Content,
        Embeds = page.StatementEmbeds.Select(embed => new { StatementRevisionId = embed.RevisionId, Offset = embed.MarkdownOffset })
    };

    private sealed record RetainedLink(object Page, string WhenToRead,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ParentPageId);

    // Object members are written in ordinal name order and arrays keep their order, so equal drafts hash equally.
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
