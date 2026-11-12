using System.Xml.Linq;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.Repositories;
using Epic.Reviews.Contracts.WorkItems;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "reviews-owned-contracts")]
public sealed class ReviewsModuleStructureTests
{
    [Fact]
    public void Solution_GroupsAllReviewsProjectsUnderModulesReviews()
    {
        var solution = XDocument.Load(Path.Combine(ServerProcess.Repository, "Epic.slnx"));
        var group = Assert.Single(solution.Descendants("Folder"), folder => (string?)folder.Attribute("Name") == "/src/modules/reviews/");
        var expected = new[] { "Epic.Reviews", "Epic.Reviews.Contracts", "Epic.Reviews.Domain", "Epic.Reviews.Data.Sql", "Epic.Modules.Reviews" };
        Assert.Equal(expected.Order(StringComparer.Ordinal), group.Elements("Project")
            .Select(project => Path.GetFileNameWithoutExtension((string)project.Attribute("Path")!)).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(solution.Descendants("Folder"), folder => ((string?)folder.Attribute("Name"))?.Contains("/domain/", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void DiscoveryOriginAndWorkItemContracts_AreOwnedByReviews()
    {
        var assembly = typeof(IRepositoryService).Assembly;
        Assert.Equal("Epic.Reviews.Contracts", assembly.GetName().Name);
        Assert.Same(assembly, typeof(IGitOriginQueryService).Assembly);
        Assert.Same(assembly, typeof(IWorkItemReportService).Assembly);
        Assert.Same(assembly, typeof(ProviderRepositoryDto).Assembly);
        Assert.All(assembly.GetReferencedAssemblies(), dependency => Assert.StartsWith("System.", dependency.Name!, StringComparison.Ordinal));
    }
}
