using System.Text;
using System.Text.Json;
using Epic.Index.Domain;
using Epic.Primitives;

namespace Epic.Index;

/// <summary>
/// Defines the persisted identities used to recognize repeated dossier requests.
/// </summary>
public static class IndexRequestFingerprint
{
    /// <summary>
    /// Hashes the normalized composition with the current version and stable field order.
    /// </summary>
    internal static string Dossier(DossierRevision revision) => RequestFingerprint.CanonicalJson("index-dossier-v1",
        JsonSerializer.SerializeToElement(DossierMapping.ToDraft(revision), JsonSerializerOptions.Web));

    /// <summary>
    /// Matches a retained draft from before the canonical layout was introduced.
    /// </summary>
    public static bool MatchesUnversionedDossier(string retainedHash, DossierRevision revision) =>
        retainedHash.Length == 64 && string.Equals(retainedHash, RequestFingerprint.Digest(JsonSerializer.SerializeToUtf8Bytes(
            DossierMapping.ToDraft(revision), JsonSerializerOptions.Web)), StringComparison.Ordinal);

    /// <summary>
    /// Writes the retained upload layout including the optional executive-summary suffix.
    /// </summary>
    public static string DossierSource(Guid? folderId, MarkdownDocument document, string digest, string? executiveSummary)
    {
        string requestHash = "upload/" + RequestFingerprint.Write(writer =>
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
            : requestHash + "/" + RequestFingerprint.Digest(Encoding.UTF8.GetBytes(executiveSummary));
    }
}
