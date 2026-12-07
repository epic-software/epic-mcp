using Epic.Reviews.Contracts.Evidence;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Returns the scoped artifact identity with the authored evidence and exact report bytes.
/// </summary>
/// <param name="RepositoryKey">Short key of the repository that scopes the revision ID.</param>
/// <param name="RevisionId">ID of the evidence revision.</param>
/// <param name="EvidenceSchemaVersion">Version of the evidence layout.</param>
/// <param name="Digest">SHA-256 of the revision as lowercase hex, for integrity checks; not an identity.</param>
/// <param name="Title">Short title of the concern.</param>
/// <param name="ShortDescription">The concern and its consequence.</param>
/// <param name="Severity">Critical, High, Medium or Low.</param>
/// <param name="OptionalEvidence">The evidence as it was registered.</param>
/// <param name="ReportBytes">The review report as base64 of UTF-8 text.</param>
/// <param name="BlockMetadata">Opaque layout metadata of the report, or null.</param>
public sealed record FindingRevisionResponse(
    string RepositoryKey,
    string RevisionId,
    int EvidenceSchemaVersion,
    string Digest,
    string Title,
    string ShortDescription,
    string Severity,
    EvidencePayload OptionalEvidence,
    byte[] ReportBytes,
    string? BlockMetadata);
