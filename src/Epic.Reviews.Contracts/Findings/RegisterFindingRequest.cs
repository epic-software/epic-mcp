using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Requires explicit attribution, scope and artifact identity at the registration boundary.
/// </summary>
/// <param name="OperationKey">Your own stable key for this registration, such as a new GUID. Send the same key and payload again after a lost response; a new key registers a second Finding.</param>
/// <param name="Title">Short title of the concern.</param>
/// <param name="ShortDescription">The concern and its concrete consequence, in a few sentences.</param>
/// <param name="OwnerReference">Opaque key of the owner the Finding belongs to, such as a workspace ID or a team name; stored as given.</param>
/// <param name="RepositoryKey">Short key of the repository (its name when it has no short key). Scopes revisionId.</param>
/// <param name="RevisionId">Your own ID for this evidence revision, unique within the repository key.</param>
/// <param name="EvidenceSchemaVersion">Version of the evidence layout you send; 1 for the layout described here. Must be positive.</param>
/// <param name="Severity">Choose Critical, High, Medium or Low.</param>
/// <param name="ReportBase64">The full review report as base64 of UTF-8 text with CRLF line endings; an empty string for no report.</param>
/// <param name="RepositoryId">ID of the registered repository the Finding concerns.</param>
/// <param name="OptionalEvidence">The evidence behind the concern. Supply every field you have; null means no evidence was supplied.</param>
/// <param name="BlockMetadata">Opaque layout metadata of the report, stored as given; null when none.</param>
/// <param name="PullRequest">The pull request the Finding was found in, as its provider reported it; null when the Finding is not about a pull request.</param>
public sealed record RegisterFindingRequest(
    string OperationKey,
    string Title,
    string ShortDescription,
    string OwnerReference,
    string RepositoryKey,
    string RevisionId,
    int EvidenceSchemaVersion,
    string Severity,
    string ReportBase64,
    Guid RepositoryId,
    EvidencePayload? OptionalEvidence = null,
    string? BlockMetadata = null,
    PullRequestPayload? PullRequest = null);
