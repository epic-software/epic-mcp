using System.Reflection;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Reviews.Contracts.WorkItems;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "reviews-owned-contracts")]
public sealed class ReviewsBoundaryTests
{
    [Fact]
    public void ReviewsBoundary_OwnsApplicationPortsAndPublishedModels()
    {
        Assembly assembly = typeof(IPullRequestQueryService).Assembly;
        Assert.Equal("Epic.Reviews.Contracts", assembly.GetName().Name);
        foreach (Type? type in new[]
        {
            typeof(IWorkItemReportService), typeof(IPullRequestCommentService), typeof(IRepositoryService), typeof(IGitOriginQueryService),
            typeof(WorkItemReportDto), typeof(PullRequestLocatorDto),
            typeof(PullRequestSnapshotDto), typeof(PullRequestPreviewDto), typeof(PullRequestEvidenceDto),
            typeof(PullRequestCommitDto), typeof(PullRequestChangeDto), typeof(PullRequestReviewerDto), typeof(PullRequestPolicyDto)
        })
        {
            Assert.Same(assembly, type.Assembly);
        }

        Assert.NotSame(assembly, typeof(WorkspaceCatalogScope).Assembly);
        foreach (Type type in assembly.GetExportedTypes())
        {
            Assert.True(type.Namespace == "Epic.Reviews.Contracts" || type.Namespace!.StartsWith("Epic.Reviews.Contracts.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void ReviewsBoundary_DependsOnlyOnFrameworkAndWorkspaceIdentityContracts()
    {
        Assert.All(typeof(IPullRequestQueryService).Assembly.GetReferencedAssemblies(), reference =>
            Assert.True(reference.Name == "Epic.Workspace.Contracts" || reference.Name!.StartsWith("System.", StringComparison.Ordinal)));
    }
}
