using ModelContextProtocol;

namespace Epic.Mcp;

/// <summary>
/// Turns the failure of a resource read into the exception that tells the client what went wrong.
/// </summary>
/// <remarks>
/// A resource read has no result that states a failure, so it ends in a JSON-RPC error. A resource that does not
/// exist is reported with <see cref="McpErrorCode.InvalidParams"/> (-32602), the code that the 2026-07-28 revision
/// names for it and that the SDK asks of new code. A client of an older revision, where the code was -32002,
/// receives -32602 as well. Every other failure keeps the code that the SDK gives an exception that names none.
/// </remarks>
public static class ResourceFailures
{
    /// <summary>
    /// Builds the exception for a failed resource read.
    /// </summary>
    /// <param name="failure">The failure as the caller may see it.</param>
    /// <param name="cause">The original failure for local diagnostics, or null to keep it out of the exception.</param>
    /// <returns>
    /// An <see cref="McpProtocolException"/> with <see cref="McpErrorCode.InvalidParams"/> when the addressed entity
    /// does not exist. Otherwise an <see cref="McpException"/> that names no code. Both carry the message of the failure.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="failure"/> is null.</exception>
    public static McpException ToException(ToolFailure failure, Exception? cause = null)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Failure == ModuleFailure.NotFound
            ? new McpProtocolException(failure.Message, cause, McpErrorCode.InvalidParams)
            : new McpException(failure.Message, cause);
    }
}
