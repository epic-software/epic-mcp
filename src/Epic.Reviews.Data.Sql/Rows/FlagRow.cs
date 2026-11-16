namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one Flag: its identity, raising provenance, state and the pointer to its evidence revision.
/// </summary>
internal sealed class FlagRow
{
    public required string FlagId { get; init; }

    public required string OwnerReference { get; init; }

    public required string State { get; set; }

    public required string RaisedBy { get; init; }

    public required long RaisedUtcTicks { get; init; }

    public required short RaisedOffsetMinutes { get; init; }

    public required string RepositoryId { get; init; }

    /// <summary>
    /// Points at the evidence revision. It is part of a key that decisions reference, so it changes only through a guarded update.
    /// </summary>
    public required string RevisionId { get; init; }

    public string? PullRequestId { get; init; }

    public ContentRevisionRow? Revision { get; init; }

    public FlagDecisionRow? Decision { get; init; }

    public PullRequestRow? PullRequest { get; init; }

    /// <summary>
    /// The number the database assigned for the display identity. Null until the number row is saved or loaded.
    /// </summary>
    public FlagDisplayNumberRow? DisplayNumber { get; init; }
}
