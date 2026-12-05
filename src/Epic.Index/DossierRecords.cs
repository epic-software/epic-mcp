using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Epic.Index;

/// <summary>
/// Carries one complete edit so page order, links and sources become visible together.
/// </summary>
public sealed record DossierDraft(
    [property: Description("Dossier ID. For a new dossier, a new GUID you choose; for an edit, the dossierId from index_dossier_draft_read.")] Guid DossierId,
    [property: Description("New GUID that names this saved revision. Use a new one for every changed draft and the same one to retry an identical save.")] Guid RevisionId,
    [property: Description("For an edit, the revisionId returned by index_dossier_draft_read; null or omitted for a new dossier. A save against an older revision is refused.")] Guid? ExpectedRevisionId,
    [property: Description("Dossier title; required.")] string Title,
    [property: Description("Short description of the dossier; null or empty for none.")] string? Description,
    [property: Description("Executive summary shown above the main page; required.")] string ExecutiveSummary,
    [property: Description("Main page: the entry page of the dossier.")] DossierPageDraft MainPage,
    [property: Description("Subpages in reading order. Each names a page, when to read it and an optional parent subpage.")] DossierLinkDraft[] Subpages,
    [property: Description("Document IDs of uploaded Index documents the dossier attaches, from index_sources. Every document a statement cites must be listed.")] string[] SourceIds,
    [property: Description("Statements (claims with their sources) that pages embed; null means none. Every statement listed must be embedded by a page.")] DossierStatementDraft[]? Statements = null);

/// <summary>
/// Carries authored Markdown before statement expansion; null embeds mean no placements.
/// </summary>
public sealed record DossierPageDraft(
    [property: Description("Page ID: a GUID that stays the same across revisions of the page. Choose a new one for a new page.")] Guid Id,
    [property: Description("Page title.")] string Title,
    [property: Description("Authored Markdown of the page, without the text of embedded statements.")] string Markdown,
    [property: Description("Where statements are embedded in the Markdown; null means none.")] DossierEmbedDraft[]? Embeds = null);

/// <summary>
/// Places a subpage in input order under an optional parent; null means the dossier root.
/// </summary>
public sealed record DossierLinkDraft(
    [property: Description("The subpage.")] DossierPageDraft Page,
    [property: Description("Reading guidance: when a reader should open this page. Empty for none.")] string WhenToRead = "",
    [property: Description("Page ID of the parent subpage; null or omitted places the page at the top level.")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ParentPageId = null);

/// <summary>
/// Pins a statement revision at a zero-based UTF-16 insertion offset in the authored Markdown.
/// </summary>
public sealed record DossierEmbedDraft(
    [property: Description("Revision ID of the statement to embed, as listed in statements.")] Guid StatementRevisionId,
    [property: Description("Character position in the page Markdown where the statement text is inserted, counted from 0 in UTF-16 code units.")] int Offset);

/// <summary>
/// Supplies the exact wording and captured sources of a statement revision used by a page.
/// </summary>
public sealed record DossierStatementDraft(
    [property: Description("Statement ID: a GUID that stays the same across revisions of the statement.")] Guid Id,
    [property: Description("Revision ID of this wording of the statement. A changed wording needs a new revision ID.")] Guid RevisionId,
    [property: Description("Markdown text of the statement, inserted where a page embeds it.")] string Markdown,
    [property: Description("Sources that support the statement.")] SourceReferenceDraft[] Sources);

/// <summary>
/// Identifies a saved dossier revision without loading its pages or sources.
/// </summary>
public sealed record DossierEntry(
    [property: Description("Dossier ID. Pass it as dossierId to the dossier tools.")] Guid Id,
    [property: Description("ID of the current saved revision. Pass it as revisionId to read pages and sources of this revision.")] Guid RevisionId,
    [property: Description("Dossier title.")] string Title,
    [property: Description("Dossier description; empty when none is set.")] string Description);

/// <summary>
/// Pins navigation metadata and parent membership to the page revision selected by a dossier revision.
/// </summary>
public sealed record DossierLink(
    [property: Description("Page ID. Pass it as pageId to index_dossier_page_read.")] Guid PageId,
    [property: Description("ID of the page revision this dossier revision pins.")] Guid RevisionId,
    [property: Description("Page title.")] string Title,
    [property: Description("Reading guidance: when to open this page; empty when none is given.")] string WhenToRead,
    [property: Description("Page ID of the parent subpage, or null for a top-level subpage.")] Guid? ParentPageId,
    [property: Description("False when the page has no text and embeds no statement.")] bool HasContent = true);

/// <summary>
/// Describes an attached upload with its byte count and stored SHA-256 digest.
/// </summary>
public sealed record DossierSource(
    [property: Description("Document ID. Pass it as documentId to index_dossier_source_read.")] string Id,
    [property: Description("Filename the document was uploaded with.")] string OriginalFileName,
    [property: Description("Size of the uploaded file in bytes.")] long Size,
    [property: Description("SHA-256 digest of the uploaded bytes, as uppercase hexadecimal.")] string Digest);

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
