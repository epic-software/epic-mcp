using Epic.Database.Migrations;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Runs the same checkout port contract against the deployed SQLite schema.
/// </summary>
[InheritsTests]
public sealed class SqliteWorkspaceCheckoutPortTests : WorkspaceCheckoutStoreContract, IAsyncDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly List<ServiceProvider> _providers = [];
    private string Database => Path.Combine(_directory.Path, "epic.db");

    internal override async Task PrepareAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        db.InsertWorkspace(Workspace.ToString("D"), organization, "visible", "Visible");
        db.InsertWorkspace(OtherWorkspace.ToString("D"), organization, "hidden", "Hidden");
    }

    internal override IWorkspaceCheckoutStore Open(WorkspaceAccess access)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(Database, access);
        ServiceProvider provider = services.BuildServiceProvider();
        _providers.Add(provider);
        return provider.GetRequiredService<IWorkspaceCheckoutStore>();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            foreach (ServiceProvider provider in _providers)
            {
                await provider.DisposeAsync();
            }
        }
        finally
        {
            _directory.Dispose();
        }
    }
}
