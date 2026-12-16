using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.ContractTests.DesignerReading;
using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Addresses;
using Epic.Designer.Data.Sql;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Designer;
using Epic.Requests;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests.Requests;

/// <summary>
/// Composes the Designer module on a storage that registers only what <see cref="IDesignerStorageProvider"/> asks of a
/// storage without the provider ports, as a storage written from that interface does.
/// </summary>
public sealed class DesignerRequestStoreCompositionTests
{
    private static readonly Guid s_workspace = new("61000000-0000-0000-0000-000000000001");

    // The stores that only an installation with the provider ports registers.
    private static readonly Type[] s_providerStores =
    [
        typeof(IDesignerStore<IDesignerSourceReader, IDesignerSourceWriter>),
        typeof(IDesignerStore<IDesignerEvidenceReader, IDesignerEvidenceWriter>),
        typeof(IDesignerStore<IDesignerWorkItemReader, IDesignerWorkItemWriter>),
        typeof(IDesignerReadStore<IDesignerTraceReader>)
    ];

    /// <summary>
    /// A storage that registers the four stores of the models and not the store of typed requests stops the
    /// composition of the module with words that name what is missing, and does not wait for the first typed request
    /// to fail.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task ConfigureServices_OnAStorageWithoutTheRequestStore_StopsTheComposition()
    {
        // Arrange
        var module = new DesignerModule(new StoresOnly("designer.db", [.. s_providerStores, typeof(IDesignerRequestStore)]));
        var services = new ServiceCollection();

        // Act
        Action act = () => module.ConfigureServices(services);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>().WithMessage(
            "The Designer storage registers no IDesignerRequestStore, so designer_change cannot run a request. " +
            "Register it in IDesignerStorageProvider.ConfigureServices.", StringComparison.Ordinal);
    }

    /// <summary>
    /// A storage that registers the four stores of the models and the store of typed requests, and nothing of the
    /// provider ports, starts, and <c>designer_change</c> applies a request on it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Change_OnAStorageWithOnlyWhatTheInterfaceAsks_IsApplied(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string file = await DatabaseAsync(directory, cancellationToken);
        var module = new DesignerModule(new StoresOnly(file, s_providerStores));
        await using InMemoryMcpSession session = await InMemoryMcpSession.StartAsync(module, services =>
        {
            services.AddWorkspacePersistence(file, WorkspaceAccess.Only(s_workspace));
            services.AddSingleton<IHostedGitSourceReader, UnreachedGitSource>();
            module.ConfigureServices(services);
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
        }, cancellationToken);
        await module.InitializeAsync(session.Services, cancellationToken);
        var request = new JsonObject
        {
            ["type"] = SaveDomainRequest.TypeName,
            ["version"] = 1,
            ["requestId"] = "61000000-0000-0000-0000-000000000002",
            ["target"] = DesignerAddress.OfWorkspace(s_workspace),
            ["input"] = new JsonObject { ["name"] = "Shipping", ["purpose"] = "Sends paid orders to customers.", ["reviewStatus"] = "Draft" }
        };

        // Act
        CallToolResult result = await session.Client.CallToolAsync("designer_change",
            JsonSerializer.SerializeToElement(request).EnumerateObject().ToDictionary(member => member.Name, member => (object?)member.Value),
            cancellationToken: cancellationToken);

        // Assert
        JsonObject receipt = JsonNode.Parse(result.Content.OfType<TextContentBlock>().Single().Text)!.AsObject();
        await Assert.That((result.IsError is true, receipt["outcome"]!.GetValue<string>())).IsEqualTo((false, "applied"));
        await Assert.That(Rows(file)).IsEqualTo(1);
    }

    private static async Task<string> DatabaseAsync(TemporaryDirectory directory, CancellationToken cancellationToken)
    {
        string file = Path.Combine(directory.Path, "designer.db");
        await EpicDatabaseMigrator.ApplyAsync(file, cancellationToken);
        var registrations = new ServiceCollection();
        registrations.AddWorkspacePersistence(file, WorkspaceAccess.Only(s_workspace));
        await using ServiceProvider provider = registrations.BuildServiceProvider();
        var workspace = new WorkspaceModel(s_workspace, WorkspaceCatalogScope.OrganizationId, "stores-only", "Stores only");
        return provider.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .TryRegister(workspace, new Dictionary<Guid, (string Path, string? ShortName)>(), cancellationToken)
            ? file
            : throw new InvalidOperationException("The workspace of the test was not registered.");
    }

    private static long Rows(string file)
    {
        using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Requests";
        return (long)command.ExecuteScalar()!;
    }

    /// <summary>
    /// Keeps the Designer models in the SQLite database of a test as a storage without the provider ports, and
    /// registers what the SQLite storage registers, except the services it is told to leave out.
    /// </summary>
    /// <param name="file">The path of the database.</param>
    /// <param name="leftOut">The services that it does not register.</param>
    private sealed class StoresOnly(string file, Type[] leftOut) : IDesignerStorageProvider
    {
        public DesignerStoragePorts Ports => DesignerStoragePorts.None;

        public InstallationKind Kind => InstallationKind.Shared;

        public void ConfigureServices(IServiceCollection services)
        {
            var sqlite = new ServiceCollection();
            sqlite.AddDesignerPersistence(file);
            foreach (ServiceDescriptor descriptor in sqlite.Where(descriptor => !leftOut.Contains(descriptor.ServiceType)))
            {
                services.Add(descriptor);
            }
        }

        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
