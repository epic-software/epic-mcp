namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one Finding: its identity, its two revision pointers and its transition times.
/// </summary>
internal sealed class FindingRow
{
    /// <summary>
    /// The value of <see cref="SourceFlagId"/> for a Finding that was registered directly.
    /// </summary>
    internal const string NoSourceFlag = "";

    /// <summary>
    /// The Finding identity. The key.
    /// </summary>
    public required string FindingId { get; init; }

    /// <summary>
    /// The reference of the owner of the Finding.
    /// </summary>
    public required string OwnerReference { get; init; }

    /// <summary>
    /// The identity of the Flag whose acceptance established the Finding,
    /// or <see cref="NoSourceFlag"/>.
    /// </summary>
    public required string SourceFlagId { get; init; }

    /// <summary>
    /// Tells whether this Finding was established by accepting a Flag. Not a column.
    /// </summary>
    internal bool HasSourceFlag => SourceFlagId.Length != 0;

    /// <summary>
    /// The stored identity of the catalog repository the Finding belongs to.
    /// </summary>
    public required string RepositoryId { get; init; }

    /// <summary>
    /// The identity of the revision the Finding was established with. It never changes.
    /// </summary>
    public required string InitialRevisionId { get; init; }

    /// <summary>
    /// The identity of the current evidence revision.
    /// Equal to the initial one until the Finding is revised.
    /// </summary>
    public required string CurrentRevisionId { get; set; }

    /// <summary>
    /// The creation time in UTC ticks.
    /// </summary>
    public required long CreatedUtcTicks { get; init; }

    /// <summary>
    /// The offset of the creation time from UTC, in minutes.
    /// </summary>
    public required short CreatedOffsetMinutes { get; init; }

    /// <summary>
    /// The time of the last transition in UTC ticks.
    /// </summary>
    public required long UpdatedUtcTicks { get; set; }

    /// <summary>
    /// The offset of the last transition from UTC, in minutes.
    /// </summary>
    public required short UpdatedOffsetMinutes { get; set; }

    /// <summary>
    /// The local identity of the retained pull request the Finding belongs to, or null.
    /// </summary>
    public string? PullRequestId { get; set; }

    /// <summary>
    /// Counts the revisions of this row. Every update states the version it read, so a stale writer changes nothing.
    /// </summary>
    public long Version { get; set; }

    /// <summary>
    /// The initial revision.
    /// Null unless a query included it or the operation that adds the row set it.
    /// </summary>
    public ContentRevisionRow? InitialRevision { get; set; }

    /// <summary>
    /// The current revision.
    /// Null unless a query included it or the operation that adds the row set it.
    /// </summary>
    public ContentRevisionRow? CurrentRevision { get; set; }

    /// <summary>
    /// The retained pull request. Null when the Finding has none or the query did not include it.
    /// </summary>
    public PullRequestRow? PullRequest { get; set; }

    /// <summary>
    /// The number the database assigned for the display identity. Null until the number row is saved or loaded.
    /// </summary>
    public FindingDisplayNumberRow? DisplayNumber { get; set; }

    /// <summary>
    /// The annotations of the Finding.
    /// Empty unless a query included them or the adding operation filled them.
    /// </summary>
    public List<FindingNoteRow> Notes { get; init; } = [];
}
