using System.Reflection;
using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index.SchemaText;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Declares which Index tools the model and the app view may call, apart from the tools themselves.
/// </summary>
/// <remarks>
/// A tool that takes a storage gets two things here that its attribute cannot state. Its output schema declares the
/// member that names the storage of a result (<see cref="StorageNamedResult"/>). And in a connected installation it
/// declares the open world: its call can send a document to a host that other people read, or return text that
/// other people wrote there. The hint belongs to the tool and not to the call, so it also holds for a call that
/// passes the local storage. Names, inputs and outputs are the same in both modes.
/// </remarks>
internal static class IndexToolSurface
{
    private static readonly ToolMethod[] Tools =
    [
        Describe(nameof(IndexTools.Catalog), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.Sources), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.ReadSummary)),
        Describe(nameof(IndexTools.SaveSummary)),
        Describe(nameof(IndexTools.ListDossiers), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.ReadDossier), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.ReadDossierPage), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.ReadDossierSource), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.SaveDossier), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        AppOnly(nameof(IndexTools.ReadDossierActivity)),
        Describe(nameof(IndexTools.EditDossier), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.UploadDossierSource), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.Read), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.Create), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.CreateFolder), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.Upload), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        AppOnly(nameof(IndexTools.RequestSummary)),
        AppOnly(nameof(IndexTools.SummaryStatus))
    ];

    /// <summary>
    /// Describes the same tools that will be registered for this composition.
    /// </summary>
    internal static IEnumerable<McpFeature> Features => Tools.Select(tool => new McpFeature("tool", tool.Name));

    /// <summary>
    /// Registers the Index tools with their declared app and model visibility.
    /// </summary>
    /// <param name="server">The server builder to add the tools to.</param>
    /// <param name="connected">Whether the installation offers the indexes on a host next to its local ones.</param>
    internal static void Register(IMcpServerBuilder server, bool connected) =>
        server.WithTools(Tools.Select(tool => Create(tool, connected)));

    private static ToolMethod AppOnly(string methodName) => Describe(methodName, [McpUiToolVisibility.App]);

    private static ToolMethod Describe(string methodName, string[]? visibility = null)
    {
        MethodInfo method = typeof(IndexTools).GetMethod(methodName)
            ?? throw new InvalidOperationException($"Missing Index tool method '{methodName}'.");
        var name = method.GetCustomAttribute<McpServerToolAttribute>()?.Name
            ?? throw new InvalidOperationException($"Index tool '{methodName}' must declare its wire name.");
        return new(method, name, visibility, method.GetParameters().Any(parameter => parameter.ParameterType == typeof(IndexStorage?)));
    }

    private static McpServerTool Create(ToolMethod registration, bool connected)
    {
        var tool = McpServerTool.Create(registration.Method,
            context => ActivatorUtilities.CreateInstance<IndexTools>(context.Services!),
            new McpServerToolCreateOptions { SchemaCreateOptions = IndexSchemaText.Descriptions.SchemaOptions });
        if (registration.Visibility is { } visibility)
        {
            McpApps.SetAppUi(tool, new() { Visibility = visibility });
        }

        if (registration.TakesStorage)
        {
            StorageNamedResult.Declare(tool.ProtocolTool);
            if (connected)
            {
                (tool.ProtocolTool.Annotations ??= new()).OpenWorldHint = true;
            }
        }

        return tool;
    }

    private sealed record ToolMethod(MethodInfo Method, string Name, string[]? Visibility, bool TakesStorage);
}
