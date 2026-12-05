using System.ComponentModel;
using Epic.Reviews.Contracts.Evidence;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Returns the scoped artifact identity with the authored evidence and exact report bytes.
/// </summary>
public sealed record FindingRevisionResponse(
    [property: Description("Short key of the repository that scopes the revision ID.")] string RepositoryKey,
    [property: Description("ID of the evidence revision.")] string RevisionId,
    [property: Description("Version of the evidence layout.")] int EvidenceSchemaVersion,
    [property: Description("SHA-256 of the revision as lowercase hex, for integrity checks; not an identity.")] string Digest,
    [property: Description("Short title of the concern.")] string Title,
    [property: Description("The concern and its consequence.")] string ShortDescription,
    [property: Description("Critical, High, Medium or Low.")] string Severity,
    [property: Description("The evidence as it was registered.")] EvidencePayload OptionalEvidence,
    [property: Description("The review report as base64 of UTF-8 text.")] byte[] ReportBytes,
    [property: Description("Opaque layout metadata of the report, or null.")] string? BlockMetadata);
