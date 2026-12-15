using Epic.Backlog;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Modules.Backlog;

/// <summary>
/// Keeps provider registration and readiness checks outside the tool surface.
/// </summary>
public interface IBacklogInstallation
{
    /// <summary>
    /// Names the configured host, even before a sign-in has succeeded.
    /// </summary>
    string? Address { get; }

    /// <summary>
    /// Adds the local store and, when configured, a separately keyed remote adapter.
    /// </summary>
    void ConfigureServices(IServiceCollection services);

    /// <summary>
    /// Verifies local deployment without requiring the connected host to be online.
    /// </summary>
    ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps planning, publishing to shared storage and recording a judgement separately grantable.
/// </summary>
internal static class BacklogActions
{
    /// <summary>
    /// Reads planning data.
    /// </summary>
    internal const string Read = "backlog.read";

    /// <summary>
    /// Changes the plan.
    /// </summary>
    internal const string Write = "backlog.write";

    /// <summary>
    /// Sends edits to the connected host.
    /// </summary>
    internal const string Share = "backlog.share";

    /// <summary>
    /// Records a human acceptance, waiver or rejection.
    /// </summary>
    internal const string Decide = "backlog.decide";
}

/// <summary>
/// Defer opening either store until the tool has checked all permissions.
/// </summary>
internal sealed record BacklogStores(string? Address, bool DesignerEnabled, Func<BacklogStorage, IBacklogOperations?> Resolve);

/// <summary>
/// Composes the planning surface with the catalogue owned by Designer.
/// </summary>
public sealed class BacklogModule(IBacklogInstallation installation) : IMcpModule
{
    /// <summary>
    /// Identifies this optional module in configuration and navigation.
    /// </summary>
    public const string ModuleId = "backlog";

    /// <inheritdoc />
    public string Id => ModuleId;

    /// <inheritdoc />
    public IReadOnlyCollection<McpFeature> Features =>
    [
        new("tool", BacklogTools.CatalogName), new("tool", BacklogTools.ReadName),
        new("tool", BacklogTools.ChangeName), new("tool", BacklogTools.DecideName), new("tool", BacklogTools.RequirementName)
    ];

    /// <inheritdoc />
    public IReadOnlyCollection<ModuleCapability> Capabilities =>
    [
        new(BacklogActions.Read, BacklogTools.ReadName), new(BacklogActions.Write, BacklogTools.ChangeName, Writes: true),
        new(BacklogActions.Share, BacklogTools.ChangeName, Writes: true), new(BacklogActions.Decide, BacklogTools.DecideName, Writes: true)
    ];

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddServerInstructions("Plan future work with backlog_catalog and backlog_read. Connected writes are shared. Keep storage, workspaceId and backlogId together. Read the selected backlog before changing it. Requirement wording is shared across the workspace. Only record a decision the user explicitly made.");
        installation.ConfigureServices(services);
        services.AddSingleton(provider => new BacklogStores(installation.Address,
            provider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IDesignerDefinitions)),
            storage => provider.GetKeyedService<IBacklogOperations>(storage)));
        services.AddHostActor();
        services.TryAddSingleton(TimeProvider.System);
        services.AddKeyedSingleton<IBacklogOperations>(BacklogStorage.Local, (provider, _) =>
            new BacklogService(provider.GetRequiredService<IPlanStore>(), provider.GetRequiredService<IWorkspaceCatalogQueryService>(),
                provider.GetRequiredService<IRequirementCatalogue>(), provider.GetRequiredService<TimeProvider>(),
                () => provider.GetRequiredService<IHostActor>().Name, provider.GetService<IDesignerDefinitions>(), provider.GetService<IDesignerProcesses>(), "local"));
    }

    /// <inheritdoc />
    public void ConfigureMcp(IMcpServerBuilder server) => server.WithDescribedTools<BacklogTools>(BacklogSchemaText.Descriptions);

    /// <inheritdoc />
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        installation.InitializeAsync(services, cancellationToken);
}
