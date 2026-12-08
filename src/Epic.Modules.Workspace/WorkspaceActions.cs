using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Configuration;
using Epic.Mcp;
using Epic.Primitives;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using ModelContextProtocol.Protocol;

namespace Epic.Modules.Workspace;

/// <summary>
/// Applies the Workspace module's one failure policy to every tool.
/// </summary>
internal static class WorkspaceToolEnvelope
{
    private const string WriteReferenceKey = "epic/reference";

    /// <summary>
    /// Shares the boundary for declared setup, repository, work item, settings and storage failures.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new("Workspace access is not authorized.", error =>
        error is WorkspaceSetupException or WorkspaceStorageException or RepositoryChangesException or WorkItemReportAccessException
            or ConfigurationRequestException or InputRuleException,
        error => error switch
        {
            WorkspaceStorageException storage => ToolResults.Error(
                storage.OutcomeUnknown ? ModuleFailure.OutcomeUnknown : ModuleFailure.Unavailable,
                storage.Message, StorageOutcome(storage, storage.ReadFailure), storage),
            WorkItemReportAccessException => ToolResults.Error(ModuleFailure.Unavailable, error.Message),
            _ => null
        });

    /// <summary>
    /// Supplies a recovery reference and the write outcome when storage can state it.
    /// </summary>
    internal static CallToolResult WriteFailure<T>(WorkspaceStorageException error, T reference, bool readBeforeWrite = false)
    {
        CallToolResult result = ToolResults.Error(error.OutcomeUnknown ? ModuleFailure.OutcomeUnknown : ModuleFailure.Unavailable,
            error.Message, StorageOutcome(error, error.ReadFailure && !readBeforeWrite), error);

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
            ? ToolResults.WithWriteOutcome(result, WriteOutcome.Rejected)
            : result;

    private static WriteOutcome? StorageOutcome(WorkspaceStorageException error, bool read) =>
        read ? null : error.OutcomeUnknown ? WriteOutcome.Unknown : WriteOutcome.Rejected;
}
