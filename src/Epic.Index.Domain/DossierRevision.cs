using System.Collections.Immutable;
using Epic.Primitives;

namespace Epic.Index.Domain;

/// <summary>
/// Freezes one complete dossier composition after its cross-page invariants hold.
/// </summary>
public sealed class DossierRevision
{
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
            throw new InputRuleException("A dossier revision ID is required.", nameof(revisionId));
        }

        if (expectedRevisionId == Guid.Empty)
        {
            throw new InputRuleException("An expected revision ID cannot be empty.", nameof(expectedRevisionId));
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
                throw new InputRuleException("Attach each valid source only once.", nameof(sourceIds));
            }
        }

        var claims = new Dictionary<Guid, StatementRevision>();
        foreach (StatementRevision statement in statements)
        {
            if (statement is null || statement.DossierId != dossier.Id || !claims.TryAdd(statement.RevisionId, statement))
            {
                throw new InputRuleException("Supply distinct statement revisions from this dossier.", nameof(statements));
            }

            if (statement.SourceReferences.Any(source => source.DocumentId is { } id && !sources.Contains(id)))
            {
                throw new InputRuleException("Attach the uploaded documents cited by the dossier.", nameof(sourceIds));
            }
        }

        Subpages = subpages.Select(link => link is null
            ? throw new InputRuleException("Subpages cannot contain null entries.", nameof(subpages))
            : new DossierPageLink(link.Page, link.WhenToRead, link.ParentPageId == mainPage.Id ? null : link.ParentPageId))
            .ToImmutableArray();
        var pageIds = new HashSet<Guid> { mainPage.Id };
        foreach (DossierPageLink link in Subpages)
        {
            if (!pageIds.Add(link.Page.Id))
            {
                throw new InputRuleException("Give the main page and each subpage distinct identities.", nameof(subpages));
            }
        }

        ValidateParents(Subpages, nameof(subpages));
        var usedClaims = new HashSet<Guid>();
        foreach (DossierPage page in Subpages.Select(link => link.Page).Prepend(mainPage))
        {
            foreach (StatementPlacement embed in page.StatementEmbeds)
            {
                if (!claims.ContainsKey(embed.RevisionId))
                {
                    throw new InputRuleException("Supply the exact statement revision for every embed.", nameof(statements));
                }

                usedClaims.Add(embed.RevisionId);
            }
        }

        if (usedClaims.Count != claims.Count)
        {
            throw new InputRuleException("Supply only statement revisions embedded by a page.", nameof(statements));
        }

        Dossier = dossier;
        RevisionId = revisionId;
        ExpectedRevisionId = expectedRevisionId;
        MainPage = mainPage;
        SourceIds = sources.OrderBy(source => source.Value, StringComparer.Ordinal).ToImmutableArray();
        Statements = claims.Values.OrderBy(statement => statement.RevisionId).ToImmutableArray();
        CreatedAt = createdAt;
    }

    private static void ValidateParents(ImmutableArray<DossierPageLink> links, string parameterName)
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
                    throw new InputRuleException("Choose a parent from this dossier's subpages.", parameterName);
                }

                if (!ancestors.Add(id))
                {
                    throw new InputRuleException("A page cannot be its own ancestor.", parameterName);
                }
            }

            checkedPages.UnionWith(ancestors);
        }
    }
}
