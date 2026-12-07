using Epic.Reviews;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Findings;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests;

/// <summary>
/// Composes real adapters and use cases across published ports for contract tests.
/// </summary>
internal static class ReviewAdapters
{
    /// <summary>
    /// Keeps the catalog connection separate from the Reviews unit of work.
    /// </summary>
    internal static SqliteFindingStorageService Findings(IDbContextFactory<ReviewsDbContext> factory)
    {
        SqliteWorkspaceCatalogQueryService catalog = Catalog(factory);
        return new SqliteFindingStorageService(new ReviewsUnitOfWork(factory), catalog, new(catalog));
    }

    /// <summary>
    /// Composes the Finding use case over the real storage and the real catalog.
    /// </summary>
    internal static FindingService FindingService(IDbContextFactory<ReviewsDbContext> factory, TimeProvider? clock = null) =>
        new(Findings(factory), Catalog(factory), clock ?? TimeProvider.System);

    /// <summary>
    /// Composes local-only Flag registration over the real storage and catalog.
    /// </summary>
    internal static FlagRegistrationService Flags(IDbContextFactory<ReviewsDbContext> factory, TimeProvider? clock = null) =>
        new(FlagStorage(factory), new ReviewsWorkspaceAssignments(Catalog(factory)), clock ?? TimeProvider.System, LocalOnlyHostedCommitVerifier.Instance);

    /// <summary>
    /// Gives a case the Flag storage port itself, for state no use case can arrange.
    /// </summary>
    internal static SqliteFlagStorageService FlagStorage(IDbContextFactory<ReviewsDbContext> factory) =>
        new(new ReviewsUnitOfWork(factory));

    /// <summary>
    /// Uses the same published catalog boundary as the real module composition.
    /// </summary>
    internal static SqliteReviewQueryService Query(IDbContextFactory<ReviewsDbContext> factory)
    {
        SqliteWorkspaceCatalogQueryService catalog = Catalog(factory);
        return new SqliteReviewQueryService(new ReviewsUnitOfWork(factory), new(catalog), catalog);
    }

    /// <summary>
    /// Composes decision storage without sharing another owner's context.
    /// </summary>
    internal static SqliteFlagDecisionStorageService Decisions(IDbContextFactory<ReviewsDbContext> factory) =>
        new(new ReviewsUnitOfWork(factory), new ReviewsWorkspaceAssignments(Catalog(factory)));

    /// <summary>
    /// Gives path-based fixtures the production operation lifetime without sharing an EF context.
    /// </summary>
    internal static ReviewsUnitOfWork UnitOfWork(string databasePath) => new(new DatabaseFactory(databasePath));

    private sealed class DatabaseFactory(string databasePath) : IDbContextFactory<ReviewsDbContext>
    {
        public ReviewsDbContext CreateDbContext() => ReviewsDbContext.Create(databasePath);
    }

    internal static SqliteWorkspaceCatalogQueryService Catalog(IDbContextFactory<ReviewsDbContext> factory)
    {
        using ReviewsDbContext context = factory.CreateDbContext();
        return new(context.Database.GetDbConnection().DataSource);
    }
}
