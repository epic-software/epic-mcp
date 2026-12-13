using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Mcp;

/// <summary>
/// Applies the checks every tool call passes before a module's tool runs.
/// </summary>
/// <remarks>
/// Two rules hold for every module. A tool declared for the app view alone is neither listed to nor callable by
/// a client that did not declare MCP Apps support, because such a client hands every listed tool to the model.
/// The filter reports missing or unknown arguments, incompatible JSON types and values that a parameter cannot
/// hold when it can identify them before binding. These calls do not run the tool or consume an operation permit. Each refusal is an error
/// result that states <see cref="WriteOutcome.Rejected"/> in its metadata and carries no structured content,
/// so it is the same for a tool with and without an output schema.
/// </remarks>
public static partial class ToolBoundary
{
    private const string UnknownTool = "unknown";

    private static readonly Func<ILogger, string?, string, IDisposable?> s_beginCall =
        LoggerMessage.DefineScope<string?, string>("Tool {Tool}, request {RequestId}");

    /// <summary>
    /// Registers the list and call filters on the host's server builder.
    /// </summary>
    /// <param name="server">Host-owned SDK builder; modules may register their tools before or after this call.</param>
    /// <returns>The builder provided in <paramref name="server"/>.</returns>
    public static IMcpServerBuilder WithToolBoundary(this IMcpServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return WithBoundary(server, describeCause: null);
    }

    /// <summary>
    /// Adds the tool boundary for a host whose log must hold no text that a client sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The message of a failure is written for the client and may repeat what the client sent, and so may the text of
    /// its cause. With this overload the boundary logs every failed call itself, without such text: a classified
    /// failure with its code and kind, any other failure as unclassified, both with what
    /// <paramref name="describeCause"/> makes of the cause. Neither a message nor an exception is logged. The scope
    /// of a call names the tool only when it is a registered one, and the request ID only when it is a number.
    /// </para>
    /// <para>
    /// The SDK logs for itself, and this boundary cannot change what it writes there: a failure of the protocol, such
    /// as a call of a tool that does not exist, with the name and the message the client gets, and a resource that
    /// cannot be read with its address. A host that must keep those out of its log turns the log categories of the SDK
    /// off. It loses no failed tool call by that, because the boundary logs each one.
    /// </para>
    /// </remarks>
    /// <param name="server">The server to add the boundary to.</param>
    /// <param name="describeCause">Describes the cause of a failure without any text a client sent.</param>
    /// <returns>The server.</returns>
    public static IMcpServerBuilder WithToolBoundary(this IMcpServerBuilder server, Func<Exception, string> describeCause)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(describeCause);
        return WithBoundary(server, describeCause);
    }

    private static IMcpServerBuilder WithBoundary(IMcpServerBuilder server, Func<Exception, string>? describeCause)
    {
        // The SDK handles exceptions outside its call filter. Scope the enclosing message so its log shares the call ID.
        server.WithMessageFilters(filters => filters.AddIncomingFilter(next => async (context, cancellationToken) =>
        {
            if (context.JsonRpcMessage is not JsonRpcRequest { Method: "tools/call" } request)
            {
                await next(context, cancellationToken).ConfigureAwait(false);
                return;
            }

            string? tool = request.Params is JsonObject parameters && parameters["name"] is JsonValue name
                && name.TryGetValue(out string? value) ? value : null;
            string requestId = request.Id.ToString();
            if (describeCause is not null)
            {
                // Both values are the client's. Only a name the server registered and a number say nothing else.
                tool = tool is not null && context.Server.ServerOptions.ToolCollection is { } tools && tools.TryGetPrimitive(tool, out _)
                    ? tool : UnknownTool;
                requestId = request.Id.Id is long ? requestId : "text";
            }

            ILogger? logger = ToolLogger(context.Services ?? context.Server.Services);
            using IDisposable? scope = logger is null ? null : s_beginCall(logger, tool, requestId);
            await next(context, cancellationToken).ConfigureAwait(false);
        }));
        return server.WithRequestFilters(filters =>
        {
            filters.AddListToolsFilter(next => async (context, cancellationToken) =>
            {
                ListToolsResult result = await next(context, cancellationToken).ConfigureAwait(false);
                if (!McpAppDisplay.IsAvailable(context.Server.ClientCapabilities))
                {
                    result.Tools = [.. result.Tools.Where(tool => !AppToolVisibility.IsAppOnly(tool))];
                }

                return result;
            });
            filters.AddCallToolFilter(next => async (context, cancellationToken) =>
            {
                McpServerTool? tool = FindTool(context);
                CallToolResult? refusal = Refuse(context, tool);
                CallToolResult result = refusal ?? await CallAsync(next, context, tool?.ProtocolTool, describeCause, cancellationToken).ConfigureAwait(false);
                if (result.IsError == true && ToolResults.FailureOf(result) is { } failure)
                {
                    if (ToolLogger(context.Services ?? context.Server.Services) is { } logger)
                    {
                        LogFailure(logger, failure, describeCause);
                    }
                }

                return result;
            });
        });
    }

    // A failure that no tool classified leaves the filter, and the SDK logs it as it is and answers the client with a
    // fixed text. Where the log must hold no text of a client, the boundary logs the failure by its description and
    // hands the SDK one that holds only that description. A failure of the protocol is handed on as it is, because
    // the SDK gives its message to the client, who sent the request; what the SDK logs of it is the host's to turn off.
    private static async ValueTask<CallToolResult> CallAsync(McpRequestHandler<CallToolRequestParams, CallToolResult> next,
        RequestContext<CallToolRequestParams> context, Tool? tool, Func<Exception, string>? describeCause, CancellationToken cancellationToken)
    {
        if (describeCause is null)
        {
            return await next(context, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await next(context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            string cause = describeCause(failure);
            if (ToolLogger(context.Services ?? context.Server.Services) is { } logger)
            {
                ToolFailedUnclassified(logger, tool?.Name ?? UnknownTool, cause);
            }

            if (failure is McpException)
            {
                throw;
            }

            throw new InvalidOperationException(cause);
        }
    }

    [LoggerMessage(EventId = 3104, Level = LogLevel.Error, Message = "Tool call failed without a classification. Tool {Tool}. Cause: {Cause}")]
    private static partial void ToolFailedUnclassified(ILogger logger, string tool, string cause);

    private static ILogger? ToolLogger(IServiceProvider? services) =>
        services?.GetService<ILoggerFactory>()?.CreateLogger("Epic.Tools");

    private static void LogFailure(ILogger logger, ToolFailureRecord failure, Func<Exception, string>? describeCause)
    {
        WriteOutcome? outcome = failure.Failure.WriteOutcome;
        string message = failure.Failure.Message;
        LogLevel level = outcome == WriteOutcome.Unknown ? LogLevel.Error
            : failure.Cause is not null ? LogLevel.Warning
            : LogLevel.Information;
        if (describeCause is null)
        {
            ToolFailed(logger, level, outcome, message[..Math.Min(message.Length, 512)], failure.Cause);
            return;
        }

        string cause = failure.Cause is null ? "none" : describeCause(failure.Cause);
        ToolFailedWithoutText(logger, level, outcome, failure.Failure.Code, failure.Failure.Failure, cause);
    }

    [LoggerMessage(EventId = 3101, Message = "Tool call failed: {Outcome}. {Message}")]
    private static partial void ToolFailed(ILogger logger, LogLevel level, WriteOutcome? outcome, string message, Exception? cause);

    [LoggerMessage(EventId = 3103, Message = "Tool call failed: {Outcome}. {Code} {Failure}. Cause: {Cause}")]
    private static partial void ToolFailedWithoutText(ILogger logger, LogLevel level, WriteOutcome? outcome, string code, ModuleFailure failure,
        string cause);

    private static McpServerTool? FindTool(RequestContext<CallToolRequestParams> context)
    {
        var tool = context.MatchedPrimitive as McpServerTool;
        if (tool is null && context.Params?.Name is { } name
            && context.Server.ServerOptions.ToolCollection is { } tools && tools.TryGetPrimitive(name, out McpServerTool? registered))
        {
            tool = registered;
        }

        return tool;
    }

    // Returns the refusal for a call that must not reach its tool, or null when the call may proceed.
    private static CallToolResult? Refuse(RequestContext<CallToolRequestParams> context, McpServerTool? registered)
    {
        if (registered is null)
        {
            // The SDK answers an unknown tool with its own protocol error.
            return null;
        }

        Tool tool = registered.ProtocolTool;
        if (AppToolVisibility.IsAppOnly(tool) && !McpAppDisplay.IsAvailable(context.Server.ClientCapabilities))
        {
            return ToolResults.Error(ModuleFailure.Forbidden, $"'{tool.Name}' is available only inside the Epic app view. " +
                "This client did not declare MCP Apps support, so the tool is not offered here.", WriteOutcome.Rejected);
        }

        // The SDK puts the method of a tool first among its metadata. Its parameters say what the schema does not.
        MethodInfo? method = registered.Metadata.OfType<MethodInfo>().FirstOrDefault();
        IReadOnlyList<string> problems = ToolArguments.Validate(tool.InputSchema, context.Params?.Arguments, method);
        return problems.Count == 0
            ? null
            : ToolResults.Error(ModuleFailure.Validation,
                $"Invalid arguments for '{tool.Name}'. {string.Join(" ", problems)} Correct the arguments and call the tool again.", WriteOutcome.Rejected);
    }
}
