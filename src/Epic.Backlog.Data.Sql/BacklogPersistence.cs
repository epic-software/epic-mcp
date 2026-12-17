using System.Text.Json;
using Epic.Backlog.Data.EntityFramework;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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
        workspace.Reference(model.Entity<BacklogSnapshot>(), row => row.WorkspaceId);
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
            await SqliteSchemaValidationService.VerifyAsync(context, "KeepBacklogSnapshots", cancellationToken).ConfigureAwait(false);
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
internal sealed class SqlitePlanStore(IDbContextFactory<BacklogDbContext> factory,
    SqliteSnapshotReader<PlanningQuery, PlanningCatalogue> readCatalogue) : IPlanStore
{
    private readonly SqliteUnitOfWork<BacklogDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking, readOnly: true);

    /// <inheritdoc />
    public Task<PlanSnapshot> ReadAsync(Guid workspaceId, Guid backlogId, CancellationToken cancellationToken) =>
        _work.ReadAsync(db => BacklogLedger.ReadAsync(db, workspaceId, backlogId,
            token => CatalogueAsync(db, new(workspaceId, true), token), cancellationToken),
            error => Translate(error, SqliteOperationPhase.BeforeCommit), cancellationToken);

    /// <inheritdoc />
    public Task<PlanReceipt> AppendAsync(WriteIdentity identity, ScenarioLink? scenario, Func<PlanSnapshot, Revision> admit,
        CancellationToken cancellationToken) =>
        _work.WriteAsync(async db =>
        {
            PlanReceipt receipt = await BacklogLedger.AppendAsync(db, identity,
                token => CatalogueAsync(db, new(identity.WorkspaceId, scenario is { Linked: true }, scenario?.DomainId), token),
                admit, cancellationToken).ConfigureAwait(false);
            return new SqliteWrite<PlanReceipt>(receipt, db.ChangeTracker.HasChanges());
        }, Translate, cancellationToken);

    private Task<PlanningCatalogue> CatalogueAsync(BacklogDbContext db, PlanningQuery query, CancellationToken token) =>
        Task.FromResult(readCatalogue(db.Database.CurrentTransaction!.GetDbTransaction(), query, token));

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
