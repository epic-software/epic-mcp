using System.Text.RegularExpressions;
using System.Text.Json;
using Epic.Domain.Reviews.PullRequest;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Enforces repository-qualified pointers and replay ownership at the storage boundary.
/// </summary>
internal sealed class FindingsDbContext(DbContextOptions<FindingsDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model)
    {
        var revisions = model.Entity<RevisionRow>();
        revisions.ToTable("content_revisions", table =>
        {
            table.HasCheckConstraint("ck_revision_schema", "evidence_schema_version > 0");
            table.HasCheckConstraint("ck_revision_digest", "length(digest_sha256) = 64 AND digest_sha256 NOT GLOB '*[^0-9a-f]*'");
        });
        revisions.HasKey(x => new { x.RepositoryKey, x.RevisionId });

        var pullRequests = model.Entity<PullRequestRow>();
        pullRequests.ToTable("pull_requests", table => table.HasCheckConstraint("ck_pull_request_identity",
            "(number IS NOT NULL AND number > 0) OR (number IS NULL AND external_reference IS NOT NULL AND length(trim(external_reference)) > 0)"));
        pullRequests.HasKey(x => new { x.RepositoryKey, x.Reference });
        pullRequests.HasIndex(x => new { x.Provider, x.Organization, x.NativeRepositoryId, x.Reference }).IsUnique();
        pullRequests.Property(x => x.SourceRepository).HasConversion(
            value => JsonSerializer.Serialize(value, (JsonSerializerOptions?)null),
            value => JsonSerializer.Deserialize<RepositoryIdentity>(value, (JsonSerializerOptions?)null));

        var findings = model.Entity<FindingRow>();
        findings.ToTable("findings", table =>
        {
            table.HasCheckConstraint("ck_finding_origin",
                "(origin_kind = 'direct' AND source_flag_id IS NULL) OR (origin_kind = 'accepted_flag' AND source_flag_id IS NOT NULL)");
            table.HasCheckConstraint("ck_finding_version", "version >= 0");
            table.HasCheckConstraint("ck_finding_chronology", "updated_utc_ticks >= created_utc_ticks");
            table.HasCheckConstraint("ck_finding_offsets",
                "created_offset_minutes BETWEEN -840 AND 840 AND updated_offset_minutes BETWEEN -840 AND 840");
        });
        findings.HasKey(x => x.FindingId);
        findings.Property(x => x.Version).IsConcurrencyToken();
        findings.HasOne(x => x.InitialRevision).WithMany()
            .HasForeignKey(x => new { x.RepositoryKey, x.InitialRevisionId }).OnDelete(DeleteBehavior.Restrict);
        findings.HasOne(x => x.CurrentRevision).WithMany()
            .HasForeignKey(x => new { x.RepositoryKey, x.CurrentRevisionId }).OnDelete(DeleteBehavior.Restrict);
        findings.HasIndex(x => new { x.CreatedUtcTicks, x.FindingId }).IsDescending(true, false);
        findings.HasIndex(x => new { x.UpdatedUtcTicks, x.FindingId });
        findings.HasOne(x => x.PullRequest).WithMany()
            .HasForeignKey(x => new { x.RepositoryKey, x.PullRequestReference }).OnDelete(DeleteBehavior.Restrict);

        var notes = model.Entity<NoteRow>();
        notes.ToTable("finding_notes", table => table.HasCheckConstraint("ck_note_ordinal", "ordinal >= 0"));
        notes.HasKey(x => new { x.FindingId, x.Ordinal });
        notes.HasIndex(x => new { x.FindingId, x.NoteId }).IsUnique();
        notes.HasOne<FindingRow>().WithMany(x => x.Notes).HasForeignKey(x => x.FindingId);

        var receipts = model.Entity<RegistrationReceiptRow>();
        receipts.ToTable("finding_registration_receipts", table =>
            table.HasCheckConstraint("ck_receipt_fingerprint", "length(request_fingerprint) = 32"));
        receipts.HasKey(x => x.OperationKey);
        receipts.HasOne(x => x.Finding).WithOne(x => x.Receipt)
            .HasForeignKey<RegistrationReceiptRow>(x => x.FindingId).OnDelete(DeleteBehavior.Restrict);

        foreach (var property in model.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties()))
            property.SetColumnName(Regex.Replace(property.Name, "(?<!^)[A-Z]", "_$0").ToLowerInvariant());
    }
}

/// <summary>
/// Retains immutable content separately from lifecycle state.
/// </summary>
internal sealed class RevisionRow
{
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
    public string? PullRequestReference { get; set; }
    public PullRequestRow? PullRequest { get; set; }
    public required string RepositoryKey { get; init; }
    public required string OriginKind { get; init; }
    public string? SourceFlagId { get; init; }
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
