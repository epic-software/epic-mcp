using System.Xml.Linq;
using Epic.Testing;
using Xunit;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps an ordinary solution test run independent of package preparation and child hosts.
/// </summary>
[Trait("Requirement", "test-execution")]
public sealed class TestExecutionBoundaryTests
{
    /// <summary>
    /// Requires explicit selection of the process stage so adding coverage cannot silently slow the default command.
    /// </summary>
    [Fact]
    public void DefaultSolution_ContainsStructuralChecksAndExcludesTheProcessStage()
    {
        var solution = XDocument.Load(Path.Combine(RepositoryPaths.Root, "Epic.slnx"));
        string[] projects = solution.Descendants("Project")
            .Select(project => Path.GetFileNameWithoutExtension((string)project.Attribute("Path")!)).ToArray();

        Assert.Contains("Epic.Architecture.Tests", projects);
        Assert.DoesNotContain("Epic.Process.Tests", projects);
    }
}
