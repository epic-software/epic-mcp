using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Binds application and review ports to the SQLite adapters.
/// </summary>
public static class ReviewsPersistence
{
    /// <summary>
    /// Supplies short-lived contexts for each operation against the selected file.
    /// </summary>
    /// <param name="services">The composition service collection.</param>
    /// <param name="databasePath">The shared SQLite database file path.</param>
    /// <remarks>
    /// Registers storage and query adapters. Domain decision policy belongs to the application layer.
    /// Registration does not apply migrations; readiness checks require deployment to provision the schema.
    /// Registration timestamps use the caller-selected TimeProvider, or TimeProvider.System when none was supplied.
    /// </remarks>
    public static void AddReviewsPersistence(this IServiceCollection services, string databasePath)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContextFactory<ReviewsDbContext>(options => EpicDatabase.Configure(options, databasePath));
        services.AddSingleton<SqlitePullRequestReviewStorageService>(provider => new SqlitePullRequestReviewStorageService(databasePath, provider.GetRequiredService<IWorkspaceCatalogQueryService>()));
        services.AddSingleton<IPullRequestReviewStorageService>(provider => provider.GetRequiredService<SqlitePullRequestReviewStorageService>());
        services.AddSingleton<SqliteFindingStorageService>();
        services.AddSingleton<IFindingStorageService>(provider => provider.GetRequiredService<SqliteFindingStorageService>());
        services.AddSingleton<IFlagRegistrationStorageService>(provider => provider.GetRequiredService<SqliteFindingStorageService>());
        services.AddSingleton<IReviewQueryService, SqliteReviewQueryService>();
        services.AddSingleton<IFindingCommentPublicationStorage, SqliteFindingCommentPublicationStorage>();
        services.AddSingleton<IFlagDecisionStorageService, SqliteFlagDecisionStorageService>();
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
            await using var db = ReviewsDbContext.Create(databasePath);
            await SqliteSchemaValidationService.VerifyAsync(db, "IsolateModulePersistence", cancellationToken);
        }, logger);
}
