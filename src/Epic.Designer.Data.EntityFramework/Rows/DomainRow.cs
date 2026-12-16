namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Retains the authored domain independently of its mutable aggregate.
/// </summary>
internal sealed class DomainRow
{
    /// <summary>
    /// The identity of the domain. The key.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The workspace that owns the domain.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The name of the domain.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The authored purpose of the domain.
    /// </summary>
    public required string Purpose { get; init; }

    /// <summary>
    /// The authored description of what the domain covers.
    /// </summary>
    public required string Scope { get; init; }

    /// <summary>
    /// The authored description of what the domain leaves out.
    /// </summary>
    public required string Exclusions { get; init; }

    /// <summary>
    /// The authored notes on the domain.
    /// </summary>
    public required string Notes { get; init; }

    /// <summary>
    /// The review status of the domain.
    /// </summary>
    public required string ReviewStatus { get; init; }

    /// <summary>
    /// The version of the domain that guards against concurrent edits.
    /// </summary>
    public required long Version { get; init; }
}
