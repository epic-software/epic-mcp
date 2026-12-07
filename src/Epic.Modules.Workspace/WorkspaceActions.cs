using System.Text.Json;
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
    /// Creates workspaces, links contexts and browses host folders for setup.
    /// </summary>
    internal const string Write = "workspace.write";
}

/// <summary>
/// Applies the Workspace module's one failure policy to every tool.
/// </summary>
internal static class WorkspaceToolEnvelope
{
    /// <summary>
    /// Shared envelope: setup, repository, work item, argument and JSON faults reach the caller; everything else propagates.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new("Workspace access is not authorized.", error =>
        error is WorkspaceSetupException or WorkspaceStorageException or RepositoryChangesException or WorkItemReportAccessException
            or ArgumentException or JsonException or KeyNotFoundException,
        error => error is WorkspaceStorageException storage
            ? ToolResults.Error(storage.Message, storage.OutcomeUnknown ? WriteOutcome.Unknown : WriteOutcome.Rejected, storage)
            : null);

    /// <summary>
    /// States the outcome of a failed Workspace write: refused before anything was written.
    /// </summary>
    /// <remarks>
    /// A refusal before storage is rejected. A classified storage failure already carries its own outcome.
    /// </remarks>
    /// <param name="result">The result of a Workspace write tool.</param>
    /// <returns>The same result, with <see cref="WriteOutcome.Rejected"/> stated when it is an error without an outcome.</returns>
    internal static CallToolResult Write(CallToolResult result) =>
        result.IsError == true && ToolResults.WriteOutcomeOf(result) is null
            ? ToolResults.Rejected(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)))
            : result;
}
