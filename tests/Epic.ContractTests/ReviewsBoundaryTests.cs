using Epic.Workspace.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Reviews.Contracts.WorkItems;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "reviews-owned-contracts")]
public sealed class ReviewsBoundaryTests
{
    [Fact]
    public void ReviewsBoundary_OwnsApplicationPortsAndPublishedModels()
    {
        var assembly = typeof(IPullRequestQueryService).Assembly;
        Assert.Equal("Epic.Reviews.Contracts", assembly.GetName().Name);
        foreach (var type in new[]
        {
            typeof(IWorkItemReportService), typeof(IPullRequestCommentService), typeof(IRepositoryService), typeof(IGitOriginQueryService),
            typeof(WorkItemReportDto), typeof(ProviderRepositoryDto), typeof(PullRequestLocatorDto),
            typeof(PullRequestSnapshotDto), typeof(PullRequestPreviewDto), typeof(PullRequestEvidenceDto),
            typeof(PullRequestCommitDto), typeof(PullRequestChangeDto), typeof(PullRequestReviewerDto), typeof(PullRequestPolicyDto)
        }) Assert.Same(assembly, type.Assembly);
        Assert.NotSame(assembly, typeof(WorkspaceCatalogScope).Assembly);
        foreach (var type in assembly.GetExportedTypes())
        {
            Assert.True(type.Namespace == "Epic.Reviews.Contracts" || type.Namespace!.StartsWith("Epic.Reviews.Contracts.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void ReviewsBoundary_HasOnlyFrameworkDependencies()
    {
        Assert.All(typeof(IPullRequestQueryService).Assembly.GetReferencedAssemblies(), reference =>
            Assert.StartsWith("System.", reference.Name!, StringComparison.Ordinal));
    }
}
