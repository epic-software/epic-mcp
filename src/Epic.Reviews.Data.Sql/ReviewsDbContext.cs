using Epic.Infra.Sqlite;
using Epic.Reviews.Data.Sql.Rows;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Holds the Reviews tables for one unit of work, independently of other module models.
/// </summary>
/// <remarks>Operation contexts are not thread-safe. Dispose each context after its unit of work. Deployment owns migrations.</remarks>
/// <param name="options">The provider and connection settings of this context.</param>
public sealed class ReviewsDbContext(DbContextOptions<ReviewsDbContext> options) : DbContext(options)
{
    // The rows are internal, so the typed query roots are too. Every table is named by its configuration.
    internal DbSet<ContentRevisionRow> ContentRevisions => Set<ContentRevisionRow>();

    internal DbSet<FindingRow> Findings => Set<FindingRow>();

    internal DbSet<FindingDisplayNumberRow> FindingDisplayNumbers => Set<FindingDisplayNumberRow>();

    internal DbSet<FindingRegistrationReceiptRow> FindingRegistrationReceipts => Set<FindingRegistrationReceiptRow>();

    internal DbSet<FindingCommentPublicationRow> FindingCommentPublications => Set<FindingCommentPublicationRow>();

    internal DbSet<FlagRow> Flags => Set<FlagRow>();

    internal DbSet<FlagDisplayNumberRow> FlagDisplayNumbers => Set<FlagDisplayNumberRow>();

    internal DbSet<FlagDecisionRow> FlagDecisions => Set<FlagDecisionRow>();

    internal DbSet<PullRequestRow> PullRequests => Set<PullRequestRow>();

    internal DbSet<WorkspacePullRequestReviewRow> WorkspacePullRequestReviews => Set<WorkspacePullRequestReviewRow>();

    /// <inheritdoc/>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => ReviewsDataModel.ConfigureRuntime(optionsBuilder);

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ReviewsDataModel.Configure(modelBuilder);
        // The search function exists for queries of this context only; the deployment model has no use for it.
        modelBuilder.HasDbFunction(() => ReviewTextSearch.Contains(default!, default!)).HasName(ReviewTextSearch.FunctionName);
        // The document reader is a function SQLite already has, so it needs a mapping only and no registration.
        modelBuilder.HasDbFunction(() => StoredJson.Text(default!, default!)).HasName(StoredJson.FunctionName).IsBuiltIn();
    }

    /// <summary>
    /// Creates an operation-owned context for the selected database file and access mode.
    /// </summary>
    /// <param name="path">The SQLite database file path.</param>
    /// <param name="mode">The open mode; the default requires an existing database.</param>
    /// <returns>A new context that the caller must dispose. No connection or transaction is borrowed.</returns>
    /// <remarks>For schema verification and tooling. Runtime adapters receive their contexts from the registered factory.</remarks>
    public static ReviewsDbContext Create(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) =>
        new(new DbContextOptionsBuilder<ReviewsDbContext>().UseSqlite(EpicDatabase.ConnectionString(path, mode)).Options);
}
