using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Mcp;

/// <summary>
/// Keeps the code an app view loads away from a client that cannot display an app view.
/// </summary>
/// <remarks>
/// A module serves the scripts of its view as resources, so the view can request them through its host. A client
/// that did not declare MCP Apps support shows every listed resource to the person, who could attach megabytes
/// of script to a conversation by accident. Such a client is neither offered these resources nor allowed to
/// read them. The app HTML itself stays listed for every client, because a host finds a view through the
/// resource a tool names.
/// </remarks>
public static class AppResourceBoundary
{
    /// <summary>
    /// Registers the list and read filters on the host's server builder.
    /// </summary>
    /// <param name="server">Host-owned SDK builder; modules may register their resources before or after this call.</param>
    /// <returns>The builder provided in <paramref name="server"/>.</returns>
    public static IMcpServerBuilder WithAppResourceBoundary(this IMcpServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return server.WithRequestFilters(filters =>
        {
            filters.AddListResourcesFilter(next => async (context, cancellationToken) =>
            {
                ListResourcesResult result = await next(context, cancellationToken).ConfigureAwait(false);
                if (!McpAppDisplay.IsAvailable(context.Server.ClientCapabilities))
                {
                    result.Resources = [.. result.Resources.Where(resource => !IsAppCode(resource.MimeType))];
                }

                return result;
            });
            filters.AddListResourceTemplatesFilter(next => async (context, cancellationToken) =>
            {
                ListResourceTemplatesResult result = await next(context, cancellationToken).ConfigureAwait(false);
                if (!McpAppDisplay.IsAvailable(context.Server.ClientCapabilities))
                {
                    result.ResourceTemplates = [.. result.ResourceTemplates.Where(template => !IsAppCode(template.MimeType))];
                }

                return result;
            });
            filters.AddReadResourceFilter(next => (context, cancellationToken) =>
            {
                if (context.MatchedPrimitive is McpServerResource resource && IsAppCode(resource.ProtocolResourceTemplate.MimeType)
                    && !McpAppDisplay.IsAvailable(context.Server.ClientCapabilities))
                {
                    // The same answer class the SDK gives for a resource that is not listed.
                    throw new McpProtocolException($"'{context.Params?.Uri}' is code for the Epic app view. " +
                        "This client did not declare MCP Apps support, so the resource is not offered here.", McpErrorCode.InvalidParams);
                }

                return next(context, cancellationToken);
            });
        });
    }

    /// <summary>
    /// Reports whether a resource of this media type is script that only an app view can use.
    /// </summary>
    /// <param name="mimeType">The media type a resource declares, with or without parameters; null when it declares none.</param>
    /// <returns>True for JavaScript. Every other type, including the app HTML, is content a client may list.</returns>
    public static bool IsAppCode(string? mimeType)
    {
        if (mimeType is null)
        {
            return false;
        }

        ReadOnlySpan<char> type = mimeType.AsSpan();
        int parameters = type.IndexOf(';');
        type = (parameters < 0 ? type : type[..parameters]).Trim();
        return type.Equals("text/javascript", StringComparison.OrdinalIgnoreCase)
            || type.Equals("application/javascript", StringComparison.OrdinalIgnoreCase);
    }
}
