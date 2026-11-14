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
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync($"INSERT INTO ConfigurationSpecs (OwnerId, Json) VALUES ({"invalid"}, {"not-json"})"));
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync($"INSERT INTO ConfigurationSpecs (OwnerId, Json) VALUES ({"owner.one"}, {"{\"id\":\"owner.two\"}"})"));
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM ConfigurationSpecs").SingleAsync());
    }
    [Fact]
    public async Task Settings_PersistOrganizationAndMaximumWritingStyleAcrossServices()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var service = new AdoSettingsService(new SqliteSettingsStorageService(path));
        AdoSettings initial = await service.GetSettingsAsync(CancellationToken.None);
        Assert.Null(initial.AzureDevOpsOrganizationUrl);
        Assert.Equal("", initial.AzureDevOpsCommentWritingStyle);
        var organization = new Uri("https://dev.azure.com/contoso");
        var style = "Use short sentences.\r\n".PadRight(1000, 'x');
        await service.SaveSettingsAsync(organization, style, CancellationToken.None);
        AdoSettings retained = await new AdoSettingsService(new SqliteSettingsStorageService(path)).GetSettingsAsync(CancellationToken.None);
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
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync($"INSERT INTO SettingsDocuments (OwnerId, Json) VALUES ({"invalid"}, {"not-json"})"));
    }

    [Fact]
    public async Task GetSettingsAsync_StoredUntrustedOrganizationUrl_ReturnsUnconfiguredOrganization()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var storage = new SqliteSettingsStorageService(path);
        JsonElement stored = JsonSerializer.SerializeToElement(new
        {
            azureDevOpsOrganizationUrl = "https://untrusted.example/contoso",
            azureDevOpsCommentWritingStyle = "Original style"
        });
        await storage.SaveValuesAsync(AdoSettingsService.OwnerId, stored, CancellationToken.None);

        AdoSettings settings = await new AdoSettingsService(storage).GetSettingsAsync(CancellationToken.None);

        Assert.Null(settings.AzureDevOpsOrganizationUrl);
        Assert.Equal("Original style", settings.AzureDevOpsCommentWritingStyle);
    }

    [Fact]
    public async Task Settings_IsolateOwnerDocumentsAndReplaceOneOwnerAtomically()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] existingOwners = await db.Database.SqlQueryRaw<string>("SELECT OwnerId AS Value FROM SettingsDocuments").ToArrayAsync();
        var storage = new SqliteSettingsStorageService(path);
        JsonElement first = JsonSerializer.SerializeToElement(new { value = "First" });
        JsonElement second = JsonSerializer.SerializeToElement(new { value = "Second" });
        await storage.SaveValuesAsync("module.one", first, CancellationToken.None);
        await storage.SaveValuesAsync("module.two", second, CancellationToken.None);
        await storage.SaveValuesAsync("module.one", second, CancellationToken.None);
        Assert.Equal("Second", (await storage.GetValuesAsync("module.one", CancellationToken.None))!.Value.GetProperty("value").GetString());
        Assert.Equal("Second", (await storage.GetValuesAsync("module.two", CancellationToken.None))!.Value.GetProperty("value").GetString());
        Assert.Null(await storage.GetValuesAsync("module.unknown", CancellationToken.None));
        Assert.Equal(existingOwners.Concat(["module.one", "module.two"]).Order(StringComparer.Ordinal),
            (await db.Database.SqlQueryRaw<string>("SELECT OwnerId AS Value FROM SettingsDocuments").ToArrayAsync()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Upgrade_PreservesExistingAdoPreferencesInTheOwnerDocument()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            var oldMigration = previous.Database.GetMigrations().TakeWhile(id => !id.EndsWith("_AddSettingsDocuments", StringComparison.Ordinal)).Last();
            await previous.GetService<IMigrator>().MigrateAsync(oldMigration);
            await previous.Database.ExecuteSqlAsync($"UPDATE Settings SET AzureDevOpsOrganizationUrl = {"https://dev.azure.com/retained"}, AzureDevOpsCommentWritingStyle = {"Keep this wording.\r\nAnd this line."} WHERE Id = 1");
        }
        await EpicDatabaseMigrator.ApplyAsync(path);
        await EpicDatabaseMigrator.ApplyAsync(path);
        AdoSettings settings = await new AdoSettingsService(new SqliteSettingsStorageService(path)).GetSettingsAsync(CancellationToken.None);
        Assert.Equal(new Uri("https://dev.azure.com/retained"), settings.AzureDevOpsOrganizationUrl);
        Assert.Equal("Keep this wording.\r\nAnd this line.", settings.AzureDevOpsCommentWritingStyle);
    }
}
