using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Epic.Mcp;

/// <summary>
/// Registers a class's tools with the schema text a module supplies for the records they take and return.
/// </summary>
public static class DescribedTools
{
    /// <summary>
    /// Adds every method of <typeparamref name="TTools"/> that is marked as a tool, as the SDK's own
    /// <c>WithTools</c> does, and writes the text of <paramref name="descriptions"/> into their schemas.
    /// </summary>
    /// <typeparam name="TTools">The class that declares the tool methods.</typeparam>
    /// <param name="server">The server builder to add the tools to.</param>
    /// <param name="descriptions">The text for the members of the records the tools take or return.</param>
    /// <returns>The same builder, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="server"/> or <paramref name="descriptions"/> is null.</exception>
    /// <remarks>
    /// An instance method gets a new <typeparamref name="TTools"/> for each call, built from the request's services.
    /// </remarks>
    public static IMcpServerBuilder WithDescribedTools<TTools>(this IMcpServerBuilder server, SchemaDescriptions descriptions)
        where TTools : class
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(descriptions);
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        foreach (MethodInfo method in typeof(TTools).GetMethods(Declared).Where(method => method.IsDefined(typeof(McpServerToolAttribute), inherit: false)))
        {
            server.Services.AddSingleton(services =>
            {
                McpServerToolCreateOptions options = new() { Services = services, SchemaCreateOptions = descriptions.SchemaOptions };
                return method.IsStatic
                    ? McpServerTool.Create(method, options: options)
                    : McpServerTool.Create(method, context => ActivatorUtilities.CreateInstance<TTools>(context.Services!), options);
            });
        }

        return server;
    }
}
