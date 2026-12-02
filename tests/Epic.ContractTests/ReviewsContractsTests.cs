using System.Reflection;
using Epic.Mcp;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "reviews-contracts")]
public sealed class ReviewsContractsTests
{
    [Fact]
    public void PublishedReviewApi_HasOneOwnerWithoutAliasesInTransportOrProviderContracts()
    {
        Assembly assembly = typeof(IReviewQueryService).Assembly;
        Assert.Equal("Epic.Reviews.Contracts", assembly.GetName().Name);
        Assert.Same(assembly, typeof(IFlagDecisionService).Assembly);
        Assert.Same(assembly, typeof(PullRequestSummary).Assembly);
        Assert.Same(assembly, typeof(PullRequestReviewReference).Assembly);
        foreach (Type type in assembly.GetExportedTypes())
        {
            Assert.True(type.Namespace == "Epic.Reviews.Contracts" || type.Namespace?.StartsWith("Epic.Reviews.Contracts.", StringComparison.Ordinal) == true);
            Assert.Null(typeof(IMcpModule).Assembly.GetType("Epic.Mcp." + type.Name));
        }
        Assert.Equal("Epic.Workspace.Contracts", typeof(ProviderRepositoryDto).Assembly.GetName().Name);
        Assert.NotSame(typeof(ProviderRepositoryDto).Assembly, typeof(PullRequestSnapshotDto).Assembly);
        Assert.NotSame(typeof(ProviderRepositoryDto).Assembly, typeof(PullRequestEvidenceDto).Assembly);
    }

    [Fact]
    public void PublishedReviewApi_HasNoDomainPersistenceApplicationOrTransportDependency()
    {
        AssemblyName[] references = typeof(IReviewQueryService).Assembly.GetReferencedAssemblies();
        Assert.All(references, reference => Assert.True(reference.Name == "Epic.Workspace.Contracts" || reference.Name!.StartsWith("System.", StringComparison.Ordinal)));
    }
}
