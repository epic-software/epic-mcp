using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Protects retained evidence identity within its local repository.
/// </summary>
internal sealed class RevisionConfiguration : IEntityTypeConfiguration<RevisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<RevisionRow> builder)
    {
        builder.ToTable("ContentRevisions", table =>
        {
            table.HasCheckConstraint("CK_ContentRevisions_Schema", "EvidenceSchemaVersion > 0");
            table.HasCheckConstraint("CK_ContentRevisions_Digest", "length(DigestSha256) = 64 AND DigestSha256 NOT GLOB '*[^0-9a-f]*'");
        });
        builder.HasKey(x => new { x.RepositoryId, x.RevisionId });
        builder.HasOne<RepositoryRow>().WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Keeps the evidence and pull request links within the Finding's repository.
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
            table.HasCheckConstraint("CK_Findings_Offsets",
                "CreatedOffsetMinutes BETWEEN -840 AND 840 AND UpdatedOffsetMinutes BETWEEN -840 AND 840");
        });
        builder.HasKey(x => x.FindingId);
        builder.HasAlternateKey(x => new { x.RepositoryId, x.FindingId, x.InitialRevisionId });
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasOne(x => x.InitialRevision).WithMany()
            .HasForeignKey(x => new { x.RepositoryId, x.InitialRevisionId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.CurrentRevision).WithMany()
            .HasForeignKey(x => new { x.RepositoryId, x.CurrentRevisionId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.PullRequest).WithMany()
            .HasForeignKey(nameof(FindingRow.RepositoryId), nameof(FindingRow.PullRequestId))
            .HasPrincipalKey(PullRequestConfiguration.RepositoryId, PullRequestConfiguration.PullRequestId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.CreatedUtcTicks, x.FindingId }).IsDescending(true, false);
        builder.HasIndex(x => new { x.UpdatedUtcTicks, x.FindingId });
    }
}

/// <summary>
/// Enforces stable insertion order and Finding ownership for notes.
/// </summary>
internal sealed class NoteConfiguration : IEntityTypeConfiguration<NoteRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<NoteRow> builder)
    {
        builder.ToTable("FindingNotes", table => table.HasCheckConstraint("CK_FindingNotes_Ordinal", "Ordinal >= 0"));
        builder.HasKey(x => new { x.FindingId, x.Ordinal });
        builder.HasIndex(x => new { x.FindingId, x.NoteId }).IsUnique();
        builder.HasOne<FindingRow>().WithMany(x => x.Notes).HasForeignKey(x => x.FindingId);
    }
}

/// <summary>
/// Binds Finding registration replays to their committed result.
/// </summary>
internal sealed class RegistrationReceiptConfiguration : IEntityTypeConfiguration<RegistrationReceiptRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<RegistrationReceiptRow> builder)
    {
        builder.ToTable("FindingRegistrationReceipts", table =>
            table.HasCheckConstraint("CK_FindingRegistrationReceipts_Fingerprint", "length(RequestFingerprint) = 32"));
        builder.HasKey(x => x.OperationKey);
        builder.HasOne(x => x.Finding).WithOne(x => x.Receipt)
            .HasForeignKey<RegistrationReceiptRow>(x => x.FindingId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Generates a display number as part of Finding creation.
/// </summary>
internal sealed class FindingDisplayNumberConfiguration : IEntityTypeConfiguration<FindingDisplayNumber>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingDisplayNumber> builder)
    {
        builder.ToTable("FindingDisplayNumbers");
        builder.HasKey(x => x.Number);
        builder.HasOne<FindingRow>().WithOne().HasForeignKey<FindingDisplayNumber>(x => x.FindingId);
    }
}
