using Epic.Mcp;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;

namespace Epic.Labs.Workspace;

/// <summary>Hosts the Domain workspace without a second web server.</summary>
public sealed class WorkspaceModule : IMcpModule
{
    /// <inheritdoc/>
    public string Id => "workspace";
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        ..WorkspaceTools.Names.Select(name => new McpFeature("tool", name)), new("resource", "workspace_app"), new("resource", "workspace_diagram_renderer")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("workspace.read", "workspace_model_get"), new("workspace.write", "workspace_context_create")];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        var path = Environment.GetEnvironmentVariable("EPIC_DATABASE");
        if (string.IsNullOrWhiteSpace(path))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Epic", "epic.db");
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Use an absolute Epic database path.");
        var connection = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString();
        services.AddDbContextFactory<WorkspaceDbContext>(options => options.UseSqlite(connection));
        services.AddSingleton<WorkspaceModelService>();
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) =>
        server.WithTools<WorkspaceTools>().WithResources([WorkspaceResource.Create(), WorkspaceResource.CreateDiagramRenderer()]).WithMcpApps();

    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var factory = services.GetRequiredService<IDbContextFactory<WorkspaceDbContext>>();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await WorkspaceSchema.InitializeAsync(db, cancellationToken);
    }
}
