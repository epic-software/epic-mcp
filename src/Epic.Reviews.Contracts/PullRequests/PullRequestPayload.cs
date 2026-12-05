using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Preserves the MCP pull request fields independently of the persisted aggregate.
/// </summary>
public sealed record PullRequestPayload(
    [property: Description("The repository the pull request merges into.")] PullRequestRepositoryPayload TargetRepository,
    [property: Description("Number of the pull request at its provider; null when the provider identifies it by externalReference instead.")] long? Number,
    [property: Description("Provider text that identifies a pull request without a number; null when it has a number.")] string? ExternalReference,
    [property: Description("The repository the changes come from; null when it is the target repository or unknown.")] PullRequestRepositoryPayload? SourceRepository,
    [property: Description("Full name of the source branch, such as refs/heads/topic; null when unknown.")] string? SourceRefName,
    [property: Description("Full name of the target branch, such as refs/heads/main; null when unknown.")] string? TargetRefName,
    [property: Description("Title as the provider reports it; null when unknown.")] string? Title,
    [property: Description("State as the provider reports it, such as Active, Completed or Abandoned; null when unknown.")] string? Status,
    [property: Description("Whether the pull request is a draft; null when unknown.")] bool? IsDraft,
    [property: Description("Display name of the author; null when unknown.")] string? CreatedBy,
    [property: Description("When the pull request was created, as an ISO 8601 time; null when unknown.")] DateTimeOffset? CreatedAtUtc,
    [property: Description("When the pull request was completed or abandoned, as an ISO 8601 time; null while open or when unknown.")] DateTimeOffset? ClosedAtUtc,
    [property: Description("Address of the pull request page at its provider; null when unknown.")] Uri? WebUrl,
    [property: Description("When these values were read from the provider, as an ISO 8601 time.")] DateTimeOffset ObservedAtUtc)
{
    /// <summary>
    /// Returns the canonical reference assigned during domain admission.
    /// </summary>
    [Description("The reference Epic assigned to the pull request, such as number:42. Ignored in a request; returned on a read.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; init; }
}
