using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using Epic.Index;

namespace Epic.Index.Data.EntityFramework.StoredFormats;

/// <summary>
/// Lists the frozen name and position of every member that a stored Index document holds.
/// </summary>
/// <remarks>
/// Each stored name stands next to the member that holds its value, so renaming a contract member is a
/// compile error in this file until the pair is updated, and the stored name stays the same. A member
/// without an entry fails the first read or write instead of silently changing what is stored. A new
/// member must be optional in its type, or retained rows that lack it can no longer be read. Changing a
/// stored name or an order needs a migration of the retained rows and an update of the stored-format
/// test vectors.
/// </remarks>
internal static class StoredDocumentContract
{
    private static readonly Dictionary<Type, StoredMember[]> s_members = new()
    {
        [typeof(DossierEmbedDraft)] =
        [
            new("statementRevisionId", nameof(DossierEmbedDraft.StatementRevisionId)),
            new("offset", nameof(DossierEmbedDraft.Offset))
        ],
        [typeof(SourceReferenceDraft)] =
        [
            new("title", nameof(SourceReferenceDraft.Title)),
            new("publication", nameof(SourceReferenceDraft.Publication)),
            new("publishedOn", nameof(SourceReferenceDraft.PublishedOn)),
            new("locator", nameof(SourceReferenceDraft.Locator)),
            new("documentId", nameof(SourceReferenceDraft.DocumentId)),
            new("passageLocation", nameof(SourceReferenceDraft.PassageLocation)),
            new("exactPassage", nameof(SourceReferenceDraft.ExactPassage)),
            new("retrievedAt", nameof(SourceReferenceDraft.RetrievedAt))
        ],
        [typeof(UploadReceipt)] =
        [
            new("uploadId", nameof(UploadReceipt.UploadId)),
            new("destination", nameof(UploadReceipt.Destination)),
            new("documentId", nameof(UploadReceipt.DocumentId)),
            new("folderId", nameof(UploadReceipt.FolderId)),
            new("originalFileName", nameof(UploadReceipt.OriginalFileName)),
            new("size", nameof(UploadReceipt.Size))
        ],
        [typeof(IndexDestination)] =
        [
            new("workspaceId", nameof(IndexDestination.WorkspaceId)),
            new("shortKey", nameof(IndexDestination.ShortKey))
        ]
    };

    /// <summary>
    /// Applies the frozen names and their order to the serialization contract of one stored type.
    /// </summary>
    /// <param name="info">The contract that the serializer built from the members of the type.</param>
    /// <exception cref="InvalidOperationException">
    /// The type has no entry, one of its members has no stored name, or a listed member no longer exists.
    /// </exception>
    internal static void Pin(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        if (!s_members.TryGetValue(info.Type, out StoredMember[]? members))
        {
            throw new InvalidOperationException($"{info.Type.Name} has no stored document contract.");
        }

        var pinned = 0;
        foreach (JsonPropertyInfo property in info.Properties)
        {
            var member = (property.AttributeProvider as MemberInfo)?.Name ?? property.Name;
            var index = Array.FindIndex(members, candidate => candidate.Member == member);
            if (index < 0)
            {
                throw new InvalidOperationException($"{info.Type.Name}.{member} has no stored name.");
            }

            property.Name = members[index].Stored;
            property.Order = index;
            pinned++;
        }

        if (pinned != members.Length)
        {
            throw new InvalidOperationException($"{info.Type.Name} no longer has every member its stored document lists.");
        }
    }

    private sealed record StoredMember(string Stored, string Member);
}
