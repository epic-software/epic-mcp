using Epic.Database.Migrations;
using Epic.Database.Migrations.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.ContractTests;

/// <summary>
/// Prepares a real historical schema without bypassing the special Reviews UTC upgrade.
/// </summary>
internal static class SchemaUpgradeFixture
{
    /// <summary>
    /// Identifies the last schema that stored public operation IDs as physical keys.
    /// </summary>
    internal const string BeforeWorkspaceIdentities = "20261203052522_AddFlagHostedSource";

    /// <summary>
    /// Identifies the last schema that stored Index revision times as text.
    /// </summary>
    internal const string BeforeIndexTimestamps = "20261203152341_ScopeCallerIdentitiesToWorkspaces";

    /// <summary>
    /// Identifies the last schema whose provider endpoints were shared across an organization.
    /// </summary>
    internal const string BeforeWorkspaceProviderConnections = _20261207024823_StoreIndexTimesInUtc.Id;

    /// <summary>
    /// Identifies the last schema before workspace folders and persisted checkout operations.
    /// </summary>
    internal const string BeforeWorkspaceCheckoutStorage = "20261208113703_AddWorkspaceRecentSelections";

    /// <summary>
    /// Identifies the last schema whose Designer names used SQLite's ASCII collation.
    /// </summary>
    internal const string BeforeDesignerNames = "20261207230241_RecordScenarioCreations";

    /// <summary>
    /// Identifies the original workspace deletion schema.
    /// </summary>
    internal const string BeforeDeletionHardening = "20261210160000_DeleteWorkspaces";

    /// <summary>
    /// Prepares the recorded legacy schema for an upgrade through the production path.
    /// </summary>
    internal static async Task PrepareAsync(string path, string target, CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] migrations = [.. db.Database.GetMigrations()];
        IMigrator migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(migrations[0], cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        await EpicDatabaseMigrator.ApplyReviewsUtcUpgradeAsync(
            db, migrations, Array.IndexOf(migrations, _20261119120319_StoreReviewTimesInUtc.Id), cancellationToken);
        if (target is BeforeIndexTimestamps or BeforeWorkspaceProviderConnections or BeforeDesignerNames or BeforeWorkspaceCheckoutStorage or BeforeDeletionHardening)
        {
            await EpicDatabaseMigrator.ApplyWorkspaceIdentityUpgradeAsync(
                db, migrations, Array.IndexOf(migrations, BeforeIndexTimestamps), cancellationToken);
            if (target != BeforeIndexTimestamps)
            {
                await EpicDatabaseMigrator.ApplyIndexUtcUpgradeAsync(
                    db, migrations, Array.IndexOf(migrations, BeforeWorkspaceProviderConnections), cancellationToken, cancellationToken);
            }

            if (target == BeforeDesignerNames)
            {
                await migrator.MigrateAsync(target, cancellationToken);
            }
            else if (target is BeforeWorkspaceCheckoutStorage or BeforeDeletionHardening)
            {
                var connection = (SqliteConnection)db.Database.GetDbConnection();
                DesignerNameKeyUpgrade.Register(connection);
                try
                {
                    await migrator.MigrateAsync(target, cancellationToken);
                }
                finally
                {
                    DesignerNameKeyUpgrade.Remove(connection);
                }
            }
        }
        else
        {
            await migrator.MigrateAsync(target, cancellationToken);
        }
    }
}
