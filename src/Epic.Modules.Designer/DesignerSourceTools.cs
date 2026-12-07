using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer sources through the MCP capability boundary.
/// </summary>
[McpServerToolType]
internal sealed class DesignerSourceTools(IDesignerSources service, ICapabilityAuthorization authorization)
{
    private const string ProviderListName = "designer_provider_list";
    private const string ProviderRegisterName = "designer_provider_register";
    private const string GitSourceRegisterName = "designer_git_source_register";
    private const string GitSourceListName = "designer_git_source_list";
    private const string GitSourceInspectName = "designer_git_source_inspect";
    private const string CheckoutBindName = "designer_checkout_bind";

    /// <summary>
    /// Declares exactly the tools registered by this class.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", ProviderListName),
        new("tool", ProviderRegisterName),
        new("tool", GitSourceRegisterName),
        new("tool", GitSourceListName),
        new("tool", GitSourceInspectName),
        new("tool", CheckoutBindName)
    ];

    /// <summary>
    /// Lists the provider endpoints available to the workspace.
    /// </summary>
    [McpServerTool(Name = ProviderListName, ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Lists the provider endpoints available to the workspace.")]
    public Task<CallToolResult> ListProviders(Guid workspaceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ListProviders(workspaceId, cancellationToken));

    /// <summary>
    /// Registers a provider endpoint for the workspace. Other workspaces do not get it.
    /// </summary>
    [McpServerTool(Name = ProviderRegisterName, ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Registers a provider endpoint for this workspace only. Another workspace that uses the same endpoint registers it itself.")]
    public Task<CallToolResult> RegisterProvider(RegisterDesignerProvider request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.RegisterProvider(request, cancellationToken));

    /// <summary>
    /// Verifies and registers a hosted repository by its stable provider identity.
    /// </summary>
    [McpServerTool(Name = GitSourceRegisterName, ReadOnly = false, Destructive = false, OpenWorld = true)]
    [Description("Verifies and registers a hosted repository by its stable provider identity.")]
    public Task<CallToolResult> RegisterSourceAsync(RegisterGitSource request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.RegisterSourceAsync(request, cancellationToken));

    /// <summary>
    /// Lists registered hosted repositories that are currently accessible.
    /// </summary>
    [McpServerTool(Name = GitSourceListName, ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Lists registered hosted repositories that are currently accessible.")]
    public Task<CallToolResult> ListSourcesAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ListSourcesAsync(workspaceId, cancellationToken));

    /// <summary>
    /// Reads the current hosted branch head and latest recorded inspection of that ref.
    /// </summary>
    [McpServerTool(Name = GitSourceInspectName, ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Reads the current hosted branch head and latest recorded inspection of that ref.")]
    public Task<CallToolResult> InspectSourceAsync(Guid workspaceId, Guid sourceId, string refName, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.InspectSourceAsync(workspaceId, sourceId, refName, cancellationToken));

    /// <summary>
    /// Links a Workspace checkout to the provider identity verified for a hosted source.
    /// </summary>
    [McpServerTool(Name = CheckoutBindName, ReadOnly = false, Destructive = false, OpenWorld = true)]
    [Description("Links a Workspace checkout to the provider identity verified for a hosted source.")]
    public Task<CallToolResult> BindCheckoutAsync(Guid workspaceId, Guid repositoryId, Guid sourceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], async () => { await service.BindCheckoutAsync(workspaceId, repositoryId, sourceId, cancellationToken).ConfigureAwait(false); return new { saved = true }; });
}
