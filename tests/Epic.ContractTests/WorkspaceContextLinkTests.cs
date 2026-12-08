using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies over the wire that a link the installation asks about is made only with the person's consent: the
/// client asks the person when it can, a model's confirmed argument does not replace that answer, and a client
/// that cannot ask keeps the confirmed argument as its fallback.
/// </summary>
[Property("Requirement", "workspace-context-links")]
public sealed class WorkspaceContextLinkTests
{
    /// <summary>
    /// The person is asked which workspace is linked to the chat, and the link is made when they accept.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(WorkspaceWire.Handshake)]
    [Arguments(WorkspaceWire.PerRequest)]
    public async Task Link_PersonAccepts_LinksAfterAskingThem(string protocolVersion, CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(protocolVersion, "accept", askBeforeLinking: true, cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await Link(wire, "accepted", cancellationToken);

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(WorkspaceWire.Text(actual));
        await Assert.That(actual.StructuredContent!.Value.GetProperty("requiresConfirmation").GetBoolean()).IsFalse();
        await Assert.That(actual.StructuredContent.Value.GetProperty("workspaceId").GetGuid()).IsEqualTo(WorkspaceWire.Workspace);
        await Assert.That(wire.Asked).IsEquivalentTo(new[]
        {
            "Link the Epic workspace \"Payments\" to this chat? It also becomes the project default if the project has none."
        }, CollectionOrdering.Matching);
        await Assert.That(await LinkedWorkspace(wire, "accepted", cancellationToken)).IsEqualTo(WorkspaceWire.Workspace);
    }

    /// <summary>
    /// A person who declines or dismisses the question leaves the chat unlinked, even when the caller passed
    /// confirmed=true, and the failure says nothing was written.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    /// <param name="answer">What the person did with the question.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(WorkspaceWire.Handshake, "decline")]
    [Arguments(WorkspaceWire.PerRequest, "decline")]
    [Arguments(WorkspaceWire.PerRequest, "cancel")]
    public async Task Link_PersonDeclinesWhileTheCallerClaimsConsent_LinksNothing(string protocolVersion, string answer, CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(protocolVersion, answer, askBeforeLinking: true, cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await Link(wire, "declined", cancellationToken, confirmed: true);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(actual.StructuredContent).IsNull();
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(WorkspaceWire.Text(actual)).StartsWith("The person declined the link. Nothing was linked.", StringComparison.Ordinal);
        await Assert.That(wire.Asked).HasSingleItem();
        await Assert.That(await LinkedWorkspace(wire, "declined", cancellationToken)).IsNull();
    }

    /// <summary>
    /// A client that cannot ask gets requiresConfirmation and nothing is linked, until the caller passes
    /// confirmed=true after asking the user in the conversation.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(WorkspaceWire.Handshake)]
    [Arguments(WorkspaceWire.PerRequest)]
    public async Task Link_ClientWithoutElicitation_KeepsTheConfirmedArgumentAsFallback(string protocolVersion, CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(protocolVersion, askBeforeLinking: true, cancellationToken: cancellationToken);
        CallToolResult pending = await Link(wire, "fallback", cancellationToken);

        // Act
        CallToolResult actual = await Link(wire, "fallback", cancellationToken, confirmed: true);

        // Assert
        await Assert.That(pending.StructuredContent!.Value.GetProperty("requiresConfirmation").GetBoolean()).IsTrue();
        await Assert.That(pending.StructuredContent.Value.GetProperty("requestedWorkspaceId").GetGuid()).IsEqualTo(WorkspaceWire.Workspace);
        await Assert.That(pending.StructuredContent.Value.GetProperty("workspaceId").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(actual.StructuredContent!.Value.GetProperty("requiresConfirmation").GetBoolean()).IsFalse();
        await Assert.That(await LinkedWorkspace(wire, "fallback", cancellationToken)).IsEqualTo(WorkspaceWire.Workspace);
    }

    /// <summary>
    /// With automatic linking the person is not asked, whatever the client can do.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Link_AutomaticLinking_LinksWithoutAsking(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(answer: "decline", cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await Link(wire, "automatic", cancellationToken);

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(WorkspaceWire.Text(actual));
        await Assert.That(wire.Asked).IsEmpty();
        await Assert.That(await LinkedWorkspace(wire, "automatic", cancellationToken)).IsEqualTo(WorkspaceWire.Workspace);
    }

    /// <summary>
    /// The project question names what a yes changes, and a workspace that is not registered is refused before
    /// anyone is asked.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Link_ProjectScopeAndUnknownWorkspace_AskTheRightQuestionOrNone(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(answer: "accept", askBeforeLinking: true, cancellationToken: cancellationToken);

        // Act
        CallToolResult project = await wire.CallAsync("workspace_context_link", new()
        {
            ["workspaceId"] = WorkspaceWire.Workspace,
            ["context"] = WorkspaceWire.Context("project-scope"),
            ["scope"] = "project"
        }, cancellationToken);
        CallToolResult unknown = await wire.CallAsync("workspace_context_link", new()
        {
            ["workspaceId"] = Guid.NewGuid(),
            ["context"] = WorkspaceWire.Context("unknown")
        }, cancellationToken);

        // Assert
        await Assert.That(project.IsError == true).IsFalse().Because(WorkspaceWire.Text(project));
        await Assert.That(unknown.IsError).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(unknown)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(wire.Asked).IsEquivalentTo(new[]
        {
            "Make the Epic workspace \"Payments\" the default for this project? Chats with their own link keep it."
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// The Epic view asks with its own dialog: its app-only link waits for the click and never puts a second
    /// question to the person.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task LinkFromView_PersonClickedInTheView_LinksWithoutAskingAgain(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(answer: "decline", apps: true, askBeforeLinking: true, cancellationToken: cancellationToken);
        var arguments = new Dictionary<string, object?> { ["workspaceId"] = WorkspaceWire.Workspace, ["context"] = WorkspaceWire.Context("view") };
        CallToolResult pending = await wire.CallAsync("workspace_context_link_app", arguments, cancellationToken);

        // Act
        arguments["confirmed"] = true;
        CallToolResult actual = await wire.CallAsync("workspace_context_link_app", arguments, cancellationToken);

        // Assert
        await Assert.That(pending.StructuredContent!.Value.GetProperty("requiresConfirmation").GetBoolean()).IsTrue();
        await Assert.That(actual.StructuredContent!.Value.GetProperty("requiresConfirmation").GetBoolean()).IsFalse();
        await Assert.That(wire.Asked).IsEmpty();
        await Assert.That(await LinkedWorkspace(wire, "view", cancellationToken)).IsEqualTo(WorkspaceWire.Workspace);
    }

    /// <summary>
    /// A client without MCP Apps support, which hands every listed tool to its model, is neither offered the
    /// view's link nor allowed to call it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task LinkFromView_ClientWithoutApps_IsNeitherListedNorCallable(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(askBeforeLinking: true, cancellationToken: cancellationToken);

        // Act
        IList<ModelContextProtocol.Client.McpClientTool> listed = await wire.Client.ListToolsAsync(cancellationToken: cancellationToken);
        CallToolResult actual = await wire.CallAsync("workspace_context_link_app", new()
        {
            ["workspaceId"] = WorkspaceWire.Workspace,
            ["context"] = WorkspaceWire.Context("model"),
            ["confirmed"] = true
        }, cancellationToken);

        // Assert
        await Assert.That(listed.Select(tool => tool.Name)).DoesNotContain("workspace_context_link_app");
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(await LinkedWorkspace(wire, "model", cancellationToken)).IsNull();
    }

    /// <summary>
    /// A context identifier that breaks a Workspace rule is refused with the rule itself, in words the caller can act on.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    public async Task Resolve_ContextIdentifierBreaksARule_ReportsTheRule(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("workspace_context_resolve", new() { ["context"] = WorkspaceWire.Context("two\nlines") },
            cancellationToken);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(actual)).IsEqualTo("Use a nonblank single-line identifier of at most 512 characters.");
    }

    private static Task<CallToolResult> Link(WorkspaceWire wire, string thread, CancellationToken cancellationToken, bool confirmed = false)
    {
        var arguments = new Dictionary<string, object?> { ["workspaceId"] = WorkspaceWire.Workspace, ["context"] = WorkspaceWire.Context(thread) };
        if (confirmed)
        {
            arguments["confirmed"] = true;
        }

        return wire.CallAsync("workspace_context_link", arguments, cancellationToken);
    }

    // Reads which workspace the chat opens now; a fresh project per thread keeps one case's default out of another.
    private static async Task<Guid?> LinkedWorkspace(WorkspaceWire wire, string thread, CancellationToken cancellationToken)
    {
        CallToolResult resolved = await wire.CallAsync("workspace_context_resolve", new() { ["context"] = WorkspaceWire.Context(thread) }, cancellationToken);
        JsonElement workspace = resolved.StructuredContent!.Value.GetProperty("workspaceId");
        return workspace.ValueKind == JsonValueKind.Null ? null : workspace.GetGuid();
    }
}
