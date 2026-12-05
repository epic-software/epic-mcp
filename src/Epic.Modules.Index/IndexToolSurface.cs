using System.Reflection;
using Epic.Index;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Keeps tool visibility separate from the explicit Index app launcher.
/// </summary>
internal static class IndexToolSurface
{
    private static readonly ToolMethod[] Tools =
    [
        Describe(nameof(IndexTools.Open), [McpUiToolVisibility.Model, McpUiToolVisibility.App]),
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
    internal static void Register(IMcpServerBuilder server) => server.WithTools(Tools.Select(Create));

    private static ToolMethod AppOnly(string methodName) => Describe(methodName, [McpUiToolVisibility.App]);

    private static ToolMethod Describe(string methodName, string[]? visibility = null)
    {
        MethodInfo method = typeof(IndexTools).GetMethod(methodName)
            ?? throw new InvalidOperationException($"Missing Index tool method '{methodName}'.");
        var name = method.GetCustomAttribute<McpServerToolAttribute>()?.Name
            ?? throw new InvalidOperationException($"Index tool '{methodName}' must declare its wire name.");
        return new(method, name, visibility);
    }

    private static McpServerTool Create(ToolMethod registration)
    {
        var tool = McpServerTool.Create(registration.Method,
            context => ActivatorUtilities.CreateInstance<IndexTools>(context.Services!));
        if (registration.Visibility is { } visibility)
        {
            McpApps.SetAppUi(tool, new()
            {
                ResourceUri = registration.Method.Name == nameof(IndexTools.Open) ? IndexAssets.AppUri : null,
                Visibility = visibility
            });
        }

        return tool;
    }

    private sealed record ToolMethod(MethodInfo Method, string Name, string[]? Visibility);
}
