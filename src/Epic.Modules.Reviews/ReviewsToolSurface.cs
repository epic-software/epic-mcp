using System.Reflection;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;
using Epic.Modules.Reviews.SchemaText;

namespace Epic.Modules.Reviews;

/// <summary>
/// Uses the declared tool methods for both feature discovery and SDK registration.
/// </summary>
internal static class ReviewsToolSurface<TTool> where TTool : class
{
    private static readonly MethodInfo[] s_methods = typeof(TTool)
        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
        .Where(method => method.IsDefined(typeof(McpServerToolAttribute), inherit: false))
        .ToArray();

    /// <summary>
    /// Exposes the wire names used by SDK discovery.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } = s_methods.Select(method =>
        new McpFeature("tool", method.GetCustomAttribute<McpServerToolAttribute>()?.Name
            ?? throw new InvalidOperationException($"Reviews tool '{method.Name}' must declare its wire name."))).ToArray();

    /// <summary>
    /// Registers the declared Reviews tools and attaches their visibility when the Workspace app is available.
    /// </summary>
    internal static void Register(IMcpServerBuilder server, string? resourceUri, params string[] visibility) =>
        server.WithTools(s_methods.Select(method =>
        {
            var tool = McpServerTool.Create(method,
                context => ActivatorUtilities.CreateInstance<TTool>(context.Services!),
                new McpServerToolCreateOptions { SchemaCreateOptions = ReviewsSchemaText.Descriptions.SchemaOptions });
            if (resourceUri is not null)
            {
                McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = visibility });
            }

            return tool;
        }));
}
