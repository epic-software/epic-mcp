using Epic.Domain.Reviews.PullRequest;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Pins the evidence available to the Flag reviewer.
/// </summary>
internal sealed class FlagRow
{
    public required string FlagId { get; init; }
    public required string RepositoryId { get; init; }
    public string? PullRequestId { get; init; }
    public required string OwnerReference { get; init; }
    public required string RevisionId { get; init; }
    public required string RaisedBy { get; init; }
    public long RaisedUtcTicks { get; init; }
    public short RaisedOffsetMinutes { get; init; }
    public RevisionRow Revision { get; set; } = null!;
    public PullRequest? PullRequest { get; set; }
    public FlagDecisionRow? Decision { get; set; }
}

/// <summary>
/// Records the terminal decision and serves as its durable replay receipt.
/// </summary>
internal sealed class FlagDecisionRow
{
    public required string FlagId { get; init; }
    public required string RepositoryId { get; init; }
    public required string ReviewedRevisionId { get; init; }
    public required string Outcome { get; init; }
    public string? FindingId { get; init; }
    public string? FindingInitialRevisionId { get; init; }
    public string? DecidedBy { get; init; }
    public long DecidedUtcTicks { get; init; }
    public short DecidedOffsetMinutes { get; init; }
}

/// <summary>
/// Keeps Flag numbering independent from stable review identity.
/// </summary>
internal sealed record FlagDisplayNumber(string FlagId, long Number = 0);
