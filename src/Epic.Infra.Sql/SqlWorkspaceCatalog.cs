using Epic.Providers.Contracts.Repositories;
using System.Text.Json;
using Epic.Labs.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Infra.Sql;

/// <summary>
/// Keeps catalog SQL in one adapter and borrows write transactions without weakening membership checks.
/// </summary>
public sealed class SqlWorkspaceCatalog : IWorkspaceCatalog
{
    private readonly string? databasePath;
    private readonly SqliteConnection? connection;
    private readonly SqliteTransaction? transaction;

    /// <summary>
    /// Gives standalone consumers short-lived read-only catalog connections.
    /// </summary>
    public SqlWorkspaceCatalog(string databasePath) => this.databasePath = databasePath;

    /// <summary>
    /// Keeps catalog reads in the caller's snapshot without owning its connection or transaction.
    /// </summary>
    public SqlWorkspaceCatalog(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        this.connection = connection;
        this.transaction = transaction;
    }

    /// <summary>
    /// Preserves EF admission transactions while returning only the published catalog port.
    /// </summary>
    internal static IWorkspaceCatalog InContext(EpicDbContext db)
    {
        db.Database.OpenConnection();
        return new SqlWorkspaceCatalog((SqliteConnection)db.Database.GetDbConnection(),
            (SqliteTransaction?)db.Database.CurrentTransaction?.GetDbTransaction());
    }

    /// <inheritdoc/>
    public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) =>
        Execute((db, snapshot) => Read(db, snapshot, """
            SELECT WorkspaceId, OrganizationId, Code, Name FROM Workspaces
            WHERE $organization IS NULL OR OrganizationId = $organization
            ORDER BY Name, WorkspaceId
            """, Workspace, cancellationToken, ("$organization", Text(organizationId))), cancellationToken);

    /// <inheritdoc/>
    public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) =>
        Execute((db, snapshot) => Read(db, snapshot, """
            SELECT WorkspaceId, OrganizationId, Code, Name FROM Workspaces
            WHERE WorkspaceId = $workspace COLLATE NOCASE
            """, Workspace, cancellationToken, ("$workspace", workspaceId.ToString("D"))).SingleOrDefault(), cancellationToken);

    /// <inheritdoc/>
    public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null,
        CancellationToken cancellationToken = default) => Execute((db, snapshot) => Read(db, snapshot, """
            SELECT w.WorkspaceId, w.Name, c.RepositoryId, c.CheckoutName, r.ShortName, c.CheckoutPath
            FROM WorkspaceRepositories c
            JOIN Workspaces w ON w.WorkspaceId = c.WorkspaceId AND w.OrganizationId = c.OrganizationId
            JOIN Repositories r ON r.RepositoryId = c.RepositoryId AND r.OrganizationId = c.OrganizationId
            WHERE w.WorkspaceId = $workspace COLLATE NOCASE
              AND ($organization IS NULL OR w.OrganizationId = $organization)
            ORDER BY c.CheckoutName, c.RepositoryId
            """, row => new RepositoryCheckout(row.GetGuid(0), row.GetString(1), row.GetGuid(2), row.GetString(3),
                row.IsDBNull(4) ? null : row.GetString(4), row.IsDBNull(5) ? null : row.GetString(5)), cancellationToken,
            ("$workspace", workspaceId.ToString("D")), ("$organization", Text(organizationId))), cancellationToken);

    /// <inheritdoc/>
    public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) => Execute((db, snapshot) =>
    {
        var id = repositoryId.ToString("D");
        if (Read(db, snapshot, "SELECT RepositoryId FROM Repositories WHERE RepositoryId = $repository COLLATE NOCASE",
            row => row.GetGuid(0), cancellationToken, ("$repository", id)).Count == 0) return null;
        var remotes = Read(db, snapshot, """
            SELECT ConnectionId, RepositoryLocator, ProviderIdentity FROM RepositoryRemotes
            WHERE RepositoryId = $repository AND ConnectionId IS NOT NULL ORDER BY Ordinal
            """, row => new HostedRepository(row.GetGuid(0), row.GetString(1),
                row.IsDBNull(2) ? null : ProviderIdentity(row.GetString(2))), cancellationToken, ("$repository", id));
        return new RepositoryRegistration(repositoryId, remotes.AsReadOnly());
    }, cancellationToken);

    private T Execute<T>(Func<SqliteConnection, SqliteTransaction?, T> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (connection is not null) return read(connection, transaction);
        using var db = new SqliteConnection(EpicDatabase.ConnectionString(databasePath!, SqliteOpenMode.ReadOnly));
        db.Open();
        using var snapshot = db.BeginTransaction(deferred: true);
        var result = read(db, snapshot);
        snapshot.Commit();
        return result;
    }

    private static WorkspaceSummary Workspace(SqliteDataReader row) => new(row.GetGuid(0), row.GetGuid(1), row.GetString(2), row.GetString(3));
    private static object Text(Guid? id) => id is { } value ? value.ToString("D") : DBNull.Value;

    private static ProviderRepositoryDto ProviderIdentity(string json)
    {
        var identity = JsonSerializer.Deserialize<Epic.Labs.Workspace.Domain.RepositoryIdentity>(json)
            ?? throw new InvalidDataException("Stored provider repository identity is missing.");
        return new(identity.Provider, identity.Organization, identity.NativeRepositoryId);
    }

    private static List<T> Read<T>(SqliteConnection db, SqliteTransaction? snapshot, string sql,
        Func<SqliteDataReader, T> map, CancellationToken token, params (string Name, object Value)[] parameters)
    {
        token.ThrowIfCancellationRequested();
        using var command = db.CreateCommand();
        command.Transaction = snapshot;
        command.CommandText = sql;
        foreach (var parameter in parameters) command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        using var cancellation = token.Register(command.Cancel);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) { token.ThrowIfCancellationRequested(); rows.Add(map(reader)); }
        token.ThrowIfCancellationRequested();
        return rows;
    }
}
