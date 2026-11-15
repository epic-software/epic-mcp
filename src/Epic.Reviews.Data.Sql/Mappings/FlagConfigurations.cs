using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Domain.PullRequests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Maps the Flag aggregate and its pinned evidence directly.
/// </summary>
internal sealed class FlagConfiguration : IEntityTypeConfiguration<Flag>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Flag> builder)
    {
        builder.ToTable("Flags", table => table.HasCheckConstraint("CK_Flags_RaisedOffset", "RaisedOffsetMinutes BETWEEN -840 AND 840"));
        builder.Property(x => x.Id).HasConversion(value => value.Value, value => new FlagId(value)).HasColumnName("FlagId");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Owner).HasConversion(value => value.Value, value => new OwnerReference(value)).HasColumnName("OwnerReference");
        builder.Property(x => x.State).HasConversion<string>();
        builder.Property(x => x.RaisedBy);
        builder.Property(x => x.RaisedAt).HasConversion(value => value.UtcTicks, value => new DateTimeOffset(value, TimeSpan.Zero)).HasColumnName("RaisedUtcTicks");
        builder.Property<short>("RaisedOffsetMinutes");
        builder.Property<string>("RepositoryId"); builder.Property<string>("RevisionId");
        builder.Ignore(x => x.Repository); builder.Ignore(x => x.DraftContentRevisionId);
        builder.HasAlternateKey("RepositoryId", nameof(Flag.Id), "RevisionId");
        builder.HasOne(x => x.DraftContentRevision).WithMany().HasForeignKey("RepositoryId", "RevisionId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PullRequest>().WithMany().HasForeignKey("RepositoryId", "PullRequestId")
            .HasPrincipalKey(PullRequestConfiguration.RepositoryId, PullRequestConfiguration.PullRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(nameof(Flag.RaisedAt), nameof(Flag.Id)).IsDescending(true, false);
    }
}

/// <summary>
/// Retains the domain decision and enforces same-repository acceptance evidence.
/// </summary>
internal sealed class FlagDecisionConfiguration : IEntityTypeConfiguration<FlagDecision>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlagDecision> builder)
    {
        builder.ToTable("FlagDecisions", table =>
        {
            table.HasCheckConstraint("CK_FlagDecisions_Outcome", "(Outcome = 'Accepted' AND FindingId IS NOT NULL AND FindingInitialRevisionId IS NOT NULL) OR (Outcome = 'Dismissed' AND FindingId IS NULL AND FindingInitialRevisionId IS NULL)");
            table.HasCheckConstraint("CK_FlagDecisions_Actor", "length(trim(DecidedBy)) > 0");
            table.HasCheckConstraint("CK_FlagDecisions_Offset", "DecidedOffsetMinutes BETWEEN -840 AND 840");
        });
        builder.Property<FlagId>("FlagId").HasConversion(value => value.Value, value => new FlagId(value));
        builder.HasKey("FlagId");
        builder.Property<string>("RepositoryId").IsRequired(); builder.Property<string>("ReviewedRevisionId").IsRequired();
        builder.Property<string>("FindingInitialRevisionId"); builder.Property<string>("Outcome").IsRequired();
        builder.Property(x => x.OperationKey).HasConversion(value => value.Value, value => new OperationKey(value));
        builder.Property(x => x.DecidedBy);
        builder.Property(x => x.DecidedAt).HasConversion(value => value.UtcTicks, value => new DateTimeOffset(value, TimeSpan.Zero)).HasColumnName("DecidedUtcTicks");
        builder.Property<short>("DecidedOffsetMinutes");
        builder.Property(x => x.FindingId).HasConversion(value => value!.Value, value => new FindingId(value));
        builder.Property(x => x.AcceptedContentRevisionId).HasConversion(value => ReviewJson.Write(value), value => ReviewJson.Read<RevisionReference>(value)).HasColumnName("AcceptedRevisionJson");
        builder.Property(x => x.Reason);
        builder.HasIndex(x => x.FindingId).IsUnique();
        builder.HasOne<Flag>().WithOne(x => x.Decision).HasForeignKey<FlagDecision>("RepositoryId", "FlagId", "ReviewedRevisionId")
            .HasPrincipalKey<Flag>("RepositoryId", nameof(Flag.Id), "RevisionId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DomainFinding>().WithOne().HasForeignKey<FlagDecision>("RepositoryId", nameof(FlagDecision.FindingId), "FindingInitialRevisionId")
            .HasPrincipalKey<DomainFinding>("RepositoryId", nameof(DomainFinding.Id), "InitialRevisionId").OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Allocates Flag display numbers with the actual aggregate.
/// </summary>
internal sealed class FlagDisplayNumberConfiguration : IEntityTypeConfiguration<FlagDisplayNumber>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlagDisplayNumber> builder)
    {
        builder.ToTable("FlagDisplayNumbers"); builder.HasKey(x => x.Number);
        builder.Property(x => x.FlagId).HasConversion(value => value.Value, value => new FlagId(value));
        builder.HasOne<Flag>().WithOne().HasForeignKey<FlagDisplayNumber>(x => x.FlagId);
    }
}
