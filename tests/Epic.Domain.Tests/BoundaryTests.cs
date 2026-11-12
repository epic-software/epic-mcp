using System.Text.Json;
using Epic.Configuration;
using Epic.Labs.Workspace.Domain;
using Epic.Labs.Reviews.Domain;
using Epic.Labs.Index.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "domain-dependencies")]
public sealed class BoundaryTests
{
    [Theory]
    [InlineData(typeof(AzureDevOpsSettings))]
    [InlineData(typeof(Workspace))]
    [InlineData(typeof(Finding))]
    [InlineData(typeof(KnowledgeIndex))]
    public void ModelAssembly_HasOnlyFrameworkDependencies(Type model)
    {
        var dependencies = model.Assembly.GetReferencedAssemblies();

        Assert.All(dependencies, dependency => Assert.StartsWith("System.", dependency.Name!, StringComparison.Ordinal));
    }

    [Fact]
    public void ModelOwnership_SeparatesWorkspaceReviewsAndConfiguration()
    {
        Assert.Same(typeof(Finding).Assembly, typeof(Epic.Labs.Reviews.Domain.PullRequests.PullRequest).Assembly);
        var workspaceDomain = typeof(Workspace).Assembly;
        Assert.Equal("Epic.Labs.Workspace.Domain", workspaceDomain.GetName().Name);
        Assert.Equal("Epic.Configuration", typeof(AzureDevOpsSettings).Assembly.GetName().Name);
        Assert.NotSame(workspaceDomain, typeof(AzureDevOpsSettings).Assembly);
        Assert.Same(workspaceDomain, typeof(RepositoryIdentity).Assembly);
        Assert.All(workspaceDomain.GetExportedTypes(), type =>
            Assert.Equal("Epic.Labs.Workspace.Domain", type.Namespace));
        Assert.DoesNotContain(workspaceDomain.GetExportedTypes(), type => type.Name is "PullRequest" or "PullRequestIdentity" or "Settings" or "AzureDevOpsSettings");
        Assert.Equal(new Guid("99b7162e-af26-46ca-90bf-1c4b4363538a"), InstallationDefaults.OrganizationId);
        Assert.Equal(new[] { typeof(AzureDevOpsSettings), typeof(InstallationDefaults) },
            typeof(AzureDevOpsSettings).Assembly.GetExportedTypes().OrderBy(type => type.Name, StringComparer.Ordinal));
    }

    [Fact]
    public void RetainedClassifiedConcepts_HaveAnImplementationWithoutPromotingUnclassifiedVocabulary()
    {
        using var snapshot = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "finding-model.json")));
        var concepts = snapshot.RootElement.GetProperty("concepts").EnumerateArray().ToArray();
        var reviewsDomain = typeof(Finding).Assembly;
        Assert.Equal("Epic.Labs.Reviews.Domain", reviewsDomain.GetName().Name);
        var types = reviewsDomain.GetExportedTypes();
        Assert.All(types, type => Assert.True(type.Namespace == "Epic.Labs.Reviews.Domain" ||
            type.Namespace?.StartsWith("Epic.Labs.Reviews.Domain.", StringComparison.Ordinal) == true));
        var reviewTypes = types.ToLookup(type => type.Name, StringComparer.Ordinal);
        var otherTypes = typeof(Workspace).Assembly.GetExportedTypes()
            .Concat(typeof(AzureDevOpsSettings).Assembly.GetExportedTypes()).ToLookup(type => type.Name, StringComparer.Ordinal);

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
