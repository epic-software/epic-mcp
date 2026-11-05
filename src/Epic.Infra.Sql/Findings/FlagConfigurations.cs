using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Keeps the Flag, its evidence and its pull request within one repository.
/// </summary>
internal sealed class FlagConfiguration : IEntityTypeConfiguration<FlagRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlagRow> builder)
    {
        builder.ToTable("Flags", table => table.HasCheckConstraint("CK_Flags_RaisedOffset", "RaisedOffsetMinutes BETWEEN -840 AND 840"));
        builder.HasKey(x => x.FlagId);
        builder.HasAlternateKey(x => new { x.RepositoryId, x.FlagId, x.RevisionId });
        builder.HasOne(x => x.Revision).WithMany().HasForeignKey(x => new { x.RepositoryId, x.RevisionId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.PullRequest).WithMany()
            .HasForeignKey(nameof(FlagRow.RepositoryId), nameof(FlagRow.PullRequestId))
            .HasPrincipalKey(PullRequestConfiguration.RepositoryId, PullRequestConfiguration.PullRequestId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.RaisedUtcTicks, x.FlagId }).IsDescending(true, false);
    }
}

/// <summary>
/// Makes the decision the sole acceptance link and pins both evidence references.
/// </summary>
internal sealed class FlagDecisionConfiguration : IEntityTypeConfiguration<FlagDecisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlagDecisionRow> builder)
    {
        builder.ToTable("FlagDecisions", table =>
        {
            table.HasCheckConstraint("CK_FlagDecisions_Outcome", """
                (Outcome = 'Accepted' AND FindingId IS NOT NULL AND FindingInitialRevisionId IS NOT NULL)
                OR (Outcome = 'Dismissed' AND FindingId IS NULL AND FindingInitialRevisionId IS NULL)
                """);
            table.HasCheckConstraint("CK_FlagDecisions_Actor",
                "DecidedBy IS NULL OR length(trim(DecidedBy)) > 0");
            table.HasCheckConstraint("CK_FlagDecisions_Offset", "DecidedOffsetMinutes BETWEEN -840 AND 840");
        });
        builder.HasKey(x => x.FlagId);
        builder.HasIndex(x => x.FindingId).IsUnique();
        builder.HasOne<FlagRow>().WithOne(x => x.Decision)
            .HasForeignKey<FlagDecisionRow>(x => new { x.RepositoryId, x.FlagId, x.ReviewedRevisionId })
            .HasPrincipalKey<FlagRow>(x => new { x.RepositoryId, x.FlagId, x.RevisionId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FindingRow>().WithOne(x => x.FlagDecision)
            .HasForeignKey<FlagDecisionRow>(x => new { x.RepositoryId, x.FindingId, x.FindingInitialRevisionId })
            .HasPrincipalKey<FindingRow>(x => new { x.RepositoryId, x.FindingId, x.InitialRevisionId }).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Generates a display number with the retained Flag.
/// </summary>
internal sealed class FlagDisplayNumberConfiguration : IEntityTypeConfiguration<FlagDisplayNumber>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlagDisplayNumber> builder)
    {
        builder.ToTable("FlagDisplayNumbers");
        builder.HasKey(x => x.Number);
        builder.HasOne<FlagRow>().WithOne().HasForeignKey<FlagDisplayNumber>(x => x.FlagId);
    }
}
