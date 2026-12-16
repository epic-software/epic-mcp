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
    private const string RequiredMigration = "FlagVerificationHistory";
    private static readonly object s_assignmentSource = new();

    /// <summary>
    /// Registers the storage and query adapters against one database file.
    /// </summary>
    /// <param name="services">The composition service collection.</param>
    /// <param name="databasePath">The shared SQLite database file path.</param>
    /// <returns>The same service collection, so registrations can be chained.</returns>
    /// <exception cref="ArgumentNullException">The service collection is null.</exception>
    /// <exception cref="ArgumentException">The database path is null or blank.</exception>
    /// <exception cref="InvalidOperationException">A custom assignment reader is registered with a nonsingleton lifetime.</exception>
    /// <remarks>
    /// Every adapter gets its contexts from one registered factory, through one unit of work. Decision and
    /// registration policy belong to the application layer. Registration does not apply migrations; readiness
    /// checks require deployment to provision the schema. Timestamps use the caller-selected TimeProvider, or
    /// TimeProvider.System when none was registered.
    /// </remarks>
    public static IServiceCollection AddReviewsPersistence(this IServiceCollection services, string databasePath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContextFactory<ReviewsDbContext>(options => EpicDatabase.Configure(options, databasePath));
        services.AddSingleton<ReviewsUnitOfWork>();
        services.AddSingleton<ScanJournal>();
        ScopeAssignments(services);
        services.AddSingleton<IPullRequestReviewStorageService, SqlitePullRequestReviewStorageService>();
        services.AddSingleton<SqliteFindingStorageService>();
        services.AddSingleton<IFindingStorageService>(provider => provider.GetRequiredService<SqliteFindingStorageService>());
        services.AddSingleton<IFindingRevisionStorageService>(provider => provider.GetRequiredService<SqliteFindingStorageService>());
        services.AddSingleton<IFlagRegistrationStorageService, SqliteFlagStorageService>();
        services.AddSingleton<IReviewQueryService, SqliteReviewQueryService>();
        services.AddSingleton<IFindingPublicationTargetReader, SqliteFindingPublicationTargetReader>();
        services.TryAddSingleton<IPublicationIdentity, GitHubPublicationIdentity>();
        services.TryAddSingleton<PublicationPolicy>();
        services.AddSingleton<IFindingCommentPublicationStorage, SqliteFindingCommentPublicationStorage>();
        services.AddSingleton<IFindingIssuePublicationStorage, SqliteFindingIssuePublicationStorage>();
        services.AddSingleton<IFlagDecisionStorageService, SqliteFlagDecisionStorageService>();
        return services;
    }

    private static void ScopeAssignments(IServiceCollection services)
    {
        Type port = typeof(IWorkspaceRepositoryAssignments);
        if (services.Any(descriptor => descriptor.ServiceType == port && descriptor.ServiceKey == s_assignmentSource))
        {
            return;
        }

        ServiceDescriptor? reader = services.LastOrDefault(descriptor => descriptor.ServiceType == port && !descriptor.IsKeyedService);
        if (reader is null)
        {
            services.AddKeyedSingleton<IWorkspaceRepositoryAssignments>(s_assignmentSource,
                (provider, _) => provider.GetRequiredService<IWorkspaceCatalogQueryService>());
        }
        else
        {
            if (reader.Lifetime != ServiceLifetime.Singleton)
            {
                throw new InvalidOperationException("The Reviews repository assignment reader must be registered as a singleton.");
            }

            services.Remove(reader);
            ServiceDescriptor keyed = reader.ImplementationInstance is { } instance
                ? ServiceDescriptor.KeyedSingleton(port, s_assignmentSource, instance)
                : reader.ImplementationFactory is { } factory
                    ? ServiceDescriptor.KeyedSingleton(port, s_assignmentSource, (provider, _) => factory(provider))
                    : ServiceDescriptor.KeyedSingleton(port, s_assignmentSource, reader.ImplementationType!);
            services.Add(keyed);
        }

        services.AddSingleton<IWorkspaceRepositoryAssignments>(provider => new ReviewsWorkspaceAssignments(
            provider.GetRequiredService<IWorkspaceCatalogQueryService>(),
            provider.GetRequiredKeyedService<IWorkspaceRepositoryAssignments>(s_assignmentSource)));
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
