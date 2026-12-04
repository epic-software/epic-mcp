using System.Reflection;
using Epic.Mcp;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

[Property("Requirement", "reviews-contracts")]
public sealed class ReviewsContractsTests
{
    private static Assembly Sut => typeof(IReviewQueryService).Assembly;

    [Test]
    public async Task PublishedReviewApi_HasOneOwnerWithoutAliasesInTransportOrProviderContracts()
    {
        // Arrange
        Assembly assembly = Sut;

        // Act
        var actual = assembly.GetName().Name;

        // Assert
        await Assert.That(actual).IsEqualTo("Epic.Reviews.Contracts");
        await Assert.That(typeof(IFlagDecisionService).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(PullRequestSummary).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(PullRequestReviewReference).Assembly).IsSameReferenceAs(assembly);
        foreach (Type type in assembly.GetExportedTypes())
        {
            await Assert.That(type.Namespace == "Epic.Reviews.Contracts" || type.Namespace?.StartsWith("Epic.Reviews.Contracts.", StringComparison.Ordinal) == true).IsTrue();
            await Assert.That(typeof(IMcpModule).Assembly.GetType("Epic.Mcp." + type.Name)).IsNull();
        }
        await Assert.That(typeof(ProviderRepositoryDto).Assembly.GetName().Name).IsEqualTo("Epic.Workspace.Contracts");
        await Assert.That(typeof(PullRequestSnapshotDto).Assembly).IsNotSameReferenceAs(typeof(ProviderRepositoryDto).Assembly);
        await Assert.That(typeof(PullRequestEvidenceDto).Assembly).IsNotSameReferenceAs(typeof(ProviderRepositoryDto).Assembly);
    }

    [Test]
    public async Task PublishedReviewApi_HasNoDomainPersistenceApplicationOrTransportDependency()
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
