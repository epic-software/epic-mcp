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
    /// Reads the rows of the record of requests on a connection of its own.
    /// </summary>
    /// <returns>Type, target, door, asker and fingerprint of every row, in the order of their IDs.</returns>
    public (string Type, string Target, string Door, string? Asker, string Fingerprint)[] Rows()
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(_directory.Path, "designer.db")};Pooling=False");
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
}
