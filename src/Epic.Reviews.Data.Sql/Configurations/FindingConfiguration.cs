using Epic.Reviews.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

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
        // SQLite has no row version type, so the writer increments this counter and the update states the value it read.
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
        builder.HasOne(row => row.PullRequest).WithMany()
            .HasForeignKey(row => new { row.RepositoryId, row.PullRequestId })
            .HasPrincipalKey(pullRequest => new { pullRequest.RepositoryId, pullRequest.PullRequestId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.CreatedUtcTicks, row.FindingId }).IsDescending(true, false);
        builder.HasIndex(row => new { row.UpdatedUtcTicks, row.FindingId });
    }
}
