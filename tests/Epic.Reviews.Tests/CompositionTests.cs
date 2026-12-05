using System.Data.Common;
using Epic.Reviews;
using Epic.Reviews.Composition;
using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Reviews.Tests;

public sealed class CompositionTests
{
    private static Task<ReviewsScenario> Sut => ReviewsScenario.CreateAsync();

    /// <summary>
    /// The registered production context factory must use an existing migrated file with WAL, foreign keys and the selected timeout.
    /// </summary>
    /// <remarks>
    /// <para>Given the real Reviews core registered against a migrated scenario file, resolve its registered
    /// context factory and create an operation context.</para>
    /// <para>The selected connection must target that file in ReadWrite mode with pooling enabled, foreign keys
    /// enabled and default timeout 30 seconds. Live PRAGMA reads must confirm WAL and foreign-key enforcement. This
    /// checks production registration, not a separately hand-configured context.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("reviews-composition-boundary")]
    [EpicRequirement("test-platform-migration")]
    public async Task ContextFactory_ProductionComposition_UsesMigratedSqlitePolicy()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;

        await using ReviewsDbContext context = await scenario.ExecuteAsync<IDbContextFactory<ReviewsDbContext>, ReviewsDbContext>(
            (factory, token) => factory.CreateDbContextAsync(token));

        // Act
        var policy = new SqliteConnectionStringBuilder(context.Database.GetConnectionString());

        // Assert
        await Assert.That(policy.DataSource).IsEqualTo(scenario.DatabasePath);
        await Assert.That(policy.Mode).IsEqualTo(SqliteOpenMode.ReadWrite);
        await Assert.That(policy.Pooling).IsTrue();
        await Assert.That(policy.ForeignKeys).IsTrue();
        await Assert.That(policy.DefaultTimeout).IsEqualTo(30);
        await context.Database.OpenConnectionAsync(scenario.Token);
        await using DbCommand command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        await Assert.That(await command.ExecuteScalarAsync(scenario.Token)).IsEqualTo("wal");
        command.CommandText = "PRAGMA foreign_keys";
        await Assert.That(await command.ExecuteScalarAsync(scenario.Token)).IsEqualTo(1L);
    }

    /// <summary>
    /// Composition applies the host limit before using the catalog or the configured assignment reader.
    /// </summary>
    [Test]
    [EpicRequirement("reviews-composition-boundary")]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task AssignmentReader_CompositionUsesCatalogByDefaultAndPreservesAnExplicitOverride(bool useOverride, bool registerAfterReviews)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        var services = new ServiceCollection();
        services.AddSingleton<IWorkspaceCatalogQueryService>(scenario.Catalog);
        scenario.Catalog.Access = WorkspaceAccess.Only(ReviewsScenario.Workspace);
        ScenarioCatalog expected = useOverride ? new ScenarioCatalog() : scenario.Catalog;
        if (useOverride && !registerAfterReviews)
        {
            services.AddSingleton<IWorkspaceRepositoryAssignments>(expected);
        }

        services.AddReviewsCore(scenario.DatabasePath);
        if (registerAfterReviews)
        {
            services.AddSingleton<IWorkspaceRepositoryAssignments>(expected);
        }

        await using ServiceProvider provider = services.BuildServiceProvider();

        // Act
        ReviewsWorkspaceAssignments actual = provider.GetRequiredService<ReviewsWorkspaceAssignments>();

        // Assert
        await Assert.That(actual.ListRepositories(ReviewsScenario.Workspace, cancellationToken: scenario.Token)).HasSingleItem();
        await Assert.That(actual.ListRepositories(ReviewsScenario.ForeignWorkspace, cancellationToken: scenario.Token)).IsEmpty();
        await Assert.That(expected.MembershipReads.Single()).IsEqualTo((ReviewsScenario.Workspace, (Guid?)null, scenario.Token));
        if (useOverride)
        {
            await Assert.That(scenario.Catalog.MembershipReads).IsEmpty();
        }
    }

    /// <summary>
    /// Separate scenario roots must not share files or expose each other's committed review state.
    /// </summary>
    /// <remarks>
    /// <para>Given one scenario has committed an addressable Flag and another scenario has its own file/provider,
    /// read the second overview.</para>
    /// <para>Both second-scenario pages must be empty and the database paths must differ. The first read proves
    /// setup actually retained the Flag, so isolation cannot pass because both stores were empty.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("reviews-composition-boundary")]
    public async Task ReadAsync_AnotherScenarioHasCommittedFlag_ReturnsEmptyInventory()
    {
        // Arrange
        await using ReviewsScenario first = await Sut;
        await using ReviewsScenario second = await Sut;
        await first.RaiseAsync("isolated");

        // Act
        FlagDetail? actual = await first.FlagAsync("isolated");

        // Assert
        await Assert.That(actual).IsNotNull();

        ReviewSnapshot empty = await second.SnapshotAsync();

        await Assert.That(second.DatabasePath).IsNotEqualTo(first.DatabasePath);
        await Assert.That(empty.Flags.Items).IsEmpty();
        await Assert.That(empty.Findings.Items).IsEmpty();
    }

    /// <summary>
    /// Separate operation-owned contexts must not share a mutable SQLite connection.
    /// </summary>
    /// <remarks>
    /// <para>Given one context was created through the registered factory, request another operation context from
    /// the same composition.</para>
    /// <para>The context and connection instances must differ while their connection strings agree. The case guards
    /// ownership of mutable connection state; it does not assert model-cache allocation or connection-pool
    /// internals.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("reviews-composition-boundary")]
    public async Task ContextFactory_SecondOperation_CreatesIndependentConnection()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await using ReviewsDbContext first = await scenario.ExecuteAsync<IDbContextFactory<ReviewsDbContext>, ReviewsDbContext>(
            (factory, token) => factory.CreateDbContextAsync(token));

        // Act
        await using ReviewsDbContext second = await scenario.ExecuteAsync<IDbContextFactory<ReviewsDbContext>, ReviewsDbContext>(
            (factory, token) => factory.CreateDbContextAsync(token));

        // Assert
        await Assert.That(second).IsNotSameReferenceAs(first);
        await Assert.That(second.Database.GetDbConnection()).IsNotSameReferenceAs(first.Database.GetDbConnection());
        await Assert.That(second.Database.GetConnectionString()).IsEqualTo(first.Database.GetConnectionString());
    }
}
