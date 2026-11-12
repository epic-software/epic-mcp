using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using Epic.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>Routes settings discovery and edits without owning module or connector fields.</summary>
public sealed class SettingsTools(ConfigurationCatalog catalog, ICapabilityAuthorization authorization)
{
    /// <summary>Declares shared settings primitives once for the Workspace app.</summary>
    public static readonly McpFeature[] Features = [new("tool", "settings_pages_list"), new("tool", "settings_page_get"), new("tool", "settings_page_save")];
    /// <summary>Connects selected settings pages to the optional app resource.</summary>
    public static void Register(IMcpServerBuilder server, string? resourceUri)
    {
        server.WithTools(new[] { nameof(List), nameof(Get), nameof(Save) }.Select(method =>
        {
            var tool = McpServerTool.Create(typeof(SettingsTools).GetMethod(method)!, context => ActivatorUtilities.CreateInstance<SettingsTools>(context.Services!));
            if (resourceUri is not null) McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = [McpUiToolVisibility.App] });
            return tool;
        }));
    }
    /// <summary>Shows only pages whose owner permits reading.</summary>
    [McpServerTool(Name = "settings_pages_list", ReadOnly = true, Destructive = false)]
    [Description("Lists settings pages contributed by selected modules and connectors.")]
    public async Task<CallToolResult> List(CancellationToken cancellationToken) => Result(new { pages = (await catalog.ListPagesAsync(cancellationToken)).Where(page => authorization.Allows(page.ReadAction)) });
    /// <summary>Checks owner permission before reading its preferences.</summary>
    [McpServerTool(Name = "settings_page_get", ReadOnly = true, Destructive = false)]
    [Description("Reads one selected settings page.")]
    public Task<CallToolResult> Get(string pageId, CancellationToken cancellationToken) => Run(pageId, false, service => service.GetValuesAsync(cancellationToken), cancellationToken);
    /// <summary>Checks owner permission before passing an edit to its validation and storage.</summary>
    [McpServerTool(Name = "settings_page_save", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Saves validated values for one selected settings page.")]
    public Task<CallToolResult> Save(string pageId, JsonElement values, CancellationToken cancellationToken) => Run(pageId, true, service => service.SaveValuesAsync(values, cancellationToken), cancellationToken);
    private async Task<CallToolResult> Run(string pageId, bool write, Func<IConfigurationOwner, ValueTask<JsonElement>> operation, CancellationToken cancellationToken)
    {
        try
        {
            var service = catalog.GetService(pageId);
            var definition = await catalog.GetSpecificationAsync(pageId, cancellationToken);
            authorization.Demand(write ? definition.SaveAction : definition.ReadAction);
            return Result(await operation(service));
        }
        catch (Exception error) when (error is ArgumentException or UnauthorizedAccessException or JsonException or KeyNotFoundException)
        { return new() { IsError = true, Content = [new TextContentBlock { Text = error is UnauthorizedAccessException ? "Settings access is not authorized." : error.Message }] }; }
    }
    private static CallToolResult Result(object value) => new() { StructuredContent = JsonSerializer.SerializeToElement(value, ModuleContract.Json), Content = [] };
}
