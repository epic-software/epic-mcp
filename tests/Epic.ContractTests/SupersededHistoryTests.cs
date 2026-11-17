using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Epic.ContractTests;

/// <summary>
/// Verifies how a database prepared before the migrations were consolidated joins the current baseline.
/// </summary>
[Trait("Requirement", "database-schema-lineage")]
public sealed class SupersededHistoryTests
{
    // The history recorded by the last build before the consolidation, stated here independently of the migrator.
    private static readonly string[] s_superseded =
    [
        "20261105003939_EpicBaseline",
        "20261105055606_RemoveLegacyReviewMetadata",
        "20261105135755_MapReviewAggregates",
        "20261105143003_AddSettings",
        "20261107081654_AddWorkspacePullRequestReviews",
        "20261107173100_ScopePullRequestIdentity",
        "20261108034127_ResolveHostedRepositoryIdentity",
        "20261108190535_AddDossierNavigation",
        "20261108223725_AddDossierExecutiveSummary",
        "20261109000927_RecordDossierRevisionTimes",
        "20261109005400_AddIndexProjectWorkspaceAndPageHierarchy",
        "20261112022509_AddSettingsDocuments",
        "20261112042616_RemoveIndexProjectWorkspaces",
        "20261112061903_PersistConfigurationSpecs",
        "20261112170526_IsolateModulePersistence",
        "20261112190516_AddIndexUploadReceipts",
        "20261112203707_AddWorkspaceContextBindings",
        "20261114094854_AddFindingCommentPublications",
    ];

    /// <summary>
    /// Lets an up-to-date database from the earlier history continue without losing what it holds.
    /// </summary>
    [Fact]
    public async Task Prepare_DatabaseAtTheEndOfTheSupersededHistory_AdoptsTheBaselineAndKeepsData()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await MigrateToBaselineAsync(db);
        string workspace = Guid.NewGuid().ToString("D");
        db.InsertWorkspace(workspace, WorkspaceCatalogScope.OrganizationId.ToString("D"), "retained", "Retained workspace");
        await RecordAsync(db, s_superseded);
        await Assert.ThrowsAsync<SqliteSchemaException>(async () =>
            await WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None));

        await EpicDatabaseMigrator.ApplyAsync(path);
        await EpicDatabaseMigrator.ApplyAsync(path);

        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        await WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None);
        Assert.Equal("Retained workspace", await db.Database.SqlQuery<string>(
            $"SELECT Name AS Value FROM Workspaces WHERE WorkspaceId = {workspace}").SingleAsync());
    }

    /// <summary>
    /// Keeps a database that never received the later superseded migrations from being treated as current.
    /// </summary>
    [Fact]
    public async Task Prepare_DatabaseBehindTheEndOfTheSupersededHistory_FailsAndLeavesItsHistoryIntact()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await MigrateToBaselineAsync(db);
        await RecordAsync(db, s_superseded[..^1]);

        SqliteSchemaException error = await Assert.ThrowsAsync<SqliteSchemaException>(() =>
            EpicDatabaseMigrator.ApplyAsync(path).AsTask());

        Assert.Contains("Unsupported Epic database schema", error.Message);
        Assert.Equal(s_superseded[..^1], await db.Database.GetAppliedMigrationsAsync());
    }

    /// <summary>
    /// Refuses to relabel a file whose tables do not match the schema the superseded history ended at.
    /// </summary>
    [Fact]
    public async Task Prepare_SupersededHistoryWithoutItsSchema_FailsBeforeChangingTheHistory()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE __EFMigrationsHistory (MigrationId TEXT PRIMARY KEY, ProductVersion TEXT NOT NULL);");
        await RecordAsync(db, s_superseded);

        await Assert.ThrowsAsync<SqliteSchemaException>(() => EpicDatabaseMigrator.ApplyAsync(path).AsTask());

        Assert.Equal(s_superseded, await db.Database.GetAppliedMigrationsAsync());
    }

    /// <summary>
    /// Gives the file the schema the superseded history ended at: the baseline, without any later migration.
    /// </summary>
    private static Task MigrateToBaselineAsync(EpicDbContext db) =>
        db.GetService<IMigrator>().MigrateAsync(db.Database.GetMigrations().First());

    private static async Task RecordAsync(EpicDbContext db, string[] history)
    {
        await db.Database.ExecuteSqlRawAsync("DELETE FROM __EFMigrationsHistory;");
        foreach (string id in history)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ({id}, {"11.0.0"})");
        }
    }
}
