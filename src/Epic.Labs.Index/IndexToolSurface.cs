using System.Reflection;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Labs.Index;

/// <summary>
/// Uses one tool inventory for composition and registration so app operations cannot leak into agent discovery.
/// </summary>
internal static class IndexToolSurface
{
    private static readonly ToolMethod[] AgentTools =
    [
        Describe(nameof(IndexTools.Catalog), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
        Describe(nameof(IndexTools.SaveWorkItemDossier)),
        Describe(nameof(IndexTools.ReadSummary)),
        Describe(nameof(IndexTools.SaveSummary))
    ];

    private static readonly ToolMethod[] AppOnlyTools =
    [
        AppOnly(nameof(IndexTools.Read)),
        AppOnly(nameof(IndexTools.Create)),
        AppOnly(nameof(IndexTools.CreateFolder)),
        AppOnly(nameof(IndexTools.Upload)),
        AppOnly(nameof(IndexTools.RequestSummary)),
        AppOnly(nameof(IndexTools.SummaryStatus))
    ];

    /// <summary>
    /// Describes the same tools that will be registered for this composition.
    /// </summary>
    internal static IEnumerable<McpFeature> Features(string? appResourceUri) =>
        SelectTools(appResourceUri).Select(tool => new McpFeature("tool", tool.Name));

    /// <summary>
    /// Associates app tools with the selected app host while keeping standalone tools callable without UI metadata.
    /// </summary>
    internal static void Register(IMcpServerBuilder server, string? appResourceUri = null) =>
        server.WithTools(SelectTools(appResourceUri).Select(tool => Create(tool, appResourceUri)));

    private static IEnumerable<ToolMethod> SelectTools(string? appResourceUri) =>
        appResourceUri is null ? AgentTools : AgentTools.Concat(AppOnlyTools);

    private static ToolMethod AppOnly(string methodName) => Describe(methodName, [McpUiToolVisibility.App]);

    private static ToolMethod Describe(string methodName, string[]? visibility = null)
    {
        var method = typeof(IndexTools).GetMethod(methodName)
            ?? throw new InvalidOperationException($"Missing Index tool method '{methodName}'.");
        var name = method.GetCustomAttribute<McpServerToolAttribute>()?.Name
            ?? throw new InvalidOperationException($"Index tool '{methodName}' must declare its wire name.");
        return new(method, name, visibility);
    }

    private static McpServerTool Create(ToolMethod registration, string? appResourceUri)
    {
        var tool = McpServerTool.Create(registration.Method,
            context => ActivatorUtilities.CreateInstance<IndexTools>(context.Services!));
        if (appResourceUri is not null && registration.Visibility is { } visibility)
            McpApps.SetAppUi(tool, new() { ResourceUri = appResourceUri, Visibility = visibility });
        return tool;
    }

    private sealed record ToolMethod(MethodInfo Method, string Name, string[]? Visibility);
}
