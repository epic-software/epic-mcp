namespace Epic.Mcp;

/// <summary>
/// Marks an exception that a budget raises when it has no permit left for a call.
/// </summary>
/// <remarks>
/// The budget exceptions derive from an exception type of the MCP SDK, so that the SDK forwards their message to
/// the client. This library references no MCP package and cannot name them. <see cref="ModuleInvocation"/> reads
/// this marker instead and reports every exception that carries it as <see cref="ModuleFailure.Throttled"/>, with
/// the message of the exception. A new budget exception implements the marker and needs no change here.
/// </remarks>
public interface IBudgetRefusal;
