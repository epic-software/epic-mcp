using Epic.Infra.Sqlite;
using Epic.Reviews.Contracts;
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
    private const string RequiredMigration = "ConsolidatedBaseline";

    /// <summary>
    /// Registers the storage and query adapters against one database file.
    /// </summary>
    /// <param name="services">The composition service collection.</param>
    /// <param name="databasePath">The shared SQLite database file path.</param>
    /// <exception cref="ArgumentNullException">The service collection is null.</exception>
    /// <remarks>
    /// Every adapter gets its contexts from one registered factory, through one unit of work. Decision and
    /// registration policy belong to the application layer. Registration does not apply migrations; readiness
    /// checks require deployment to provision the schema. Timestamps use the caller-selected TimeProvider, or
    /// TimeProvider.System when none was registered.
    /// </remarks>
    public static void AddReviewsPersistence(this IServiceCollection services, string databasePath)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContextFactory<ReviewsDbContext>(options => EpicDatabase.Configure(options, databasePath));
        services.AddSingleton<ReviewsUnitOfWork>();
        services.AddSingleton<IPullRequestReviewStorageService, SqlitePullRequestReviewStorageService>();
        services.AddSingleton<IFindingStorageService, SqliteFindingStorageService>();
        services.AddSingleton<IFlagRegistrationStorageService, SqliteFlagStorageService>();
        services.AddSingleton<IReviewQueryService, SqliteReviewQueryService>();
        services.AddSingleton<IFindingCommentPublicationStorage, SqliteFindingCommentPublicationStorage>();
        services.AddSingleton<IFlagDecisionStorageService, SqliteFlagDecisionStorageService>();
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
        SqliteSchemaValidationService.ReportFailureAsync(async () =>
        {
            await using var db = ReviewsDbContext.Create(databasePath);
            await SqliteSchemaValidationService.VerifyAsync(db, RequiredMigration, cancellationToken);
        }, logger);
}
