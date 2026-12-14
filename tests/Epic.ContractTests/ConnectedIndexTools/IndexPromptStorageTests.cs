using System.Text.RegularExpressions;
using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedIndexTools;

/// <summary>
/// Verifies that the two Index prompts speak of the storages of the installation that serves them: both of them on an
/// installation that is connected to a host, and none on an installation that has only one.
/// </summary>
[Property("Boundary", "Contract")]
[EpicRequirement("REQ-C19")]
public sealed partial class IndexPromptStorageTests
{
    private const string Summarize = "index_summarize_document";
    private const string Author = "index_author_dossier";

    /// <summary>
    /// On a connected installation the instructions look in both storages, and every step that names a tool with a
    /// storage argument says which storage to pass. Without it a read goes to the host and a write is refused.
    /// </summary>
    /// <param name="prompt">The name of the prompt.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(Summarize)]
    [Arguments(Author)]
    public async Task Prompt_OfAConnectedInstallation_NamesTheStorageInEveryStepThatTakesOne(string prompt, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(new ScriptedHost(), cancellationToken);
        HashSet<string> taking = [.. (await server.Client.ListToolsAsync(cancellationToken: cancellationToken)).Select(tool => tool.ProtocolTool)
            .Where(tool => tool.InputSchema.GetProperty("properties").TryGetProperty("storage", out _)).Select(tool => tool.Name)];

        // Act
        string actual = await TextAsync(server.Client, prompt, cancellationToken);

        // Assert
        string[] steps = [.. actual.Split('\n').Where(line => line.Length > 0 && char.IsAsciiDigit(line[0])
            && ToolName().Matches(line).Any(name => taking.Contains(name.Value)))];
        await Assert.That(steps.Length).IsGreaterThan(2);
        await Assert.That(steps.Where(step => !step.Contains("storage", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(actual).Contains("with storage connected and again with storage local");
    }

    /// <summary>
    /// Before anything is written the person is asked where the dossier is kept, and is told who can read it there.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AuthorPrompt_OfAConnectedInstallation_ConfirmsWhereTheDossierIsKeptAndWhoReadsIt(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(new ScriptedHost(), cancellationToken);

        // Act
        string actual = await TextAsync(server.Client, Author, cancellationToken);

        // Assert
        string confirm = actual.Split('\n').Single(line => line.StartsWith("3. Confirm", StringComparison.Ordinal));
        await Assert.That(confirm).Contains("before you write anything").And.Contains("in which storage").And.Contains("everyone who signs in to the host");
    }

    /// <summary>
    /// An installation without a host has one storage, so its instructions do not speak of it.
    /// </summary>
    /// <param name="prompt">The name of the prompt.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(Summarize)]
    [Arguments(Author)]
    public async Task Prompt_OfAStandaloneInstallation_DoesNotSpeakOfAStorage(string prompt, CancellationToken cancellationToken)
    {
        // Arrange
        var local = new IndexTestApplication(new IndexTestStore(NoDatabase.Path, new SqliteWorkspaceCatalogQueryService(NoDatabase.Path)));
        await using InMemoryMcpSession session = await InMemoryMcpSession.StartAsync(LocalIndexModule.Create(NoDatabase.Path), services =>
        {
            services.AddSingleton<IIndexCatalogs>(local.Catalogs);
            services.AddSingleton<IIndexAccess>(local.Catalogs);
            services.AddSingleton<IIndexDocuments>(local.Documents);
            services.AddSingleton(local.Summaries);
            services.AddSingleton<IIndexDossiers>(local.Dossiers);
            services.AddSingleton(local.Changes);
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
        }, cancellationToken);

        // Act
        string actual = await TextAsync(session.Client, prompt, cancellationToken);

        // Assert
        await Assert.That(actual).DoesNotContain("storage").And.Contains("1. Call ").And.Contains("index_catalog");
    }

    private static async Task<string> TextAsync(McpClient client, string prompt, CancellationToken cancellationToken)
    {
        Dictionary<string, object?> arguments = prompt == Summarize ? new() { ["document"] = "Release notes" } : new() { ["workItemId"] = "42" };
        GetPromptResult result = await client.GetPromptAsync(prompt, arguments, cancellationToken: cancellationToken);
        return string.Join('\n', result.Messages.Select(message => message.Content).OfType<TextContentBlock>().Select(block => block.Text));
    }

    [GeneratedRegex("index_[a-z_]+")]
    private static partial Regex ToolName();
}
