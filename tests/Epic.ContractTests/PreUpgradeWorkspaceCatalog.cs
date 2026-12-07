using Epic.Database.Migrations;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests;

/// <summary>
/// Answers Workspace catalog questions for a fixture that seeds another owner's data before an upgrade.
/// </summary>
/// <remarks>
/// The Workspace adapter reads the current schema only, so it cannot read a database that stops at an earlier
/// migration. Until every migration is applied, this catalog answers workspace and checkout questions from the
/// columns that every recorded schema has. From then on it is the adapter. Before the upgrade a checkout path is
/// returned as stored, because the adapter's path rule is not available here.
/// </remarks>
/// <param name="path">The database the fixture prepares.</param>
/// <param name="access">The operator's workspace limit, or null when the host may see every workspace.</param>
internal sealed class PreUpgradeWorkspaceCatalog(string path, WorkspaceAccess? access = null) : IWorkspaceCatalogQueryService
{
    private readonly SqliteWorkspaceCatalogQueryService _adapter = new(path, access);
    private bool _upgraded;

    /// <inheritdoc/>
    public WorkspaceAccess Access => _adapter.Access;

    /// <inheritdoc/>
    public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) =>
        IsUpgraded()
            ? _adapter.ListWorkspaces(organizationId, cancellationToken)
            : [.. StoredWorkspaces().Where(workspace => organizationId is null || workspace.OrganizationId == organizationId)];

    /// <inheritdoc/>
    public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) =>
        IsUpgraded()
            ? _adapter.FindWorkspace(workspaceId, cancellationToken)
            : StoredWorkspaces().SingleOrDefault(workspace => workspace.Id == workspaceId);

    /// <inheritdoc/>
    public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null,
        CancellationToken cancellationToken = default)
    {
        if (IsUpgraded())
        {
            return _adapter.ListRepositories(workspaceId, organizationId, cancellationToken);
        }

        if (!Access.Allows(workspaceId))
        {
            return [];
        }

        const string checkouts = """
            SELECT checkout.WorkspaceId, workspace.Name, checkout.RepositoryId, checkout.CheckoutName, repository.ShortName,
                   checkout.CheckoutPath, checkout.OrganizationId
            FROM WorkspaceRepositories AS checkout
            JOIN Workspaces AS workspace ON workspace.WorkspaceId = checkout.WorkspaceId
            JOIN Repositories AS repository ON repository.RepositoryId = checkout.RepositoryId
            ORDER BY checkout.CheckoutName, checkout.RepositoryId
            """;
        return [.. Read(checkouts, row => (
                Checkout: new RepositoryCheckout(Guid.Parse(row.GetString(0)), row.GetString(1), Guid.Parse(row.GetString(2)),
                    row.GetString(3), Text(row, 4), Text(row, 5)),
                Organization: Guid.Parse(row.GetString(6))))
            .Where(row => row.Checkout.WorkspaceId == workspaceId && (organizationId is null || row.Organization == organizationId))
            .Select(row => row.Checkout)];
    }

    /// <inheritdoc/>
    /// <remarks>Repositories and their remotes are read by the adapter, whose reads of them fit every recorded schema.</remarks>
    public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) =>
        _adapter.FindRepository(repositoryId, cancellationToken);

    /// <inheritdoc/>
    public RepositoryRegistration? FindAssignedRepository(RepositoryCheckout checkout, CancellationToken cancellationToken = default) =>
        _adapter.FindAssignedRepository(checkout, cancellationToken);

    // Identities are compared after parsing, because fixtures and the adapter do not write them in the same letter case.
    private IEnumerable<WorkspaceSummary> StoredWorkspaces() =>
        Read("SELECT WorkspaceId, OrganizationId, Code, Name FROM Workspaces ORDER BY Name, WorkspaceId",
                row => new WorkspaceSummary(Guid.Parse(row.GetString(0)), Guid.Parse(row.GetString(1)), row.GetString(2), row.GetString(3)))
            .Where(workspace => Access.Allows(workspace.Id));

    private List<T> Read<T>(string sql, Func<SqliteDataReader, T> map)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        using SqliteDataReader reader = command.ExecuteReader();
        List<T> rows = [];
        while (reader.Read())
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static string? Text(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : row.GetString(column);

    // A database stays upgraded once it is, so the answer is kept from then on.
    private bool IsUpgraded()
    {
        if (!_upgraded)
        {
            using EpicDbContext db = EpicDbContextFactory.Create(path, SqliteOpenMode.ReadOnly);
            _upgraded = db.Database.GetAppliedMigrations().LastOrDefault() == db.Database.GetMigrations().Last();
        }

        return _upgraded;
    }
}
