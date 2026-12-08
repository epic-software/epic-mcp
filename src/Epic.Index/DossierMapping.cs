using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Translates editor inputs while leaving composition policy with the dossier.
/// </summary>
internal static class DossierMapping
{
    /// <summary>
    /// Converts mutable request arrays before the domain freezes and validates the composition.
    /// </summary>
    internal static DossierRevision ToDomain(DossierDraft draft, DateTimeOffset createdAt)
    {
        IndexRuleException.RequireValue(draft);
        IndexRuleException.RequireValue(draft.SourceIds);
        IndexRuleException.RequireValue(draft.Subpages);
        if (draft.ExecutiveSummary is null)
        {
            throw new IndexRuleException("An executive summary is required.", nameof(draft.ExecutiveSummary));
        }

        var dossier = Dossier.Create(draft.DossierId, draft.Title?.Trim()!, draft.Description ?? "", draft.ExecutiveSummary);
        IEnumerable<StatementRevision> statements = (draft.Statements ?? []).Select(statement =>
        {
            IndexRuleException.RequireValue(statement);
            IndexRuleException.RequireValue(statement.Sources);
            return new StatementRevision(dossier.Id, statement.Id, statement.Markdown, statement.Sources.Select(source =>
            {
                IndexRuleException.RequireValue(source);
                return source.ToDomain();
            }), createdAt, statement.RevisionId);
        });
        IEnumerable<DossierPageLink> links = draft.Subpages.Select(link =>
        {
            IndexRuleException.RequireValue(link);
            return new DossierPageLink(ToDomain(link.Page), link.WhenToRead, link.ParentPageId);
        });
        return dossier.Compose(draft.RevisionId, draft.ExpectedRevisionId, ToDomain(draft.MainPage), links,
            draft.SourceIds.Select(id => IndexDocuments.AdmitId(id, nameof(draft.SourceIds))), statements, createdAt);
    }

    /// <summary>
    /// Hashes the admitted values rather than caller-owned mutable arrays.
    /// </summary>
    internal static DossierDraft ToDraft(DossierRevision revision) =>
        new(revision.Dossier.Id, revision.RevisionId, revision.ExpectedRevisionId,
            revision.Dossier.Title, revision.Dossier.Description, revision.Dossier.ExecutiveSummary,
            ToDraft(revision.MainPage), revision.Subpages.Select(link =>
                new DossierLinkDraft(ToDraft(link.Page), link.WhenToRead, link.ParentPageId)).ToArray(),
            revision.SourceIds.Select(id => id.Value).ToArray(),
            revision.Statements.Select(statement => new DossierStatementDraft(statement.StatementId, statement.RevisionId,
                statement.Content, statement.SourceReferences.Select(SourceReferenceDraft.FromDomain).ToArray())).ToArray());

    private static DossierPage ToDomain(DossierPageDraft page)
    {
        IndexRuleException.RequireValue(page);
        IndexRuleException.RequireValue(page.Markdown);
        return new(page.Id, page.Title, page.Markdown, (page.Embeds ?? []).Select(embed =>
        {
            IndexRuleException.RequireValue(embed);
            return new StatementPlacement(embed.StatementRevisionId, embed.Offset);
        }));
    }

    private static DossierPageDraft ToDraft(DossierPage page) =>
        new(page.Id, page.Title, page.Content, page.StatementEmbeds.Select(embed =>
            new DossierEmbedDraft(embed.RevisionId, embed.MarkdownOffset)).ToArray());
}
