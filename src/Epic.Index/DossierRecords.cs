using System.Text.Json.Serialization;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Carries one complete edit so page order, links and sources become visible together.
/// </summary>
public sealed record DossierDraft(Guid DossierId, Guid RevisionId, Guid? ExpectedRevisionId, string Title, string? Description,
    string ExecutiveSummary, DossierPageDraft MainPage, DossierLinkDraft[] Subpages, string[] SourceIds, DossierStatementDraft[]? Statements = null);

/// <summary>
/// Carries authored Markdown before statement expansion; null embeds mean no placements.
/// </summary>
public sealed record DossierPageDraft(Guid Id, string Title, string Markdown, DossierEmbedDraft[]? Embeds = null);

/// <summary>
/// Places a subpage in input order under an optional parent; null means the dossier root.
/// </summary>
public sealed record DossierLinkDraft(DossierPageDraft Page, string WhenToRead = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ParentPageId = null);

/// <summary>
/// Pins a statement revision at a zero-based UTF-16 insertion offset in the authored Markdown.
/// </summary>
public sealed record DossierEmbedDraft(Guid StatementRevisionId, int Offset);

/// <summary>
/// Supplies the exact wording and captured sources of a statement revision used by a page.
/// </summary>
public sealed record DossierStatementDraft(Guid Id, Guid RevisionId, string Markdown, SourceReference[] Sources);

/// <summary>
/// Identifies a saved dossier revision without loading its pages or sources.
/// </summary>
public sealed record DossierEntry(Guid Id, Guid RevisionId, string Title, string Description);

/// <summary>
/// Pins navigation metadata and parent membership to the page revision selected by a dossier revision.
/// </summary>
public sealed record DossierLink(Guid PageId, Guid RevisionId, string Title, string WhenToRead, Guid? ParentPageId, bool HasContent = true);

/// <summary>
/// Describes an attached upload with its byte count and stored SHA-256 digest.
/// </summary>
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
