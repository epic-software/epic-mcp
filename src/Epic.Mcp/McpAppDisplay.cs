using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp;

/// <summary>
/// Tells view-opening tools whether the connected client can display an MCP App.
/// </summary>
/// <remarks>
/// The answer comes from the capabilities the client sent at initialize. A client that advertises the
/// MCP Apps extension can still fail to run a view; that failure is only visible inside the view.
/// </remarks>
public static class McpAppDisplay
{
    /// <summary>
    /// Reports whether the client advertised the MCP Apps extension for app HTML.
    /// </summary>
    /// <param name="capabilities">Capabilities from the initialize handshake; null before it completes.</param>
    /// <returns>
    /// True when the extension is advertised and its MIME types, if listed, include the app HTML type.
    /// </returns>
    public static bool IsAvailable(ClientCapabilities? capabilities) =>
        capabilities is not null && McpApps.GetUiCapability(capabilities) is { } ui
        && (ui.MimeTypes is null || ui.MimeTypes.Contains(McpApps.HtmlMimeType));

    /// <summary>
    /// Words the text a tool returns when the client cannot display the view it was asked to open.
    /// </summary>
    /// <param name="view">Name of the view as the user knows it, for example "Epic Index app".</param>
    /// <param name="launcher">Source checkout command that opens the same view in a browser.</param>
    /// <returns>A sentence pair naming the limitation and the places where the view is available.</returns>
    public static string Unavailable(string view, string launcher) =>
        $"This client cannot display the {view}. To use it, open Epic from a client that supports MCP Apps, " +
        $"or run {launcher} from a source checkout.";
}
