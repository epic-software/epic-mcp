using Epic.Infra.Sqlite;
using Epic.Reviews.Contracts;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Binds the Reviews storage ports to the SQLite adapters.
/// </summary>
public static class ReviewsPersistence
{
    private const string RequiredMigration = "AddFlagHostedSource";

    /// <summary>
    /// Registers the storage and query adapters against one database file.
    /// </summary>
    /// <param name="services">The composition service collection.</param>
    /// <param name="databasePath">The shared SQLite database file path.</param>
    /// <returns>The same service collection, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException">The service collection is null.</exception>
    /// <exception cref="ArgumentException">The database path is null or blank.</exception>
    /// <exception cref="InvalidOperationException">
    /// A custom assignment reader already in the service collection has a nonsingleton lifetime.
    /// </exception>
    /// <remarks>
    /// Every adapter gets its contexts from one registered factory, through one unit of work. Decision and
    /// registration policy belong to the application layer. Registration does not apply migrations; readiness
    /// checks require deployment to provision the schema. Both Finding storage ports share one stateless adapter.
    /// Timestamps use the caller-selected <see cref="TimeProvider"/>, or <see cref="TimeProvider.System"/> when none was registered. A custom assignment reader can be registered before or
    /// after this call. Both registration orders require a singleton because Reviews holds the reader for the host's lifetime.
    /// </remarks>
    public static IServiceCollection AddReviewsPersistence(this IServiceCollection services, string databasePath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContextFactory<ReviewsDbContext>(options => EpicDatabase.Configure(options, databasePath));
        services.AddSingleton<ReviewsUnitOfWork>();
        ScopeAssignments(services);
        services.AddSingleton<IPullRequestReviewStorageService, SqlitePullRequestReviewStorageService>();
        services.AddSingleton<SqliteFindingStorageService>();
        services.AddSingleton<IFindingStorageService>(provider => provider.GetRequiredService<SqliteFindingStorageService>());
        services.AddSingleton<IFindingRevisionStorageService>(provider => provider.GetRequiredService<SqliteFindingStorageService>());
        services.AddSingleton<IFlagRegistrationStorageService, SqliteFlagStorageService>();
        services.AddSingleton<IReviewQueryService, SqliteReviewQueryService>();
        services.AddSingleton<IFindingPublicationTargetReader, SqliteFindingPublicationTargetReader>();
        services.AddSingleton<IFindingCommentPublicationStorage, SqliteFindingCommentPublicationStorage>();
        services.AddSingleton<IFindingIssuePublicationStorage, SqliteFindingIssuePublicationStorage>();
        services.AddSingleton<IFlagDecisionStorageService, SqliteFlagDecisionStorageService>();
        return services;
    }

    private static void ScopeAssignments(IServiceCollection services)
    {
        ServiceDescriptor? reader = services.LastOrDefault(descriptor =>
            descriptor.ServiceType == typeof(IWorkspaceRepositoryAssignments) && !descriptor.IsKeyedService);
        if (reader is { Lifetime: not ServiceLifetime.Singleton })
        {
            throw new InvalidOperationException("The Reviews repository assignment reader must be registered as a singleton.");
        }

        services.TryAddSingleton<IWorkspaceRepositoryAssignments>(provider => provider.GetRequiredService<IWorkspaceCatalogQueryService>());
        // Reviews uses a separate service identity so a later catalog reader cannot replace the policy.
        services.TryAddSingleton<ReviewsWorkspaceAssignments>(provider => new(
            provider.GetRequiredService<IWorkspaceCatalogQueryService>(),
            provider.GetRequiredService<IWorkspaceRepositoryAssignments>()));
    }

    /// <summary>
    /// Requires the deployed schema before the package serves requests.
    /// </summary>
    /// <param name="databasePath">The prepared SQLite database file.</param>
    /// <param name="cancellationToken">Cancels the schema checks.</param>
    /// <param name="logger">Receives recovery diagnostics when the schema is unavailable.</param>
    /// <returns>Completion when this adapter can serve requests.</returns>
    /// <remarks>Deployment owns migrations; startup only verifies the schema.</remarks>
    public static ValueTask VerifySchemaAsync(string databasePath, CancellationToken cancellationToken, ILogger? logger = null) =>
        SqliteSchemaValidationService.ReportFailureAsync(
            async () =>
            {
                var db = ReviewsDbContext.Create(databasePath);
                await using (db.ConfigureAwait(false))
                {
                    await SqliteSchemaValidationService.VerifyAsync(db, RequiredMigration, cancellationToken).ConfigureAwait(false);
                }
            },
            logger);
}
