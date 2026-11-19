using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps Flag verdicts and ties an acceptance to the reviewed revision and to the Finding it established.
/// </summary>
internal sealed class FlagDecisionConfiguration : IEntityTypeConfiguration<FlagDecisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlagDecisionRow> builder)
    {
        builder.ToTable("FlagDecisions", table =>
        {
            table.HasCheckConstraint("CK_FlagDecisions_Outcome", "(Outcome = 'Accepted' AND FindingId IS NOT NULL AND FindingInitialRevisionId IS NOT NULL) OR (Outcome = 'Dismissed' AND FindingId IS NULL AND FindingInitialRevisionId IS NULL)");
            table.HasCheckConstraint("CK_FlagDecisions_Actor", "length(trim(DecidedBy)) > 0");
        });
        builder.HasKey(row => row.FlagId);
        builder.Property(row => row.DecidedUtc).HasConversion<UtcTimestamp>();
        builder.HasIndex(row => row.FindingId).IsUnique();
        builder.HasOne<FlagRow>().WithOne(flag => flag.Decision)
            .HasForeignKey<FlagDecisionRow>(row => new { row.RepositoryId, row.FlagId, row.ReviewedRevisionId })
            .HasPrincipalKey<FlagRow>(flag => new { flag.RepositoryId, flag.FlagId, flag.RevisionId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FindingRow>().WithOne()
            .HasForeignKey<FlagDecisionRow>(row => new { row.RepositoryId, row.FindingId, row.FindingInitialRevisionId })
            .HasPrincipalKey<FindingRow>(finding => new { finding.RepositoryId, finding.FindingId, finding.InitialRevisionId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
