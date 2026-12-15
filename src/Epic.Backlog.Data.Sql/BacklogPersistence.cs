using System.Text.Json;
using Epic.Backlog.Data.EntityFramework;
using Epic.Backlog.Domain;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Backlog.Data.Sql;

/// <summary>
/// Supplies the SQLite adapter and its deployment checks independently of any connected storage.
/// </summary>
public static class BacklogPersistence
{
    /// <summary>
    /// Binds the operation context to the installation selected by the host.
    /// </summary>
    public static void AddBacklogPersistence(this IServiceCollection services, string path)
    {
        services.AddDbContextFactory<BacklogDbContext>(options => EpicDatabase.Configure(options, path));
        services.AddSingleton<IPlanStore, SqlitePlanStore>();
    }

    /// <summary>
    /// Keeps the workspace foreign key in the deployment model only.
    /// </summary>
    public static void Configure(ModelBuilder model, ISqliteForeignKeyTarget workspace)
    {
        BacklogLedger.Configure(model);
        workspace.Reference(model.Entity<BacklogRevision>(), row => row.WorkspaceId);
    }

    /// <summary>
    /// Refuses to start on an incomplete deployment.
    /// </summary>
    public static ValueTask VerifySchemaAsync(string path, ILogger? logger, CancellationToken cancellationToken) =>
        SqliteSchemaValidationService.ReportFailureAsync(async () =>
        {
            var options = new DbContextOptionsBuilder<BacklogDbContext>();
            EpicDatabase.Configure(options, path);
            await using var context = new BacklogDbContext(options.Options);
            await SqliteSchemaValidationService.VerifyAsync(context, "ScopeBacklogPlans", cancellationToken).ConfigureAwait(false);
        }, logger);
}

/// <summary>
/// Limits the runtime model to planning data.
/// </summary>
internal sealed class BacklogDbContext(DbContextOptions<BacklogDbContext> options) : DbContext(options)
{
    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => SqliteStorageConventions.Configure(configurationBuilder);

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder) => BacklogLedger.Configure(modelBuilder);
}

/// <summary>
/// Holds the SQLite writer lock across validation and receipt creation.
/// </summary>
internal sealed class SqlitePlanStore(IDbContextFactory<BacklogDbContext> factory) : IPlanStore
{
    private readonly SqliteUnitOfWork<BacklogDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking, readOnly: true);

    /// <inheritdoc />
    public PlanSnapshot Read(Guid workspaceId, Guid backlogId, CancellationToken cancellationToken) =>
        _work.Read(db => BacklogLedger.Read(db, workspaceId, backlogId, cancellationToken),
            error => Translate(error, SqliteOperationPhase.BeforeCommit), cancellationToken);

    /// <inheritdoc />
    public PlanReceipt Append(WriteIdentity identity, Func<PlanSnapshot, Revision> admit, CancellationToken cancellationToken) =>
        _work.Write(db =>
        {
            PlanReceipt receipt = BacklogLedger.Append(db, identity, admit, cancellationToken);
            return new SqliteWrite<PlanReceipt>(receipt, db.ChangeTracker.HasChanges());
        }, Translate, cancellationToken);

    private static Exception? Translate(Exception error, SqliteOperationPhase phase)
    {
        if (phase == SqliteOperationPhase.Commit && SqliteFailures.IsCommitFailure(error))
        {
            return new BacklogStorageException("The change could not be confirmed. Reconcile with the original operation ID.", true, error);
        }

        if (SqliteFailures.IsConcurrencyConflict(error) || error is DbUpdateException && SqliteFailures.IsUniqueConstraint(error))
        {
            return new BacklogConflictException("The plan changed. Reload before editing.", error);
        }

        return SqliteFailures.IsStorageFailure(error) || error is JsonException
            ? new BacklogStorageException("The plan could not be loaded or saved.", false, error) : null;
    }
}
