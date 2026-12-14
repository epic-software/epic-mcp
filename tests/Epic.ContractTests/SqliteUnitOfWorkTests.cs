using System.Data.Common;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Runtime.Loader;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.ContractTests;

/// <summary>
/// Exercises transaction ownership with independent connections and failures at the provider boundary.
/// </summary>
[Property("Requirement", "module-data-sql")]
public sealed class SqliteUnitOfWorkTests
{
    /// <summary>
    /// Each completed write reports bounded dimensions, independently of its database file or payload.
    /// </summary>
    [Test]
    public async Task Write_ReportsQueueAcquisitionAndHoldSeparately()
    {
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);
        int thread = Environment.CurrentManagedThreadId;
        var samples = new List<(double Seconds, string Tags)>();
        using (var listener = new MeterListener())
        {
            listener.InstrumentPublished = (instrument, source) =>
            {
                if (instrument.Meter.Name == "Epic.Infra.Sqlite" && instrument.Name == "epic.sqlite.write.duration")
                {
                    source.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<double>((_, seconds, tags, _) =>
            {
                if (Environment.CurrentManagedThreadId == thread)
                {
                    samples.Add((seconds, string.Join(",", tags.ToArray().Select(pair => $"{pair.Key}={pair.Value}"))));
                }
            });
            listener.Start();
            work.Write(_ => new SqliteWrite<bool>(true, HasWrite: true), static (_, _) => null, default);
        }

        await Assert.That(samples.All(sample => sample.Seconds >= 0)).IsTrue();
        await Assert.That(samples.Select(sample => sample.Tags)).IsEquivalentTo(
        [
            "context=OperationContext,phase=queue,outcome=committed",
            "context=OperationContext,phase=acquire,outcome=committed",
            "context=OperationContext,phase=hold,outcome=committed"
        ], CollectionOrdering.Matching);
    }

    [Test]
    [NotInParallel]
    public async Task Write_WhenAListenerThrowsOnPublication_StillAcknowledgesThisAndLaterCommits()
    {
        // A fresh copy isolates first publication from writes in other tests.
        var isolated = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            isolated.LoadFromAssemblyPath(typeof(SqliteUnitOfWork<>).Assembly.Location);
            Assembly tests = isolated.LoadFromAssemblyPath(typeof(SqliteUnitOfWorkTests).Assembly.Location);
            Func<string, Func<int>> bind = tests.GetType(typeof(SqliteUnitOfWorkTests).FullName!)!
                .GetMethod(nameof(BindWrite), BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<string, Func<int>>>();

            using var directory = new TemporaryDirectory();
            Func<int> write = bind(directory.Path);
            int publications = 0;
            int first;
            using (var listener = new MeterListener())
            {
                int thread = Environment.CurrentManagedThreadId;
                bool armed = false;
                listener.InstrumentPublished = (instrument, _) =>
                {
                    if (armed && thread == Environment.CurrentManagedThreadId && instrument.Name == "epic.sqlite.write.duration")
                    {
                        publications++;
                        throw new InvalidOperationException("The listener failed during publication.");
                    }
                };
                listener.Start();
                armed = true;
                first = write();
            }

            int second = write();
            await Assert.That(publications).IsEqualTo(1);
            await Assert.That((first, second)).IsEqualTo((1, 2));
        }
        finally
        {
            isolated.Unload();
        }
    }

    private static Func<int> BindWrite(string path)
    {
        Factory factory = Prepare(path);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);
        return () =>
        {
            work.Write(db =>
            {
                db.Database.ExecuteSqlRaw("INSERT INTO Entries DEFAULT VALUES");
                return new SqliteWrite<bool>(true, HasWrite: true);
            }, static (_, _) => null, default);
            using OperationContext reopened = factory.CreateDbContext();
            return Count(reopened);
        };
    }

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

    [Test]
    public async Task Write_WhileAnotherWriteIsBusy_StopsWaitingWhenItIsCancelled()
    {
        // Arrange: a write that stays open, in this process and on the same file.
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);
        using SqliteUnitOfWork<OperationContext>.WriteLease busy = work.StageWrite(static _ => null, default);
        using var request = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        // Act
        Task<bool> waiting = Writing(() => work.Write(static _ => new SqliteWrite<bool>(true, HasWrite: false), static (_, _) => null, request.Token));

        // Assert: the provider alone would hold the caller for the whole timeout of the connection.
        await Assert.That(async () => await waiting).Throws<OperationCanceledException>();
    }

    [Test]
    [Arguments(1)]
    [Arguments(30)]
    public async Task WriteAsync_CancellationDuringAnIndependentWriterWait_StopsBeforeTheCallback(int timeout)
    {
        using var directory = new TemporaryDirectory();
        using var request = new CancellationTokenSource();
        var cancel = new CancellationAtTheWriteLock(request);
        Factory factory = Prepare(directory.Path, cancel, timeoutInSeconds: timeout);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);
        using OperationContext holder = factory.CreateDbContext();
        using var connection = new SqliteConnection(holder.Database.GetConnectionString());
        connection.Open();
        using SqliteTransaction transaction = connection.BeginTransaction();

        Task<bool> waiting = Writing(() => work.WriteAsync<bool>(
            static _ => throw new InvalidOperationException("A cancelled write entered the callback."),
            static (_, _) => null, request.Token)).Unwrap();

        await Assert.That(async () => await waiting.WaitAsync(TimeSpan.FromSeconds(5))).Throws<OperationCanceledException>();
        await Assert.That(cancel.Asked.IsCompletedSuccessfully).IsTrue();
    }

    [Test]
    public async Task WriteAsync_CancellableWaitRetainsTheFullTimeoutUntilTheIndependentWriterFinishes(CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path, timeoutInSeconds: 7);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);
        using OperationContext holder = factory.CreateDbContext();
        using IDbContextTransaction transaction = holder.Database.BeginTransaction();

        Task<int> waiting = Writing(() => work.WriteAsync(static db => Task.FromResult(new SqliteWrite<int>(
            db.Database.SqlQueryRaw<int>("SELECT timeout AS Value FROM pragma_busy_timeout").Single(), HasWrite: false)),
            static (_, _) => null, cancellationToken)).Unwrap();
        // Keep the other writer past one short attempt, but well within the original timeout.
        await Task.Delay(TimeSpan.FromMilliseconds(1500), cancellationToken);
        transaction.Commit();

        await Assert.That(await waiting).IsEqualTo(7000);
    }

    [Test]
    public async Task Write_WhileAnotherWriteStaysBusy_FailsAsABusyDatabase()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path, timeoutInSeconds: 1);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);
        using SqliteUnitOfWork<OperationContext>.WriteLease busy = work.StageWrite(static _ => null, default);

        // Act
        Task<bool> waiting = Writing(() => work.Write(static _ => new SqliteWrite<bool>(true, HasWrite: false), static (_, _) => null, default));

        // Assert: the code the storage adapters already classify.
        SqliteException error = (await Assert.That(async () => await waiting).Throws<SqliteException>())!;
        await Assert.That(error.SqliteErrorCode).IsEqualTo(5);
    }

    [Test]
    public async Task Write_AfterAWriteThatFailed_TakesItsTurn()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path, timeoutInSeconds: 1);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);
        await Assert.That(() => work.Write<bool>(static _ => throw new InvalidOperationException("The operation failed."), static (_, _) => null,
            default)).Throws<InvalidOperationException>();

        // Act
        int result = work.Write(static _ => new SqliteWrite<int>(42, HasWrite: false), static (_, _) => null, default);

        // Assert
        await Assert.That(result).IsEqualTo(42);
    }

    [Test]
    public async Task Write_ForAWriterOfAnotherProcess_LetsSqliteWaitInsteadOfTheProvider()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        var work = new SqliteUnitOfWork<OperationContext>(Prepare(directory.Path, timeoutInSeconds: 7), QueryTrackingBehavior.NoTracking);

        // Act
        int wait = work.Write(static db => new SqliteWrite<int>(
            db.Database.SqlQueryRaw<int>("SELECT timeout AS Value FROM pragma_busy_timeout").Single(), HasWrite: false), static (_, _) => null, default);

        // Assert
        await Assert.That(wait).IsEqualTo(7000);
    }

    [Test]
    [NotInParallel]
    public async Task Write_ManyAtOnce_CommitWithoutThePausesOfTheProvider()
    {
        // Arrange: twenty short writes that arrive together. With the pause of the provider they took over two seconds.
        const int Writers = 20;
        using var directory = new TemporaryDirectory();
        Factory factory = Prepare(directory.Path);
        var work = new SqliteUnitOfWork<OperationContext>(factory, QueryTrackingBehavior.NoTracking);
        long started = TimeProvider.System.GetTimestamp();

        // Act
        await Task.WhenAll(Enumerable.Range(1, Writers).Select(id => Writing(() => work.Write(db =>
        {
            db.Database.ExecuteSql($"INSERT INTO Entries VALUES ({id})");
            return new SqliteWrite<bool>(true, HasWrite: true);
        }, static (_, _) => null, default))));

        // Assert
        await Assert.That(TimeProvider.System.GetElapsedTime(started)).IsLessThan(TimeSpan.FromSeconds(1));
        using OperationContext reopened = factory.CreateDbContext();
        await Assert.That(Count(reopened)).IsEqualTo(Writers);
    }

    // A write blocks its thread, so each gets one of its own.
    private static Task<T> Writing<T>(Func<T> write) =>
        Task.Factory.StartNew(write, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static int Count(OperationContext db) =>
        db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Entries").Single();

    private static Factory Prepare(string directory, IInterceptor? interceptor = null, int timeoutInSeconds = 30)
    {
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "operations.db"),
            Pooling = false,
            DefaultTimeout = timeoutInSeconds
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
