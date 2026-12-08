using Epic.Database.Migrations;
using Epic.Database.Migrations.Migrations;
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
    /// Identifies the last schema whose workspaces had no folder.
    /// </summary>
    internal const string BeforeWorkspaceFolders = "20261207073539_ScopeProviderConnectionsToWorkspaces";

    /// <summary>
    /// Identifies the last schema whose checkout operations lived only in the memory of each host.
    /// </summary>
    internal const string BeforeWorkspaceCheckoutOperations = "20261207215159_AddWorkspaceFolder";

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
        if (target is BeforeIndexTimestamps or BeforeWorkspaceProviderConnections or BeforeWorkspaceFolders or BeforeWorkspaceCheckoutOperations)
        {
            await EpicDatabaseMigrator.ApplyWorkspaceIdentityUpgradeAsync(
                db, migrations, Array.IndexOf(migrations, BeforeIndexTimestamps), cancellationToken);
            if (target is BeforeWorkspaceProviderConnections or BeforeWorkspaceFolders or BeforeWorkspaceCheckoutOperations)
            {
                await EpicDatabaseMigrator.ApplyIndexUtcUpgradeAsync(
                    db, migrations, Array.IndexOf(migrations, BeforeWorkspaceProviderConnections), cancellationToken, cancellationToken);
            }

            if (target is BeforeWorkspaceFolders or BeforeWorkspaceCheckoutOperations)
            {
                // No migration between the Index time upgrade and these schemas needs a path of its own.
                await migrator.MigrateAsync(target, cancellationToken);
            }
        }
        else
        {
            await migrator.MigrateAsync(target, cancellationToken);
        }
    }
}
