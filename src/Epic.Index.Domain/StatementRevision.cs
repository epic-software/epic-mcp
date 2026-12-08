using System.Collections.Immutable;
using Epic.Primitives;

namespace Epic.Index.Domain;

/// <summary>
/// Freezes the wording and evidence that dossier pages cite together.
/// </summary>
/// <remarks>
/// Source order and passage whitespace are preserved. An empty source list is allowed and does not
/// establish that the claim is verified. The supplied timestamp is retained without chronological validation.
/// </remarks>
public sealed class StatementRevision
{
    /// <summary>
    /// Pins a specific version of the claim.
    /// </summary>
    public Guid RevisionId { get; }

    /// <summary>
    /// Identifies the claim whose wording this revision preserves.
    /// </summary>
    public Guid StatementId { get; }

    /// <summary>
    /// Carries the scope needed to check dossier page placements.
    /// </summary>
    public Guid DossierId { get; }

    /// <summary>
    /// Preserves the claim as written in Markdown.
    /// </summary>
    public string Content { get; }

    /// <summary>
    /// Records when this version was saved.
    /// </summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// Keeps the source passages in citation order.
    /// </summary>
    public ImmutableArray<SourceReference> SourceReferences { get; }

    /// <summary>
    /// Snapshots a claim and its evidence for future citations.
    /// </summary>
    /// <param name="dossierId">The nonempty dossier identity that scopes reuse.</param>
    /// <param name="statementId">The nonempty identity shared by the claim's revisions.</param>
    /// <param name="content">Nonblank Markdown retained verbatim.</param>
    /// <param name="sourceReferences">The complete evidence sequence, without null entries.</param>
    /// <param name="createdAt">The caller-supplied save time.</param>
    /// <param name="revisionId">A nonempty reserved revision identity, or null to allocate one.</param>
    /// <exception cref="ArgumentNullException">Content or sources are null.</exception>
    /// <exception cref="InputRuleException">An identity, content or source entry is invalid.</exception>
    public StatementRevision(Guid dossierId, Guid statementId, string content,
        IEnumerable<SourceReference> sourceReferences, DateTimeOffset createdAt, Guid? revisionId = null)
    {
        if (dossierId == Guid.Empty)
        {
            throw new InputRuleException("A dossier ID is required.", nameof(dossierId));
        }

        if (statementId == Guid.Empty)
        {
            throw new InputRuleException("A statement ID is required.", nameof(statementId));
        }

        if (revisionId == Guid.Empty)
        {
            throw new InputRuleException("A revision ID is required.", nameof(revisionId));
        }

        InputRuleException.RequireText(content);
        ArgumentNullException.ThrowIfNull(sourceReferences);
        SourceReferences = sourceReferences.ToImmutableArray();
        if (SourceReferences.Any(reference => reference is null))
        {
            throw new InputRuleException("Source references cannot contain null entries.", nameof(sourceReferences));
        }

        RevisionId = revisionId ?? Guid.NewGuid();
        DossierId = dossierId;
        StatementId = statementId;
        Content = content;
        CreatedAt = createdAt;
    }
}
