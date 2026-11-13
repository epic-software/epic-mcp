using Epic.Reviews.Data.Sql;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests;

/// <summary>
/// Composes real adapters across published ports for contract tests.
/// </summary>
internal static class ReviewAdapters
{
    /// <summary>
    /// Keeps the catalog connection separate from the Reviews unit of work.
    /// </summary>
    internal static SqliteFindingStorageService Findings(IDbContextFactory<ReviewsDbContext> factory) =>
        new(factory, Catalog(factory), TimeProvider.System);

    /// <summary>
    /// Uses the same published catalog boundary as the real module composition.
    /// </summary>
    internal static SqliteReviewQueryService Query(IDbContextFactory<ReviewsDbContext> factory) =>
        new(factory, Catalog(factory));

    /// <summary>
    /// Composes decision storage without sharing another owner's context.
    /// </summary>
    internal static SqliteFlagDecisionStorageService Decisions(IDbContextFactory<ReviewsDbContext> factory) =>
        new(factory, Catalog(factory));

    private static SqliteWorkspaceCatalogQueryService Catalog(IDbContextFactory<ReviewsDbContext> factory)
    {
        using ReviewsDbContext context = factory.CreateDbContext();
        return new(context.Database.GetDbConnection().DataSource);
    }
}
