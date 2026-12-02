using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;

namespace Epic.Reviews.Findings;

/// <summary>
/// Carries admitted registration facts from the wire command to the registration use case.
/// </summary>
/// <param name="OperationKey">The caller's replay identity.</param>
/// <param name="Owner">The opaque owner of the new Finding.</param>
/// <param name="Revision">The immutable initial evidence.</param>
/// <param name="RepositoryId">The catalog repository the Finding belongs to.</param>
/// <param name="PullRequest">The pull request observation to retain with the Finding, or null.</param>
public sealed record FindingRegistration(OperationKey OperationKey, OwnerReference Owner, ConcernContentRevision Revision, Guid RepositoryId, PullRequest? PullRequest = null);
