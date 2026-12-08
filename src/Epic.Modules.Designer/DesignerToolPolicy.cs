using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Protocol;

namespace Epic.Modules.Designer;

/// <summary>
/// Maps Designer application failures consistently across its MCP tools.
/// </summary>
internal static class DesignerToolPolicy
{
    private static readonly ToolEnvelope s_envelope = new("Designer access is not authorized.", Classify);

    /// <summary>
    /// Applies the same authorization and errors to a local operation.
    /// </summary>
    internal static Task<CallToolResult> Run<T>(ICapabilityAuthorization authorization, string[] actions, Func<T> operation) =>
        RunAsync(authorization, actions, () => Task.FromResult(operation()));

    /// <summary>
    /// Demands capabilities before invoking the application and reporting its declared failures.
    /// </summary>
    internal static Task<CallToolResult> RunAsync<T>(ICapabilityAuthorization authorization, string[] actions, Func<Task<T>> operation) =>
        s_envelope.RunAsync(authorization, actions, actions.Contains(DesignerActions.Write),
            async () => ToolResults.Ok(await operation().ConfigureAwait(false))).AsTask();

    private static ModuleOperationException? Classify(Exception error) => error switch
    {
        DesignerValidationException => new(ModuleFailure.Validation, error.Message),
        DesignerConflictException => new(ModuleFailure.Conflict, error.Message),
        DesignerNotFoundException => new(ModuleFailure.NotFound, error.Message),
        DesignerSourceException => new(ModuleFailure.Unavailable, error.Message),
        DesignerStorageException storage => StorageFailure(error, storage.OutcomeUnknown),
        WorkspaceStorageException storage => StorageFailure(error, storage.OutcomeUnknown),
        _ => null
    };

    private static ModuleOperationException StorageFailure(Exception error, bool outcomeUnknown)
    {
        ModuleFailure kind = outcomeUnknown ? ModuleFailure.OutcomeUnknown : ModuleFailure.Unavailable;
        return new(kind, ModuleErrorCodes.For(kind) + ": " + error.Message, error);
    }
}
