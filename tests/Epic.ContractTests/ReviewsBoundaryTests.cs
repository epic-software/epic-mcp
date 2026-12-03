using System.Reflection;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

[Property("Requirement", "reviews-owned-contracts")]
public sealed class ReviewsBoundaryTests
{
    private static Assembly Sut => typeof(IPullRequestQueryService).Assembly;

    [Test]
    public async Task ReviewsBoundary_OwnsApplicationPortsAndPublishedModels()
    {
        // Arrange
        Assembly assembly = Sut;

        // Act
        var actual = assembly.GetName().Name;

        // Assert
        await Assert.That(actual).IsEqualTo("Epic.Reviews.Contracts");
        foreach (Type? type in new[]
        {
            typeof(IPullRequestCommentService), typeof(IRepositoryService), typeof(IGitOriginQueryService),
            typeof(PullRequestLocatorDto),
            typeof(PullRequestSnapshotDto), typeof(PullRequestPreviewDto), typeof(PullRequestEvidenceDto),
            typeof(PullRequestCommitDto), typeof(PullRequestChangeDto), typeof(PullRequestReviewerDto), typeof(PullRequestPolicyDto)
        })
        {
            await Assert.That(type.Assembly).IsSameReferenceAs(assembly);
        }

        await Assert.That(typeof(WorkspaceCatalogScope).Assembly).IsNotSameReferenceAs(assembly);
        foreach (Type type in assembly.GetExportedTypes())
        {
            await Assert.That(type.Namespace == "Epic.Reviews.Contracts" || type.Namespace!.StartsWith("Epic.Reviews.Contracts.", StringComparison.Ordinal)).IsTrue();
        }
    }

    [Test]
    public async Task ReviewsBoundary_DependsOnlyOnFrameworkAndWorkspaceIdentityContracts()
    {
        // Arrange

        // Act
        AssemblyName[] references = Sut.GetReferencedAssemblies();

        // Assert
        foreach (AssemblyName reference in references)
        {
            await Assert.That(reference.Name == "Epic.Workspace.Contracts" || reference.Name!.StartsWith("System.", StringComparison.Ordinal)).IsTrue();
        }
    }
}
