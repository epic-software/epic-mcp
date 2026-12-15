using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp.Launch;

/// <summary>
/// Holds one read that an opening view makes, with the result the tool gave for it.
/// </summary>
/// <param name="Tool">The wire name of the tool the view calls.</param>
/// <param name="Arguments">
/// The arguments exactly as the view sends them. The view finds its answer by the tool and these arguments, so a
/// member the view omits is omitted here too.
/// </param>
/// <param name="Result">The result of the tool for these arguments, a failure included.</param>
public sealed record AppLaunchAnswer(string Tool, JsonObject Arguments, CallToolResult Result);
