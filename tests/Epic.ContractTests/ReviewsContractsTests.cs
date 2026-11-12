using Epic.Providers.Contracts.PullRequests;
using Epic.Providers.Contracts.Repositories;
using Epic.Labs.Reviews.Contracts;
using Epic.Mcp;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "reviews-contracts")]
public sealed class ReviewsContractsTests
{
    [Fact]
    public void PublishedReviewApi_HasOneOwnerWithoutAliasesInTransportOrProviderContracts()
    {
        var assembly = typeof(IWorkspaceReviewCatalog).Assembly;
        Assert.Equal("Epic.Labs.Reviews.Contracts", assembly.GetName().Name);
        Assert.Same(assembly, typeof(IWorkspaceFlagReview).Assembly);
        Assert.Same(assembly, typeof(PullRequestSummary).Assembly);
        Assert.Same(assembly, typeof(PullRequestReviewReference).Assembly);
        foreach (var type in assembly.GetExportedTypes())
        {
            Assert.Equal("Epic.Labs.Reviews.Contracts", type.Namespace);
            Assert.Null(typeof(IMcpModule).Assembly.GetType("Epic.Mcp." + type.Name));
            Assert.DoesNotContain(typeof(ProviderRepositoryDto).Assembly.GetExportedTypes(), providerType => providerType.Name == type.Name);
        }
        Assert.Equal("Epic.Providers.Contracts", typeof(ProviderRepositoryDto).Assembly.GetName().Name);
        Assert.Same(typeof(ProviderRepositoryDto).Assembly, typeof(PullRequestSnapshotDto).Assembly);
        Assert.Same(typeof(ProviderRepositoryDto).Assembly, typeof(PullRequestEvidenceDto).Assembly);
    }

    [Fact]
    public void PublishedReviewApi_HasNoDomainPersistenceApplicationOrTransportDependency()
    {
        var references = typeof(IWorkspaceReviewCatalog).Assembly.GetReferencedAssemblies();
        Assert.Equal(new[] { "Epic.Providers.Contracts" }, references.Where(reference => !reference.Name!.StartsWith("System.", StringComparison.Ordinal))
            .Select(reference => reference.Name).Order(StringComparer.Ordinal));
    }
}
