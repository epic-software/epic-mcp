using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Maps immutable evidence revisions, keyed by repository and revision identity.
/// </summary>
internal sealed class ContentRevisionConfiguration : IEntityTypeConfiguration<ContentRevisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ContentRevisionRow> builder)
    {
        builder.ToTable("ContentRevisions", table =>
        {
            table.HasCheckConstraint("CK_ContentRevisions_Schema", "EvidenceSchemaVersion > 0");
            table.HasCheckConstraint("CK_ContentRevisions_Digest", "length(DigestSha256) = 64 AND DigestSha256 NOT GLOB '*[^0-9a-f]*'");
        });
        builder.HasKey(row => new { row.RepositoryId, row.RevisionId });
    }
}

/// <summary>
/// Maps Findings with their revision pointers, their pull request link and their concurrency version.
/// </summary>
internal sealed class FindingConfiguration : IEntityTypeConfiguration<FindingRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingRow> builder)
    {
        builder.ToTable("Findings", table =>
        {
            table.HasCheckConstraint("CK_Findings_Version", "Version >= 0");
            table.HasCheckConstraint("CK_Findings_Chronology", "UpdatedUtcTicks >= CreatedUtcTicks");
            table.HasCheckConstraint("CK_Findings_Offsets", "CreatedOffsetMinutes BETWEEN -840 AND 840 AND UpdatedOffsetMinutes BETWEEN -840 AND 840");
        });
        builder.HasKey(row => row.FindingId);
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.HasAlternateKey(row => new { row.RepositoryId, row.FindingId, row.InitialRevisionId });
        builder.HasOne(row => row.InitialRevision).WithMany()
            .HasForeignKey(row => new { row.RepositoryId, row.InitialRevisionId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.CurrentRevision).WithMany()
            .HasForeignKey(row => new { row.RepositoryId, row.CurrentRevisionId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(row => row.Notes).WithOne()
            .HasForeignKey(note => note.FindingId);
        builder.HasOne<PullRequestRow>().WithMany()
            .HasForeignKey(row => new { row.RepositoryId, row.PullRequestId })
            .HasPrincipalKey(pullRequest => new { pullRequest.RepositoryId, pullRequest.PullRequestId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.CreatedUtcTicks, row.FindingId }).IsDescending(true, false);
        builder.HasIndex(row => new { row.UpdatedUtcTicks, row.FindingId });
    }
}

/// <summary>
/// Maps the notes of a Finding and keeps their authored order.
/// </summary>
internal sealed class FindingNoteConfiguration : IEntityTypeConfiguration<FindingNoteRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingNoteRow> builder)
    {
        builder.ToTable("FindingNotes", table => table.HasCheckConstraint("CK_FindingNotes_Ordinal", "Ordinal >= 0"));
        builder.HasKey(row => new { row.FindingId, row.NoteId });
        builder.HasIndex(row => new { row.FindingId, row.Ordinal }).IsUnique();
    }
}

/// <summary>
/// Maps registration receipts, one per operation key and one per Finding.
/// </summary>
internal sealed class FindingRegistrationReceiptConfiguration : IEntityTypeConfiguration<FindingRegistrationReceiptRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingRegistrationReceiptRow> builder)
    {
        builder.ToTable("FindingRegistrationReceipts", table =>
            table.HasCheckConstraint("CK_FindingRegistrationReceipts_Fingerprint", "length(RequestFingerprint) = 32"));
        builder.HasKey(row => row.OperationKey);
        builder.HasOne<FindingRow>().WithOne()
            .HasForeignKey<FindingRegistrationReceiptRow>(row => row.FindingId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Maps the database-assigned display numbers of Findings.
/// </summary>
internal sealed class FindingDisplayNumberConfiguration : IEntityTypeConfiguration<FindingDisplayNumberRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingDisplayNumberRow> builder)
    {
        builder.ToTable("FindingDisplayNumbers");
        builder.HasKey(row => row.Number);
        builder.HasOne<FindingRow>().WithOne()
            .HasForeignKey<FindingDisplayNumberRow>(row => row.FindingId);
    }
}
