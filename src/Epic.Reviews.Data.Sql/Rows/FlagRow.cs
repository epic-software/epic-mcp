namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one Flag: its identity, raising provenance, state and the pointer to its evidence revision.
/// </summary>
internal sealed class FlagRow
{
    /// <summary>
    /// The Flag identity, chosen by the caller. The key.
    /// </summary>
    public required string FlagId { get; init; }

    /// <summary>
    /// The reference of the owner of the Flag.
    /// </summary>
    public required string OwnerReference { get; init; }

    /// <summary>
    /// The lifecycle state. Stored under frozen names.
    /// </summary>
    public required string State { get; set; }

    /// <summary>
    /// The attribution of who raised the Flag.
    /// </summary>
    public required string RaisedBy { get; init; }

    /// <summary>
    /// Preserves the original branch. Empty text represents an unknown branch for a recorded commit.
    /// </summary>
    public string? SourceBranch { get; init; }

    /// <summary>
    /// Preserves the original commit when it was recorded at registration.
    /// </summary>
    public string? SourceCommit { get; init; }

    /// <summary>
    /// Preserves the provider observation when the commit was verified at registration.
    /// </summary>
    public string? SourceHostedRepositoryJson { get; init; }

    /// <summary>
    /// The raising time in UTC.
    /// </summary>
    public required DateTime RaisedUtc { get; init; }

    /// <summary>
    /// The stored identity of the catalog repository the Flag belongs to.
    /// </summary>
    public required string RepositoryId { get; init; }

    /// <summary>
    /// Points at the evidence revision. It is part of a key that decisions reference, so it changes only through a guarded update.
    /// </summary>
    public required string RevisionId { get; init; }

    /// <summary>
    /// The local identity of the retained pull request the Flag belongs to, or null.
    /// This adapter leaves it null when it adds a Flag.
    /// </summary>
    public string? PullRequestId { get; init; }

    /// <summary>
    /// The evidence revision. Null unless a query included it.
    /// </summary>
    public ContentRevisionRow? Revision { get; init; }

    /// <summary>
    /// The verdict. Null while the Flag has none, or when the query did not include it.
    /// </summary>
    public FlagDecisionRow? Decision { get; init; }

    /// <summary>
    /// The retained pull request. Null when the Flag has none or the query did not include it.
    /// </summary>
    public PullRequestRow? PullRequest { get; init; }

    /// <summary>
    /// The number the database assigned for the display identity. Null until the number row is saved or loaded.
    /// </summary>
    public FlagDisplayNumberRow? DisplayNumber { get; init; }
}
