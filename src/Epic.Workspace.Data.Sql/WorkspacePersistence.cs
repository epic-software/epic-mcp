using Epic.Infra.Sqlite;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Binds module-owned ports without exposing its domain definitions to shared projects.
/// </summary>
public static class WorkspacePersistence
{
    /// <summary>
    /// Binds this module ports to its selected SQL adapters.
    /// </summary>
    /// <param name="services">The composition service collection.</param>
    /// <param name="path">The shared SQLite database file path.</param>
    /// <param name="access">The operator's workspace limit. Null reads <see cref="WorkspaceAccess.EnvironmentVariable"/>.</param>
    /// <exception cref="ArgumentException">The environment setting contains an entry that is not a workspace ID.</exception>
    /// <remarks>
    /// Registers operation-owned context factories and singleton ports. Deployment must provision the schema before readiness checks.
    /// Every registered adapter applies the same workspace limit, so an omitted argument cannot widen access.
    /// </remarks>
    public static void AddWorkspacePersistence(this IServiceCollection services, string path, WorkspaceAccess? access = null)
    {
        access ??= WorkspaceAccess.FromEnvironment();
        services.AddSingleton<IWorkspaceCatalogQueryService>(new SqliteWorkspaceCatalogQueryService(path, access));
        services.AddSingleton<IWorkspaceRepositoryIdentityStore>(new SqliteWorkspaceRepositoryIdentityStore(path, access));
        services.AddDbContextFactory<WorkspaceDbContext>(options => EpicDatabase.Configure(options, path));
        services.AddSingleton<IWorkspaceRegistrationStorageService>(new SqliteWorkspaceRegistrationStorageService(path, access));
        services.AddSingleton<IWorkspaceContextStorageService>(new SqliteWorkspaceContextStorageService(path, access));
    }

    /// <summary>
    /// Requires the deployed schema and catalog before the package serves requests.
    /// </summary>
    /// <param name="databasePath">The prepared SQLite database file.</param>
    /// <param name="cancellationToken">Cancels the schema checks.</param>
    /// <param name="logger">Receives recovery diagnostics when the schema is unavailable.</param>
    /// <returns>Completion when this adapter can serve requests.</returns>
    /// <remarks>Deployment owns migrations; startup only verifies the schema.</remarks>
    public static ValueTask VerifySchemaAsync(string databasePath, CancellationToken cancellationToken, ILogger? logger = null) =>
        SqliteSchemaValidationService.ReportFailureAsync(async () =>
        {
            await using var db = WorkspaceDbContext.Create(databasePath);
            await SqliteSchemaValidationService.VerifyAsync(db, "ConsolidatedBaseline", cancellationToken);
            await SqliteWorkspaceCatalogSchemaService.VerifyReadyAsync(databasePath, cancellationToken);
        }, logger);
}
