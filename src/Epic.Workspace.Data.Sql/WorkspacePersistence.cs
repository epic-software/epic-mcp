using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Binds the Workspace storage ports and the published catalog to the SQLite adapters.
/// </summary>
public static class WorkspacePersistence
{
    private const string RequiredMigration = "RetainCheckoutProvenance";

    /// <summary>
    /// Registers the storage adapters and the catalog against one database file.
    /// </summary>
    /// <param name="services">The composition service collection.</param>
    /// <param name="path">The shared SQLite database file path.</param>
    /// <param name="access">The operator's workspace limit. Null reads <see cref="WorkspaceAccess.EnvironmentVariable"/>.</param>
    /// <exception cref="ArgumentNullException">The service collection is null.</exception>
    /// <exception cref="ArgumentException">
    /// The database path is null or blank, or the environment setting contains an entry that is not a workspace ID.
    /// </exception>
    /// <remarks>
    /// Every adapter gets its contexts from one registered factory, through one unit of work, and every
    /// adapter applies the same workspace limit, so an omitted argument cannot widen access. The limit is
    /// read once, at registration. Registration does not apply migrations; readiness checks require
    /// deployment to provision the schema.
    /// </remarks>
    public static void AddWorkspacePersistence(this IServiceCollection services, string path, WorkspaceAccess? access = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        WorkspaceAccess limit = access ?? WorkspaceAccess.FromEnvironment();
        services.AddDbContextFactory<WorkspaceDbContext>(options => EpicDatabase.Configure(options, path));
        services.AddSingleton<WorkspaceUnitOfWork>();
        services.AddSingleton<IWorkspaceHostedRemoteStore>(provider =>
            new SqliteWorkspaceHostedRemoteStore(provider.GetRequiredService<WorkspaceUnitOfWork>(), limit, provider.GetService<IWorkspaceCheckoutFiles>()));
        // Both ports must apply the same authorization and checkout snapshot policy.
        services.AddSingleton<IWorkspaceHostedCheckoutReader>(provider => provider.GetRequiredService<IWorkspaceHostedRemoteStore>());
        services.AddSingleton<IWorkspaceProviderConnections>(provider =>
            new SqliteWorkspaceProviderConnections(provider.GetRequiredService<WorkspaceUnitOfWork>(), limit));
        services.AddSingleton<IWorkspaceProviderConnectionReader>(provider =>
            provider.GetRequiredService<IWorkspaceProviderConnections>());
        services.AddSingleton<IWorkspaceRepositoryIdentityStore>(provider =>
            new SqliteWorkspaceRepositoryIdentityStore(provider.GetRequiredService<WorkspaceUnitOfWork>(), limit));
        services.AddSingleton(provider =>
            new SqliteWorkspaceCatalogQueryService(provider.GetRequiredService<WorkspaceUnitOfWork>(), limit));
        services.AddSingleton<IWorkspaceCatalogQueryService>(provider => provider.GetRequiredService<SqliteWorkspaceCatalogQueryService>());
        services.AddSingleton<IWorkspaceCatalogReader>(provider => provider.GetRequiredService<SqliteWorkspaceCatalogQueryService>());
        services.AddSingleton<IWorkspaceDirectory>(provider => provider.GetRequiredService<SqliteWorkspaceCatalogQueryService>());
        services.TryAddSingleton<IWorkspaceRepositoryAssignments>(provider => provider.GetRequiredService<IWorkspaceCatalogQueryService>());
        services.AddSingleton(provider =>
            new SqliteWorkspaceRegistrationStorageService(provider.GetRequiredService<WorkspaceUnitOfWork>(), limit,
                provider.GetService<IWorkspaceFolderFiles>(), provider.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddSingleton<IWorkspaceRegistrationStorageService>(provider =>
            provider.GetRequiredService<SqliteWorkspaceRegistrationStorageService>());
        services.TryAddSingleton<IWorkspaceCheckoutLookup>(provider =>
            provider.GetRequiredService<SqliteWorkspaceRegistrationStorageService>());
        services.AddSingleton<IWorkspaceContextStorageService>(provider =>
            new SqliteWorkspaceContextStorageService(provider.GetRequiredService<WorkspaceUnitOfWork>(), limit));
        services.AddSingleton<IWorkspaceFolderStorage>(provider =>
            new SqliteWorkspaceFolderStorage(provider.GetRequiredService<WorkspaceUnitOfWork>(), limit,
                provider.GetRequiredService<IWorkspaceFolderFiles>(), provider.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddSingleton<IWorkspaceCheckoutStore>(provider =>
            new SqliteWorkspaceCheckoutStore(provider.GetRequiredService<WorkspaceUnitOfWork>(), limit));
        services.AddSingleton<IWorkspaceRecentSelectionStorageService>(provider =>
            new SqliteWorkspaceRecentSelectionStorageService(provider.GetRequiredService<WorkspaceUnitOfWork>(), limit));
    }

    /// <summary>
    /// Requires the deployed schema before the package serves requests.
    /// </summary>
    /// <param name="databasePath">The prepared SQLite database file.</param>
    /// <param name="cancellationToken">Cancels the schema checks.</param>
    /// <param name="logger">Receives recovery diagnostics when the schema is unavailable.</param>
    /// <returns>Completion when this adapter can serve requests.</returns>
    /// <exception cref="SqliteSchemaException">
    /// The file is missing, the required migration is not applied, or a mapped column of a Workspace table is missing.
    /// </exception>
    /// <remarks>
    /// Deployment owns migrations; startup only verifies the schema. Every column of every table in the
    /// Workspace model is checked, which includes the tables the published catalog reads.
    /// </remarks>
    public static ValueTask VerifySchemaAsync(string databasePath, CancellationToken cancellationToken, ILogger? logger = null) =>
        SqliteSchemaValidationService.ReportFailureAsync(
            async () =>
            {
                var db = WorkspaceDbContext.Create(databasePath);
                await using (db.ConfigureAwait(false))
                {
                    await SqliteSchemaValidationService.VerifyAsync(db, RequiredMigration, cancellationToken).ConfigureAwait(false);
                }
            },
            logger);
}
