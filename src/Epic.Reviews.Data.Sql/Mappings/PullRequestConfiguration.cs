using Epic.Reviews.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Maps retained pull request observations and enforces their canonical provider key.
/// </summary>
internal sealed class PullRequestConfiguration : IEntityTypeConfiguration<PullRequestRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PullRequestRow> builder)
    {
        builder.ToTable("PullRequests", table => table.HasCheckConstraint("CK_PullRequests_Identity", """
            (Number IS NOT NULL AND Number > 0 AND ProviderPrKey = 'number:' || CAST(Number AS TEXT))
            OR (Number IS NULL AND ExternalReference IS NOT NULL AND length(trim(ExternalReference)) > 0
                AND ProviderPrKey = 'external:' || ExternalReference)
            """));
        builder.HasKey(row => row.PullRequestId);
        builder.Property(row => row.PullRequestId).ValueGeneratedNever();
        builder.HasAlternateKey(row => new { row.RepositoryId, row.PullRequestId });
        builder.HasIndex(row => new { row.RepositoryId, row.ProviderPrKey, row.Provider, row.ProviderOrganization, row.NativeRepositoryId }).IsUnique();
    }
}

/// <summary>
/// Maps the explicit review choice, one per retained pull request.
/// </summary>
internal sealed class WorkspacePullRequestReviewConfiguration : IEntityTypeConfiguration<WorkspacePullRequestReviewRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspacePullRequestReviewRow> builder)
    {
        builder.ToTable("WorkspacePullRequestReviews");
        builder.HasKey(row => row.PullRequestId);
        builder.HasOne<PullRequestRow>().WithOne()
            .HasForeignKey<WorkspacePullRequestReviewRow>(row => row.PullRequestId);
    }
}

/// <summary>
/// Maps comment publication attempts, one per operation key.
/// </summary>
internal sealed class FindingCommentPublicationConfiguration : IEntityTypeConfiguration<FindingCommentPublicationRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingCommentPublicationRow> builder)
    {
        builder.ToTable("FindingCommentPublications", table =>
        {
            table.HasCheckConstraint("CK_FindingCommentPublications_Fingerprint", "length(RequestFingerprint) = 32");
            table.HasCheckConstraint("CK_FindingCommentPublications_Status",
                $"Status IN ('{nameof(FindingCommentStatus.Uncertain)}', '{nameof(FindingCommentStatus.Rejected)}', '{nameof(FindingCommentStatus.Posted)}')");
        });
        builder.HasKey(row => row.OperationKey);
        builder.Property(row => row.Status).HasConversion<string>();
        builder.HasOne<FindingRow>().WithMany()
            .HasForeignKey(row => row.FindingId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.FindingId, row.Status });
    }
}
