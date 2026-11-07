using Epic.Ado.Connector.PullRequests;
using Epic.Ado.Connector.Work;
using Epic.Infra.Sql;
using Epic.Labs.Workspace;
using Epic.Mcp;
using Epic.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Workspace.Package;

/// <summary>Composes the bundled providers without making Workspace depend on their implementations.</summary>
public sealed class WorkspacePackage : IMcpModule, IMcpAppHost
{
    private readonly WorkspaceModule workspace = new();

    /// <inheritdoc/>
    public string Id => workspace.Id;
    /// <inheritdoc/>
    public string AppResourceUri => workspace.AppResourceUri;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [..workspace.Features,
        new("tool", AdoSettingsTools.ReadName), new("tool", AdoSettingsTools.SaveName)];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => workspace.Capabilities;

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        workspace.ConfigureServices(services);
        var settings = new SettingsStore(EpicDatabase.ResolvePath());
        services.AddSingleton(settings);
        services.AddSingleton<IRepositoryPullRequestProvider>(_ => new AdoPullRequestSource(Organization, ReadAdoToken));
        services.TryAddSingleton<IRepositoryPullRequestSource, RepositoryPullRequestRouter>();
        services.TryAddSingleton<IWorkItemReportSource>(_ => new AdoWorkItemReportSource(Organization, ReadAdoToken));

        Uri? Organization(CancellationToken token) => settings.Read(token).AzureDevOpsOrganizationUrl;
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        workspace.ConfigureMcp(server);
        server.WithTools<AdoSettingsTools>();
    }

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        workspace.InitializeAsync(services, cancellationToken);

    /// <summary>Reads the credential at call time so the status and adapter use one policy.</summary>
    internal static string? ReadAdoToken() => Environment.GetEnvironmentVariable("EPIC_ADO_PAT");
}
