using System.Text.Json.Serialization;

namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Preserves the MCP pull request fields independently of the persisted aggregate.
/// </summary>
public sealed record PullRequestPayload(PullRequestRepositoryPayload TargetRepository, long? Number, string? ExternalReference,
    PullRequestRepositoryPayload? SourceRepository, string? SourceRefName, string? TargetRefName,
    string? Title, string? Status, bool? IsDraft, string? CreatedBy, DateTimeOffset? CreatedAtUtc,
    DateTimeOffset? ClosedAtUtc, Uri? WebUrl, DateTimeOffset ObservedAtUtc)
{
    /// <summary>
    /// Returns the canonical reference assigned during domain admission.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; init; }
}
