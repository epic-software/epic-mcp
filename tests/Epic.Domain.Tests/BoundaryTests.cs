using System.Reflection;
using Epic.Index.Domain;
using Epic.Reviews.Domain;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Domain.Tests;

/// <summary>
/// Checks compiled aggregate ownership and dependency direction through assembly metadata.
/// </summary>
[Property("Requirement", "domain-dependencies")]
public sealed class BoundaryTests
{
    private static System.Reflection.Assembly Sut => typeof(KnowledgeIndex).Assembly;

    /// <summary>
    /// Permits framework dependencies and the dependency-free shared primitives.
    /// </summary>
    [Test]
    [Arguments(typeof(WorkspaceAggregate))]
    [Arguments(typeof(Finding))]
    [Arguments(typeof(KnowledgeIndex))]
    public async Task ModelAssembly_DependsOnlyOnFrameworkAndSharedPrimitives(Type model)
    {
        // Arrange

        // Act
        AssemblyName[] dependencies = model.Assembly.GetReferencedAssemblies();

        // Assert
        await Assert.That(dependencies).DoesNotContain(dependency =>
            dependency.Name != "Epic.Primitives" && dependency.Name?.StartsWith("System.", StringComparison.Ordinal) != true);
    }

    [Test]
    public async Task ModelOwnership_SeparatesWorkspaceReviewsIndexAndCatalogScope()
    {
        // Arrange

        // Act
        Assembly actual = typeof(Epic.Reviews.Domain.PullRequests.PullRequest).Assembly;

        // Assert
        await Assert.That(actual).IsSameReferenceAs(typeof(Finding).Assembly);
        Assembly indexDomain = Sut;
        await Assert.That(indexDomain.GetName().Name).IsEqualTo("Epic.Index.Domain");
        Assembly workspaceDomain = typeof(WorkspaceAggregate).Assembly;
        await Assert.That(workspaceDomain.GetName().Name).IsEqualTo("Epic.Workspace.Domain");
        await Assert.That(typeof(WorkspaceCatalogScope).Assembly.GetName().Name).IsEqualTo("Epic.Workspace.Contracts");
        await Assert.That(typeof(WorkspaceCatalogScope).Assembly).IsNotSameReferenceAs(workspaceDomain);
        await Assert.That(typeof(RepositoryIdentity).Assembly).IsSameReferenceAs(workspaceDomain);
        await Assert.That(workspaceDomain.GetExportedTypes()).DoesNotContain(type => type.Name is "PullRequest" or "PullRequestIdentity" or "Settings" or "AdoSettings");
        await Assert.That(typeof(WorkspaceCatalogScope).Assembly).IsSameReferenceAs(typeof(IWorkspaceCatalogQueryService).Assembly);
    }

}
