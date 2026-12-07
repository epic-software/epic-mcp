using Epic.Infra.Sqlite;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.Stores;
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
    /// <summary>
    /// Binds Finding operations to this context and its evidence store.
    /// </summary>
    internal FindingStore FindingStore => new(this, new RevisionStore(this));

    /// <summary>
    /// Binds Flag operations to the same revision and transaction scope.
    /// </summary>
    internal FlagStore FlagStore => new(this, new RevisionStore(this));

    /// <summary>
    /// Queries PR observations from this operation.
    /// </summary>
    internal PullRequestStore PullRequestStore => new(this);

    /// <summary>
    /// Reads publication receipts in this operation.
    /// </summary>
    internal PublicationStore PublicationStore => new(this);

    /// <summary>
    /// Reserves and reconciles provider issue writes for this operation.
    /// </summary>
    internal IssuePublicationStore IssuePublicationStore => new(this);

    // The rows are internal, so the typed query roots are too. Every table is named by its configuration.

    /// <summary>
    /// The evidence revisions.
    /// </summary>
    internal DbSet<ContentRevisionRow> ContentRevisions => Set<ContentRevisionRow>();

    /// <summary>
    /// The Findings.
    /// </summary>
    internal DbSet<FindingRow> Findings => Set<FindingRow>();

    /// <summary>
    /// The display numbers of the Findings.
    /// </summary>
    internal DbSet<FindingDisplayNumberRow> FindingDisplayNumbers => Set<FindingDisplayNumberRow>();

    /// <summary>
    /// The replay receipts of the Finding registrations.
    /// </summary>
    internal DbSet<FindingRegistrationReceiptRow> FindingRegistrationReceipts => Set<FindingRegistrationReceiptRow>();

    /// <summary>
    /// The attempts to publish Finding comments.
    /// </summary>
    internal DbSet<FindingCommentPublicationRow> FindingCommentPublications => Set<FindingCommentPublicationRow>();

    /// <summary>
    /// The attempts to open an issue for a Finding.
    /// </summary>
    internal DbSet<FindingIssuePublicationRow> FindingIssuePublications => Set<FindingIssuePublicationRow>();

    /// <summary>
    /// The Flags.
    /// </summary>
    internal DbSet<FlagRow> Flags => Set<FlagRow>();

    /// <summary>
    /// The display numbers of the Flags.
    /// </summary>
    internal DbSet<FlagDisplayNumberRow> FlagDisplayNumbers => Set<FlagDisplayNumberRow>();

    /// <summary>
    /// The verdicts of the Flags.
    /// </summary>
    internal DbSet<FlagDecisionRow> FlagDecisions => Set<FlagDecisionRow>();

    /// <summary>
    /// The retained observations of pull requests.
    /// </summary>
    internal DbSet<PullRequestRow> PullRequests => Set<PullRequestRow>();

    /// <summary>
    /// The choices to retain a pull request for review.
    /// </summary>
    internal DbSet<WorkspacePullRequestReviewRow> WorkspacePullRequestReviews => Set<WorkspacePullRequestReviewRow>();

    /// <inheritdoc/>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => SqliteStorageConventions.Configure(configurationBuilder);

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
