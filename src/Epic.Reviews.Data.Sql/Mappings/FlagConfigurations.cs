using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Maps Flags with the pointer to their evidence revision.
/// </summary>
internal sealed class FlagConfiguration : IEntityTypeConfiguration<FlagRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlagRow> builder)
    {
        builder.ToTable("Flags", table => table.HasCheckConstraint("CK_Flags_RaisedOffset", "RaisedOffsetMinutes BETWEEN -840 AND 840"));
        builder.HasKey(row => row.FlagId);
        builder.HasAlternateKey(row => new { row.RepositoryId, row.FlagId, row.RevisionId });
        builder.HasOne(row => row.Revision).WithMany()
            .HasForeignKey(row => new { row.RepositoryId, row.RevisionId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PullRequestRow>().WithMany()
            .HasForeignKey(row => new { row.RepositoryId, row.PullRequestId })
            .HasPrincipalKey(pullRequest => new { pullRequest.RepositoryId, pullRequest.PullRequestId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.RaisedUtcTicks, row.FlagId }).IsDescending(true, false);
    }
}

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
            table.HasCheckConstraint("CK_FlagDecisions_Offset", "DecidedOffsetMinutes BETWEEN -840 AND 840");
        });
        builder.HasKey(row => row.FlagId);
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

/// <summary>
/// Maps the database-assigned display numbers of Flags.
/// </summary>
internal sealed class FlagDisplayNumberConfiguration : IEntityTypeConfiguration<FlagDisplayNumberRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlagDisplayNumberRow> builder)
    {
        builder.ToTable("FlagDisplayNumbers");
        builder.HasKey(row => row.Number);
        builder.HasOne<FlagRow>().WithOne()
            .HasForeignKey<FlagDisplayNumberRow>(row => row.FlagId);
    }
}
