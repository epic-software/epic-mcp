using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Configuration;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Domain;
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
    internal static ToolEnvelope Instance { get; } = new("Workspace access is not authorized.", Classify);

    /// <summary>
    /// Classifies a failure the caller may be told about; this is the only place that knows the wire classification of a Workspace failure.
    /// </summary>
    /// <param name="error">The failure of an application operation.</param>
    /// <returns>The typed failure with its caller-readable message, or null when the failure must not reach the caller.</returns>
    internal static ModuleOperationFailure? Classify(Exception error) => error switch
    {
        WorkspaceDeletionException { Failure: WorkspaceDeletionFailure.Busy } or WorkspaceActivityBusyException =>
            new(ModuleFailure.Conflict, error.Message, WriteOutcome: WriteOutcome.Rejected),
        WorkspaceActivityUnavailableException =>
            new(ModuleFailure.Unavailable, error.Message, error, WriteOutcome.Rejected),
        WorkspaceStorageException storage => new(StorageFailure(storage), error.Message, error),
        WorkspaceProviderException { Failure: WorkspaceProviderFailure.InvalidRequest } => new(ModuleFailure.Validation, error.Message),
        WorkspaceProviderException { Failure: WorkspaceProviderFailure.NotFound } => new(ModuleFailure.NotFound, error.Message),
        WorkspaceProviderException => new(ModuleFailure.Unavailable, error.Message),
        WorkItemReportAccessException => new(ModuleFailure.Unavailable, error.Message),
        WorkspaceWorktreeException { OutcomeUnknown: true } =>
            new(ModuleFailure.OutcomeUnknown, ModuleErrorCodes.OutcomeUnknown + ": " + error.Message, error),
        WorkspaceSetupException { Failure: WorkspaceSetupFailure.DraftUnavailable } =>
            new(ModuleFailure.NotFound, error.Message, WriteOutcome: WriteOutcome.NotCommitted),
        WorkspaceSetupException { Failure: WorkspaceSetupFailure.DraftUsed } =>
            new(ModuleFailure.NotFound, error.Message, WriteOutcome: WriteOutcome.Rejected),
        WorkspaceSetupException or RepositoryChangesException or ConfigurationRequestException or WorkspaceRuleException or WorkspaceWorktreeException =>
            new(ModuleFailure.Validation, error.Message),
        _ => null
    };

    /// <summary>
    /// Supplies a recovery reference and the write outcome when storage can state it.
    /// </summary>
    /// <remarks>
    /// A write tool catches the storage failure itself when it can name what the caller must keep to recover. A
    /// failed read after the write says nothing about the write, so that failure states no outcome.
    /// </remarks>
    internal static CallToolResult WriteFailure<T>(WorkspaceStorageException error, T reference, bool readBeforeWrite = false)
    {
        WriteOutcome? outcome = error.ReadFailure && !readBeforeWrite ? null
            : error.OutcomeUnknown ? WriteOutcome.Unknown
            : WriteOutcome.Rejected;
        CallToolResult result = ToolResults.Error(StorageFailure(error), error.Message, outcome, error);
        result.Meta ??= new JsonObject();
        result.Meta[WriteReferenceKey] = JsonSerializer.SerializeToNode(reference, ModuleContract.Json);
        return result;
    }

    private static ModuleFailure StorageFailure(WorkspaceStorageException error) =>
        error.OutcomeUnknown ? ModuleFailure.OutcomeUnknown : ModuleFailure.Unavailable;
}
