using System.Collections.Immutable;

namespace Epic.Index.Domain;

/// <summary>
/// Freezes the wording and evidence that a recording can cite together.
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
    /// Carries the scope needed to check recording embeds.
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
    internal StatementRevision(Guid dossierId, Guid statementId, string content,
        IEnumerable<SourceReference> sourceReferences, DateTimeOffset createdAt, Guid? revisionId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        ArgumentNullException.ThrowIfNull(sourceReferences);
        SourceReferences = sourceReferences.ToImmutableArray();
        if (SourceReferences.Any(reference => reference is null))
            throw new ArgumentException("Source references cannot contain null entries.", nameof(sourceReferences));

        RevisionId = revisionId ?? Guid.NewGuid();
        DossierId = dossierId;
        StatementId = statementId;
        Content = content;
        CreatedAt = createdAt;
    }
}
