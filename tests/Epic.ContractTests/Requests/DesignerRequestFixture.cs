using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Sql;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests.Requests;

/// <summary>
/// A database from the production migrator with one workspace, and the Designer storage and definitions service that
/// the composition registers on it.
/// </summary>
/// <remarks>
/// The catalog of workspaces is the one of the composition, behind a test double that can stop serving the workspace,
/// as a narrower limit of the operator does, and that tells when the next service call asks for a workspace.
/// </remarks>
internal sealed class DesignerRequestFixture : IAsyncDisposable
{
    /// <summary>
    /// The workspace of every request.
    /// </summary>
    public static readonly Guid Workspace = new("60000000-0000-0000-0000-000000000001");

    private static readonly DateTimeOffset s_now = new(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);

    private readonly TemporaryDirectory _directory;
    private readonly ServiceProvider _services;

    private DesignerRequestFixture(TemporaryDirectory directory, ServiceProvider services)
    {
        _directory = directory;
        _services = services;
    }

    /// <summary>
    /// Gets the store of typed requests, as it is registered.
    /// </summary>
    public IDesignerRequestStore Requests => _services.GetRequiredService<IDesignerRequestStore>();

    /// <summary>
    /// Gets the definitions service, as it is registered.
    /// </summary>
    public IDesignerDefinitions Definitions => _services.GetRequiredService<IDesignerDefinitions>();

    /// <summary>
    /// Gets the store of the definitions, as it is registered, for a test that calls it as a service does.
    /// </summary>
    public IDesignerStore<IDesignerDefinitionReader, IDesignerDefinitionWriter> DefinitionStore =>
        _services.GetRequiredService<IDesignerStore<IDesignerDefinitionReader, IDesignerDefinitionWriter>>();

    private ServedCatalog Catalog => (ServedCatalog)_services.GetRequiredService<IWorkspaceCatalogQueryService>();

    private string Database => Path.Combine(_directory.Path, "designer.db");

    /// <summary>
    /// Creates the database, the composition and the workspace.
    /// </summary>
    /// <param name="cancellationToken">Ends the setup.</param>
    /// <returns>The fixture.</returns>
    public static async Task<DesignerRequestFixture> CreateAsync(CancellationToken cancellationToken)
    {
        var directory = new TemporaryDirectory();
        ServiceProvider? provider = null;
        try
        {
            string file = Path.Combine(directory.Path, "designer.db");
            await EpicDatabaseMigrator.ApplyAsync(file, cancellationToken);
            var services = new ServiceCollection();
            services.AddWorkspacePersistence(file, WorkspaceAccess.Only(Workspace));
            services.AddSingleton<IWorkspaceCatalogQueryService>(registered =>
                new ServedCatalog(registered.GetRequiredService<SqliteWorkspaceCatalogQueryService>()));
            services.AddSingleton<TimeProvider>(new FixedClock());
            services.AddDesignerPersistence(file);
            services.AddSingleton<IDesignerDefinitions, DesignerDefinitions>();
            provider = services.BuildServiceProvider();
            var workspace = new WorkspaceModel(Workspace, WorkspaceCatalogScope.OrganizationId, "requests", "Requests");
            if (!provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
                new Dictionary<Guid, (string Path, string? ShortName)>(), cancellationToken))
            {
                throw new InvalidOperationException("The workspace of the fixture was not registered.");
            }

            return new(directory, provider);
        }
        catch
        {
            if (provider is not null)
            {
                await provider.DisposeAsync();
            }

            directory.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Stops serving the workspace, as an installation does whose operator narrowed the limit of workspaces.
    /// </summary>
    public void StopServing() => Catalog.Served = false;

    /// <summary>
    /// Tells when the next call asks the catalog for a workspace, after the catalog answered it.
    /// </summary>
    /// <returns>Completes when the next lookup was answered.</returns>
    public Task NextLookupAsync() => Catalog.NextLookup();

    /// <summary>
    /// Writes a kept receipt into every row of the record of requests that the record cannot read.
    /// </summary>
    public void DamageReceipts()
    {
        using var connection = new SqliteConnection($"Data Source={Database};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "UPDATE Requests SET ReceiptJson = '[]'";
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Reads the rows of the record of requests on a connection of its own.
    /// </summary>
    /// <returns>Type, target, door, asker and fingerprint of every row, in the order of their IDs.</returns>
    public (string Type, string Target, string Door, string? Asker, string Fingerprint)[] Rows()
    {
        using var connection = new SqliteConnection($"Data Source={Database};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Type, Target, Door, Asker, Fingerprint FROM Requests ORDER BY RequestId";
        using SqliteDataReader reader = command.ExecuteReader();
        var rows = new List<(string, string, string, string?, string)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetString(4)));
        }

        return [.. rows];
    }

    /// <summary>
    /// Reads the receipt that the record keeps of each request, as it is stored.
    /// </summary>
    /// <returns>Request ID, workspace and the stored receipt of every row, in the order of their IDs.</returns>
    public (string RequestId, string Workspace, string Receipt)[] Receipts()
    {
        using var connection = new SqliteConnection($"Data Source={Database};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT RequestId, WorkspaceId, ReceiptJson FROM Requests ORDER BY RequestId";
        using SqliteDataReader reader = command.ExecuteReader();
        var rows = new List<(string, string, string)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }

        return [.. rows];
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _directory.Dispose();
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => s_now;
    }

    /// <summary>
    /// The catalog of the composition, which can stop serving every workspace and tells when it was asked for one.
    /// </summary>
    /// <param name="inner">The catalog of the composition.</param>
    private sealed class ServedCatalog(IWorkspaceCatalogQueryService inner) : IWorkspaceCatalogQueryService
    {
        private TaskCompletionSource? _lookup;

        public bool Served { get; set; } = true;

        public WorkspaceAccess Access => inner.Access;

        public Task NextLookup()
        {
            var lookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _lookup, lookup);
            return lookup.Task;
        }

        public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) =>
            Served ? inner.ListWorkspaces(organizationId, cancellationToken) : [];

        public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            WorkspaceSummary? found = Served ? inner.FindWorkspace(workspaceId, cancellationToken) : null;
            Interlocked.Exchange(ref _lookup, null)?.SetResult();
            return found;
        }

        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null,
            CancellationToken cancellationToken = default) => inner.ListRepositories(workspaceId, organizationId, cancellationToken);

        public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) =>
            inner.FindRepository(repositoryId, cancellationToken);
    }
}
