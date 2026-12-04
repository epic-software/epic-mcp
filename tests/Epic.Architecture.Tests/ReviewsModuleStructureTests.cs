using System.Reflection;
using System.Xml.Linq;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.Architecture.Tests;

[Property("Requirement", "reviews-owned-contracts")]
public sealed class ReviewsModuleStructureTests
{
    private static XDocument Sut => XDocument.Load(Path.Combine(RepositoryPaths.Root, "Epic.slnx"));

    /// <summary>
    /// Keeps the shared composition library discoverable alongside the Reviews layers it selects.
    /// </summary>
    [Test]
    [EpicRequirement("reviews-composition-boundary")]
    public async Task Solution_GroupsAllReviewsProjectsUnderModulesReviews()
    {
        // Arrange
        XDocument solution = Sut;

        // Act
        IEnumerable<XElement> actual = solution.Descendants("Folder").Where(folder => (string?)folder.Attribute("Name") == "/src/modules/reviews/");

        // Assert
        XElement group = await Assert.That(actual).HasSingleItem();
        var expected = new[] { "Epic.Reviews", "Epic.Reviews.Contracts", "Epic.Reviews.Domain", "Epic.Reviews.Data.Sql", "Epic.Reviews.Composition", "Epic.Modules.Reviews" };
        await Assert.That(group.Elements("Project")
            .Select(project => Path.GetFileNameWithoutExtension((string)project.Attribute("Path")!)).Order(StringComparer.Ordinal)).IsEquivalentTo(expected.Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(solution.Descendants("Folder")).DoesNotContain(folder => ((string?)folder.Attribute("Name"))?.Contains("/domain/", StringComparison.Ordinal) == true);
    }

    [Test]
    public async Task DiscoveryAndFindingContracts_AreOwnedByReviews()
    {
        // Arrange
        Assembly assembly = typeof(IRepositoryService).Assembly;

        // Act
        var actual = assembly.GetName().Name;

        // Assert
        await Assert.That(actual).IsEqualTo("Epic.Reviews.Contracts");
        await Assert.That(typeof(IGitOriginQueryService).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(IFindingService).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(RegisterFindingRequest).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(FindingResponse).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(FindingDetailResponse).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(FindingNoteResponse).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(FindingRevisionResponse).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(EvidencePayload).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(PullRequestPayload).Assembly).IsSameReferenceAs(assembly);
        await Assert.That(typeof(ProviderRepositoryDto).Assembly.GetName().Name).IsEqualTo("Epic.Workspace.Contracts");
        foreach (AssemblyName dependency in assembly.GetReferencedAssemblies())
        {
            await Assert.That(dependency.Name == "Epic.Workspace.Contracts" || dependency.Name!.StartsWith("System.", StringComparison.Ordinal)).IsTrue();
        }
    }
    /// <summary>
    /// Keeps protocol handlers in the module adapter while application workflows remain transport-free.
    /// </summary>
    [Test]
    public async Task ReviewsApplication_DoesNotReferenceMcpAndModuleOwnsToolHandlers()
    {
        // Arrange
        Assembly application = typeof(Epic.Reviews.Findings.FindingService).Assembly;

        // Act
        AssemblyName[] actual = application.GetReferencedAssemblies();

        // Assert
        await Assert.That(actual).DoesNotContain(dependency =>
            dependency.Name == "Epic.Mcp" || dependency.Name!.StartsWith("ModelContextProtocol", StringComparison.Ordinal));
        await Assert.That(typeof(Epic.Modules.Reviews.FindingTools).Assembly).IsSameReferenceAs(typeof(Epic.Modules.Reviews.ReviewsModule).Assembly);
    }

    /// <summary>
    /// Keeps the acceptance graph independent of transport, frontend builds and other owners' adapters.
    /// </summary>
    [Test]
    [EpicRequirement("reviews-composition-boundary")]
    public async Task SharedReviewsComposition_IsTheOnlyNewOuterBoundary()
    {
        // Arrange
        string root = RepositoryPaths.Root;
        var core = XDocument.Load(Path.Combine(root, "src", "Epic.Reviews.Composition", "Epic.Reviews.Composition.csproj"));

        // Act
        IOrderedEnumerable<string> actual = core.Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!)).Order(StringComparer.Ordinal);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "Epic.Reviews", "Epic.Reviews.Data.Sql" }, CollectionOrdering.Matching);
        await Assert.That(core.Descendants("PackageReference")).IsEmpty();
        await Assert.That(core.Descendants("Target")).IsEmpty();
        await Assert.That(core.Descendants("EmbeddedResource")).IsEmpty();
        var module = XDocument.Load(Path.Combine(root, "src", "Epic.Modules.Reviews", "Epic.Modules.Reviews.csproj"));
        await Assert.That(module.Descendants("ProjectReference")).Contains(reference =>
            Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!) == "Epic.Reviews.Composition");
        var tests = XDocument.Load(Path.Combine(root, "tests", "Epic.Reviews.Tests", "Epic.Reviews.Tests.csproj"));
        XElement[] references = tests.Descendants("ProjectReference").ToArray();
        await Assert.That(references).IsNotEmpty();
        foreach (XElement reference in references)
        {
            string name = Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!);
            await Assert.That(name.StartsWith("Epic.Reviews.", StringComparison.Ordinal) || name == "Epic.Database.Migrations").IsTrue().Because($"Reviews acceptance depends on unrelated implementation {name}.");
        }
    }

}
