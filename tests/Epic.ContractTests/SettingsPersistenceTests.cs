using System.Text.Json;
using Epic.Connectors.Ado.Settings;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "owner-settings-storage")]
public sealed class SettingsPersistenceTests
{
    [Fact]
    public async Task Specifications_RejectInvalidJsonAndMismatchedOwnerIdentity()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using var db = EpicDbContextFactory.Create(path);
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync($"INSERT INTO ConfigurationSpecs (OwnerId, Json) VALUES ({"invalid"}, {"not-json"})"));
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync($"INSERT INTO ConfigurationSpecs (OwnerId, Json) VALUES ({"owner.one"}, {"{\"id\":\"owner.two\"}"})"));
        Assert.Empty(await db.Set<ConfigurationSpecRow>().ToArrayAsync());
    }
    [Fact]
    public async Task Migration_StaysTransactionalAndRoundTripsPreferencesWithoutRebuildingPullRequests()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var service = new AdoSettingsService(new SqliteSettingsStorageService(path));
        await service.SaveSettingsAsync(new Uri("https://dev.azure.com/retained"), "Retained wording", CancellationToken.None);
        await using (var db = EpicDbContextFactory.Create(path))
        {
            var migrations = db.Database.GetMigrations().ToArray();
            var settingsIndex = Array.FindIndex(migrations, migration => migration.EndsWith("_AddSettingsDocuments", StringComparison.Ordinal));
            Assert.True(settingsIndex > 0);
            var beforeSettings = migrations[settingsIndex - 1];
            var settingsMigration = migrations[settingsIndex];
            var migrator = db.GetService<IMigrator>();
            foreach (var sql in new[] { migrator.GenerateScript(beforeSettings, settingsMigration), migrator.GenerateScript(settingsMigration, beforeSettings) })
            {
                Assert.DoesNotContain("PRAGMA foreign_keys", sql, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("ef_temp_PullRequests", sql, StringComparison.OrdinalIgnoreCase);
            }
            await migrator.MigrateAsync(beforeSettings);
        }
        await EpicDatabaseMigrator.ApplyAsync(path);
        var retained = await service.GetSettingsAsync(CancellationToken.None);
        Assert.Equal(new Uri("https://dev.azure.com/retained"), retained.AzureDevOpsOrganizationUrl);
        Assert.Equal("Retained wording", retained.AzureDevOpsCommentWritingStyle);
    }

    [Fact]
    public async Task Settings_PersistOrganizationAndMaximumWritingStyleAcrossServices()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var service = new AdoSettingsService(new SqliteSettingsStorageService(path));
        var initial = await service.GetSettingsAsync(CancellationToken.None);
        Assert.Null(initial.AzureDevOpsOrganizationUrl);
        Assert.Equal("", initial.AzureDevOpsCommentWritingStyle);
        var organization = new Uri("https://dev.azure.com/contoso");
        var style = "Use short sentences.\r\n".PadRight(1000, 'x');
        await service.SaveSettingsAsync(organization, style, CancellationToken.None);
        var retained = await new AdoSettingsService(new SqliteSettingsStorageService(path)).GetSettingsAsync(CancellationToken.None);
        Assert.Equal(organization, retained.AzureDevOpsOrganizationUrl);
        Assert.Equal(style, retained.AzureDevOpsCommentWritingStyle);
    }

    [Fact]
    public async Task Settings_RejectInvalidEditsBeforeReplacingSavedValues()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var service = new AdoSettingsService(new SqliteSettingsStorageService(path));
        await service.SaveSettingsAsync(null, "Original style", CancellationToken.None);
        await Assert.ThrowsAsync<ArgumentException>(async () => await service.SaveSettingsAsync(null, new string('x', 1001), CancellationToken.None));
        Assert.Equal("Original style", (await service.GetSettingsAsync(CancellationToken.None)).AzureDevOpsCommentWritingStyle);
        await using var db = EpicDbContextFactory.Create(path);
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync($"INSERT INTO SettingsDocuments (OwnerId, Json) VALUES ({"invalid"}, {"not-json"})"));
    }

    [Fact]
    public async Task Settings_IsolateOwnerDocumentsAndReplaceOneOwnerAtomically()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var storage = new SqliteSettingsStorageService(path);
        var first = JsonSerializer.SerializeToElement(new { value = "First" });
        var second = JsonSerializer.SerializeToElement(new { value = "Second" });
        await storage.SaveValuesAsync("module.one", first, CancellationToken.None);
        await storage.SaveValuesAsync("module.two", second, CancellationToken.None);
        await storage.SaveValuesAsync("module.one", second, CancellationToken.None);
        Assert.Equal("Second", (await storage.GetValuesAsync("module.one", CancellationToken.None))!.Value.GetProperty("value").GetString());
        Assert.Equal("Second", (await storage.GetValuesAsync("module.two", CancellationToken.None))!.Value.GetProperty("value").GetString());
        Assert.Null(await storage.GetValuesAsync("module.unknown", CancellationToken.None));
        await using var db = EpicDbContextFactory.Create(path);
        Assert.Equal(3, await db.Set<SettingsDocumentRow>().CountAsync());
    }

    [Fact]
    public async Task Upgrade_PreservesExistingAdoPreferencesInTheOwnerDocument()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await using (var previous = EpicDbContextFactory.Create(path))
        {
            var oldMigration = previous.Database.GetMigrations().TakeWhile(id => !id.EndsWith("_AddSettingsDocuments", StringComparison.Ordinal)).Last();
            await previous.GetService<IMigrator>().MigrateAsync(oldMigration);
            await previous.Database.ExecuteSqlAsync($"UPDATE Settings SET AzureDevOpsOrganizationUrl = {"https://dev.azure.com/retained"}, AzureDevOpsCommentWritingStyle = {"Keep this wording.\r\nAnd this line."} WHERE Id = 1");
        }
        await EpicDatabaseMigrator.ApplyAsync(path);
        await EpicDatabaseMigrator.ApplyAsync(path);
        var settings = await new AdoSettingsService(new SqliteSettingsStorageService(path)).GetSettingsAsync(CancellationToken.None);
        Assert.Equal(new Uri("https://dev.azure.com/retained"), settings.AzureDevOpsOrganizationUrl);
        Assert.Equal("Keep this wording.\r\nAnd this line.", settings.AzureDevOpsCommentWritingStyle);
    }
}
