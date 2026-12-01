using Epic.Database.Migrations;
using Epic.Database.Migrations.Migrations;
using Epic.Designer.Data.Sql;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the Designer application and deployment schema through their public ports.
/// </summary>
public sealed class DesignerTests
{
    /// <summary>
    /// Proves key composition survives a Workspace table rename without exposing either module's rows.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-typed-deployment")]
    public void DeploymentOwnership_SurvivesAWorkspaceTableRename()
    {
        var model = new ModelBuilder();
        WorkspaceDataModel.Configure(model);
        DesignerDataModel.Configure(model);
        IMutableEntityType workspace = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == "Workspaces");
        workspace.SetTableName("InstallationWorkspaces");

        DesignerDataModel.ConfigureOwnership(model, WorkspaceDataModel.WorkspaceKey, WorkspaceDataModel.ProviderConnectionKey);

        IMutableEntityType domain = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == "DesignerDomains");
        Assert.Contains(domain.GetForeignKeys(), key => key.PrincipalEntityType == workspace
            && key.Properties.Single().Name == "WorkspaceId" && key.DeleteBehavior == DeleteBehavior.Restrict);
        foreach (string table in new[] { "DesignerProcessFlows", "DesignerScenarios" })
        {
            IMutableEntityType workflow = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == table);
            Assert.Contains(workflow.GetForeignKeys(), key => key.PrincipalEntityType == domain
                && key.Properties.Select(property => property.Name).SequenceEqual(["WorkspaceId", "DomainId"]));
        }
    }

    /// <summary>
    /// Verifies the placement upgrade preserves existing scenario rows and gives unnamed sections the order used by authoring.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-placement-upgrade")]
    public async Task PlacementUpgrade_PreservesExistingColumnsAndUsesAuthoringOrder()
    {
        const string previousMigration = "20261129120347_CreateDesignerSchema";
        const string named = """{"Placement":{"Section":"Orders","SectionOrder":1,"Position":2}}""";
        const string unnamed = """{"Placement":{"Position":5}}""";
        const string empty = """{"Placement":{"Section":"","SectionOrder":2,"Position":6}}""";
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "designer-upgrade.db");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string workspace = Guid.NewGuid().ToString("D");

        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            string[] migrations = [.. previous.Database.GetMigrations()];
            IMigrator migrator = previous.GetService<IMigrator>();
            await migrator.MigrateAsync(migrations[0], cancellationToken);
            await previous.Database.OpenConnectionAsync(cancellationToken);
            await EpicDatabaseMigrator.ApplyReviewsUtcUpgradeAsync(
                previous, migrations, Array.IndexOf(migrations, _20261119120319_StoreReviewTimesInUtc.Id), cancellationToken);
            await migrator.MigrateAsync(previousMigration, cancellationToken);

            previous.InsertWorkspace(workspace, WorkspaceCatalogScope.OrganizationId.ToString("D"), "designer", "Designer");
            await previous.Database.ExecuteSqlAsync($"""
                INSERT INTO DesignerDomains (Id, WorkspaceId, Name, Purpose, Scope, Exclusions, Notes, ReviewStatus, Version)
                VALUES ('orders', {workspace}, 'Orders', '', '', '', '', 'Draft', 0);
                ALTER TABLE DesignerScenarios ADD COLUMN ExtraValue TEXT;
                INSERT INTO DesignerScenarios (WorkspaceId, DomainId, Id, Title, Narrative, Version, ExtraValue) VALUES
                    ({workspace}, 'orders', 'named', 'Named', {named}, 0, 'keep named'),
                    ({workspace}, 'orders', 'unnamed', 'Unnamed', {unnamed}, 0, 'keep unnamed'),
                    ({workspace}, 'orders', 'empty', 'Empty', {empty}, 0, 'keep empty'),
                    ({workspace}, 'orders', 'unfiled', 'Unfiled', {"{}"}, 0, 'keep unfiled');
                """, cancellationToken);
        }

        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);

        await using EpicDbContext current = EpicDbContextFactory.Create(path);
        Assert.Equal(current.Database.GetMigrations(), await current.Database.GetAppliedMigrationsAsync(cancellationToken));
        string[] retained = [.. await current.Database.SqlQueryRaw<string>("""
            SELECT json_array(Id, Section, SectionOrder, Position, ExtraValue, json_type(Narrative, '$.Placement')) AS Value
            FROM DesignerScenarios
            ORDER BY COALESCE(SectionOrder, 2147483647), COALESCE(Position, 2147483647)
            """).ToListAsync(cancellationToken)];
        Assert.Equal(
            [
                """["named","Orders",1,2,"keep named",null]""",
                """["unnamed","",2147483647,5,"keep unnamed",null]""",
                """["empty","",2147483647,6,"keep empty",null]""",
                """["unfiled",null,null,null,"keep unfiled",null]""",
            ],
            retained);

        SqliteException error = await Assert.ThrowsAsync<SqliteException>(() => current.Database.ExecuteSqlRawAsync(
            "UPDATE DesignerScenarios SET SectionOrder = NULL WHERE Id = 'named';", cancellationToken));
        Assert.Contains("CK_DesignerScenarios_Placement", error.Message, StringComparison.Ordinal);
    }
}
