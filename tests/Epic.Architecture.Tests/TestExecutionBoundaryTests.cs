using System.Xml.Linq;
using Epic.Testing;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps an ordinary solution test run independent of package preparation and child hosts.
/// </summary>
[Property("Requirement", "test-execution")]
public sealed class TestExecutionBoundaryTests
{
    private static XDocument Sut => XDocument.Load(Path.Combine(RepositoryPaths.Root, "Epic.slnx"));

    /// <summary>
    /// Requires explicit selection of the process stage so adding coverage cannot silently slow the default command.
    /// </summary>
    [Test]
    public async Task DefaultSolution_ContainsStructuralChecksAndExcludesTheProcessStage()
    {
        // Arrange
        XDocument solution = Sut;

        // Act
        string[] projects = solution.Descendants("Project")
            .Select(project => Path.GetFileNameWithoutExtension((string)project.Attribute("Path")!)).ToArray();

        // Assert
        await Assert.That(projects).Contains("Epic.Architecture.Tests");
        await Assert.That(projects).DoesNotContain("Epic.Process.Tests");
    }
}
