using System.Text.Json;
using Epic.Configuration;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Settings;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Mcp.Host;
using Epic.Modules.Reviews;
using Epic.Modules.Workspace;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "owner-settings-storage")]
public sealed class SettingsPageTests
{
    [Fact]
    public async Task Discovery_PublishesSelectedOwnersAndExcludesStoredUnselectedOwners()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var storage = new SqliteSettingsStorageService(path);
        await new ConfigurationCatalog([new Page("unselected")], storage).InitializeAsync(CancellationToken.None);
        var first = new Page("shared");
        var catalog = new ConfigurationCatalog([first], storage);
        await catalog.InitializeAsync(CancellationToken.None);

        Assert.Equal("shared", Assert.Single(await catalog.ListPagesAsync(CancellationToken.None)).Id);
        Assert.Equal(2, (await storage.ListSpecificationsAsync(["shared", "unselected"], CancellationToken.None)).Count);
        Assert.Empty(await new ConfigurationCatalog([], storage).ListPagesAsync(CancellationToken.None));
        Assert.Throws<ArgumentException>(() => catalog.GetService("unselected"));
        await Assert.ThrowsAsync<ArgumentException>(async () => await catalog.GetSpecificationAsync("unselected", CancellationToken.None));
        Assert.Equal(0, first.Reads);
        Assert.Equal(0, first.Writes);
    }

    /// <summary>
    /// Equal page definitions cannot establish equal handler behavior.
    /// </summary>
    /// <param name="duplicate">The repeated registration, equal definition or conflicting definition to reject.</param>
    [Theory]
    [InlineData("same-instance")]
    [InlineData("same-definition")]
    [InlineData("different-definition")]
    public void Discovery_RejectsDuplicatePageIdsBeforeStorageAccess(string duplicate)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "unused.db");
        var first = new Page("duplicate");
        Page second = duplicate switch
        {
            "same-instance" => first,
            "same-definition" => new Page("duplicate", value: "different handler"),
            _ => new Page("duplicate", "Other title")
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            new ConfigurationCatalog([first, second], new SqliteSettingsStorageService(path)));

        Assert.Equal("Duplicate settings page: duplicate", error.Message);
        Assert.False(File.Exists(path));
        Assert.Equal(0, first.Reads + first.Writes + second.Reads + second.Writes);
    }

    /// <summary>
    /// Optional Reviews services share the connector without contributing another settings page.
    /// </summary>
    /// <param name="includeReviews">Whether the optional Reviews adapter is registered.</param>
    /// <param name="reviewsFirst">Whether Reviews precedes Workspace in this registration-order regression.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Composition_WorkspaceOwnsOneAdoPageWithOrWithoutReviews(bool includeReviews, bool reviewsFirst)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var registrations = new ServiceCollection();
        registrations.AddSingleton<IConfigurationStorage>(new SqliteSettingsStorageService(path));
        if (includeReviews && reviewsFirst)
        {
            new ReviewsModule().ConfigureServices(registrations);
        }
        new WorkspaceModule().ConfigureServices(registrations);
        if (includeReviews && !reviewsFirst)
        {
            new ReviewsModule().ConfigureServices(registrations);
        }
        using ServiceProvider services = registrations.BuildServiceProvider();
        IConfigurationOwner[] owners = services.GetServices<IConfigurationOwner>().ToArray();
        IConfigurationOwner owner = Assert.Single(owners, page => page.DescribePage().Id == "connector.ado");
        Assert.IsType<AdoSettingsPageService>(owner);
        Assert.Equal(new[] { "connector.ado", "workspace.context" },
            owners.Select(page => page.DescribePage().Id).Order(StringComparer.Ordinal));
        ConfigurationCatalog catalog = services.GetRequiredService<ConfigurationCatalog>();
        Assert.Same(owner, catalog.GetService("connector.ado"));
        await catalog.InitializeAsync(CancellationToken.None);
        await owner.SaveValuesAsync(JsonSerializer.SerializeToElement(new
        {
            azureDevOpsOrganizationUrl = "https://dev.azure.com/contoso",
            azureDevOpsCommentWritingStyle = "Short sentences."
        }), CancellationToken.None);

        AdoSettings saved = await services.GetRequiredService<IAdoSettingsService>().GetSettingsAsync(CancellationToken.None);
        Assert.Equal(new Uri("https://dev.azure.com/contoso"), saved.OrganizationUrl);
        Assert.Equal("Short sentences.", saved.CommentWritingStyle);
        Assert.Same(services.GetRequiredService<AdoConnector>().WorkItems,
            services.GetRequiredService<IWorkItemReportService>());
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

    private sealed class Page(string id, string title = "Title", ConfigurationField? field = null, string value = "saved") : IConfigurationOwner
    {
        internal int Reads { get; private set; }
        internal int Writes { get; private set; }
        public ConfigurationSpec DescribePage() => new(id, title, id + ".read", id + ".write", [field ?? new("value", "Value", "multiline")]);
        public ValueTask<JsonElement> GetValuesAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return ValueTask.FromResult(JsonSerializer.SerializeToElement(new { value }));
        }
        public ValueTask<JsonElement> SaveValuesAsync(JsonElement values, CancellationToken cancellationToken)
        {
            Writes++;
            return ValueTask.FromResult(values.Clone());
        }
    }
}
