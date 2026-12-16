namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Retains classification and the ownership key used by field and relationship constraints.
/// </summary>
internal sealed class ConceptRow
{
    /// <summary>
    /// The identity of the concept. The key.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The domain that owns the concept.
    /// </summary>
    public required string DomainId { get; init; }

    /// <summary>
    /// The name of the concept as it was authored.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The key of the name, written by <see cref="Epic.Designer.Domain.DesignerNameKey"/>. Unique per domain.
    /// </summary>
    public required string NameKey { get; init; }

    /// <summary>
    /// The authored definition of the concept.
    /// </summary>
    public required string Definition { get; init; }

    /// <summary>
    /// The classification of the concept, or null while it is unclassified.
    /// </summary>
    public required string? Kind { get; init; }

    /// <summary>
    /// The authored notes on the concept.
    /// </summary>
    public required string Notes { get; init; }

    /// <summary>
    /// The review status of the concept.
    /// </summary>
    public required string ReviewStatus { get; init; }

    /// <summary>
    /// The version of the concept that guards against concurrent edits.
    /// </summary>
    public required long Version { get; init; }
}
