using ModelContextProtocol;

namespace Epic.Mcp;

/// <summary>
/// Signals that the configured operation budget has no permit left for this call.
/// </summary>
/// <remarks>
/// Derives from <see cref="McpException"/> so the SDK forwards <see cref="Text"/> to the MCP client. That base type
/// keeps it in this project: the other failure kinds live in the request library, which references no MCP package
/// and knows this exception by <see cref="IBudgetRefusal"/>.
/// </remarks>
public sealed class OperationBudgetExceededException() : McpException(Text), IBudgetRefusal
{
    /// <summary>
    /// The one message every budget rejection carries.
    /// </summary>
    public const string Text = "Request limit exceeded. Retry later.";
}
