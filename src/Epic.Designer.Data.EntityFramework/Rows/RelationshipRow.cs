namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Keeps one role unique to its source within the domain.
/// </summary>
internal sealed class RelationshipRow
{
    /// <summary>
    /// The domain that owns both concepts of the relationship. Part of the key.
    /// </summary>
    public required string DomainId { get; init; }

    /// <summary>
    /// The concept the relationship starts from. Part of the key.
    /// </summary>
    public required string SourceId { get; init; }

    /// <summary>
    /// The role the target plays for the source. Part of the key.
    /// </summary>
    public required string Role { get; init; }

    /// <summary>
    /// The concept the relationship points to.
    /// </summary>
    public required string TargetId { get; init; }

    /// <summary>
    /// The kind of relationship. Stored as Contains or References.
    /// </summary>
    public required string Kind { get; init; }

    /// <summary>
    /// The version of the relationship that a replacement or a removal must name.
    /// </summary>
    public required long Version { get; init; }
}
