using Epic.Reviews;
using Epic.Reviews.Domain.PullRequests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Records the user's review choice independently of the provider observation.
/// </summary>
internal sealed record WorkspacePullRequestReviewRow(string PullRequestId);

/// <summary>
/// Keeps one explicit Workspace review per retained pull request.
/// </summary>
internal sealed class WorkspacePullRequestReviewConfiguration : IEntityTypeConfiguration<WorkspacePullRequestReviewRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspacePullRequestReviewRow> builder)
    {
        builder.ToTable("WorkspacePullRequestReviews");
        builder.HasKey(x => x.PullRequestId);
        builder.HasOne<PullRequest>().WithOne().HasForeignKey<WorkspacePullRequestReviewRow>(x => x.PullRequestId);
    }
}
