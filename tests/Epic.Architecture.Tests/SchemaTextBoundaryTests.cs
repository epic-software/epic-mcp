using System.Text.RegularExpressions;
using Epic.Testing;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps the text a model reads in tool schemas inside the MCP layer.
/// </summary>
/// <remarks>
/// The MCP SDK reads a member's <c>Description</c> attribute into the schema of every tool that carries the record.
/// On a contract or application record that text would tie the record to the tool surface: a tool rename would
/// reach the contract. A module supplies the text for those records through a schema description table instead.
/// </remarks>
[Property("Requirement", "project-boundaries")]
public sealed partial class SchemaTextBoundaryTests
{
    /// <summary>
    /// Only the MCP projects and the modules declare Description attributes.
    /// </summary>
    [Test]
    public async Task SourceProjects_OutsideTheMcpLayer_DeclareNoDescriptionAttributes()
    {
        // Arrange
        var source = Path.Combine(RepositoryPaths.Root, "src");

        // Act
        string[] actual = [.. Directory.EnumerateDirectories(source)
            .Where(project => !IsMcpLayer(Path.GetFileName(project)))
            .SelectMany(project => Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
            .Where(file => !IsBuildOutput(file) && DescriptionAttribute().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(RepositoryPaths.Root, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    private static bool IsMcpLayer(string project) =>
        project is "Epic.Mcp" or "Epic.Mcp.Host" || project.StartsWith("Epic.Modules.", StringComparison.Ordinal);

    private static bool IsBuildOutput(string file)
    {
        var separator = Path.DirectorySeparatorChar;
        return file.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
            || file.Contains($"{separator}bin{separator}", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"[\[,]\s*(?:\w+:\s*)?(?:System\.ComponentModel\.)?Description(?:Attribute)?\s*\(")]
    private static partial Regex DescriptionAttribute();
}
