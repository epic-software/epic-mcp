using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps Flags with the pointer to their evidence revision.
/// </summary>
internal sealed class FlagConfiguration : IEntityTypeConfiguration<FlagRow>
{
    /// <summary>
    /// Maps Flag rows and requires a recorded commit whenever hosted provenance is present.
    /// </summary>
    public void Configure(EntityTypeBuilder<FlagRow> builder)
    {
        builder.ToTable("Flags", table =>
        {
            table.HasCheckConstraint("CK_Flags_SourcePair", "(SourceBranch IS NULL) = (SourceCommit IS NULL)");
            table.HasCheckConstraint("CK_Flags_HostedSourceCommit", "SourceHostedRepositoryJson IS NULL OR SourceCommit IS NOT NULL");
        });
        builder.HasKey(row => row.FlagId);
        builder.Property(row => row.RaisedUtc).HasConversion<UtcTimestamp>();
        builder.HasAlternateKey(row => new { row.RepositoryId, row.FlagId, row.RevisionId });
        builder.HasOne(row => row.Revision).WithMany()
            .HasForeignKey(row => new { row.RepositoryId, row.RevisionId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.PullRequest).WithMany()
            .HasForeignKey(row => new { row.RepositoryId, row.PullRequestId })
            .HasPrincipalKey(pullRequest => new { pullRequest.RepositoryId, pullRequest.PullRequestId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.RaisedUtc, row.FlagId }).IsDescending(true, false);
    }
}
