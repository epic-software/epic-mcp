using System.Text.Json;
using Epic.Modules.Workspace;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that every Workspace tool declares the surface a model and a client rely on, and that its results
/// have the shape its output schema promises.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class WorkspaceToolSurfaceTests
{
    /// <summary>
    /// Each Workspace tool has a title, a description, a description on every parameter, explicit read-only,
    /// destructive and open-world annotations and an output schema.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_WorkspaceModule_ReportsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var module = new WorkspaceModule();

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// Parameters with a closed set of values declare it, so a model reads the choices instead of guessing them.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ListAsync_WorkspaceModule_DeclaresTheValueSetsOfItsChoices(CancellationToken cancellationToken)
    {
        // Arrange
        var module = new WorkspaceModule();

        // Act
        IReadOnlyList<Tool> actual = await ToolSurface.ListAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(Choices(actual, "epic_open", "module")).IsEquivalentTo(new[] { "workspace", "index", "designer" }, CollectionOrdering.Matching);
        foreach (var tool in new[] { "workspace_context_link", "workspace_context_link_app", "workspace_context_unlink" })
        {
            await Assert.That(Choices(actual, tool, "scope")).IsEquivalentTo(new[] { "thread", "project" }, CollectionOrdering.Matching);
        }

        foreach (var tool in new[] { "repository_changes_list", "repository_changes_patch" })
        {
            await Assert.That(Choices(actual, tool, "comparison"))
                .IsEquivalentTo(new[] { "workingTree", "againstMain", "previousCommit", "againstCommit" }, CollectionOrdering.Matching);
        }

        await Assert.That(Choices(actual, "repository_changes_patch", "layer"))
            .IsEquivalentTo(new[] { "committed", "staged", "unstaged", "conflict" }, CollectionOrdering.Matching);
        JsonElement limit = actual.Single(tool => tool.Name == "workspace_work_item_read").InputSchema.GetProperty("properties").GetProperty("limit");
        await Assert.That(limit.GetProperty("maximum").GetInt32()).IsEqualTo(Epic.Mcp.TextWindow.MaxLimit);
    }

    /// <summary>
    /// Existing Workspace tools return their declared payloads. Checkout tools use the Git-backed fixture in <see cref="WorkspaceRepositoryWireTests"/>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task CallToolAsync_SetupAndChangesTools_ReturnTheDeclaredShape(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken);
        IReadOnlyList<Tool> tools = await ToolSurface.ListAsync(new WorkspaceModule(), cancellationToken: cancellationToken);
        Guid workspace = WorkspaceWire.Workspace;
        Guid repository = WorkspaceWire.Repository;
        object context = WorkspaceWire.Context("surface");
        var calls = new (string Tool, Dictionary<string, object?> Arguments)[]
        {
            ("epic_open", new() { ["context"] = context }),
            ("workspace_open", new() { ["context"] = context }),
            ("workspace_create", new() { ["context"] = context }),
            ("workspace_browse_folders", new()),
            ("workspace_context_resolve", new() { ["context"] = context }),
            ("workspace_context_link", new() { ["workspaceId"] = workspace, ["context"] = context }),
            ("workspace_context_link_app", new() { ["workspaceId"] = workspace, ["context"] = context, ["scope"] = "project" }),
            ("workspace_context_unlink", new() { ["context"] = context }),
            ("workspace_remember", new() { ["workspaceId"] = workspace, ["context"] = context }),
            ("settings_pages_list", new()),
            ("settings_page_get", new() { ["pageId"] = "workspace.context" }),
            ("settings_page_save", new() { ["pageId"] = "workspace.context", ["values"] = new { askBeforeLinking = false } }),
            ("workspace_work_item_read", new() { ["workItemId"] = 42 }),
            ("repository_changes_list", new() { ["workspaceId"] = workspace, ["repositoryId"] = repository, ["comparison"] = "workingTree" }),
            ("repository_changes_patch", new()
            {
                ["workspaceId"] = workspace, ["repositoryId"] = repository, ["layer"] = "unstaged", ["path"] = "src/api.cs",
                ["headCommit"] = WorkspaceWire.FixedDiffReader.Head, ["baseCommit"] = null, ["comparison"] = "workingTree"
            }),
            ("repository_commits_list", new() { ["workspaceId"] = workspace, ["repositoryId"] = repository }),
            ("repository_main_activity", new() { ["workspaceId"] = workspace, ["repositoryId"] = repository }),
            ("repository_main_activity_links", new()
            {
                ["workspaceId"] = workspace, ["repositoryId"] = repository, ["baseRef"] = "origin/main",
                ["headCommit"] = WorkspaceWire.FixedDiffReader.Head
            }),
        };
        string draft = (await wire.CallAsync("workspace_create", new(), cancellationToken)).StructuredContent!.Value.GetProperty("draftId").GetString()!;
        calls = [.. calls, ("workspace_launch", new() { ["draftId"] = draft, ["name"] = "Second", ["repositories"] = Array.Empty<object>() })];

        // Act
        var actual = new List<string>();
        foreach ((string name, Dictionary<string, object?> arguments) in calls)
        {
            CallToolResult result = await wire.CallAsync(name, arguments, cancellationToken);
            actual.AddRange(ToolSurface.ResultProblems(tools.Single(tool => tool.Name == name), result).Select(problem => $"{name}: {problem} {WorkspaceWire.Text(result)}"));
            if (name == "repository_main_activity")
            {
                await WebPayload.MatchAsync(name, "populated", result, cancellationToken);
            }
            else if (name == "repository_main_activity_links")
            {
                await WebPayload.MatchAsync(name, "unbound", result, cancellationToken);
            }
        }

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That(tools.Select(tool => tool.Name).Except(WorkspaceRepositoryTools.Names).Except(calls.Select(call => call.Tool))).IsEmpty();
    }

    /// <summary>
    /// Keeps the local history callable when storage for the optional hosted read is unavailable.
    /// </summary>
    [Test]
    public async Task CallToolAsync_HostedCheckoutReadFails_StillReturnsLocalMainActivity(CancellationToken cancellationToken)
    {
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true,
            overrides: services => services.AddSingleton<IWorkspaceHostedCheckoutReader>(new UnavailableHostedCheckout()),
            cancellationToken: cancellationToken);
        Dictionary<string, object?> scope = new()
        {
            ["workspaceId"] = WorkspaceWire.Workspace,
            ["repositoryId"] = WorkspaceWire.Repository
        };

        CallToolResult activity = await wire.CallAsync("repository_main_activity", scope, cancellationToken);
        CallToolResult links = await wire.CallAsync("repository_main_activity_links", new(scope)
        {
            ["baseRef"] = "origin/main",
            ["headCommit"] = WorkspaceWire.FixedDiffReader.Head
        }, cancellationToken);

        await Assert.That(activity.IsError == true).IsFalse();
        await Assert.That(activity.StructuredContent!.Value.GetProperty("commits")[0].GetProperty("sha").GetString())
            .IsEqualTo(WorkspaceWire.FixedDiffReader.Head);
        await Assert.That(links.IsError == true).IsTrue();
        await Assert.That(WorkspaceWire.Text(links)).Contains("Workspace storage is temporarily unavailable");
    }

    private sealed class UnavailableHostedCheckout : IWorkspaceHostedCheckoutReader
    {
        public HostedCheckoutSnapshot? ReadCheckout(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
            throw new WorkspaceStorageException(outcomeUnknown: false, readFailure: true);
    }

    private static string[] Choices(IReadOnlyList<Tool> tools, string tool, string parameter)
    {
        JsonElement schema = tools.Single(candidate => candidate.Name == tool).InputSchema.GetProperty("properties").GetProperty(parameter);
        return [.. schema.GetProperty("enum").EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!)];
    }
}
