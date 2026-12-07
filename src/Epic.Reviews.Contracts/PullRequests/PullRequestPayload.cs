using System.Text.Json.Serialization;

namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Preserves the MCP pull request fields independently of the persisted aggregate.
/// </summary>
/// <param name="TargetRepository">The repository the pull request merges into.</param>
/// <param name="Number">Number of the pull request at its provider; null when the provider identifies it by externalReference instead.</param>
/// <param name="ExternalReference">Provider text that identifies a pull request without a number; null when it has a number.</param>
/// <param name="SourceRepository">The repository the changes come from; null when it is the target repository or unknown.</param>
/// <param name="SourceRefName">Full name of the source branch, such as refs/heads/topic; null when unknown.</param>
/// <param name="TargetRefName">Full name of the target branch, such as refs/heads/main; null when unknown.</param>
/// <param name="Title">Title as the provider reports it; null when unknown.</param>
/// <param name="Status">State as the provider reports it, such as Active, Completed or Abandoned; null when unknown.</param>
/// <param name="IsDraft">Whether the pull request is a draft; null when unknown.</param>
/// <param name="CreatedBy">Display name of the author; null when unknown.</param>
/// <param name="CreatedAtUtc">When the pull request was created, as an ISO 8601 time; null when unknown.</param>
/// <param name="ClosedAtUtc">When the pull request was completed or abandoned, as an ISO 8601 time; null while open or when unknown.</param>
/// <param name="WebUrl">Address of the pull request page at its provider; null when unknown.</param>
/// <param name="ObservedAtUtc">When these values were read from the provider, as an ISO 8601 time.</param>
public sealed record PullRequestPayload(
    PullRequestRepositoryPayload TargetRepository,
    long? Number,
    string? ExternalReference,
    PullRequestRepositoryPayload? SourceRepository,
    string? SourceRefName,
    string? TargetRefName,
    string? Title,
    string? Status,
    bool? IsDraft,
    string? CreatedBy,
    DateTimeOffset? CreatedAtUtc,
    DateTimeOffset? ClosedAtUtc,
    Uri? WebUrl,
    DateTimeOffset ObservedAtUtc)
{
    /// <summary>
    /// Returns the canonical reference assigned during domain admission.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; init; }
}
