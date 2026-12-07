using Epic.Mcp;
using Epic.Reviews.Contracts.Findings;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in the <c>Epic.Reviews.Contracts/Findings</c> folder.
/// </summary>
internal static class FindingsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (FindingDetailResponse value) => value.OwnerReference, "Opaque key of the owner the Finding belongs to." },
        { (FindingDetailResponse value) => value.Origin, "How the Finding came to be: direct for a registration, accepted_flag for an accepted Flag." },
        { (FindingDetailResponse value) => value.SourceFlagId, "ID of the Flag the Finding was accepted from, or null." },
        { (FindingDetailResponse value) => value.UpdatedAt, "When the Finding last changed, as an ISO 8601 time." },
        { (FindingDetailResponse value) => value.InitialRevision, "The evidence revision the Finding was registered with." },
        { (FindingDetailResponse value) => value.CurrentRevision, "The latest evidence revision." },
        { (FindingDetailResponse value) => value.Notes, "Notes added to the Finding, oldest first." },
        { (FindingDetailResponse value) => value.PullRequest, "The pull request the Finding was found in; absent when there is none." },

        { (FindingNoteResponse value) => value.Id, "ID of the note." },
        { (FindingNoteResponse value) => value.Body, "Text of the note." },
        { (FindingNoteResponse value) => value.CreatedAt, "When the note was added, as an ISO 8601 time." },
        { (FindingNoteResponse value) => value.UpdatedAt, "When the note last changed, as an ISO 8601 time." },
        { (FindingNoteResponse value) => value.Placement, "The code location the note is attached to, or null." },

        { (FindingResponse value) => value.Id, "Retained ID of the Finding. Pass it as id to reviews_finding_get." },
        { (FindingResponse value) => value.OperationKey, "The operation key it was registered with, or null when it was not registered through reviews_finding_register." },
        { (FindingResponse value) => value.Title, "Short title of the concern." },
        { (FindingResponse value) => value.Description, "The concern and its consequence." },
        { (FindingResponse value) => value.RegisteredAt, "When the Finding was registered, as an ISO 8601 time." },
        { (FindingResponse value) => value.Detail, "Both evidence revisions, notes and pull request; absent in a search result." },

        { (FindingRevisionResponse value) => value.RepositoryKey, "Short key of the repository that scopes the revision ID." },
        { (FindingRevisionResponse value) => value.RevisionId, "ID of the evidence revision." },
        { (FindingRevisionResponse value) => value.EvidenceSchemaVersion, "Version of the evidence layout." },
        { (FindingRevisionResponse value) => value.Digest, "SHA-256 of the revision as lowercase hex, for integrity checks; not an identity." },
        { (FindingRevisionResponse value) => value.Title, "Short title of the concern." },
        { (FindingRevisionResponse value) => value.ShortDescription, "The concern and its consequence." },
        { (FindingRevisionResponse value) => value.Severity, "Critical, High, Medium or Low." },
        { (FindingRevisionResponse value) => value.OptionalEvidence, "The evidence as it was registered." },
        { (FindingRevisionResponse value) => value.ReportBytes, "The review report as base64 of UTF-8 text." },
        { (FindingRevisionResponse value) => value.BlockMetadata, "Opaque layout metadata of the report, or null." },

        { (RegisterFindingRequest value) => value.OperationKey, "Your own stable key for this registration, such as a new GUID. Send the same key and payload again after a lost response; a new key registers a second Finding." },
        { (RegisterFindingRequest value) => value.Title, "Short title of the concern." },
        { (RegisterFindingRequest value) => value.ShortDescription, "The concern and its concrete consequence, in a few sentences." },
        { (RegisterFindingRequest value) => value.OwnerReference, "Opaque key of the owner the Finding belongs to, such as a workspace ID or a team name; stored as given." },
        { (RegisterFindingRequest value) => value.RepositoryKey, "Short key of the repository, from workspace_catalog (its name when it has no short key). Scopes revisionId." },
        { (RegisterFindingRequest value) => value.RevisionId, "Your own ID for this evidence revision, unique within the repository key." },
        { (RegisterFindingRequest value) => value.EvidenceSchemaVersion, "Version of the evidence layout you send; 1 for the layout described here. Must be positive." },
        { (RegisterFindingRequest value) => value.Severity, "Choose Critical, High, Medium or Low." },
        { (RegisterFindingRequest value) => value.ReportBase64, "The full review report as base64 of UTF-8 text with CRLF line endings; an empty string for no report." },
        { (RegisterFindingRequest value) => value.RepositoryId, "ID of the registered repository the Finding concerns, from workspace_catalog." },
        { (RegisterFindingRequest value) => value.OptionalEvidence, "The evidence behind the concern. Supply every field you have; null means no evidence was supplied." },
        { (RegisterFindingRequest value) => value.BlockMetadata, "Opaque layout metadata of the report, stored as given; null when none." },
        { (RegisterFindingRequest value) => value.PullRequest, "The pull request the Finding was found in, as its provider reported it; null when the Finding is not about a pull request." }
    };
}
