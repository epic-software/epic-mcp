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
        const string named = """{"Placement":{"Section":"Orders","Group":" Intake ","SectionOrder":1,"Position":2,"IsGroupOverview":true}}""";
        const string unnamed = """{"Placement":{"Group":"Intake","Position":5,"IsGroupOverview":true}}""";
        const string empty = """{"Placement":{"Section":"","SectionOrder":2,"Position":6}}""";
        const string duplicate = """{"Placement":{"Section":" Orders ","Group":"Intake","SectionOrder":1,"Position":7,"IsGroupOverview":true}}""";
        const string blankGroup = """{"Placement":{"Section":"Orders","Group":" \t\u00a0","SectionOrder":1,"Position":8,"IsGroupOverview":true}}""";
        const string nonBoolean = """{"Placement":{"Section":"Orders","Group":"New","SectionOrder":1,"Position":9,"IsGroupOverview":2}}""";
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
                    ({workspace}, 'orders', 'z-duplicate', 'Duplicate', {duplicate}, 0, 'keep duplicate'),
                    ({workspace}, 'orders', 'blank', 'Blank group', {blankGroup}, 0, 'keep blank'),
                    ({workspace}, 'orders', 'numeric', 'Numeric flag', {nonBoolean}, 0, 'keep numeric'),
                    ({workspace}, 'orders', 'unfiled', 'Unfiled', {"{}"}, 0, 'keep unfiled');
                """, cancellationToken);
        }

        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);

        await using EpicDbContext current = EpicDbContextFactory.Create(path);
        Assert.Equal(current.Database.GetMigrations(), await current.Database.GetAppliedMigrationsAsync(cancellationToken));
        string[] retained = [.. await current.Database.SqlQueryRaw<string>("""
            SELECT json_array(Id, Section, SectionGroup, SectionOrder, Position, IsGroupOverview, ExtraValue, json_type(Narrative, '$.Placement')) AS Value
            FROM DesignerScenarios
            ORDER BY COALESCE(SectionOrder, 2147483647), COALESCE(Position, 2147483647)
            """).ToListAsync(cancellationToken)];
        Assert.Equal(
            [
                """["named","Orders","Intake",1,2,1,"keep named",null]""",
                """["z-duplicate","Orders","Intake",1,7,0,"keep duplicate",null]""",
                """["blank","Orders",null,1,8,0,"keep blank",null]""",
                """["numeric","Orders","New",1,9,0,"keep numeric",null]""",
                """["unnamed","",null,2147483647,5,0,"keep unnamed",null]""",
                """["empty","",null,2147483647,6,0,"keep empty",null]""",
                """["unfiled",null,null,null,null,0,"keep unfiled",null]""",
            ],
            retained);

        foreach (string invalid in new[]
        {
            "UPDATE DesignerScenarios SET SectionOrder = NULL WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET IsGroupOverview = 2 WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET SectionGroup = NULL WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET SectionGroup = char(9, 160) WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET IsGroupOverview = 1, SectionGroup = 'Intake' WHERE Id = 'unnamed';",
            "UPDATE DesignerScenarios SET Section = char(9, 160) WHERE Id = 'named';"
        })
        {
            SqliteException error = await Assert.ThrowsAsync<SqliteException>(() =>
                current.Database.ExecuteSqlRawAsync(invalid, cancellationToken));
            Assert.Contains("CK_DesignerScenarios_Placement", error.Message, StringComparison.Ordinal);
        }

        SqliteException duplicateError = await Assert.ThrowsAsync<SqliteException>(() => current.Database.ExecuteSqlRawAsync(
            "UPDATE DesignerScenarios SET IsGroupOverview = 1 WHERE Id = 'z-duplicate';", cancellationToken));
        Assert.Contains("UNIQUE constraint failed", duplicateError.Message, StringComparison.Ordinal);
    }
}
