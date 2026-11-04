using System.Text.RegularExpressions;
using Epic.Infra.Sql.Findings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Epic.Infra.Sql;

/// <summary>
/// Enforces repository-qualified pointers and replay ownership at the storage boundary.
/// </summary>
internal sealed class EpicDbContext(DbContextOptions<EpicDbContext> options) : DbContext(options)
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

        model.ApplyConfiguration(new PullRequestConfiguration());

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
            if (property.FindAnnotation(RelationalAnnotationNames.ColumnName) is null)
                property.SetColumnName(Regex.Replace(property.Name, "(?<!^)[A-Z]", "_$0").ToLowerInvariant());
    }
}
