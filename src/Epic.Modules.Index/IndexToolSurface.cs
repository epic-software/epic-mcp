using System.ComponentModel;
using System.Reflection;
using Epic.Index;
using Epic.Index.Requests;
using Epic.Mcp;
using Epic.Modules.Index.Publishing;
using Epic.Modules.Index.Requests;
using Epic.Modules.Index.SchemaText;
using Epic.Requests;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Declares which Index tools the model and the app view may call, apart from the tools themselves.
/// </summary>
/// <remarks>
/// <para>
/// A tool that takes a storage gets two things here that its attribute cannot state. Its output schema declares the
/// member that names the storage of a result (<see cref="StorageNamedResult"/>). And in a connected installation it
/// declares the open world: its call can send a document to a host that other people read, or return text that
/// other people wrote there. The hint belongs to the tool and not to the call, so it also holds for a call that
/// passes the local storage. Names, inputs and outputs are the same in both modes.
/// </para>
/// <para>
/// The two tools of typed requests (<see cref="IndexRequestTools"/>) are for a model only. The tool that takes a
/// request gets the names of the request types of the installation here, from the registry.
/// </para>
/// <para>
/// The tools that carry an index between this PC and the host take no storage, because each of them works on both
/// places: three for a model only (<see cref="IndexPublishTools"/>) and three for the app view only
/// (<see cref="IndexLocalCopyTools"/>). In a connected installation they declare the open world as well. They are
/// registered in both modes, and an installation without a host refuses their calls.
/// </para>
/// </remarks>
internal static class IndexToolSurface
{
    private static readonly ToolMethod[] Tools =
    [
        Describe(nameof(IndexTools.Catalog), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.Sources), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.ReadSummary), needs: IndexStoragePorts.Summaries),
        Describe(nameof(IndexTools.SaveSummary), needs: IndexStoragePorts.Summaries),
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
        Describe(nameof(IndexTools.RequestSummary), [McpUiToolVisibility.App], IndexStoragePorts.Summaries),
        Describe(nameof(IndexTools.SummaryStatus), [McpUiToolVisibility.App], IndexStoragePorts.Summaries),
        Describe(typeof(IndexRequestTools), nameof(IndexRequestTools.Read), [McpUiToolVisibility.Model], IndexStoragePorts.Changes),
        Describe(typeof(IndexRequestTools), nameof(IndexRequestTools.Change), [McpUiToolVisibility.Model], IndexStoragePorts.Changes),
        Describe(typeof(IndexPublishTools), nameof(IndexPublishTools.Fetch), [McpUiToolVisibility.Model]),
        Describe(typeof(IndexPublishTools), nameof(IndexPublishTools.Preview), [McpUiToolVisibility.Model]),
        Describe(typeof(IndexPublishTools), nameof(IndexPublishTools.Publish), [McpUiToolVisibility.Model]),
        Describe(typeof(IndexLocalCopyTools), nameof(IndexLocalCopyTools.Compare), [McpUiToolVisibility.App]),
        Describe(typeof(IndexLocalCopyTools), nameof(IndexLocalCopyTools.Fetch), [McpUiToolVisibility.App]),
        Describe(typeof(IndexLocalCopyTools), nameof(IndexLocalCopyTools.Publish), [McpUiToolVisibility.App])
    ];

    /// <summary>
    /// Describes the same tools that will be registered for this composition.
    /// </summary>
    /// <param name="ports">What the storage of the installation serves.</param>
    internal static IEnumerable<McpFeature> Features(IndexStoragePorts ports) => Served(ports).Select(tool => new McpFeature("tool", tool.Name));

    /// <summary>
    /// Registers the Index tools with their declared app and model visibility.
    /// </summary>
    /// <param name="server">The server builder to add the tools to.</param>
    /// <param name="connected">Whether the installation offers the indexes on a host next to its local ones.</param>
    /// <param name="requests">The request types that the installation offers.</param>
    /// <param name="ports">What the storage of the installation serves. A tool that needs another port is left out.</param>
    internal static void Register(IMcpServerBuilder server, bool connected, RequestRegistry<IndexRequestOperations> requests,
        IndexStoragePorts ports) => server.WithTools(Served(ports).Select(tool => Create(tool, connected, requests)));

    // A tool that needs a port the storage does not serve is left out, so no call can ask for that port.
    private static IEnumerable<ToolMethod> Served(IndexStoragePorts ports) => Tools.Where(tool => ports.HasFlag(tool.Needs));

    private static ToolMethod AppOnly(string methodName) => Describe(methodName, [McpUiToolVisibility.App]);

    private static ToolMethod Describe(string methodName, string[]? visibility = null, IndexStoragePorts needs = IndexStoragePorts.None) =>
        Describe(typeof(IndexTools), methodName, visibility, needs);

    private static ToolMethod Describe(Type tools, string methodName, string[]? visibility = null, IndexStoragePorts needs = IndexStoragePorts.None)
    {
        MethodInfo method = tools.GetMethod(methodName)
            ?? throw new InvalidOperationException($"Missing Index tool method '{methodName}'.");
        var name = method.GetCustomAttribute<McpServerToolAttribute>()?.Name
            ?? throw new InvalidOperationException($"Index tool '{methodName}' must declare its wire name.");
        return new(method, name, visibility, method.GetParameters().Any(parameter => parameter.ParameterType == typeof(IndexStorage?)),
            tools == typeof(IndexPublishTools) || tools == typeof(IndexLocalCopyTools), needs);
    }

    private static McpServerTool Create(ToolMethod registration, bool connected, RequestRegistry<IndexRequestOperations> requests)
    {
        var tool = McpServerTool.Create(registration.Method,
            context => ActivatorUtilities.CreateInstance(context.Services!, registration.Method.DeclaringType!),
            new McpServerToolCreateOptions { SchemaCreateOptions = IndexSchemaText.Descriptions.SchemaOptions });
        if (registration.Visibility is { } visibility)
        {
            McpApps.SetAppUi(tool, new() { Visibility = visibility });
        }

        if (registration.Method.DeclaringType == typeof(IndexPublishTools))
        {
            // The SDK adds the text on the result to the description of a tool without an output schema. The
            // descriptions of these three say what they return, so a model would read it twice.
            tool.ProtocolTool.Description = registration.Method.GetCustomAttribute<DescriptionAttribute>()!.Description;
        }

        if (registration.TakesStorage)
        {
            StorageNamedResult.Declare(tool.ProtocolTool);
        }

        // A call of either kind of tool can reach the host of a connected installation: one names the storage, the
        // other works on both places.
        if (connected && (registration.TakesStorage || registration.PairsWithHost))
        {
            (tool.ProtocolTool.Annotations ??= new()).OpenWorldHint = true;
        }

        if (registration.Name == IndexRequestTools.ChangeName)
        {
            IndexRequestTools.Declare(tool.ProtocolTool, requests, connected);
        }

        return tool;
    }

    private sealed record ToolMethod(MethodInfo Method, string Name, string[]? Visibility, bool TakesStorage, bool PairsWithHost,
        IndexStoragePorts Needs);
}
