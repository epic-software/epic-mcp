using System.Text.Json;
using Epic.Configuration;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Mcp.Host;
using Epic.Modules.Workspace;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "owner-settings-storage")]
public sealed class SettingsPageTests
{
    [Fact]
    public async Task Discovery_PersistsSharedOwnersOnceAndExcludesStoredUnselectedOwners()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var storage = new SqliteSettingsStorageService(path);
        await new ConfigurationCatalog([new Page("unselected")], storage).InitializeAsync(CancellationToken.None);
        var first = new Page("shared");
        var catalog = new ConfigurationCatalog([first, new Page("shared")], storage);
        await catalog.InitializeAsync(CancellationToken.None);

        Assert.Equal("shared", Assert.Single(await catalog.ListPagesAsync(CancellationToken.None)).Id);
        Assert.Equal(2, (await storage.ListSpecificationsAsync(["shared", "unselected"], CancellationToken.None)).Count);
        Assert.Throws<InvalidOperationException>(() => new ConfigurationCatalog([first, new Page("shared", "Other title")], storage));
        Assert.Empty(await new ConfigurationCatalog([], storage).ListPagesAsync(CancellationToken.None));
        Assert.Throws<ArgumentException>(() => catalog.GetService("unselected"));
        await Assert.ThrowsAsync<ArgumentException>(async () => await catalog.GetSpecificationAsync("unselected", CancellationToken.None));
        Assert.Equal(0, first.Reads);
        Assert.Equal(0, first.Writes);
    }

    [Theory]
    [InlineData("unknown", false, null)]
    [InlineData("status", false, null)]
    [InlineData("multiline", false, 0)]
    public void Discovery_RejectsControlsTheFormCannotRender(string editor, bool readOnly, int? maximumLength)
    {
        Assert.Throws<InvalidOperationException>(() => new ConfigurationCatalog([
            new Page("owner", field: new("value", "Value", editor, readOnly, maximumLength))], new SqliteSettingsStorageService("unused")));
    }

    [Fact]
    public async Task Permission_UsesTheLiveOwnerSpecAndIgnoresARewrittenStoredRow()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var storage = new SqliteSettingsStorageService(path);
        var page = new Page("selected");
        var catalog = new ConfigurationCatalog([page], storage);
        await catalog.InitializeAsync(CancellationToken.None);
        ConfigurationSpec spec = page.DescribePage() with { Title = "Stored title", ReadAction = "persisted.read", SaveAction = "persisted.write" };
        await storage.SaveSpecificationsAsync([spec], CancellationToken.None);

        // A rewritten storage row must not grant or rename anything: the live owner decides.
        var impostor = new SettingsTools(catalog, new CapabilityAuthorization("persisted.read,persisted.write"));
        Assert.Empty((await impostor.List(CancellationToken.None)).StructuredContent!.Value.GetProperty("pages").EnumerateArray());
        Assert.True((await impostor.Get("selected", CancellationToken.None)).IsError);
        Assert.True((await impostor.Save("selected", JsonSerializer.SerializeToElement(new { value = "changed" }), CancellationToken.None)).IsError);
        Assert.Equal(0, page.Reads);
        Assert.Equal(0, page.Writes);

        var readOnly = new SettingsTools(catalog, new CapabilityAuthorization("selected.read"));
        JsonElement discovered = Assert.Single((await readOnly.List(CancellationToken.None)).StructuredContent!.Value.GetProperty("pages").EnumerateArray());
        Assert.Equal("Title", discovered.GetProperty("title").GetString());
        Assert.Equal("selected.read", (await catalog.GetSpecificationAsync("selected", CancellationToken.None)).ReadAction);
        Assert.False((await readOnly.Get("selected", CancellationToken.None)).IsError == true);
        Assert.True((await readOnly.Save("selected", JsonSerializer.SerializeToElement(new { }), CancellationToken.None)).IsError);
        Assert.Equal(1, page.Reads);
        Assert.Equal(0, page.Writes);
        Assert.True((await readOnly.Get("unselected", CancellationToken.None)).IsError);

        var writer = new SettingsTools(catalog, new CapabilityAuthorization("selected.write"));
        Assert.False((await writer.Save("selected", JsonSerializer.SerializeToElement(new { value = "changed" }), CancellationToken.None)).IsError == true);
        Assert.Equal(1, page.Writes);
    }

    [Fact]
    public async Task Refresh_ReplacesTheSpecAndRetainsOwnerJsonAcrossStorageInstances()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var storage = new SqliteSettingsStorageService(path);
        var initial = new Page("module.example", "Original");
        await new ConfigurationCatalog([initial], storage).InitializeAsync(CancellationToken.None);
        Assert.Null(await storage.GetValuesAsync("module.example", CancellationToken.None));
        JsonElement values = JsonSerializer.SerializeToElement(new { retries = 3, enabled = true, nested = new { names = new[] { "first", "second" } } });
        await storage.SaveValuesAsync("module.example", values, CancellationToken.None);
        await storage.SaveValuesAsync("connector.other", JsonSerializer.SerializeToElement(new { endpoint = "other" }), CancellationToken.None);

        var reopened = new SqliteSettingsStorageService(path);
        var updated = new Page("module.example", "Updated", new("instructions", "Instructions", "multiline", MaximumLength: 200));
        var catalog = new ConfigurationCatalog([updated], reopened);
        await catalog.InitializeAsync(CancellationToken.None);
        ConfigurationSpec spec = Assert.Single(await catalog.ListPagesAsync(CancellationToken.None));
        Assert.Equal("Updated", spec.Title);
        Assert.Equal(200, Assert.Single(spec.Fields).MaximumLength);
        Assert.Equal(values.GetRawText(), (await reopened.GetValuesAsync("module.example", CancellationToken.None))!.Value.GetRawText());
        Assert.Equal("other", (await reopened.GetValuesAsync("connector.other", CancellationToken.None))!.Value.GetProperty("endpoint").GetString());
        Assert.Equal(0, updated.Reads);
        Assert.Equal(0, updated.Writes);
    }

    [Fact]
    public async Task DiscoveryAndRefresh_PropagateCancellation()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var storage = new SqliteSettingsStorageService(path);
        var catalog = new ConfigurationCatalog([new Page("cancelled")], storage);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await catalog.InitializeAsync(cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await catalog.ListPagesAsync(cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await catalog.GetSpecificationAsync("cancelled", cancelled.Token));
        // The cancelled publication wrote nothing, while the live owner still answers.
        Assert.Empty(await storage.ListSpecificationsAsync(["cancelled"], CancellationToken.None));
        Assert.Equal("cancelled", Assert.Single(await catalog.ListPagesAsync(CancellationToken.None)).Id);
    }

    [Fact]
    public async Task Discovery_PersistsBooleanControlsWithoutConvertingTheirValuesToText()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var storage = new SqliteSettingsStorageService(path);
        var catalog = new ConfigurationCatalog([new Page("toggle", field: new("enabled", "Enabled", "toggle"))], storage);
        await catalog.InitializeAsync(CancellationToken.None);
        await storage.SaveValuesAsync("toggle", JsonSerializer.SerializeToElement(new { enabled = false }), CancellationToken.None);
        Assert.Equal("toggle", Assert.Single((await catalog.GetSpecificationAsync("toggle", CancellationToken.None)).Fields).Editor);
        Assert.Equal(JsonValueKind.False, (await storage.GetValuesAsync("toggle", CancellationToken.None))!.Value.GetProperty("enabled").ValueKind);
    }

    private sealed class Page(string id, string title = "Title", ConfigurationField? field = null) : IConfigurationOwner
    {
        internal int Reads { get; private set; }
        internal int Writes { get; private set; }
        public ConfigurationSpec DescribePage() => new(id, title, id + ".read", id + ".write", [field ?? new("value", "Value", "multiline")]);
        public ValueTask<JsonElement> GetValuesAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return ValueTask.FromResult(JsonSerializer.SerializeToElement(new { value = "saved" }));
        }
        public ValueTask<JsonElement> SaveValuesAsync(JsonElement values, CancellationToken cancellationToken)
        {
            Writes++;
            return ValueTask.FromResult(values.Clone());
        }
    }
}
