using System.Text.RegularExpressions;
using Epic.Testing;
using Epic.UnitTests;
using ModelContextProtocol.Client;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Holds what a connected installation says about storage to what its tools declare. The rule that a write names
/// its storage is a rule of the tools that take the argument. A tool that writes and takes none writes on this PC,
/// and the instructions of the server and the guide for an operator name each of those.
/// </summary>
[Property("Boundary", "Contract")]
public sealed partial class ConnectedIndexInstructionsTests
{
    /// <summary>
    /// The instructions name, as tools that take no storage, exactly the Index tools that write and whose input
    /// schema has no storage argument. They state the rule for a write as a rule of the tools that take one, and no
    /// longer as a rule of every write or of every result.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C19")]
    public async Task Instructions_OfAConnectedInstallation_NameEachWriteThatTakesNoStorage(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(new ScriptedHost(), cancellationToken);

        // Act
        string[] expected = await WritesWithoutAStorageAsync(server, cancellationToken);
        string instructions = server.Client.ServerInstructions ?? "";

        // Assert
        string[] sentences = [.. Sentences(instructions).Where(sentence => sentence.Contains("no storage", StringComparison.Ordinal))];
        await Assert.That(expected).IsNotEmpty();
        await Assert.That(sentences.SelectMany(ToolNames).Distinct()).IsEquivalentTo(expected);
        await Assert.That(sentences.All(sentence => sentence.Contains("on this PC", StringComparison.Ordinal))).IsTrue();
        await Assert.That(instructions).Contains("A write with such a tool must pass storage")
            .And.DoesNotContain("A write must pass storage").And.DoesNotContain("every result names");
    }

    /// <summary>
    /// The guide for an operator names the same tools in its chapter on connected mode, so a reader does not take the
    /// rule for a write as a guard on every write, or the local indexes as untouched by a call without a storage.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C19")]
    public async Task OperatorGuide_OnConnectedMode_NamesEachWriteThatTakesNoStorage(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(new ScriptedHost(), cancellationToken);
        string guide = await File.ReadAllTextAsync(Path.Combine(RepositoryPaths.Root, "docs", "security-configuration.md"), cancellationToken);
        string chapter = guide[guide.IndexOf("## Connected mode", StringComparison.Ordinal)..];

        // Act
        string[] expected = await WritesWithoutAStorageAsync(server, cancellationToken);

        // Assert
        string[] sentences = [.. Sentences(chapter).Where(sentence => sentence.Contains("take no `storage`", StringComparison.Ordinal))];
        await Assert.That(expected).IsNotEmpty();
        await Assert.That(sentences.SelectMany(ToolNames).Distinct()).IsEquivalentTo(expected);
        await Assert.That(chapter).DoesNotContain("A write must say where it goes")
            .And.DoesNotContain("its local Index tables only for a call that passes");
    }

    // The Index tools that write and whose input schema has no storage argument, as a client lists them. The tools that
    // copy an index between the two places are left out: each works on both, and both texts describe them by name.
    private static async Task<string[]> WritesWithoutAStorageAsync(ConnectedIndexServer server, CancellationToken cancellationToken)
    {
        IList<McpClientTool> tools = await server.Client.ListToolsAsync(cancellationToken: cancellationToken);
        return [.. tools.Select(tool => tool.ProtocolTool)
            .Where(tool => tool.Annotations?.ReadOnlyHint != true && !tool.InputSchema.GetProperty("properties").TryGetProperty("storage", out _)
                && tool.Name is not ("index_fetch" or "index_publish") && !ToolSurface.NeedAHost.Contains(tool.Name))
            .Select(tool => tool.Name).Order(StringComparer.Ordinal)];
    }

    private static string[] Sentences(string text) => text.Split(". ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static IEnumerable<string> ToolNames(string sentence) => ToolName().Matches(sentence).Select(match => match.Value);

    [GeneratedRegex("index_[a-z_]+")]
    private static partial Regex ToolName();
}
