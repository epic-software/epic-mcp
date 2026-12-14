using System.Text.Json.Serialization;

namespace Epic.Index;

/// <summary>
/// Carries one complete edit so page order, links and sources become visible together.
/// </summary>
/// <param name="DossierId">Dossier ID: a new GUID for a new dossier, the existing ID for an edit.</param>
/// <param name="RevisionId">New GUID that names this saved revision. Use a new one for every changed draft and the same one to retry an identical save.</param>
/// <param name="ExpectedRevisionId">For an edit, the revision ID the draft was read at; null for a new dossier. A save against an older revision is refused.</param>
/// <param name="Title">Dossier title; required.</param>
/// <param name="Description">Short description of the dossier; null or empty for none.</param>
/// <param name="ExecutiveSummary">Executive summary shown above the main page; required.</param>
/// <param name="MainPage">Main page: the entry page of the dossier.</param>
/// <param name="Subpages">Subpages in reading order. Each names a page, when to read it and an optional parent subpage.</param>
/// <param name="SourceIds">Document IDs of uploaded Index documents the dossier attaches. Every document a statement cites must be listed.</param>
/// <param name="Statements">Statements (claims with their sources) that pages embed; null means none. Every statement listed must be embedded by a page.</param>
public sealed record DossierDraft(
    Guid DossierId,
    Guid RevisionId,
    Guid? ExpectedRevisionId,
    string Title,
    string? Description,
    string ExecutiveSummary,
    DossierPageDraft MainPage,
    DossierLinkDraft[] Subpages,
    string[] SourceIds,
    DossierStatementDraft[]? Statements = null);

/// <summary>
/// Carries authored Markdown before statement expansion; null embeds mean no placements.
/// </summary>
/// <param name="Id">Page ID: a GUID that stays the same across revisions of the page. Choose a new one for a new page.</param>
/// <param name="Title">Page title.</param>
/// <param name="Markdown">Authored Markdown of the page, without the text of embedded statements.</param>
/// <param name="Embeds">Where statements are embedded in the Markdown; null means none.</param>
public sealed record DossierPageDraft(Guid Id, string Title, string Markdown, DossierEmbedDraft[]? Embeds = null);

/// <summary>
/// Places a subpage in input order under an optional parent; null means the dossier root.
/// </summary>
/// <param name="Page">The subpage.</param>
/// <param name="WhenToRead">Reading guidance: when a reader should open this page. Empty for none.</param>
/// <param name="ParentPageId">Page ID of the parent subpage; null or omitted places the page at the top level.</param>
public sealed record DossierLinkDraft(
    DossierPageDraft Page,
    string WhenToRead = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ParentPageId = null);

/// <summary>
/// Pins a statement revision at a zero-based UTF-16 insertion offset in the authored Markdown.
/// </summary>
/// <remarks>
/// JSON without the offset is refused: read as its default, it would place the statement at the start of the page.
/// </remarks>
/// <param name="StatementRevisionId">Revision ID of the statement to embed, as listed in statements.</param>
/// <param name="Offset">Character position in the page Markdown where the statement text is inserted, counted from 0 in UTF-16 code units.</param>
public sealed record DossierEmbedDraft(Guid StatementRevisionId, [property: JsonRequired] int Offset);

/// <summary>
/// Supplies the exact wording and captured sources of a statement revision used by a page.
/// </summary>
/// <param name="Id">Statement ID: a GUID that stays the same across revisions of the statement.</param>
/// <param name="RevisionId">Revision ID of this wording of the statement. A changed wording needs a new revision ID.</param>
/// <param name="Markdown">Markdown text of the statement, inserted where a page embeds it.</param>
/// <param name="Sources">Sources that support the statement.</param>
public sealed record DossierStatementDraft(Guid Id, Guid RevisionId, string Markdown, SourceReferenceDraft[] Sources);

/// <summary>
/// Identifies a saved dossier revision without loading its pages or sources.
/// </summary>
/// <param name="Id">Dossier ID.</param>
/// <param name="RevisionId">ID of the current saved revision.</param>
/// <param name="Title">Dossier title.</param>
/// <param name="Description">Dossier description; empty when none is set.</param>
public sealed record DossierEntry(Guid Id, Guid RevisionId, string Title, string Description)
{
    /// <summary>
    /// Orders complete lists the same way after a local read or a paged remote read.
    /// </summary>
    public static DossierEntry[] InTitleOrder(IEnumerable<DossierEntry> entries) =>
        [.. entries.OrderBy(static entry => entry.Title, StringComparer.Ordinal).ThenBy(static entry => entry.Id)];
}

/// <summary>
/// Pins navigation metadata and parent membership to the page revision selected by a dossier revision.
/// </summary>
/// <param name="PageId">Page ID.</param>
/// <param name="RevisionId">ID of the page revision this dossier revision pins.</param>
/// <param name="Title">Page title.</param>
/// <param name="WhenToRead">Reading guidance: when to open this page; empty when none is given.</param>
/// <param name="ParentPageId">Page ID of the parent subpage, or null for a top-level subpage.</param>
/// <param name="HasContent">False when the page has no text and embeds no statement.</param>
public sealed record DossierLink(
    Guid PageId,
    Guid RevisionId,
    string Title,
    string WhenToRead,
    Guid? ParentPageId,
    bool HasContent = true);

/// <summary>
/// Describes an attached upload with its byte count and stored SHA-256 digest.
/// </summary>
/// <param name="Id">Document ID.</param>
/// <param name="OriginalFileName">Filename the document was uploaded with.</param>
/// <param name="Size">Size of the uploaded file in bytes.</param>
/// <param name="Digest">SHA-256 digest of the uploaded bytes, as uppercase hexadecimal.</param>
public sealed record DossierSource(string Id, string OriginalFileName, long Size, string Digest);

/// <summary>
/// Retains unexpanded Markdown and placements so a saved page can be rendered or edited consistently.
/// </summary>
public sealed record DossierPageSnapshot(Guid Id, Guid RevisionId, string Title, string Markdown, DossierEmbedDraft[] Embeds);

/// <summary>
/// Reads one composition with its main page, ordered navigation, sources and pinned claims.
/// </summary>
public sealed record DossierOutline(DossierEntry Dossier, string ExecutiveSummary, DossierPageSnapshot MainPage, DossierLink[] Subpages, DossierSource[] Sources,
    DossierStatementDraft[] Statements);

/// <summary>
/// Returns page Markdown with claims expanded while retaining their captured evidence.
/// </summary>
public sealed record DossierPageRead(Guid Id, Guid RevisionId, string Title, string Markdown, DossierStatementDraft[] Statements);

/// <summary>
/// Returns a dossier entry view pinned to one saved composition.
/// </summary>
public sealed record DossierRead(DossierEntry Dossier, string ExecutiveSummary, DossierPageRead MainPage, DossierLink[] Subpages, DossierSource[] Sources);
