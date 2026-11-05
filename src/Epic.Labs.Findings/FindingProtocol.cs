using Epic.Labs.Findings;
using ModelContextProtocol;

namespace Epic.Labs.Findings;

/// <summary>
/// Keeps MCP error codes outside provider-independent use cases and storage adapters.
/// </summary>
internal static class FindingProtocol
{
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
