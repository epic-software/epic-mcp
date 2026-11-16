using Epic.Reviews.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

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
