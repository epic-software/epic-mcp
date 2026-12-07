using System.ComponentModel;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Requires explicit attribution, scope and artifact identity at the registration boundary.
/// </summary>
public sealed record RegisterFindingRequest(
    [property: Description("Your own stable key for this registration, such as a new GUID. Send the same key and payload again after a lost response; a new key registers a second Finding.")] string OperationKey,
    [property: Description("Short title of the concern.")] string Title,
    [property: Description("The concern and its concrete consequence, in a few sentences.")] string ShortDescription,
    [property: Description("Opaque key of the owner the Finding belongs to, such as a workspace ID or a team name; stored as given.")] string OwnerReference,
    [property: Description("Short key of the repository, from workspace_catalog (its name when it has no short key). Scopes revisionId.")] string RepositoryKey,
    [property: Description("Your own ID for this evidence revision, unique within the repository key.")] string RevisionId,
    [property: Description("Version of the evidence layout you send; 1 for the layout described here. Must be positive.")] int EvidenceSchemaVersion,
    [property: Description("Choose Critical, High, Medium or Low.")] string Severity,
    [property: Description("The full review report as base64 of UTF-8 text with CRLF line endings; an empty string for no report.")] string ReportBase64,
    [property: Description("ID of the registered repository the Finding concerns, from workspace_catalog.")] Guid RepositoryId,
    [property: Description("The evidence behind the concern. Supply every field you have; null means no evidence was supplied.")] EvidencePayload? OptionalEvidence = null,
    [property: Description("Opaque layout metadata of the report, stored as given; null when none.")] string? BlockMetadata = null,
    [property: Description("The pull request the Finding was found in, as its provider reported it; null when the Finding is not about a pull request.")] PullRequestPayload? PullRequest = null);
