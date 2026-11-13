using Epic.Reviews;
using ModelContextProtocol;

namespace Epic.Modules.Reviews;

/// <summary>
/// Keeps MCP error codes outside provider-independent use cases and storage adapters.
/// </summary>
internal static class FindingProtocol
{
    /// <summary>
    /// Translates storage failure semantics into MCP errors while preserving cancellation and validation failures.
    /// </summary>
    /// <typeparam name="T">The operation result.</typeparam>
    /// <param name="operation">The application operation to await once.</param>
    /// <returns>The unchanged application result.</returns>
    /// <exception cref="McpException">The adapter reports a storage failure; uncertain outcomes require reconciliation with the same operation key.</exception>
    internal static async ValueTask<T> Execute<T>(Func<ValueTask<T>> operation)
    {
        try { return await operation(); }
        catch (FindingStorageException error)
        {
            var message = error.Failure switch
            {
                FindingStorageFailure.OutcomeUnknown => "MOD102: Registration outcome is uncertain. Reconcile using the same operation key.",
                FindingStorageFailure.Unavailable => "MOD101: Findings storage is unavailable or contains invalid data.",
                _ => "Findings update conflicts with a newer version."
            };
            throw new McpException(message, error);
        }
    }
}
