using System.ComponentModel;
using System.Text.Json;
using Epic.Configuration;
using Epic.Infra.Sql;
using Epic.Labs.Workspace;
using Epic.Mcp;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Workspace.Package;

/// <summary>Contributes the bundled Azure DevOps settings to the Workspace app.</summary>
[McpServerToolType]
internal sealed class AdoSettingsTools(SettingsStore store, ICapabilityAuthorization authorization)
{
    internal const string ReadName = "workspace_settings_get";
    internal const string SaveName = "workspace_settings_save";

    /// <summary>Reads the provider preferences without returning credentials.</summary>
    [McpServerTool(Name = ReadName, ReadOnly = true, Destructive = false)]
    [Description("Reads the Azure DevOps organization URL and comment writing style.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult Read(CancellationToken cancellationToken) => Run("workspace.read", () => store.Read(cancellationToken));

    /// <summary>Validates the full settings edit before committing it.</summary>
    [McpServerTool(Name = SaveName, ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Saves the Azure DevOps organization URL and comment writing style, limited to 1000 characters.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult Save(string? azureDevOpsOrganizationUrl, string azureDevOpsCommentWritingStyle,
        CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        Uri? organization = null;
        if (!string.IsNullOrWhiteSpace(azureDevOpsOrganizationUrl) && !Uri.TryCreate(azureDevOpsOrganizationUrl.Trim(), UriKind.Absolute, out organization))
            throw new ArgumentException("Use an absolute HTTPS organization URL.", nameof(azureDevOpsOrganizationUrl));
        var settings = store.Read(cancellationToken);
        settings.ConfigureAzureDevOps(organization, azureDevOpsCommentWritingStyle);
        store.Save(settings, cancellationToken);
        return settings;
    });

    private CallToolResult Run(string action, Func<AzureDevOpsSettings> operation)
    {
        try
        {
            authorization.Demand(action);
            var value = operation();
            return new()
            {
                StructuredContent = JsonSerializer.SerializeToElement(new
                {
                    AzureDevOpsOrganizationUrl = value.AzureDevOpsOrganizationUrl?.AbsoluteUri,
                    value.AzureDevOpsCommentWritingStyle,
                    AzureDevOpsPatConfigured = !string.IsNullOrWhiteSpace(WorkspacePackage.ReadAdoToken())
                }, ModuleContract.Json),
                Content = []
            };
        }
        catch (ArgumentException error) { return Error(error.Message); }
        catch (UnauthorizedAccessException) { return Error("Workspace access is not authorized."); }
    }

    private static CallToolResult Error(string message) => new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
}
