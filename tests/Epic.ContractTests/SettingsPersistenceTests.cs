using System.Text.Json;
using Epic.Configuration;
using Epic.Connectors.Ado.Settings;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.ContractTests;

/// <summary>
/// Checks connector preference admission and retained values against a temporary SQLite database.
/// </summary>
[Property("Requirement", "owner-settings-storage")]
public sealed class SettingsPersistenceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private SqliteSettingsStorageService Sut => new SqliteSettingsStorageService(Path.Combine(_directory.Path, "epic.db"));

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task Specifications_RejectInvalidJsonAndMismatchedOwnerIdentity()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);

        // Act
        Func<Task<int>> act = () => db.Database.ExecuteSqlAsync($"INSERT INTO ConfigurationSpecs (OwnerId, Json) VALUES ({"invalid"}, {"not-json"})");

        // Assert
        await Assert.That(act).ThrowsExactly<SqliteException>();
        await Assert.That(() => db.Database.ExecuteSqlAsync($"INSERT INTO ConfigurationSpecs (OwnerId, Json) VALUES ({"owner.one"}, {"{\"id\":\"owner.two\"}"})")).ThrowsExactly<SqliteException>();
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM ConfigurationSpecs").SingleAsync()).IsEqualTo(0);
    }
    [Test]
    public async Task Settings_PersistOrganizationAndMaximumWritingStyleAcrossServices()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var service = new AdoSettingsService(Sut);

        // Act
        AdoSettings initial = await service.GetSettingsAsync(CancellationToken.None);

        // Assert
        await Assert.That(initial.OrganizationUrl).IsNull();
        await Assert.That(initial.CommentWritingStyle).IsEqualTo("");
        var organization = new Uri("https://dev.azure.com/contoso");
        var style = "Use short sentences.\r\n".PadRight(1000, 'x');
        await service.SaveSettingsAsync(organization, style, CancellationToken.None);
        AdoSettings retained = await new AdoSettingsService(Sut).GetSettingsAsync(CancellationToken.None);
        await Assert.That(retained.OrganizationUrl).IsEqualTo(organization);
        await Assert.That(retained.CommentWritingStyle).IsEqualTo(style);
    }

    /// <summary>
    /// Retains the saved writing style after an invalid edit.
    /// </summary>
    [Test]
    public async Task Settings_RejectInvalidEditsBeforeReplacingSavedValues()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var service = new AdoSettingsService(Sut);
        await service.SaveSettingsAsync(null, "Original style", CancellationToken.None);

        // Act
        Func<Task> act = () => service.SaveSettingsAsync(null, new string('x', 1001), CancellationToken.None).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<ConfigurationRequestException>();
        await Assert.That((await service.GetSettingsAsync(CancellationToken.None)).CommentWritingStyle).IsEqualTo("Original style");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.That(() => db.Database.ExecuteSqlAsync($"INSERT INTO SettingsDocuments (OwnerId, Json) VALUES ({"invalid"}, {"not-json"})")).ThrowsExactly<SqliteException>();
    }

    [Test]
    public async Task GetSettingsAsync_StoredUntrustedOrganizationUrl_ReturnsUnconfiguredOrganization()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        SqliteSettingsStorageService storage = Sut;
        JsonElement stored = JsonSerializer.SerializeToElement(new
        {
            azureDevOpsOrganizationUrl = "https://untrusted.example/contoso",
            azureDevOpsCommentWritingStyle = "Original style"
        });
        await storage.SaveValuesAsync(AdoSettingsService.OwnerId, stored, CancellationToken.None);

        // Act
        AdoSettings settings = await new AdoSettingsService(storage).GetSettingsAsync(CancellationToken.None);

        // Assert
        await Assert.That(settings.OrganizationUrl).IsNull();
        await Assert.That(settings.CommentWritingStyle).IsEqualTo("Original style");
    }

    [Test]
    public async Task Settings_IsolateOwnerDocumentsAndReplaceOneOwnerAtomically()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] existingOwners = await db.Database.SqlQueryRaw<string>("SELECT OwnerId AS Value FROM SettingsDocuments").ToArrayAsync();
        SqliteSettingsStorageService storage = Sut;
        JsonElement first = JsonSerializer.SerializeToElement(new { value = "First" });
        JsonElement second = JsonSerializer.SerializeToElement(new { value = "Second" });
        await storage.SaveValuesAsync("module.one", first, CancellationToken.None);
        await storage.SaveValuesAsync("module.two", second, CancellationToken.None);
        await storage.SaveValuesAsync("module.one", second, CancellationToken.None);

        // Act
        var actual = (await storage.GetValuesAsync("module.one", CancellationToken.None))!.Value.GetProperty("value").GetString();

        // Assert
        await Assert.That(actual).IsEqualTo("Second");
        await Assert.That((await storage.GetValuesAsync("module.two", CancellationToken.None))!.Value.GetProperty("value").GetString()).IsEqualTo("Second");
        await Assert.That(await storage.GetValuesAsync("module.unknown", CancellationToken.None)).IsNull();
        await Assert.That((await db.Database.SqlQueryRaw<string>("SELECT OwnerId AS Value FROM SettingsDocuments").ToArrayAsync()).Order(StringComparer.Ordinal)).IsEquivalentTo(existingOwners.Concat(["module.one", "module.two"]).Order(StringComparer.Ordinal), CollectionOrdering.Matching);
    }

    [Test]
    public async Task Settings_ConcurrentFirstSavesForOneOwner_AllSucceedAndRetainOneDocument()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var specification = new ConfigurationSpec("module.raced", "Raced", "module.read", "module.write", []);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(number => Task.Run(async () =>
        {
            SqliteSettingsStorageService storage = Sut;
            await storage.SaveSpecificationsAsync([specification], CancellationToken.None);
            await storage.SaveValuesAsync("module.raced", JsonSerializer.SerializeToElement(new { value = number }), CancellationToken.None);
        })));

        SqliteSettingsStorageService retained = Sut;

        // Act
        var actual = (await retained.GetValuesAsync("module.raced", CancellationToken.None))!.Value.GetProperty("value").GetInt32();

        // Assert
        await Assert.That(actual).IsBetween(0, 7);
        await Assert.That(((await retained.ListSpecificationsAsync(["module.raced"], CancellationToken.None)).Single()).Id).IsEqualTo(specification.Id);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM SettingsDocuments WHERE OwnerId = 'module.raced'").SingleAsync()).IsEqualTo(1);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM ConfigurationSpecs WHERE OwnerId = 'module.raced'").SingleAsync()).IsEqualTo(1);
    }
}
