using Epic.Reviews.Contracts.Evidence;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Returns the scoped artifact identity with the authored evidence and exact report bytes.
/// </summary>
public sealed record FindingRevisionResponse(string RepositoryKey, string RevisionId, int EvidenceSchemaVersion, string Digest,
    string Title, string ShortDescription, string Severity, EvidencePayload OptionalEvidence, byte[] ReportBytes, string? BlockMetadata);
