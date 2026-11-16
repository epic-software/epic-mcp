using System.Data.Common;
using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Epic.Reviews.Tests;

public sealed class CompositionTests
{
    /// <summary>
    /// The registered production context factory must use an existing migrated file with WAL, foreign keys and the selected timeout.
    /// </summary>
    /// <remarks>
    /// <para>Given the real Reviews core registered against a migrated scenario file, resolve its registered
    /// context factory and create an operation context.</para>
    /// <para>The selected connection must target that file in ReadWrite mode with pooling disabled, foreign keys
    /// enabled and default timeout 30 seconds. Live PRAGMA reads must confirm WAL and foreign-key enforcement. This
    /// checks production registration, not a separately hand-configured context.</para>
    /// </remarks>
    [Fact]
    [EpicRequirement("reviews-composition-boundary")]
    [EpicRequirement("test-platform-migration")]
    public async Task ContextFactory_ProductionComposition_UsesMigratedSqlitePolicy()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();

        await using ReviewsDbContext context = await scenario.ExecuteAsync<IDbContextFactory<ReviewsDbContext>, ReviewsDbContext>(
            (factory, token) => factory.CreateDbContextAsync(token));

        var policy = new SqliteConnectionStringBuilder(context.Database.GetConnectionString());
        Assert.Equal(scenario.DatabasePath, policy.DataSource);
        Assert.Equal(SqliteOpenMode.ReadWrite, policy.Mode);
        Assert.False(policy.Pooling);
        Assert.True(policy.ForeignKeys);
        Assert.Equal(30, policy.DefaultTimeout);
        await context.Database.OpenConnectionAsync(scenario.Token);
        await using DbCommand command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        Assert.Equal("wal", await command.ExecuteScalarAsync(scenario.Token));
        command.CommandText = "PRAGMA foreign_keys";
        Assert.Equal(1L, await command.ExecuteScalarAsync(scenario.Token));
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
    [Fact]
    [EpicRequirement("reviews-composition-boundary")]
    public async Task ReadAsync_AnotherScenarioHasCommittedFlag_ReturnsEmptyInventory()
    {
        await using ReviewsScenario first = await ReviewsScenario.CreateAsync();
        await using ReviewsScenario second = await ReviewsScenario.CreateAsync();
        await first.RaiseAsync("isolated");
        Assert.NotNull(await first.FlagAsync("isolated"));

        ReviewSnapshot empty = await second.SnapshotAsync();

        Assert.NotEqual(first.DatabasePath, second.DatabasePath);
        Assert.Empty(empty.Flags.Items);
        Assert.Empty(empty.Findings.Items);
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
    [Fact]
    [EpicRequirement("reviews-composition-boundary")]
    public async Task ContextFactory_SecondOperation_CreatesIndependentConnection()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await using ReviewsDbContext first = await scenario.ExecuteAsync<IDbContextFactory<ReviewsDbContext>, ReviewsDbContext>(
            (factory, token) => factory.CreateDbContextAsync(token));

        await using ReviewsDbContext second = await scenario.ExecuteAsync<IDbContextFactory<ReviewsDbContext>, ReviewsDbContext>(
            (factory, token) => factory.CreateDbContextAsync(token));

        Assert.NotSame(first, second);
        Assert.NotSame(first.Database.GetDbConnection(), second.Database.GetDbConnection());
        Assert.Equal(first.Database.GetConnectionString(), second.Database.GetConnectionString());
    }
}
