using System.Text.Json;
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
    /// <summary>
    /// Applies the same authorization and errors to a local operation.
    /// </summary>
    internal static Task<CallToolResult> Run<T>(ICapabilityAuthorization authorization, string[] actions, Func<T> operation) =>
        RunAsync(authorization, actions, () => Task.FromResult(operation()));

    /// <summary>
    /// Demands capabilities before invoking the application and reporting its declared failures.
    /// </summary>
    internal static async Task<CallToolResult> RunAsync<T>(ICapabilityAuthorization authorization, string[] actions, Func<Task<T>> operation)
    {
        bool write = actions.Contains(DesignerActions.Write);
        try
        {
            foreach (string action in actions)
            {
                authorization.Demand(action);
            }

            return ToolResults.Ok(await operation().ConfigureAwait(false));
        }
        catch (CapabilityDeniedException)
        {
            return Failure("Designer access is not authorized.", write);
        }
        catch (DesignerStorageException error)
        {
            return StorageFailure(error.Message, error.OutcomeUnknown, write);
        }
        catch (WorkspaceStorageException error)
        {
            return StorageFailure(error.Message, error.OutcomeUnknown, write);
        }
        catch (Exception error) when (error is DesignerValidationException or DesignerConflictException or DesignerNotFoundException or DesignerSourceException)
        {
            return Failure(error.Message, write);
        }
    }

    private static CallToolResult StorageFailure(string message, bool outcomeUnknown, bool write) =>
        Failure((outcomeUnknown ? ModuleErrorCodes.OutcomeUnknown : ModuleErrorCodes.Unavailable) + ": " + message,
            write, outcomeUnknown ? "Unknown" : "Rejected");

    private static CallToolResult Failure(string message, bool write, string outcome = "Rejected")
    {
        CallToolResult result = ToolResults.Error(message);
        if (write)
        {
            result.StructuredContent = JsonSerializer.SerializeToElement(new { writeOutcome = outcome }, ModuleContract.Json);
        }

        return result;
    }
}
