using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer sources through the MCP capability boundary.
/// </summary>
/// <remarks>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into
/// the input schema, where a model reads it.
/// </remarks>
[McpServerToolType]
internal sealed partial class DesignerSourceTools(IDesignerSources service, DesignerEvidenceStorages storages, ICapabilityAuthorization authorization)
{
    private const string ProviderListName = "designer_provider_list";
    private const string ProviderRegisterName = "designer_provider_register";
    private const string GitSourceRegisterName = "designer_git_source_register";

    /// <summary>
    /// Names the tool that lists hosted sources, for the prompts that guide a workflow.
    /// </summary>
    internal const string GitSourceListName = "designer_git_source_list";

    /// <summary>
    /// Names the tool that reads a branch head, for the prompts that guide a workflow.
    /// </summary>
    internal const string GitSourceInspectName = "designer_git_source_inspect";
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
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The provider endpoints, or an error result.</returns>
    [McpServerTool(Name = ProviderListName, Title = "List Git provider endpoints", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ProviderList))]
    [Description("Lists the hosted Git provider endpoints registered for a workspace. Use an ID from it as providerConnectionId to register a Git source.")]
    public partial Task<CallToolResult> ListProviders(Guid workspaceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Read, DesignerActions.Read], async () =>
            new ProviderList(await service.ListProvidersAsync(workspaceId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Registers a provider endpoint for the workspace. Other workspaces do not get it.
    /// </summary>
    /// <param name="request">The provider and its base URL.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The provider endpoint, or an error result.</returns>
    [McpServerTool(Name = ProviderRegisterName, Title = "Register a Git provider endpoint", ReadOnly = false, Destructive = false, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerProvider))]
    [Description("Registers a hosted Git provider endpoint (GitHub or Azure DevOps) for the selected workspace. The provider is not contacted.")]
    public partial Task<CallToolResult> RegisterProvider(RegisterDesignerProvider request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.RegisterProviderAsync(request, cancellationToken));

    /// <summary>
    /// Verifies and registers a hosted repository by its stable provider identity.
    /// </summary>
    /// <param name="request">The provider connection and the repository to register.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider read and the save.</param>
    /// <returns>The registered source, or an error result.</returns>
    [McpServerTool(Name = GitSourceRegisterName, Title = "Register a Git source", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(GitSourceDetail))]
    [Description("Looks up a hosted repository at its provider and registers it as a Git source for evidence, by the provider's stable repository ID. Registering it again returns the same source.")]
    public partial Task<CallToolResult> RegisterSourceAsync(RegisterGitSource request,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: true, storage, services =>
            services.Sources.RegisterSourceAsync(request, cancellationToken));

    /// <summary>
    /// Lists registered hosted repositories that are currently accessible.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider checks.</param>
    /// <returns>The readable sources, or an error result.</returns>
    [McpServerTool(Name = GitSourceListName, Title = "List Git sources", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(GitSourceCatalog))]
    [Description("Lists the registered Git sources of a workspace that the provider lets the caller read now. Each source is checked at its provider. With storage connected it lists every source as it was recorded on the host, without a check at the provider: everyone with Designer read on the host sees them.")]
    public partial Task<CallToolResult> ListSourcesAsync(Guid workspaceId,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: false, storage, services =>
            services.Sources.ListSourcesAsync(workspaceId, cancellationToken));

    /// <summary>
    /// Reads the current hosted branch head and latest recorded inspection of that ref.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="sourceId">ID of the Git source, from designer_git_source_list.</param>
    /// <param name="refName">Fully qualified branch to read, such as refs/heads/main.</param>
    /// <param name="progress">Receives a notification as each provider read starts, when the request asks for progress.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider reads.</param>
    /// <returns>The source, its latest recorded scan and the current head, or an error result.</returns>
    [McpServerTool(Name = GitSourceInspectName, Title = "Read a branch head", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(GitSourceInspection))]
    [Description("Reads the current head commit of a branch at the provider, next to the head of the latest recorded assessment on that branch. Use the current head for code inspection and recording.")]
    public partial Task<CallToolResult> InspectSourceAsync(Guid workspaceId, Guid sourceId, string refName, IProgress<ProgressNotificationValue> progress,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: false, storage, services =>
            services.Sources.InspectSourceAsync(workspaceId, sourceId, refName, new DesignerToolProgress(progress), cancellationToken));

    /// <summary>
    /// Links a Workspace checkout to the provider identity verified for a hosted source.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="repositoryId">ID of the local repository checkout, from workspace_catalog.</param>
    /// <param name="sourceId">ID of the Git source, from designer_git_source_list.</param>
    /// <param name="cancellationToken">Cancels the provider read and the save.</param>
    /// <returns>A confirmation, or an error result.</returns>
    [McpServerTool(Name = CheckoutBindName, Title = "Bind a checkout to a Git source", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(DesignerSaved))]
    [Description("Links a local Workspace checkout to a registered Git source after verifying at the provider that the checkout's origin is that repository.")]
    public partial Task<CallToolResult> BindCheckoutAsync(Guid workspaceId, Guid repositoryId, Guid sourceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], async () =>
        {
            await service.BindCheckoutAsync(workspaceId, repositoryId, sourceId, cancellationToken).ConfigureAwait(false);
            return DesignerSaved.Instance;
        });
}
