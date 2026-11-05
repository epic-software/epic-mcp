using Epic.Domain.Reviews.PullRequest;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Retains immutable content separately from lifecycle state.
/// </summary>
internal sealed class RevisionRow
{
    public required string RepositoryId { get; init; }
    public required string RepositoryKey { get; init; }
    public required string RevisionId { get; init; }
    public int EvidenceSchemaVersion { get; init; }
    public required string Title { get; init; }
    public required string ShortDescription { get; init; }
    public required string Severity { get; init; }
    public required byte[] EvidencePayloadJson { get; init; }
    public required byte[] ReportBytes { get; init; }
    public string? BlockMetadata { get; init; }
    public required string DigestSha256 { get; init; }
}

/// <summary>
/// Retains Finding state and the references needed for rehydration.
/// </summary>
internal sealed class FindingRow
{
    public required string FindingId { get; init; }
    public required string OwnerReference { get; init; }
    public string? PullRequestId { get; set; }
    public PullRequest? PullRequest { get; set; }
    public required string RepositoryId { get; init; }
    public FlagDecisionRow? FlagDecision { get; set; }
    public required string InitialRevisionId { get; init; }
    public required string CurrentRevisionId { get; set; }
    public long CreatedUtcTicks { get; init; }
    public short CreatedOffsetMinutes { get; init; }
    public long UpdatedUtcTicks { get; set; }
    public short UpdatedOffsetMinutes { get; set; }
    public long Version { get; set; }
    public RevisionRow InitialRevision { get; set; } = null!;
    public RevisionRow CurrentRevision { get; set; } = null!;
    public List<NoteRow> Notes { get; } = [];
    public RegistrationReceiptRow? Receipt { get; set; }
}

/// <summary>
/// Retains a Finding-owned annotation and its insertion order.
/// </summary>
internal sealed class NoteRow
{
    public required string FindingId { get; init; }
    public int Ordinal { get; init; }
    public required string NoteId { get; init; }
    public required string Body { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public string? PlacementJson { get; init; }
}

/// <summary>
/// Ties an exact operation key to one committed Finding.
/// </summary>
internal sealed class RegistrationReceiptRow
{
    public required string OperationKey { get; init; }
    public required byte[] RequestFingerprint { get; init; }
    public required string FindingId { get; init; }
    public long CommittedUtcTicks { get; init; }
    public short CommittedOffsetMinutes { get; init; }
    public FindingRow Finding { get; set; } = null!;
}
