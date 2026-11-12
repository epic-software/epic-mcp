using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;
using System.Text.Json;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Epic.Reviews.Domain;
using Epic.Index.Domain;
using Xunit;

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
        var dependencies = model.Assembly.GetReferencedAssemblies();

        Assert.All(dependencies, dependency => Assert.StartsWith("System.", dependency.Name!, StringComparison.Ordinal));
    }

    [Fact]
    public void ModelOwnership_SeparatesWorkspaceReviewsIndexAndCatalogScope()
    {
        Assert.Same(typeof(Finding).Assembly, typeof(Epic.Reviews.Domain.PullRequests.PullRequest).Assembly);
        var indexDomain = typeof(KnowledgeIndex).Assembly;
        Assert.Equal("Epic.Index.Domain", indexDomain.GetName().Name);
        Assert.All(indexDomain.GetExportedTypes(), type => Assert.Equal("Epic.Index.Domain", type.Namespace));
        var workspaceDomain = typeof(WorkspaceAggregate).Assembly;
        Assert.Equal("Epic.Workspace.Domain", workspaceDomain.GetName().Name);
        Assert.Equal("Epic.Workspace.Contracts", typeof(WorkspaceCatalogScope).Assembly.GetName().Name);
        Assert.NotSame(workspaceDomain, typeof(WorkspaceCatalogScope).Assembly);
        Assert.Same(workspaceDomain, typeof(RepositoryIdentity).Assembly);
        Assert.All(workspaceDomain.GetExportedTypes(), type =>
            Assert.Equal("Epic.Workspace.Domain", type.Namespace));
        Assert.DoesNotContain(workspaceDomain.GetExportedTypes(), type => type.Name is "PullRequest" or "PullRequestIdentity" or "Settings" or "AdoSettings");
        Assert.Equal(new Guid("99b7162e-af26-46ca-90bf-1c4b4363538a"), WorkspaceCatalogScope.OrganizationId);
        Assert.Same(typeof(IWorkspaceCatalogQueryService).Assembly, typeof(WorkspaceCatalogScope).Assembly);
    }

    [Fact]
    public void RetainedClassifiedConcepts_HaveAnImplementationWithoutPromotingUnclassifiedVocabulary()
    {
        using var snapshot = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "finding-model.json")));
        var concepts = snapshot.RootElement.GetProperty("concepts").EnumerateArray().ToArray();
        var reviewsDomain = typeof(Finding).Assembly;
        Assert.Equal("Epic.Reviews.Domain", reviewsDomain.GetName().Name);
        var types = reviewsDomain.GetExportedTypes();
        Assert.All(types, type => Assert.True(type.Namespace == "Epic.Reviews.Domain" ||
            type.Namespace?.StartsWith("Epic.Reviews.Domain.", StringComparison.Ordinal) == true));
        var reviewTypes = types.ToLookup(type => type.Name, StringComparer.Ordinal);
        var otherTypes = typeof(WorkspaceAggregate).Assembly.GetExportedTypes()
            .Concat(typeof(WorkspaceCatalogScope).Assembly.GetExportedTypes()).ToLookup(type => type.Name, StringComparer.Ordinal);

        Assert.Equal(20, concepts.Length);
        foreach (var concept in concepts)
        {
            var name = concept.GetProperty("name").GetString();
            Assert.Single(reviewTypes[name!]);
            Assert.Empty(otherTypes[name!]);
        }
        Assert.Empty(reviewTypes["Repository"]);
        Assert.Empty(reviewTypes["Scan"]);
        Assert.Empty(reviewTypes["FindingResolutionDecision"]);
    }
}
