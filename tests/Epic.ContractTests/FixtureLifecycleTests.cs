using Epic.Infra.Sqlite;
using Epic.Modules.Reviews;
using Epic.Reviews.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SQLitePCL;

namespace Epic.ContractTests;

/// <summary>
/// Ensures a fixture failure or teardown cannot leave state for unrelated cases.
/// </summary>
public sealed class FixtureLifecycleTests
{
    /// <summary>
    /// The temporary database belongs to the factory until startup succeeds.
    /// </summary>
    [Test]
    public async Task WireFixture_ConfigurationFails_RemovesPreparedDatabase(CancellationToken cancellationToken)
    {
        string? database = null;
        var failure = new InvalidOperationException("The arranged module registration failed.");

        InvalidOperationException actual = (await Assert.That(() => WireFixture.StartAsync(new ReviewsModule(), configure: services =>
        {
            using ServiceProvider provider = services.BuildServiceProvider();
            using ReviewsDbContext db = provider.GetRequiredService<IDbContextFactory<ReviewsDbContext>>().CreateDbContext();
            database = db.Database.GetDbConnection().DataSource;
            throw failure;
        }, cancellationToken: cancellationToken)).ThrowsExactly<InvalidOperationException>())!;

        await Assert.That(actual).IsSameReferenceAs(failure);
        await Assert.That(database).IsNotNull();
        await Assert.That(Directory.Exists(Path.GetDirectoryName(database))).IsFalse();
    }

    /// <summary>
    /// A hosted service can acquire resources before startup fails.
    /// </summary>
    [Test]
    public async Task InMemorySession_HostStartupFails_StopsAndDisposesTheService(CancellationToken cancellationToken)
    {
        var failure = new InvalidOperationException("The arranged hosted service failed to start.");
        var service = new FailingHost(failure);

        InvalidOperationException actual = (await Assert.That(() => InMemoryMcpSession.StartAsync(
            (services, _) => services.AddSingleton<IHostedService>(_ => service), cancellationToken))
            .ThrowsExactly<InvalidOperationException>())!;

        await Assert.That(actual).IsSameReferenceAs(failure);
        await Assert.That(service.Stopped).IsTrue();
        await Assert.That(service.Disposed).IsTrue();
    }

    /// <summary>
    /// A failed host stop must leave both the stop error and the outcome of subsequent cleanup observable.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task WireFixture_HostTeardownFails_RemovesDatabaseAndReportsFailures(bool disposalFails, CancellationToken cancellationToken)
    {
        var stopFailure = new InvalidOperationException("The arranged hosted service failed to stop.");
        var disposeFailure = new IOException("The arranged hosted service failed to dispose.");
        var service = new FailingHost(stopFailure: stopFailure, disposeFailure: disposalFails ? disposeFailure : null);
        WireFixture fixture = await WireFixture.StartAsync(new ReviewsModule(), configure: services =>
            services.AddSingleton<IHostedService>(_ => service), cancellationToken: cancellationToken);

        if (disposalFails)
        {
            AggregateException actual = (await Assert.That(() => fixture.DisposeAsync().AsTask()).ThrowsExactly<AggregateException>())!;
            await Assert.That(actual.Flatten().InnerExceptions).IsEquivalentTo(new Exception[] { stopFailure, disposeFailure }, CollectionOrdering.Matching);
        }
        else
        {
            InvalidOperationException actual = (await Assert.That(() => fixture.DisposeAsync().AsTask()).ThrowsExactly<InvalidOperationException>())!;
            await Assert.That(actual).IsSameReferenceAs(stopFailure);
        }

        await Assert.That(service.Stopped).IsTrue();
        await Assert.That(service.Disposed).IsTrue();
        await Assert.That(Directory.Exists(Path.GetDirectoryName(fixture.DatabasePath))).IsFalse();
    }

    /// <summary>
    /// Clearing one fixture's pools releases its owned handle and leaves the other fixture's handle reusable.
    /// </summary>
    [Test]
    public async Task TemporaryDirectory_Dispose_EvictsOnlyItsDatabasePool()
    {
        using var first = new TemporaryDirectory();
        using var other = new TemporaryDirectory();
        using var owned = new SqliteConnection(EpicDatabase.ConnectionString(Path.Combine(first.Path, "owned.db")));
        using var unrelated = new SqliteConnection(EpicDatabase.ConnectionString(Path.Combine(other.Path, "kept.db")));

        owned.Open();
        sqlite3 ownedHandle = owned.Handle!;
        owned.Close();
        unrelated.Open();
        sqlite3 unrelatedHandle = unrelated.Handle!;
        unrelated.Close();

        await Assert.That(ownedHandle.IsClosed).IsFalse();
        first.Dispose();

        await Assert.That(ownedHandle.IsClosed).IsTrue();
        unrelated.Open();
        await Assert.That(unrelated.Handle).IsSameReferenceAs(unrelatedHandle);
    }

    private sealed class FailingHost(Exception? startFailure = null, Exception? stopFailure = null, Exception? disposeFailure = null)
        : IHostedService, IAsyncDisposable
    {
        internal bool Stopped { get; private set; }
        internal bool Disposed { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken) =>
            startFailure is null ? Task.CompletedTask : Task.FromException(startFailure);

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Stopped = true;
            return stopFailure is null ? Task.CompletedTask : Task.FromException(stopFailure);
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return disposeFailure is null ? ValueTask.CompletedTask : ValueTask.FromException(disposeFailure);
        }
    }
}
