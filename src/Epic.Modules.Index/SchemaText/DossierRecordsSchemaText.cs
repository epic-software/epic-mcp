using Epic.Index;
using Epic.Mcp;

namespace Epic.Modules.Index.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Index/Dossiers/DossierRecords.cs</c>.
/// </summary>
internal static class DossierRecordsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (DossierDraft value) => value.DossierId, "Dossier ID. For a new dossier, a new GUID you choose; for an edit, the dossierId from index_dossier_draft_read." },
        { (DossierDraft value) => value.RevisionId, "New GUID that names this saved revision. Use a new one for every changed draft and the same one to retry an identical save." },
        { (DossierDraft value) => value.ExpectedRevisionId, "For an edit, the revisionId returned by index_dossier_draft_read; null or omitted for a new dossier. A save against an older revision is refused." },
        { (DossierDraft value) => value.Title, "Dossier title; required." },
        { (DossierDraft value) => value.Description, "Short description of the dossier; null or empty for none." },
        { (DossierDraft value) => value.ExecutiveSummary, "Executive summary shown above the main page; required." },
        { (DossierDraft value) => value.MainPage, "Main page: the entry page of the dossier." },
        { (DossierDraft value) => value.Subpages, "Subpages in reading order. Each names a page, when to read it and an optional parent subpage." },
        { (DossierDraft value) => value.SourceIds, "Document IDs of uploaded Index documents the dossier attaches, from index_sources. Every document a statement cites must be listed." },
        { (DossierDraft value) => value.Statements, "Statements (claims with their sources) that pages embed; null means none. Every statement listed must be embedded by a page." },

        { (DossierPageDraft value) => value.Id, "Page ID: a GUID that stays the same across revisions of the page. Choose a new one for a new page." },
        { (DossierPageDraft value) => value.Title, "Page title." },
        { (DossierPageDraft value) => value.Markdown, "Authored Markdown of the page, without the text of embedded statements." },
        { (DossierPageDraft value) => value.Embeds, "Where statements are embedded in the Markdown; null means none." },

        { (DossierLinkDraft value) => value.Page, "The subpage." },
        { (DossierLinkDraft value) => value.WhenToRead, "Reading guidance: when a reader should open this page. Empty for none." },
        { (DossierLinkDraft value) => value.ParentPageId, "Page ID of the parent subpage; null or omitted places the page at the top level." },

        { (DossierEmbedDraft value) => value.StatementRevisionId, "Revision ID of the statement to embed, as listed in statements." },
        { (DossierEmbedDraft value) => value.Offset, "Character position in the page Markdown where the statement text is inserted, counted from 0 in UTF-16 code units." },

        { (DossierStatementDraft value) => value.Id, "Statement ID: a GUID that stays the same across revisions of the statement." },
        { (DossierStatementDraft value) => value.RevisionId, "Revision ID of this wording of the statement. A changed wording needs a new revision ID." },
        { (DossierStatementDraft value) => value.Markdown, "Markdown text of the statement, inserted where a page embeds it." },
        { (DossierStatementDraft value) => value.Sources, "Sources that support the statement." },

        { (DossierEntry value) => value.Id, "Dossier ID. Pass it as dossierId to the dossier tools." },
        { (DossierEntry value) => value.RevisionId, "ID of the current saved revision. Pass it as revisionId to read pages and sources of this revision." },
        { (DossierEntry value) => value.Title, "Dossier title." },
        { (DossierEntry value) => value.Description, "Dossier description; empty when none is set." },

        { (DossierLink value) => value.PageId, "Page ID. Pass it as pageId to index_dossier_page_read." },
        { (DossierLink value) => value.RevisionId, "ID of the page revision this dossier revision pins." },
        { (DossierLink value) => value.Title, "Page title." },
        { (DossierLink value) => value.WhenToRead, "Reading guidance: when to open this page; empty when none is given." },
        { (DossierLink value) => value.ParentPageId, "Page ID of the parent subpage, or null for a top-level subpage." },
        { (DossierLink value) => value.HasContent, "False when the page has no text and embeds no statement." },

        { (DossierSource value) => value.Id, "Document ID. Pass it as documentId to index_dossier_source_read." },
        { (DossierSource value) => value.OriginalFileName, "Filename the document was uploaded with." },
        { (DossierSource value) => value.Size, "Size of the uploaded file in bytes." },
        { (DossierSource value) => value.Digest, "SHA-256 digest of the uploaded bytes, as uppercase hexadecimal." }
    };
}
