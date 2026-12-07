using System.Data.Common;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Epic.ContractTests;

/// <summary>
/// Exercises transaction ownership with independent connections and failures at the provider boundary.
/// </summary>
[Property("Requirement", "module-data-sql")]
public sealed class SqliteUnitOfWorkTests
{
    [Test]
    public async Task ReadOnlySnapshot_KeepsBothReadsConsistentWhileAnotherConnectionWrites()
    {
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking, readOnly: true);

        (int first, int second) = work.Read(db =>
        {
            var connection = new SqliteConnectionStringBuilder(db.Database.GetConnectionString());
            if (connection.Mode != SqliteOpenMode.ReadOnly || connection.Pooling)
            {
                throw new InvalidOperationException("The read snapshot requires an unpooled read-only handle.");
            }

            int before = Count(db);
            using OperationContext writer = factory.CreateDbContext();
            writer.Database.ExecuteSqlRaw("INSERT INTO Entries VALUES (1)");
            return (before, Count(db));
        }, static _ => null, default);

        await Assert.That(first).IsEqualTo(0);
        await Assert.That(second).IsEqualTo(0);
        using OperationContext reopened = factory.CreateDbContext();
        await Assert.That(Count(reopened)).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Write_ReleasesRawUpdatesOnlyWhenTheOperationProceeds(bool proceed)
    {
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);

        work.Write(db =>
        {
            db.Database.ExecuteSqlRaw("INSERT INTO Entries VALUES (1)");
            return new SqliteWrite<bool>(proceed, HasWrite: proceed);
        }, static (_, _) => null, default);

        using OperationContext reopened = factory.CreateDbContext();
        await Assert.That(Count(reopened)).IsEqualTo(proceed ? 1 : 0);
    }

    [Test]
    public async Task Write_CancellationAfterSaveRollsBackAndDisposalPreservesCancellation()
    {
        using var directory = new TemporaryDirectory();
        using var request = new CancellationTokenSource();
        Factory factory = Prepare(directory.Path, new CancelAfterSave(request));
        var work = new SqliteUnitOfWork<OperationContext>(factory with { FailDisposal = true }, QueryTrackingBehavior.NoTracking);

        OperationCanceledException error = (await Assert.That(() => work.Write(db =>
        {
            db.Database.ExecuteSqlRaw("INSERT INTO Entries VALUES (1)");
            return new SqliteWrite<bool>(true, HasWrite: true);
        }, static (_, _) => null, request.Token)).Throws<OperationCanceledException>())!;

        await Assert.That(error.Data["SQLite cleanup failure"]).IsTypeOf<IOException>();
        using OperationContext reopened = factory.CreateDbContext();
        await Assert.That(Count(reopened)).IsEqualTo(0);
    }

    [Test]
    public async Task Write_DisposalAfterConfirmedCommitPreservesSuccess()
    {
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path);
        var work = new SqliteUnitOfWork<OperationContext>(factory with { FailDisposal = true }, QueryTrackingBehavior.NoTracking);

        int result = work.Write(db =>
        {
            db.Database.ExecuteSqlRaw("INSERT INTO Entries VALUES (1)");
            return new SqliteWrite<int>(42, HasWrite: true);
        }, static (_, _) => null, default);

        await Assert.That(result).IsEqualTo(42);
        using OperationContext reopened = factory.CreateDbContext();
        await Assert.That(Count(reopened)).IsEqualTo(1);
    }

    [Test]
    public async Task StagedWrite_DisposalReleasesTheWriterAndRollsBack()
    {
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);
        using (SqliteUnitOfWork<OperationContext>.WriteLease lease = work.StageWrite(static _ => null, default))
        {
            lease.Context.Database.ExecuteSqlRaw("INSERT INTO Entries VALUES (1)");
        }

        int result = work.Write(db => new SqliteWrite<int>(Count(db), HasWrite: false), static (_, _) => null, default);
        await Assert.That(result).IsEqualTo(0);
    }

    [Test]
    public async Task Write_LossOfAcknowledgementCarriesTheCommitPhaseAndCause()
    {
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path, new LoseCommitAcknowledgement());
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);

        OperationFailure fault = (await Assert.That(() => work.Write(db =>
        {
            db.Database.ExecuteSqlRaw("INSERT INTO Entries VALUES (1)");
            return new SqliteWrite<bool>(true, HasWrite: true);
        }, static (error, phase) => new OperationFailure(phase, error), default)).ThrowsExactly<OperationFailure>())!;

        await Assert.That(fault.Phase).IsEqualTo(SqliteOperationPhase.Commit);
        await Assert.That(fault.InnerException).IsTypeOf<IOException>();
        using OperationContext reopened = factory.CreateDbContext();
        await Assert.That(Count(reopened)).IsEqualTo(1);
    }

    private static int Count(OperationContext db) =>
        db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Entries").Single();

    private static Factory Prepare(string directory, IInterceptor? interceptor = null)
    {
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "operations.db"),
            Pooling = false
        };
        DbContextOptionsBuilder<OperationContext> options = new DbContextOptionsBuilder<OperationContext>().UseSqlite(connection.ConnectionString);
        if (interceptor is not null)
        {
            options.AddInterceptors(interceptor);
        }

        var factory = new Factory(options.Options);
        using OperationContext db = factory.CreateDbContext();
        db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL; CREATE TABLE Entries (Id INTEGER PRIMARY KEY);");
        return factory;
    }

    private sealed record Factory(DbContextOptions<OperationContext> Options, bool FailDisposal = false) : IDbContextFactory<OperationContext>
    {
        public OperationContext CreateDbContext() => new(Options, FailDisposal);
    }

    private sealed class OperationContext(DbContextOptions<OperationContext> options, bool failDisposal) : DbContext(options)
    {
        public override void Dispose()
        {
            base.Dispose();
            if (failDisposal)
            {
                throw new IOException("Disposal failed after releasing the native resources.");
            }
        }
    }

    private sealed class CancelAfterSave(CancellationTokenSource request) : SaveChangesInterceptor
    {
        public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            request.Cancel();
            return result;
        }
    }

    private sealed class LoseCommitAcknowledgement : DbTransactionInterceptor
    {
        public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) =>
            throw new IOException("SQLite committed, but the caller lost the acknowledgement.");
    }

    private sealed class OperationFailure(SqliteOperationPhase phase, Exception cause) : Exception("Storage fault", cause)
    {
        public SqliteOperationPhase Phase { get; } = phase;
    }
}
