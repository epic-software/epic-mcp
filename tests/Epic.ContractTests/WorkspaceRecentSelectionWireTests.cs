using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies over the wire what a launch opens when no link selects a workspace: the only workspace as the
/// implicit choice, or the last selection as a fallback that every entry tool reports the same way.
/// </summary>
[Property("Boundary", "Contract"), Property("Requirement", "workspace-recent-selection")]
public sealed class WorkspaceRecentSelectionWireTests
{
    private static readonly object s_chooser = new { authority = "test/account", threadId = "chooser" };
    private static readonly object s_newChat = new { authority = "test/account", threadId = "new-chat" };

    /// <summary>
    /// The view links an unlinked chat only to a workspace that opened without a source, so the only workspace
    /// must keep opening that way after it was remembered.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task OpenEpic_OnlyWorkspaceWithASavedSelection_OpensItWithoutASource(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken);
        await ReadAsync(wire, "workspace_remember", new() { ["workspaceId"] = WorkspaceWire.Workspace, ["context"] = s_chooser }, cancellationToken);

        // Act
        JsonElement actual = (await ReadAsync(wire, "epic_open", new() { ["context"] = s_newChat }, cancellationToken)).GetProperty("workspaceEntry");

        // Assert
        await Assert.That(actual.GetProperty("workspace").GetProperty("id").GetGuid()).IsEqualTo(WorkspaceWire.Workspace);
        await Assert.That(actual.GetProperty("selectionSource").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    /// <summary>
    /// The launcher and the Workspace entry answer an unlinked chat with the same workspace and source, and the
    /// text says that the chat is not linked to it.
    /// </summary>
    /// <param name="tool">The entry tool.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments("epic_open")]
    [Arguments("workspace_open")]
    public async Task EntryTool_UnlinkedChatWithTwoWorkspaces_RestoresTheLastSelectionAsAFallback(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken);
        Guid second = await AddWorkspaceAsync(wire, cancellationToken);
        await ReadAsync(wire, "workspace_remember", new() { ["workspaceId"] = second, ["context"] = s_chooser }, cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync(tool, new() { ["context"] = s_newChat }, cancellationToken);

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(WorkspaceWire.Text(actual));
        JsonElement entry = tool == "epic_open" ? actual.StructuredContent!.Value.GetProperty("workspaceEntry") : actual.StructuredContent!.Value;
        await Assert.That(entry.GetProperty("workspace").GetProperty("id").GetGuid()).IsEqualTo(second);
        await Assert.That(entry.GetProperty("selectionSource").GetString()).IsEqualTo("recent");
        await Assert.That(WorkspaceWire.Text(actual)).Contains("this chat is not linked to it", StringComparison.Ordinal);
        JsonElement link = await ReadAsync(wire, "workspace_context_resolve", new() { ["context"] = s_newChat }, cancellationToken);
        await Assert.That(link.GetProperty("workspaceId").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    /// <summary>
    /// A refused selection is an error the view can log, and it replaces nothing.
    /// </summary>
    /// <param name="refusal">What the call gets wrong.</param>
    /// <param name="expected">The message the caller reads.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments("unregistered", "The workspace is not registered in this installation.")]
    [Arguments("blank-authority", "Use a nonblank single-line identifier of at most 256 characters. (Parameter 'authority')")]
    [Arguments("no-thread-or-project", "Provide a stable thread or project identifier.")]
    public async Task Remember_RefusedSelection_IsRejectedAndKeepsTheEarlierOne(string refusal, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken);
        Guid second = await AddWorkspaceAsync(wire, cancellationToken);
        await ReadAsync(wire, "workspace_remember", new() { ["workspaceId"] = second, ["context"] = s_chooser }, cancellationToken);
        Dictionary<string, object?> arguments = refusal switch
        {
            "unregistered" => new() { ["workspaceId"] = Guid.NewGuid(), ["context"] = s_chooser },
            "blank-authority" => new() { ["workspaceId"] = WorkspaceWire.Workspace, ["context"] = new { authority = "", threadId = "chooser" } },
            _ => new() { ["workspaceId"] = WorkspaceWire.Workspace, ["context"] = new { authority = "test/account" } }
        };

        // Act
        CallToolResult actual = await wire.CallAsync("workspace_remember", arguments, cancellationToken);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(actual)).IsEqualTo(expected);
        await Assert.That(actual.Meta?["epic/writeOutcome"]?.GetValue<string>()).IsEqualTo("Rejected");
        JsonElement launch = await ReadAsync(wire, "epic_open", new() { ["context"] = s_newChat }, cancellationToken);
        await Assert.That(launch.GetProperty("workspaceEntry").GetProperty("workspace").GetProperty("id").GetGuid()).IsEqualTo(second);
    }

    private static async Task<Guid> AddWorkspaceAsync(WorkspaceWire wire, CancellationToken cancellationToken)
    {
        Guid draft = (await ReadAsync(wire, "workspace_create", new(), cancellationToken)).GetProperty("draftId").GetGuid();
        await ReadAsync(wire, "workspace_launch", new() { ["draftId"] = draft, ["name"] = "Recently opened", ["repositories"] = Array.Empty<object>() },
            cancellationToken);
        return draft;
    }

    private static async Task<JsonElement> ReadAsync(WorkspaceWire wire, string tool, Dictionary<string, object?> arguments,
        CancellationToken cancellationToken)
    {
        CallToolResult result = await wire.CallAsync(tool, arguments, cancellationToken);
        await Assert.That(result.IsError == true).IsFalse().Because(WorkspaceWire.Text(result));
        return result.StructuredContent!.Value;
    }
}
