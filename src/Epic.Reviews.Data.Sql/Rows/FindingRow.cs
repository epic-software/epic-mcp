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

    public required string FindingId { get; init; }

    public required string OwnerReference { get; init; }

    public required string SourceFlagId { get; init; }

    /// <summary>
    /// Tells whether this Finding was established by accepting a Flag. Not a column.
    /// </summary>
    internal bool HasSourceFlag => SourceFlagId.Length != 0;

    public required string RepositoryId { get; init; }

    public required string InitialRevisionId { get; init; }

    public required string CurrentRevisionId { get; set; }

    public required long CreatedUtcTicks { get; init; }

    public required short CreatedOffsetMinutes { get; init; }

    public required long UpdatedUtcTicks { get; set; }

    public required short UpdatedOffsetMinutes { get; set; }

    public string? PullRequestId { get; set; }

    /// <summary>
    /// Counts the revisions of this row. Every update states the version it read, so a stale writer changes nothing.
    /// </summary>
    public long Version { get; set; }

    public ContentRevisionRow? InitialRevision { get; set; }

    public ContentRevisionRow? CurrentRevision { get; set; }

    public PullRequestRow? PullRequest { get; set; }

    /// <summary>
    /// The number the database assigned for the display identity. Null until the number row is saved or loaded.
    /// </summary>
    public FindingDisplayNumberRow? DisplayNumber { get; set; }

    public List<FindingNoteRow> Notes { get; init; } = [];
}
