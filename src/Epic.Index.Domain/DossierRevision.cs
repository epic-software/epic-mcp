using System.Collections.Immutable;

namespace Epic.Index.Domain;

/// <summary>
/// Freezes one complete dossier composition after its cross-page invariants hold.
/// </summary>
public sealed class DossierRevision
{
    /// <summary>
    /// The most subpages that a save may give one revision.
    /// </summary>
    /// <remarks>
    /// A save looks up and pins every page while it holds the write of its workspace. The save applies the bound, so a
    /// revision that was kept before it stays readable.
    /// </remarks>
    public const int MaximumSubpages = 1_000;

    /// <summary>
    /// The most citations that a save may give one revision: the sources of all its statements, each time it is listed.
    /// </summary>
    /// <remarks>
    /// Every quoted passage is looked for in the text of its document, which can be as large as a document may be. The
    /// save applies the bound, so a revision that was kept before it stays readable.
    /// </remarks>
    public const int MaximumCitations = 20_000;

    /// <summary>
    /// Keeps the admitted metadata with the composition it describes.
    /// </summary>
    public Dossier Dossier { get; }

    /// <summary>
    /// Reserves a save identity for idempotent persistence.
    /// </summary>
    public Guid RevisionId { get; }

    /// <summary>
    /// Carries the baseline that storage must compare atomically.
    /// </summary>
    public Guid? ExpectedRevisionId { get; }

    /// <summary>
    /// Keeps the entry page distinct from every navigation target.
    /// </summary>
    public DossierPage MainPage { get; }

    /// <summary>
    /// Preserves input order while freezing the validated parent map.
    /// </summary>
    public ImmutableArray<DossierPageLink> Subpages { get; }

    /// <summary>
    /// Keeps attached identities unique and in canonical order.
    /// </summary>
    public ImmutableArray<DocumentId> SourceIds { get; }

    /// <summary>
    /// Retains exactly the immutable claims used by this composition.
    /// </summary>
    public ImmutableArray<StatementRevision> Statements { get; }

    /// <summary>
    /// Carries the original save time through persistence retries.
    /// </summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// Prevents persistence from receiving a partially validated dossier.
    /// </summary>
    internal DossierRevision(Dossier dossier, Guid revisionId, Guid? expectedRevisionId, DossierPage mainPage,
        IEnumerable<DossierPageLink> subpages, IEnumerable<DocumentId> sourceIds,
        IEnumerable<StatementRevision> statements, DateTimeOffset createdAt)
    {
        if (revisionId == Guid.Empty)
        {
            throw new IndexRuleException("A dossier revision ID is required.", nameof(revisionId));
        }

        if (expectedRevisionId == Guid.Empty)
        {
            throw new IndexRuleException("An expected revision ID cannot be empty.", nameof(expectedRevisionId));
        }

        ArgumentNullException.ThrowIfNull(mainPage);
        ArgumentNullException.ThrowIfNull(subpages);
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(statements);
        var sources = new HashSet<DocumentId>();
        foreach (DocumentId sourceId in sourceIds)
        {
            if (sourceId is null || !sources.Add(sourceId))
            {
                throw new IndexRuleException("Attach each valid source only once.", nameof(sourceIds));
            }
        }

        var claims = new Dictionary<Guid, StatementRevision>();
        foreach (StatementRevision statement in statements)
        {
            if (statement is null || statement.DossierId != dossier.Id || !claims.TryAdd(statement.RevisionId, statement))
            {
                throw new IndexRuleException("Supply distinct statement revisions from this dossier.", nameof(statements));
            }

            if (statement.SourceReferences.Any(source => source.DocumentId is { } id && !sources.Contains(id)))
            {
                throw new IndexRuleException("Attach the uploaded documents cited by the dossier.", nameof(sourceIds));
            }
        }

        Subpages = subpages.Select(link => link is null
            ? throw new IndexRuleException("Subpages cannot contain null entries.", nameof(subpages))
            : new DossierPageLink(link.Page, link.WhenToRead, link.ParentPageId == mainPage.Id ? null : link.ParentPageId))
            .ToImmutableArray();
        var pageIds = new HashSet<Guid> { mainPage.Id };
        foreach (DossierPageLink link in Subpages)
        {
            if (!pageIds.Add(link.Page.Id))
            {
                throw new IndexRuleException("Give the main page and each subpage distinct identities.", nameof(subpages));
            }
        }

        ValidateParents(Subpages, nameof(subpages));
        var usedClaims = new HashSet<Guid>();
        foreach (DossierPage page in Subpages.Select(link => link.Page).Prepend(mainPage))
        {
            long placed = 0;
            foreach (StatementPlacement embed in page.StatementEmbeds)
            {
                if (!claims.TryGetValue(embed.RevisionId, out StatementRevision? claim))
                {
                    throw new IndexRuleException("Supply the exact statement revision for every embed.", nameof(statements));
                }

                usedClaims.Add(embed.RevisionId);
                placed += claim.Content.Length;
            }

            DossierPage.RequirePlacedText(placed, nameof(statements));
        }

        if (usedClaims.Count != claims.Count)
        {
            throw new IndexRuleException("Supply only statement revisions embedded by a page.", nameof(statements));
        }

        Dossier = dossier;
        RevisionId = revisionId;
        ExpectedRevisionId = expectedRevisionId;
        MainPage = mainPage;
        SourceIds = sources.OrderBy(source => source.Value, StringComparer.Ordinal).ToImmutableArray();
        Statements = claims.Values.OrderBy(statement => statement.RevisionId).ToImmutableArray();
        CreatedAt = createdAt;
    }

    private static void ValidateParents(ImmutableArray<DossierPageLink> links, string member)
    {
        var parents = links.ToDictionary(link => link.Page.Id, link => link.ParentPageId);
        var checkedPages = new HashSet<Guid>();
        foreach (Guid page in parents.Keys)
        {
            var ancestors = new HashSet<Guid>();
            for (Guid? current = page; current is { } id && !checkedPages.Contains(id);)
            {
                if (!parents.TryGetValue(id, out current))
                {
                    throw new IndexRuleException("Choose a parent from this dossier's subpages.", member);
                }

                if (!ancestors.Add(id))
                {
                    throw new IndexRuleException("A page cannot be its own ancestor.", member);
                }
            }

            checkedPages.UnionWith(ancestors);
        }
    }
}
