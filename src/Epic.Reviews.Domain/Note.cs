using Epic.Reviews.Domain.Code;

namespace Epic.Reviews.Domain;

/// <summary>
/// Retains a local annotation within its owning Finding.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. No provider, thread lifecycle or publication success is inferred.</remarks>
public sealed class Note
{
    /// <summary>
    /// Identifies the annotation within its Finding.
    /// </summary>
    public NoteId Id { get; }
    /// <summary>
    /// Identifies the owning Finding.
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
    /// Creates a Note for its owning Finding.
    /// </summary>
    /// <param name="id">Stable identity within the Finding.</param>
    /// <param name="findingId">Owning Finding.</param>
    /// <param name="body">Nonblank authored text, retained exactly.</param>
    /// <param name="createdAt">Original creation time and offset.</param>
    /// <param name="placement">Optional supplied code placement; admission is external.</param>
    /// <exception cref="ArgumentNullException">A required identity is null.</exception>
    /// <exception cref="ReviewRuleException">The body is absent.</exception>
    internal Note(NoteId id, FindingId findingId, string body, DateTimeOffset createdAt, CodeReference? placement = null)
        : this(id, findingId, body, createdAt, createdAt, placement) { }

    /// <summary>
    /// Restores retained Note state for aggregate validation.
    /// </summary>
    internal Note(NoteId id, FindingId findingId, string body, DateTimeOffset createdAt, DateTimeOffset updatedAt, CodeReference? placement)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        FindingId = findingId ?? throw new ArgumentNullException(nameof(findingId));
        Body = DomainGuard.Text(body, nameof(body));
        DomainGuard.Chronology(updatedAt, createdAt, nameof(updatedAt));
        CreatedAt = createdAt; UpdatedAt = updatedAt; Placement = placement;
    }

    /// <summary>
    /// Revises communication without rewriting concern content or its accepted basis.
    /// </summary>
    /// <param name="body">Nonblank exact replacement text.</param>
    /// <param name="updatedAt">Editing time, no earlier than UpdatedAt.</param>
    /// <param name="placement">Independent replacement placement; null clears it.</param>
    /// <returns>Replacement communication with the same identity and creation provenance.</returns>
    /// <exception cref="ReviewRuleException">The body is absent.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Time precedes the previous edit.</exception>
    internal Note Revise(string body, DateTimeOffset updatedAt, CodeReference? placement)
    {
        DomainGuard.Chronology(updatedAt, UpdatedAt, nameof(updatedAt));
        return new(Id, FindingId, body, CreatedAt, updatedAt, placement);
    }
}
