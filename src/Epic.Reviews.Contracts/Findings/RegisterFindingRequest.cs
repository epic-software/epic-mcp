using System.ComponentModel;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Requires explicit attribution, scope and artifact identity at the registration boundary.
/// </summary>
public sealed record RegisterFindingRequest(string OperationKey, string Title, string ShortDescription, string OwnerReference,
    string RepositoryKey, string RevisionId, int EvidenceSchemaVersion,
    [property: Description("Choose Critical, High, Medium or Low.")] string Severity, string ReportBase64,
    Guid RepositoryId, EvidencePayload? OptionalEvidence = null, string? BlockMetadata = null, PullRequestPayload? PullRequest = null);
