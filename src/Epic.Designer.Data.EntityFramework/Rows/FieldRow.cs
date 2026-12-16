namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Protects a concept's versioned field inventory.
/// </summary>
internal sealed class FieldRow
{
    /// <summary>
    /// The identity of the field. The key.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The domain that owns the concept of the field.
    /// </summary>
    public required string DomainId { get; init; }

    /// <summary>
    /// The concept the field belongs to.
    /// </summary>
    public required string ConceptId { get; init; }

    /// <summary>
    /// The name of the field as it was authored.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The key of the name, written by <see cref="Epic.Designer.Domain.DesignerNameKey"/>. Unique per concept.
    /// </summary>
    public required string NameKey { get; init; }

    /// <summary>
    /// The authored data type of the field.
    /// </summary>
    public required string DataType { get; init; }

    /// <summary>
    /// Whether the concept requires a value for the field.
    /// </summary>
    public required bool Required { get; init; }

    /// <summary>
    /// The authored notes on the field.
    /// </summary>
    public required string Notes { get; init; }

    /// <summary>
    /// The version of the field that guards against concurrent edits.
    /// </summary>
    public required long Version { get; init; }
}
