using Epic.Domain.Reviews.Code;

namespace Epic.Domain.Reviews;

/// <summary>
/// Keeps local communication editing independent of Finding evidence and external publication.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. No provider, thread lifecycle or publication success is inferred.</remarks>
public sealed class Remark
{
    /// <summary>
    /// Preserves independent communication identity.
    /// </summary>
    public RemarkId Id { get; }
    /// <summary>
    /// References the concern being communicated.
    /// </summary>
    public FindingId FindingId { get; }
    /// <summary>
    /// Retains exact authored communication text.
    /// </summary>
    public string Body { get; }
    /// <summary>
    /// Retains independently supplied placement; null allows an unplaced communication.
    /// </summary>
    public CodeReference? Placement { get; }
    /// <summary>
    /// Preserves original creation time and offset.
    /// </summary>
    public DateTimeOffset CreatedAt { get; }
    /// <summary>
    /// Preserves the latest local editing time and offset.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; }

    /// <summary>
    /// Establishes communication without fabricating publication state.
    /// </summary>
    /// <param name="id">Stable independent identity.</param>
    /// <param name="findingId">Concern being communicated.</param>
    /// <param name="body">Nonblank authored text, retained exactly.</param>
    /// <param name="createdAt">Original creation time and offset.</param>
    /// <param name="placement">Optional supplied code placement; admission is external.</param>
    /// <exception cref="ArgumentException">A required identity or body is absent.</exception>
    public Remark(RemarkId id, FindingId findingId, string body, DateTimeOffset createdAt, CodeReference? placement = null)
        : this(id, findingId, body, createdAt, createdAt, placement) { }

    private Remark(RemarkId id, FindingId findingId, string body, DateTimeOffset createdAt, DateTimeOffset updatedAt, CodeReference? placement)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        FindingId = findingId ?? throw new ArgumentNullException(nameof(findingId));
        Body = DomainGuard.Text(body, nameof(body));
        CreatedAt = createdAt; UpdatedAt = updatedAt; Placement = placement;
    }

    /// <summary>
    /// Revises communication without rewriting concern content or its accepted basis.
    /// </summary>
    /// <param name="body">Nonblank exact replacement text.</param>
    /// <param name="updatedAt">Editing time, no earlier than UpdatedAt.</param>
    /// <param name="placement">Independent replacement placement; null clears it.</param>
    /// <returns>Replacement communication with the same identity and creation provenance.</returns>
    /// <exception cref="ArgumentException">The body is absent.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Time precedes the previous edit.</exception>
    public Remark Revise(string body, DateTimeOffset updatedAt, CodeReference? placement = null)
    {
        DomainGuard.Chronology(updatedAt, UpdatedAt, nameof(updatedAt));
        return new(Id, FindingId, body, CreatedAt, updatedAt, placement);
    }
}
