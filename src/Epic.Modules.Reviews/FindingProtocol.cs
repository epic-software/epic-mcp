using Epic.Mcp;
using Epic.Reviews;
using ModelContextProtocol;

namespace Epic.Modules.Reviews;

/// <summary>
/// Keeps MCP error semantics outside provider-independent use cases and storage adapters.
/// </summary>
/// <remarks>
/// Used by the typed Finding and Flag tools, whose return values the SDK serializes, and by the HTTP action
/// handler. Every failure becomes a <see cref="ModuleOperationException"/> so the MCP SDK forwards its message
/// and the HTTP host selects a status from its <see cref="ModuleFailure"/>.
/// </remarks>
internal static class FindingProtocol
{
    private const string DeniedMessage = "Reviews access is not authorized.";

    /// <summary>
    /// Demands one capability, then runs the operation under the Reviews failure contract.
    /// </summary>
    /// <typeparam name="T">The operation result.</typeparam>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="action">Ordinal capability action to demand.</param>
    /// <param name="operation">The application operation to await once.</param>
    /// <returns>The unchanged application result.</returns>
    /// <exception cref="McpException">The caller lacks the capability; the message names the denial.</exception>
    /// <exception cref="ModuleOperationException">Validation or storage failed; see <see cref="Execute{T}(Func{ValueTask{T}})"/>.</exception>
    internal static ValueTask<T> Execute<T>(ICapabilityAuthorization authorization, string action, Func<ValueTask<T>> operation)
    {
        try
        {
            authorization.Demand(action);
        }
        catch (CapabilityDeniedException error)
        {
            throw new McpException(DeniedMessage, error);
        }

        return Execute(operation);
    }

    /// <summary>
    /// Translates validation and storage failure semantics into typed MCP errors while preserving cancellation.
    /// </summary>
    /// <typeparam name="T">The operation result.</typeparam>
    /// <param name="operation">The application operation to await once.</param>
    /// <returns>The unchanged application result.</returns>
    /// <exception cref="ModuleOperationException">
    /// Validation for rejected input, Conflict for a newer version, Unavailable for storage faults, or
    /// OutcomeUnknown when the write must be reconciled with the same operation key.
    /// </exception>
    internal static async ValueTask<T> Execute<T>(Func<ValueTask<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (FindingStorageException error)
        {
            throw Translate(error);
        }
        catch (ArgumentException error)
        {
            throw new ModuleOperationException(ModuleFailure.Validation, error.Message, error);
        }
    }

    private static ModuleOperationException Translate(FindingStorageException error) => error.Failure switch
    {
        FindingStorageFailure.OutcomeUnknown => new(ModuleFailure.OutcomeUnknown,
            ModuleErrorCodes.OutcomeUnknown + ": Registration outcome is uncertain. Reconcile using the same operation key.", error),
        FindingStorageFailure.Unavailable => new(ModuleFailure.Unavailable,
            ModuleErrorCodes.Unavailable + ": Findings storage is unavailable or contains invalid data.", error),
        _ => new(ModuleFailure.Conflict, "Findings update conflicts with a newer version.", error)
    };
}
