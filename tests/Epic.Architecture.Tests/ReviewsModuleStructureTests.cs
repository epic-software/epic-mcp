using System.Reflection;
using System.Xml.Linq;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Reviews.Contracts.WorkItems;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "reviews-owned-contracts")]
public sealed class ReviewsModuleStructureTests
{
    /// <summary>
    /// Keeps the shared composition library discoverable alongside the Reviews layers it selects.
    /// </summary>
    [Fact]
    [EpicRequirement("reviews-composition-boundary")]
    public void Solution_GroupsAllReviewsProjectsUnderModulesReviews()
    {
        var solution = XDocument.Load(Path.Combine(RepositoryPaths.Root, "Epic.slnx"));
        XElement group = Assert.Single(solution.Descendants("Folder"), folder => (string?)folder.Attribute("Name") == "/src/modules/reviews/");
        var expected = new[] { "Epic.Reviews", "Epic.Reviews.Contracts", "Epic.Reviews.Domain", "Epic.Reviews.Data.Sql", "Epic.Reviews.Composition", "Epic.Modules.Reviews" };
        Assert.Equal(expected.Order(StringComparer.Ordinal), group.Elements("Project")
            .Select(project => Path.GetFileNameWithoutExtension((string)project.Attribute("Path")!)).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(solution.Descendants("Folder"), folder => ((string?)folder.Attribute("Name"))?.Contains("/domain/", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void DiscoveryFindingAndWorkItemContracts_AreOwnedByReviews()
    {
        Assembly assembly = typeof(IRepositoryService).Assembly;
        Assert.Equal("Epic.Reviews.Contracts", assembly.GetName().Name);
        Assert.Same(assembly, typeof(IGitOriginQueryService).Assembly);
        Assert.Same(assembly, typeof(IWorkItemReportService).Assembly);
        Assert.Same(assembly, typeof(IFindingService).Assembly);
        Assert.Same(assembly, typeof(RegisterFindingRequest).Assembly);
        Assert.Same(assembly, typeof(FindingResponse).Assembly);
        Assert.Same(assembly, typeof(FindingDetailResponse).Assembly);
        Assert.Same(assembly, typeof(FindingNoteResponse).Assembly);
        Assert.Same(assembly, typeof(FindingRevisionResponse).Assembly);
        Assert.Same(assembly, typeof(EvidencePayload).Assembly);
        Assert.Same(assembly, typeof(PullRequestPayload).Assembly);
        Assert.Equal("Epic.Workspace.Contracts", typeof(ProviderRepositoryDto).Assembly.GetName().Name);
        Assert.All(assembly.GetReferencedAssemblies(), dependency => Assert.True(dependency.Name == "Epic.Workspace.Contracts" || dependency.Name!.StartsWith("System.", StringComparison.Ordinal)));
    }
    /// <summary>
    /// Keeps protocol handlers in the module adapter while application workflows remain transport-free.
    /// </summary>
    [Fact]
    public void ReviewsApplication_DoesNotReferenceMcpAndModuleOwnsToolHandlers()
    {
        Assembly application = typeof(Epic.Reviews.Findings.FindingService).Assembly;
        Assert.DoesNotContain(application.GetReferencedAssemblies(), dependency =>
            dependency.Name == "Epic.Mcp" || dependency.Name!.StartsWith("ModelContextProtocol", StringComparison.Ordinal));
        Assert.Same(typeof(Epic.Modules.Reviews.ReviewsModule).Assembly, typeof(Epic.Modules.Reviews.FindingTools).Assembly);
    }

    /// <summary>
    /// Keeps the acceptance graph independent of transport, frontend builds and other owners' adapters.
    /// </summary>
    [Fact]
    [EpicRequirement("reviews-composition-boundary")]
    public void SharedReviewsComposition_IsTheOnlyNewOuterBoundary()
    {
        string root = RepositoryPaths.Root;
        var core = XDocument.Load(Path.Combine(root, "src", "Epic.Reviews.Composition", "Epic.Reviews.Composition.csproj"));
        Assert.Equal(new[] { "Epic.Reviews", "Epic.Reviews.Data.Sql" }, core.Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!)).Order(StringComparer.Ordinal));
        Assert.Empty(core.Descendants("PackageReference"));
        Assert.Empty(core.Descendants("Target"));
        Assert.Empty(core.Descendants("EmbeddedResource"));
        var module = XDocument.Load(Path.Combine(root, "src", "Epic.Modules.Reviews", "Epic.Modules.Reviews.csproj"));
        Assert.Contains(module.Descendants("ProjectReference"), reference =>
            Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!) == "Epic.Reviews.Composition");
        var tests = XDocument.Load(Path.Combine(root, "tests", "Epic.Reviews.Tests", "Epic.Reviews.Tests.csproj"));
        XElement[] references = tests.Descendants("ProjectReference").ToArray();
        Assert.NotEmpty(references);
        Assert.All(references, reference =>
        {
            string name = Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!);
            Assert.True(name.StartsWith("Epic.Reviews.", StringComparison.Ordinal) || name == "Epic.Database.Migrations",
                $"Reviews acceptance depends on unrelated implementation {name}.");
        });
    }

}
