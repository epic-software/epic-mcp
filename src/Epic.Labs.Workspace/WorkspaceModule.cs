using Epic.Ado.Connector.PullRequests;
using Epic.Ado.Connector.Work;
using Epic.Labs.Workspace.Definitions;
using Epic.Labs.Workspace.Persistence;
using Epic.Infra.Sql;
using Epic.Mcp;
using Epic.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Labs.Workspace;

/// <summary>Hosts the Domain workspace without a second web server.</summary>
public sealed class WorkspaceModule : IMcpModule, IMcpAppHost
{
    private const string ToolSelectionInstructions =
        "For requests to open, init, initialize, create or start an Epic workspace, call create_workspace. " +
        "For requests to open, read, show or inspect an Azure DevOps work item or workitem, call " + WorkItemTools.ReadName + ". " +
        "workspace_open is reserved for the application to resume an existing workspace. " +
        "Follow the selected tool's prerequisites and dossier workflow.";

    /// <inheritdoc/>
    public string Id => "workspace";
    /// <inheritdoc/>
    public string AppResourceUri => WorkspaceTools.Uri;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        ..WorkspaceTools.Names.Select(name => new McpFeature("tool", name)), new("resource", "workspace_app"), new("resource", "workspace_diagram_renderer")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("workspace.read", "workspace_model_get"), new("workspace.write", "workspace_context_create")];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        var path = EpicDatabase.ResolvePath();
        services.Configure<McpServerOptions>(options => options.ServerInstructions = string.Join("\r\n",
            new[] { options.ServerInstructions, ToolSelectionInstructions }.Where(instruction => !string.IsNullOrWhiteSpace(instruction))));
        services.AddWorkspacePersistence(path);
        services.AddSingleton<ICheckoutOriginReader, GitCheckoutOriginReader>();
        services.AddSingleton<IWorkItemReportSource>(_ => new AdoWorkItemReportSource(ReadAdoToken));
        services.AddSingleton<IRepositoryPullRequestSource>(provider =>
        {
            var settings = provider.GetRequiredService<ISettingsStore>();
            return new AdoPullRequestSource(token => settings.Read(token).AzureDevOpsOrganizationUrl, ReadAdoToken);
        });
        services.AddSingleton<WorkItemReports>();
        services.AddSingleton(new WorkspaceDatabasePath(path));
        services.AddSingleton<DefinitionService>();
        services.AddSingleton<WorkspaceRegistration>();
        services.AddSingleton<RepositoryPullRequests>();
        services.AddSingleton<SettingsService>();
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) =>
        server.WithTools<WorkspaceTools>().WithTools<WorkItemTools>()
            .WithResources([WorkspaceResource.Create(), WorkspaceResource.CreateDiagramRenderer()]).WithMcpApps();

    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            await EpicDatabaseMigrator.VerifyAsync(services.GetRequiredService<WorkspaceDatabasePath>().Value, cancellationToken);
        }
        catch (EpicDatabaseSchemaException error)
        {
            services.GetService<ILogger<WorkspaceModule>>()?.LogError("{Recovery}", error.Message);
            throw;
        }
    }

    private static string? ReadAdoToken() => Environment.GetEnvironmentVariable("EPIC_ADO_PAT");

    private sealed record WorkspaceDatabasePath(string Value);
}
