using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Modules.Designer.Reading;
using Epic.Modules.Designer.SchemaText;
using Epic.Requests;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Registers the tools of a class of which some take the storage their call works on.
/// </summary>
/// <remarks>
/// A tool that takes no storage is registered as <see cref="DescribedTools.WithDescribedTools{TTools}"/> registers it.
/// A tool that takes one is listed as the installation can serve it: on a connected PC its result declares the storage
/// that answered, and on a PC on its own there is nothing to choose, so the arguments for a host are not listed and
/// the result has no such member.
/// </remarks>
internal static class DesignerStorageTools
{
    private const string Argument = "storage";

    // The arguments that only a recording on a host has.
    private static readonly string[] s_hostRecording = ["domainId", "scenarioId", "includeSource"];

    /// <summary>
    /// Registers the tools of a class with the schema text of Designer.
    /// </summary>
    /// <typeparam name="TTools">The class that declares the tool methods.</typeparam>
    /// <param name="server">The server builder.</param>
    /// <param name="kind">The kind of installation.</param>
    /// <returns>The same builder, so registrations can be chained.</returns>
    /// <remarks>An instance method gets a new <typeparamref name="TTools"/> for each call, built from the request's services.</remarks>
    internal static IMcpServerBuilder Add<TTools>(IMcpServerBuilder server, InstallationKind kind) where TTools : class
    {
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        foreach (MethodInfo method in typeof(TTools).GetMethods(Declared).Where(method => method.IsDefined(typeof(McpServerToolAttribute), inherit: false)))
        {
            bool chooses = method.GetParameters().Any(parameter => parameter.ParameterType == typeof(DesignerStorage?));
            server.Services.AddSingleton(services =>
            {
                McpServerToolCreateOptions options = new() { Services = services, SchemaCreateOptions = DesignerSchemaText.Descriptions.SchemaOptions };
                McpServerTool tool = method.IsStatic
                    ? McpServerTool.Create(method, options: options)
                    : McpServerTool.Create(method, context => ActivatorUtilities.CreateInstance<TTools>(context.Services!), options);
                if (chooses && kind == InstallationKind.Connected)
                {
                    DesignerStorageNamedResult.Declare(tool.ProtocolTool);
                }
                else if (chooses)
                {
                    Hide(tool.ProtocolTool);
                }

                return tool;
            });
        }

        return server;
    }

    private static void Hide(Tool tool)
    {
        JsonObject schema = JsonObject.Create(tool.InputSchema)
            ?? throw new InvalidOperationException($"Designer tool '{tool.Name}' must declare an object input schema.");
        JsonObject properties = schema["properties"]!.AsObject();
        properties.Remove(Argument);
        if (tool.Name == DesignerEvidenceTools.ImplementationUpdateRecordName)
        {
            Array.ForEach(s_hostRecording, name => properties.Remove(name));
        }

        tool.InputSchema = JsonSerializer.SerializeToElement(schema);
    }
}
