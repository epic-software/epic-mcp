using System.Reflection;
using Epic.Index.Domain;
using Epic.Reviews.Domain;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Xunit;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Domain.Tests;

[Trait("Requirement", "domain-dependencies")]
public sealed class BoundaryTests
{
    [Theory]
    [InlineData(typeof(WorkspaceAggregate))]
    [InlineData(typeof(Finding))]
    [InlineData(typeof(KnowledgeIndex))]
    public void ModelAssembly_HasOnlyFrameworkDependencies(Type model)
    {
        AssemblyName[] dependencies = model.Assembly.GetReferencedAssemblies();

        Assert.All(dependencies, dependency => Assert.StartsWith("System.", dependency.Name!, StringComparison.Ordinal));
    }

    [Fact]
    public void ModelOwnership_SeparatesWorkspaceReviewsIndexAndCatalogScope()
    {
        Assert.Same(typeof(Finding).Assembly, typeof(Epic.Reviews.Domain.PullRequests.PullRequest).Assembly);
        Assembly indexDomain = typeof(KnowledgeIndex).Assembly;
        Assert.Equal("Epic.Index.Domain", indexDomain.GetName().Name);
        Assembly workspaceDomain = typeof(WorkspaceAggregate).Assembly;
        Assert.Equal("Epic.Workspace.Domain", workspaceDomain.GetName().Name);
        Assert.Equal("Epic.Workspace.Contracts", typeof(WorkspaceCatalogScope).Assembly.GetName().Name);
        Assert.NotSame(workspaceDomain, typeof(WorkspaceCatalogScope).Assembly);
        Assert.Same(workspaceDomain, typeof(RepositoryIdentity).Assembly);
        Assert.DoesNotContain(workspaceDomain.GetExportedTypes(), type => type.Name is "PullRequest" or "PullRequestIdentity" or "Settings" or "AdoSettings");
        Assert.Same(typeof(IWorkspaceCatalogQueryService).Assembly, typeof(WorkspaceCatalogScope).Assembly);
    }

}
