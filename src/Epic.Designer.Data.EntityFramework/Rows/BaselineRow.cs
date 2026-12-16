namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Pins the inspected object under the update's source identity.
/// </summary>
internal sealed class BaselineRow
{
    /// <summary>
    /// The implementation update the baseline belongs to. The key.
    /// </summary>
    public required Guid ImplementationUpdateId { get; init; }

    /// <summary>
    /// The Git repository source that was inspected, the same as that of the update.
    /// </summary>
    public required Guid GitRepositorySourceId { get; init; }

    /// <summary>
    /// The commit at the head of the inspected reference when it was scanned.
    /// </summary>
    public required string ScannedHeadCommit { get; init; }

    /// <summary>
    /// The moment the source was scanned. Stored as UTC ticks.
    /// </summary>
    public required DateTimeOffset ScannedAtUtc { get; init; }
}
