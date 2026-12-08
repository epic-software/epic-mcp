using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using ModelContextProtocol.Protocol;

namespace Epic.Modules.Workspace;

/// <summary>
/// Names the capability actions the Workspace module declares and demands.
/// </summary>
internal static class WorkspaceActions
{
    /// <summary>
    /// Reads workspaces, repositories, context links, changes and work items.
    /// </summary>
    internal const string Read = "workspace.read";

    /// <summary>
    /// Changes workspace settings, context links and repository assignments.
    /// </summary>
    internal const string Write = "workspace.write";

    /// <summary>
    /// Authorizes writes to a managed repository or worktree on disk.
    /// </summary>
    internal const string Checkout = WorkspaceCheckoutCapability.Action;
}

/// <summary>
/// Applies the Workspace module's one failure policy to every tool.
/// </summary>
internal static class WorkspaceToolEnvelope
{
    private const string WriteReferenceKey = "epic/reference";

    /// <summary>
    /// Shared envelope: setup, repository, work item, argument and JSON faults reach the caller; everything else propagates.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new("Workspace access is not authorized.", error =>
        error is WorkspaceSetupException or WorkspaceStorageException or RepositoryChangesException or WorkItemReportAccessException or WorkspaceWorktreeException or WorkspaceProviderException
            or ArgumentException or JsonException or KeyNotFoundException,
        error => error is WorkspaceStorageException storage
            ? ToolResults.Error(storage.Message, StorageOutcome(storage, storage.ReadFailure), storage)
            : null);

    /// <summary>
    /// Supplies a recovery reference and the write outcome when storage can state it.
    /// </summary>
    internal static CallToolResult WriteFailure<T>(WorkspaceStorageException error, T reference, bool readBeforeWrite = false)
    {
        CallToolResult result = ToolResults.Error(error.Message, StorageOutcome(error, error.ReadFailure && !readBeforeWrite), error);

        result.Meta ??= new JsonObject();
        result.Meta[WriteReferenceKey] = JsonSerializer.SerializeToNode(reference, ModuleContract.Json);
        return result;
    }

    /// <summary>
    /// Marks admission refusals while preserving the recovery metadata of classified storage failures.
    /// </summary>
    /// <param name="result">The result of a Workspace write tool.</param>
    /// <returns>The result, with a rejection added if the failure has no recovery reference or outcome.</returns>
    internal static CallToolResult Write(CallToolResult result) =>
        result.IsError == true && ToolResults.WriteOutcomeOf(result) is null && result.Meta?.ContainsKey(WriteReferenceKey) != true
            ? ToolResults.Rejected(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)))
            : result;

    private static WriteOutcome? StorageOutcome(WorkspaceStorageException error, bool read) =>
        read ? null : error.OutcomeUnknown ? WriteOutcome.Unknown : WriteOutcome.Rejected;
}
