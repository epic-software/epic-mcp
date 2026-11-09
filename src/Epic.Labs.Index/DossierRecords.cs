using System.Text.Json.Serialization;
using Epic.Labs.Index.Domain;

namespace Epic.Labs.Index;

/// <summary>
/// Carries one complete edit so page order, links and sources become visible together.
/// </summary>
internal sealed record DossierDraft(Guid DossierId, Guid RevisionId, Guid? ExpectedRevisionId, string Title, string? Description,
    string ExecutiveSummary, DossierPageDraft MainPage, DossierLinkDraft[] Subpages, string[] SourceIds, DossierStatementDraft[]? Statements = null);

internal sealed record DossierPageDraft(Guid Id, string Title, string Markdown, DossierEmbedDraft[]? Embeds = null);

internal sealed record DossierLinkDraft(DossierPageDraft Page, string WhenToRead = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ParentPageId = null);

internal sealed record DossierEmbedDraft(Guid StatementRevisionId, int Offset);

internal sealed record DossierStatementDraft(Guid Id, Guid RevisionId, string Markdown, SourceReference[] Sources);

internal sealed record DossierEntry(Guid Id, Guid RevisionId, string Title, string Description);

internal sealed record DossierLink(Guid PageId, Guid RevisionId, string Title, string WhenToRead, Guid? ParentPageId, bool HasContent = true);

internal sealed record DossierSource(string Id, string OriginalFileName, long Size, string Digest);

internal sealed record DossierPageSnapshot(Guid Id, Guid RevisionId, string Title, string Markdown, DossierEmbedDraft[] Embeds);

internal sealed record DossierOutline(DossierEntry Dossier, string ExecutiveSummary, DossierPageSnapshot MainPage, DossierLink[] Subpages, DossierSource[] Sources,
    DossierStatementDraft[] Statements);

internal sealed record DossierPageRead(Guid Id, Guid RevisionId, string Title, string Markdown, DossierStatementDraft[] Statements);

internal sealed record DossierRead(DossierEntry Dossier, string ExecutiveSummary, DossierPageRead MainPage, DossierLink[] Subpages, DossierSource[] Sources);
