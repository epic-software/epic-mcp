using System.Text.Json;
using Epic.Configuration;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Settings;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Reviews;
using Epic.Modules.Workspace;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Checks settings discovery and access using controlled page owners and isolated persistence.
/// </summary>
[Property("Requirement", "owner-settings-storage")]
public sealed class SettingsPageTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private string Database => Path.Combine(_directory.Path, "epic.db");
    private SqliteSettingsStorageService Sut => new(Database);

    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Uses only live settings owners for discovery even when the database holds older unselected pages.
    /// </summary>
    [Test]
    public async Task Discovery_PublishesSelectedOwnersAndExcludesStoredUnselectedOwners()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        SqliteSettingsStorageService storage = Sut;
        await new ConfigurationCatalog([new Page("unselected")], storage).InitializeAsync(CancellationToken.None);
        var first = new Page("shared");
        var catalog = new ConfigurationCatalog([first], storage);
        await catalog.InitializeAsync(CancellationToken.None);

        // Act
        var actual = ((await catalog.ListPagesAsync(CancellationToken.None)).Single()).Id;

        // Assert
        await Assert.That(actual).IsEqualTo("shared");
        await Assert.That((await storage.ListSpecificationsAsync(["shared", "unselected"], CancellationToken.None)).Count).IsEqualTo(2);
        await Assert.That(await new ConfigurationCatalog([], storage).ListPagesAsync(CancellationToken.None)).IsEmpty();
        await Assert.That(() => catalog.GetService("unselected")).ThrowsExactly<ConfigurationRequestException>();
        await Assert.That(async () => await catalog.GetSpecificationAsync("unselected", CancellationToken.None)).ThrowsExactly<ConfigurationRequestException>();
        await Assert.That(first.Reads).IsEqualTo(0);
        await Assert.That(first.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// Equal page definitions cannot establish equal handler behavior.
    /// </summary>
    /// <param name="duplicate">The repeated registration, equal definition or conflicting definition to reject.</param>
    [Test]
    [Arguments("same-instance")]
    [Arguments("same-definition")]
    [Arguments("different-definition")]
    public async Task Discovery_RejectsDuplicatePageIdsBeforeStorageAccess(string duplicate)
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        var first = new Page("duplicate");
        Page second = duplicate switch
        {
            "same-instance" => first,
            "same-definition" => new Page("duplicate", value: "different handler"),
            _ => new Page("duplicate", "Other title")
        };

        // Act
        Func<ConfigurationCatalog> act = () =>
            new ConfigurationCatalog([first, second], Sut);

        // Assert
        InvalidOperationException error = (await Assert.That(act).ThrowsExactly<InvalidOperationException>())!;

        await Assert.That(error.Message).IsEqualTo("Duplicate settings page: duplicate");
        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(first.Reads + first.Writes + second.Reads + second.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// Optional Reviews services share the connector without contributing another settings page.
    /// </summary>
    /// <param name="includeReviews">Whether the optional Reviews adapter is registered.</param>
    /// <param name="reviewsFirst">Whether Reviews precedes Workspace in this registration-order regression.</param>
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task Composition_WorkspaceOwnsOneAdoPageWithOrWithoutReviews(bool includeReviews, bool reviewsFirst)
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var registrations = new ServiceCollection();
        registrations.AddSingleton<IConfigurationStorage>(Sut);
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

        // Act
        IEnumerable<IConfigurationOwner> actual = owners.Where(page => page.DescribePage().Id == "connector.ado");

        // Assert
        IConfigurationOwner owner = await Assert.That(actual).HasSingleItem();
        await Assert.That(owner).IsTypeOf<AdoSettingsPageService>();
        await Assert.That(owners.Select(page => page.DescribePage().Id).Order(StringComparer.Ordinal)).IsEquivalentTo(new[] { "connector.ado", "workspace.context" }, CollectionOrdering.Matching);
        ConfigurationCatalog catalog = services.GetRequiredService<ConfigurationCatalog>();
        await Assert.That(catalog.GetService("connector.ado")).IsSameReferenceAs(owner);
        await catalog.InitializeAsync(CancellationToken.None);
        await owner.SaveValuesAsync(JsonSerializer.SerializeToElement(new
        {
            azureDevOpsOrganizationUrl = "https://dev.azure.com/contoso",
            azureDevOpsCommentWritingStyle = "Short sentences."
        }), CancellationToken.None);

        AdoSettings saved = await services.GetRequiredService<IAdoSettingsService>().GetSettingsAsync(CancellationToken.None);
        await Assert.That(saved.OrganizationUrl).IsEqualTo(new Uri("https://dev.azure.com/contoso"));
        await Assert.That(saved.CommentWritingStyle).IsEqualTo("Short sentences.");
        await Assert.That(services.GetRequiredService<IWorkItemReportService>()).IsSameReferenceAs(services.GetRequiredService<AdoConnector>().WorkItems);
    }

    /// <summary>
    /// A registered connector replacement can use the same validation contract as the default service.
    /// </summary>
    [Test]
    public async Task Save_ReplacementAdoServiceRejectsValuesWithClassifiedOutcome()
    {
        var registrations = new ServiceCollection();
        registrations.AddSingleton<IConfigurationStorage>(Sut);
        registrations.AddSingleton<IAdoSettingsService>(new RejectingAdoSettings());
        new WorkspaceModule().ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();
        var tools = new SettingsTools(services.GetRequiredService<ConfigurationCatalog>(), new CapabilityAuthorization(null));

        CallToolResult result = await tools.Save("connector.ado", JsonSerializer.SerializeToElement(new
        {
            azureDevOpsOrganizationUrl = "https://dev.azure.com/contoso",
            azureDevOpsCommentWritingStyle = "Short sentences."
        }), CancellationToken.None);

        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.Validation);
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
    }

    [Test]
    [Arguments("unknown", false, null)]
    [Arguments("status", false, null)]
    [Arguments("multiline", false, 0)]
    public async Task Discovery_RejectsControlsTheFormCannotRender(string editor, bool readOnly, int? maximumLength)
    {
        // Arrange

        // Act
        Func<ConfigurationCatalog> act = () => new ConfigurationCatalog([
            new Page("owner", field: new("value", "Value", editor, readOnly, maximumLength))], new SqliteSettingsStorageService("unused"));

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task Permission_UsesTheLiveOwnerSpecAndIgnoresARewrittenStoredRow()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        SqliteSettingsStorageService storage = Sut;
        var page = new Page("selected");
        var catalog = new ConfigurationCatalog([page], storage);
        await catalog.InitializeAsync(CancellationToken.None);
        ConfigurationSpec spec = page.DescribePage() with { Title = "Stored title", ReadAction = "persisted.read", SaveAction = "persisted.write" };
        await storage.SaveSpecificationsAsync([spec], CancellationToken.None);

        // A rewritten storage row must not grant or rename anything: the live owner decides.
        var impostor = new SettingsTools(catalog, new CapabilityAuthorization("persisted.read,persisted.write"));

        // Act
        JsonElement.ArrayEnumerator actual = (await impostor.List(CancellationToken.None)).StructuredContent!.Value.GetProperty("pages").EnumerateArray();

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That((await impostor.Get("selected", CancellationToken.None)).IsError).IsTrue();
        await Assert.That((await impostor.Save("selected", JsonSerializer.SerializeToElement(new { value = "changed" }), CancellationToken.None)).IsError).IsTrue();
        await Assert.That(page.Reads).IsEqualTo(0);
        await Assert.That(page.Writes).IsEqualTo(0);

        var readOnly = new SettingsTools(catalog, new CapabilityAuthorization("selected.read"));
        JsonElement discovered = await Assert.That((await readOnly.List(CancellationToken.None)).StructuredContent!.Value.GetProperty("pages").EnumerateArray()).HasSingleItem();
        await Assert.That(discovered.GetProperty("title").GetString()).IsEqualTo("Title");
        await Assert.That((await catalog.GetSpecificationAsync("selected", CancellationToken.None)).ReadAction).IsEqualTo("selected.read");
        await Assert.That((await readOnly.Get("selected", CancellationToken.None)).IsError == true).IsFalse();
        await Assert.That((await readOnly.Save("selected", JsonSerializer.SerializeToElement(new { }), CancellationToken.None)).IsError).IsTrue();
        await Assert.That(page.Reads).IsEqualTo(1);
        await Assert.That(page.Writes).IsEqualTo(0);
        await Assert.That((await readOnly.Get("unselected", CancellationToken.None)).IsError).IsTrue();

        var writer = new SettingsTools(catalog, new CapabilityAuthorization("selected.write"));
        await Assert.That((await writer.Save("selected", JsonSerializer.SerializeToElement(new { value = "changed" }), CancellationToken.None)).IsError == true).IsFalse();
        await Assert.That(page.Writes).IsEqualTo(1);
    }

    [Test]
    public async Task Refresh_ReplacesTheSpecAndRetainsOwnerJsonAcrossStorageInstances()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        SqliteSettingsStorageService storage = Sut;
        var initial = new Page("module.example", "Original");
        await new ConfigurationCatalog([initial], storage).InitializeAsync(CancellationToken.None);

        // Act
        JsonElement? actual = await storage.GetValuesAsync("module.example", CancellationToken.None);

        // Assert
        await Assert.That(actual).IsNull();
        JsonElement values = JsonSerializer.SerializeToElement(new { retries = 3, enabled = true, nested = new { names = new[] { "first", "second" } } });
        await storage.SaveValuesAsync("module.example", values, CancellationToken.None);
        await storage.SaveValuesAsync("connector.other", JsonSerializer.SerializeToElement(new { endpoint = "other" }), CancellationToken.None);

        SqliteSettingsStorageService reopened = Sut;
        var updated = new Page("module.example", "Updated", new("instructions", "Instructions", "multiline", MaximumLength: 200));
        var catalog = new ConfigurationCatalog([updated], reopened);
        await catalog.InitializeAsync(CancellationToken.None);
        ConfigurationSpec spec = await Assert.That(await catalog.ListPagesAsync(CancellationToken.None)).HasSingleItem();
        await Assert.That(spec.Title).IsEqualTo("Updated");
        await Assert.That((spec.Fields.Single()).MaximumLength).IsEqualTo(200);
        await Assert.That((await reopened.GetValuesAsync("module.example", CancellationToken.None))!.Value.GetRawText()).IsEqualTo(values.GetRawText());
        await Assert.That((await reopened.GetValuesAsync("connector.other", CancellationToken.None))!.Value.GetProperty("endpoint").GetString()).IsEqualTo("other");
        await Assert.That(updated.Reads).IsEqualTo(0);
        await Assert.That(updated.Writes).IsEqualTo(0);
    }

    [Test]
    public async Task DiscoveryAndRefresh_PropagateCancellation()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        SqliteSettingsStorageService storage = Sut;
        var catalog = new ConfigurationCatalog([new Page("cancelled")], storage);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        // Act
        Func<Task> act = async () => await catalog.InitializeAsync(cancelled.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(async () => await catalog.ListPagesAsync(cancelled.Token)).Throws<OperationCanceledException>();
        await Assert.That(async () => await catalog.GetSpecificationAsync("cancelled", cancelled.Token)).Throws<OperationCanceledException>();
        // The cancelled publication wrote nothing, while the live owner still answers.
        await Assert.That(await storage.ListSpecificationsAsync(["cancelled"], CancellationToken.None)).IsEmpty();
        await Assert.That(((await catalog.ListPagesAsync(CancellationToken.None)).Single()).Id).IsEqualTo("cancelled");
    }

    [Test]
    public async Task Discovery_PersistsBooleanControlsWithoutConvertingTheirValuesToText()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        SqliteSettingsStorageService storage = Sut;
        var catalog = new ConfigurationCatalog([new Page("toggle", field: new("enabled", "Enabled", "toggle"))], storage);
        await catalog.InitializeAsync(CancellationToken.None);
        await storage.SaveValuesAsync("toggle", JsonSerializer.SerializeToElement(new { enabled = false }), CancellationToken.None);

        // Act
        var actual = ((await catalog.GetSpecificationAsync("toggle", CancellationToken.None)).Fields.Single()).Editor;

        // Assert
        await Assert.That(actual).IsEqualTo("toggle");
        await Assert.That((await storage.GetValuesAsync("toggle", CancellationToken.None))!.Value.GetProperty("enabled").ValueKind).IsEqualTo(JsonValueKind.False);
    }

    private sealed class RejectingAdoSettings : IAdoSettingsService
    {
        public ValueTask<AdoSettings> GetSettingsAsync(CancellationToken cancellationToken) => ValueTask.FromResult(new AdoSettings());
        public ValueTask<AdoSettings> SaveSettingsAsync(Uri? organizationUrl, string commentWritingStyle, CancellationToken cancellationToken) =>
            ValueTask.FromException<AdoSettings>(new ConfigurationRequestException("This organization is unavailable for editing."));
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
