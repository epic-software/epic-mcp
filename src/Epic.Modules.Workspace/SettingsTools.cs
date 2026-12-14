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
/// <remarks>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into
/// the input schema.
/// </remarks>
public sealed partial class SettingsTools(ConfigurationCatalog catalog, ICapabilityAuthorization authorization)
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
    [McpServerTool(Name = "settings_pages_list", Title = "List settings pages", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(SettingsPagesResult))]
    [Description("Lists settings pages contributed by selected modules and connectors.")]
    public async partial Task<CallToolResult> List(CancellationToken cancellationToken) =>
        ToolResults.Ok(new SettingsPagesResult([.. (await catalog.ListPagesAsync(cancellationToken))
            .Where(page => authorization.Allows(page.ReadAction)).Select(SettingsPageResult.From)]));

    /// <summary>
    /// Checks owner permission before reading its preferences.
    /// </summary>
    /// <param name="pageId">ID of a settings page, from settings_pages_list.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <param name="workspaceId">ID of the workspace whose values are read. Required when the page's scope is workspace; leave it out for an installation page.</param>
    /// <returns>The owner's current values, or an error result.</returns>
    [McpServerTool(Name = "settings_page_get", Title = "Read a settings page", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(SettingsValuesResult))]
    [Description("Reads one selected settings page.")]
    public partial Task<CallToolResult> Get(string pageId, CancellationToken cancellationToken, Guid? workspaceId = null) =>
        Run(pageId, false, () => catalog.GetValuesAsync(pageId, workspaceId, cancellationToken), cancellationToken);

    /// <summary>
    /// Checks owner permission before passing an edit to its validation and storage.
    /// </summary>
    /// <param name="pageId">ID of a settings page, from settings_pages_list.</param>
    /// <param name="values">The page's values as one JSON object, one member per field ID from settings_pages_list. The page owner validates them; read-only fields are not saved.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <param name="workspaceId">ID of the workspace whose values are saved. Required when the page's scope is workspace; leave it out for an installation page.</param>
    /// <returns>The saved values, or an error result.</returns>
    [McpServerTool(Name = "settings_page_save", Title = "Save a settings page", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(SettingsValuesResult))]
    [Description("Saves validated values for one selected settings page.")]
    public partial Task<CallToolResult> Save(string pageId, JsonElement values, CancellationToken cancellationToken, Guid? workspaceId = null) =>
        Run(pageId, true, () => catalog.SaveValuesAsync(pageId, workspaceId, values, cancellationToken), cancellationToken);

    // The page's own actions are demanded before its owner is asked, so a page that is unknown reads the same for every caller.
    private async Task<CallToolResult> Run(string pageId, bool write, Func<ValueTask<JsonElement>> operation, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(pageId))
        {
            return ToolResults.Error(ModuleFailure.Validation, "Supply a settings page ID.", write ? WriteOutcome.Rejected : null);
        }

        ConfigurationSpec definition;
        try
        {
            definition = await catalog.GetSpecificationAsync(pageId, cancellationToken);
        }
        catch (ConfigurationRequestException error)
        {
            return ToolResults.Error(ModuleFailure.NotFound, error.Message, write ? WriteOutcome.Rejected : null);
        }

        return await WorkspaceToolEnvelope.Instance.RunAsync(authorization, [write ? definition.SaveAction : definition.ReadAction], write,
            async () => ToolResults.Ok(await operation()));
    }
}
