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
            or ArgumentException or JsonException or KeyNotFoundException);

    /// <summary>
    /// Names the write the caller can reconcile and distinguishes an unconfirmed commit.
    /// </summary>
    internal static CallToolResult WriteFailure<T>(WorkspaceStorageException error, T reference, bool readBeforeWrite = false)
    {
        CallToolResult result = ToolResults.Error(error.Message);
        // The read may be the readback of a committed mutation.
        result.StructuredContent = error.ReadFailure && !readBeforeWrite
            ? JsonSerializer.SerializeToElement(new { reference }, ModuleContract.Json)
            : JsonSerializer.SerializeToElement(new { writeOutcome = error.OutcomeUnknown ? "Unknown" : "Rejected", reference }, ModuleContract.Json);

        return result;
    }
}
