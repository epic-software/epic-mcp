using Epic.Testing;
using Epic.Reviews.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Epic.Reviews.Tests;

public sealed class CompositionTests
{
    /// <summary>
    /// The registered production context factory must use an existing migrated file with WAL, foreign keys and the selected timeout.
    /// </summary>
    [Fact]
    [EpicRequirement("reviews-composition-boundary")]
    [EpicRequirement("test-platform-migration")]
    public async Task ContextFactory_ProductionComposition_UsesMigratedSqlitePolicy()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();

        await using ReviewsDbContext context = await scenario.ExecuteAsync<IDbContextFactory<ReviewsDbContext>, ReviewsDbContext>(
            (factory, token) => factory.CreateDbContextAsync(token));

        var policy = new SqliteConnectionStringBuilder(context.Database.GetConnectionString());
        Assert.Equal(scenario.DatabasePath, policy.DataSource);
        Assert.Equal(SqliteOpenMode.ReadWrite, policy.Mode);
        Assert.False(policy.Pooling);
        Assert.True(policy.ForeignKeys);
        Assert.Equal(30, policy.DefaultTimeout);
        await context.Database.OpenConnectionAsync(scenario.Token);
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        Assert.Equal("wal", await command.ExecuteScalarAsync(scenario.Token));
        command.CommandText = "PRAGMA foreign_keys";
        Assert.Equal(1L, await command.ExecuteScalarAsync(scenario.Token));
    }

    /// <summary>
    /// Separate scenario roots must not share files or expose each other's committed review state.
    /// </summary>
    [Fact]
    [EpicRequirement("reviews-composition-boundary")]
    public async Task ReadAsync_AnotherScenarioHasCommittedFlag_ReturnsEmptyInventory()
    {
        await using var first = await ReviewsScenario.CreateAsync();
        await using var second = await ReviewsScenario.CreateAsync();
        await first.RaiseAsync("isolated");
        Assert.NotNull(await first.FlagAsync("isolated"));

        var empty = await second.SnapshotAsync();

        Assert.NotEqual(first.DatabasePath, second.DatabasePath);
        Assert.Empty(empty.Flags.Items);
        Assert.Empty(empty.Findings.Items);
    }

    /// <summary>
    /// Separate operation-owned contexts must not share a mutable SQLite connection.
    /// </summary>
    [Fact]
    [EpicRequirement("reviews-composition-boundary")]
    public async Task ContextFactory_SecondOperation_CreatesIndependentConnection()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await using ReviewsDbContext first = await scenario.ExecuteAsync<IDbContextFactory<ReviewsDbContext>, ReviewsDbContext>(
            (factory, token) => factory.CreateDbContextAsync(token));

        await using ReviewsDbContext second = await scenario.ExecuteAsync<IDbContextFactory<ReviewsDbContext>, ReviewsDbContext>(
            (factory, token) => factory.CreateDbContextAsync(token));

        Assert.NotSame(first, second);
        Assert.NotSame(first.Database.GetDbConnection(), second.Database.GetDbConnection());
        Assert.Equal(first.Database.GetConnectionString(), second.Database.GetConnectionString());
    }
}
