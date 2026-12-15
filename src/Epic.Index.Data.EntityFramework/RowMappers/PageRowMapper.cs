using Epic.Index;
using Epic.Index.Data.EntityFramework.Rows;
using Epic.Index.Data.EntityFramework.StoredFormats;
using Epic.Index.Domain;

namespace Epic.Index.Data.EntityFramework.RowMappers;

/// <summary>
/// Maps dossier pages to rows and stored page revisions back to snapshots.
/// </summary>
/// <remarks>The functions hold no state and are safe from any thread.</remarks>
internal static class PageRowMapper
{
    /// <summary>
    /// Lists the statement placements of a page in the shape its row stores.
    /// </summary>
    /// <param name="page">The admitted page.</param>
    /// <returns>One placement per embedded statement, in the order of the page.</returns>
    internal static DossierEmbedDraft[] ToEmbeds(DossierPage page) =>
        page.StatementEmbeds.Select(embed => new DossierEmbedDraft(embed.RevisionId, embed.MarkdownOffset)).ToArray();

    /// <summary>
    /// Writes the identity of a page as the row that reserves it for its dossier.
    /// </summary>
    /// <param name="pageId">The identity of the page.</param>
    /// <param name="dossierRowId">The dossier that owns the page.</param>
    /// <param name="workspaceId">The workspace of the dossier.</param>
    /// <returns>A new row.</returns>
    internal static DossierRecordingRow ToRow(Guid pageId, Guid dossierRowId, Guid workspaceId) => new()
    {
        RecordingId = pageId,
        DossierRowId = dossierRowId,
        WorkspaceId = workspaceId
    };

    /// <summary>
    /// Writes the content of a page as a new revision row.
    /// </summary>
    /// <param name="page">The admitted page.</param>
    /// <param name="dossierRowId">The dossier that owns the page.</param>
    /// <param name="revisionId">The identity of the new revision.</param>
    /// <param name="embeds">The statement placements of the page, from <see cref="ToEmbeds"/>.</param>
    /// <param name="createdAt">The time of the save.</param>
    /// <returns>A new row that holds the placements as a stored document.</returns>
    internal static DossierRecordingRevisionRow ToRevisionRow(DossierPage page, Guid dossierRowId, Guid revisionId,
        DossierEmbedDraft[] embeds, DateTimeOffset createdAt) => new()
        {
            DossierRowId = dossierRowId,
            RecordingRevisionId = revisionId,
            RecordingId = page.Id,
            Title = page.Title,
            Markdown = page.Content,
            Embeds = StoredDocuments.Write(embeds),
            CreatedAtUtc = createdAt
        };

    /// <summary>
    /// Reads a stored page revision as the snapshot callers get.
    /// </summary>
    /// <param name="page">The stored page revision.</param>
    /// <returns>The page with its unexpanded Markdown and statement placements.</returns>
    /// <exception cref="InvalidDataException">The stored placements are the JSON null or hold an empty entry.</exception>
    /// <exception cref="System.Text.Json.JsonException">The stored placements are not JSON of the expected shape.</exception>
    internal static DossierPageSnapshot ToSnapshot(DossierRecordingRevisionRow page)
    {
        DossierEmbedDraft[] embeds = StoredDocuments.ReadList<DossierEmbedDraft>(page.Embeds);
        try
        {
            _ = new DossierPage(page.RecordingId, page.Title, page.Markdown, embeds.Select(embed => new StatementPlacement(embed.StatementRevisionId, embed.Offset)));
        }
        // A stored page that breaks a page rule, or holds a null where the page needs a value, is corrupt data.
        catch (Exception error) when (error is IndexRuleException or ArgumentException)
        {
            throw new InvalidDataException("A stored dossier page no longer satisfies its Markdown placement rules.", error);
        }

        return new(page.RecordingId, page.RecordingRevisionId, page.Title, page.Markdown, embeds);
    }
}
