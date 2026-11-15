using System.ComponentModel;
using System.Text.Json;
using Epic.Configuration;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Routes settings discovery and edits without owning module or connector fields.
/// </summary>
public sealed class SettingsTools(ConfigurationCatalog catalog, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Declares shared settings primitives once for the Workspace app.
    /// </summary>
    public static readonly McpFeature[] Features = [new("tool", "settings_pages_list"), new("tool", "settings_page_get"), new("tool", "settings_page_save")];

    /// <summary>
    /// Connects selected settings pages to the optional app resource.
    /// </summary>
    /// <param name="server">Host-owned SDK builder.</param>
    /// <param name="resourceUri">App resource the tools attach to, or null for conversation-only tools.</param>
    public static void Register(IMcpServerBuilder server, string? resourceUri)
    {
        server.WithTools(new[] { nameof(List), nameof(Get), nameof(Save) }.Select(method =>
        {
            var tool = McpServerTool.Create(typeof(SettingsTools).GetMethod(method)!, context => ActivatorUtilities.CreateInstance<SettingsTools>(context.Services!));
            if (resourceUri is not null)
            {
                McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = [McpUiToolVisibility.App] });
            }

            return tool;
        }));
    }

    /// <summary>
    /// Shows only pages whose owner permits reading.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The live specifications of readable pages.</returns>
    [McpServerTool(Name = "settings_pages_list", ReadOnly = true, Destructive = false)]
    [Description("Lists settings pages contributed by selected modules and connectors.")]
    public async Task<CallToolResult> List(CancellationToken cancellationToken) =>
        ToolResults.Ok(new { pages = (await catalog.ListPagesAsync(cancellationToken)).Where(page => authorization.Allows(page.ReadAction)) });

    /// <summary>
    /// Checks owner permission before reading its preferences.
    /// </summary>
    /// <param name="pageId">Selected page identifier.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The owner's current values, or an error result.</returns>
    [McpServerTool(Name = "settings_page_get", ReadOnly = true, Destructive = false)]
    [Description("Reads one selected settings page.")]
    public Task<CallToolResult> Get(string pageId, CancellationToken cancellationToken) =>
        Run(pageId, false, service => service.GetValuesAsync(cancellationToken), cancellationToken);

    /// <summary>
    /// Checks owner permission before passing an edit to its validation and storage.
    /// </summary>
    /// <param name="pageId">Selected page identifier.</param>
    /// <param name="values">Caller-owned JSON object with the edited values.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The saved values, or an error result.</returns>
    [McpServerTool(Name = "settings_page_save", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Saves validated values for one selected settings page.")]
    public Task<CallToolResult> Save(string pageId, JsonElement values, CancellationToken cancellationToken) =>
        Run(pageId, true, service => service.SaveValuesAsync(values, cancellationToken), cancellationToken);

    private async Task<CallToolResult> Run(string pageId, bool write, Func<IConfigurationOwner, ValueTask<JsonElement>> operation, CancellationToken cancellationToken)
    {
        IConfigurationOwner service;
        ConfigurationSpec definition;
        try
        {
            service = catalog.GetService(pageId);
            definition = await catalog.GetSpecificationAsync(pageId, cancellationToken);
        }
        catch (ArgumentException error)
        {
            return ToolResults.Error(error.Message);
        }

        return await WorkspaceToolEnvelope.Instance.RunAsync(authorization, write ? definition.SaveAction : definition.ReadAction,
            async () => ToolResults.Ok(await operation(service)));
    }
}
