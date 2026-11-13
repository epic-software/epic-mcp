using Epic.Infra.Sqlite;
using Epic.Reviews;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Keeps this module tracking and mapping independent of other module models.
/// </summary>
internal sealed class ReviewsDbContext(DbContextOptions<ReviewsDbContext> options) : DbContext(options)
{
    private static readonly ReviewMaterialization s_materialization = new();
    /// <inheritdoc/>
    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.AddInterceptors(s_materialization);
    /// <inheritdoc/>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ReviewsChangeTracking.PrepareChanges(this);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }
    /// <inheritdoc/>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ReviewsChangeTracking.PrepareChanges(this);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model)
    {
        ReviewsDataModel.Configure(model);
        model.HasDbFunction(typeof(ReviewTextSearch).GetMethod(nameof(ReviewTextSearch.Contains))!)
            .HasName("epic_contains");
    }
    /// <summary>
    /// Creates an operation-owned context for the selected database file and access mode.
    /// </summary>
    /// <param name="path">The SQLite database file path.</param>
    /// <param name="mode">The open mode; the default requires an existing database.</param>
    /// <returns>A new context that the caller must dispose. No connection or transaction is borrowed.</returns>
    internal static ReviewsDbContext Create(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) => new(new DbContextOptionsBuilder<ReviewsDbContext>().UseSqlite(EpicDatabase.ConnectionString(path, mode)).Options);
}
