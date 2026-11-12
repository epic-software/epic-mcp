using Epic.Labs.Workspace.Domain;
using Microsoft.Data.Sqlite;

namespace Epic.Infra.Sql;

/// <summary>Identifies a workspace and its review destinations without exposing local paths.</summary>
public sealed record WorkspaceCatalogEntry(Guid Id, string Code, string Name, WorkspaceRepositoryEntry[] Repositories);

/// <summary>Identifies a registered repository independently of its provider.</summary>
public sealed record WorkspaceRepositoryEntry(Guid Id, string Name, string ShortKey);

/// <summary>Persists local registrations in the checkout catalog used by Workspace Review.</summary>
public sealed class WorkspaceRegistrationStore(string databasePath)
{
    /// <summary>Includes empty workspaces and the repository identities needed to register evidence.</summary>
    public WorkspaceCatalogEntry[] List(Guid organizationId)
    {
        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(databasePath, SqliteOpenMode.ReadOnly));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT w.WorkspaceId, w.Code, w.Name, c.RepositoryId, c.CheckoutName, COALESCE(r.ShortName, c.CheckoutName)
            FROM Workspaces w
            LEFT JOIN WorkspaceRepositories c ON c.WorkspaceId = w.WorkspaceId
            LEFT JOIN Repositories r ON r.RepositoryId = c.RepositoryId
            WHERE w.OrganizationId = $organization
            ORDER BY w.Name, w.WorkspaceId, c.CheckoutNameKey
            """;
        command.Parameters.AddWithValue("$organization", organizationId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<(Guid Id, string Code, string Name, WorkspaceRepositoryEntry? Repository)>();
        while (reader.Read())
            rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : new(reader.GetGuid(3), reader.GetString(4), reader.GetString(5))));
        return rows.GroupBy(row => (row.Id, row.Code, row.Name)).Select(group =>
            new WorkspaceCatalogEntry(group.Key.Id, group.Key.Code, group.Key.Name,
                group.Select(row => row.Repository).OfType<WorkspaceRepositoryEntry>().ToArray())).ToArray();
    }

    /// <summary>
    /// Resolves one registered checkout without exposing paths outside the installation and workspace.
    /// </summary>
    public string? CheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId)
    {
        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(databasePath, SqliteOpenMode.ReadOnly));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.CheckoutPath
            FROM WorkspaceRepositories c
            JOIN Workspaces w ON w.WorkspaceId = c.WorkspaceId AND w.OrganizationId = c.OrganizationId
            WHERE c.WorkspaceId = $workspace AND c.OrganizationId = $organization AND c.RepositoryId = $repository
            """;
        command.Parameters.AddWithValue("$workspace", workspaceId.ToString("D"));
        command.Parameters.AddWithValue("$organization", organizationId.ToString("D"));
        command.Parameters.AddWithValue("$repository", repositoryId.ToString("D"));
        return command.ExecuteScalar() as string;
    }

    /// <summary>Commits the aggregate and its checkouts together and recognizes an identical retry.</summary>
    public bool TryRegister(Workspace workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(databasePath));
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name)
            VALUES ($workspace, $organization, $code, $name)
            ON CONFLICT (WorkspaceId) DO NOTHING
            """;
        command.Parameters.AddWithValue("$workspace", workspace.Id.ToString("D"));
        command.Parameters.AddWithValue("$organization", workspace.OrganizationId.ToString("D"));
        command.Parameters.AddWithValue("$code", workspace.Code);
        command.Parameters.AddWithValue("$name", workspace.Name);
        if (command.ExecuteNonQuery() == 0)
        {
            command.CommandText = """
                SELECT a.CheckoutPath, a.CheckoutName, r.ShortName
                FROM Workspaces w
                LEFT JOIN WorkspaceRepositories a ON a.WorkspaceId = w.WorkspaceId
                LEFT JOIN Repositories r ON r.RepositoryId = a.RepositoryId
                WHERE w.WorkspaceId = $workspace AND w.OrganizationId = $organization AND w.Code = $code AND w.Name = $name
                """;
            using var reader = command.ExecuteReader();
            if (!reader.Read()) return false;
            var retained = new HashSet<(string? Path, string? Name, string? ShortName)>();
            do retained.Add((reader.IsDBNull(0) ? null : reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
            while (reader.Read());
            return checkouts.Count == 0 ? retained.SetEquals([(null, null, null)])
                : retained.SetEquals(workspace.Repositories.Select(checkout =>
                    ((string?)checkouts[checkout.RepositoryId].Path, (string?)checkout.CheckoutName, checkouts[checkout.RepositoryId].ShortName)));
        }

        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO Repositories (RepositoryId, OrganizationId, Origin, ShortName)
            VALUES ($repository, $organization, $origin, $shortName);
            INSERT INTO WorkspaceRepositories
                (RepositoryId, WorkspaceId, OrganizationId, CheckoutName, CheckoutNameKey, CheckoutPath)
            VALUES ($repository, $workspace, $organization, $checkoutName, $checkoutNameKey, $path);
            """;
        command.Parameters.AddWithValue("$workspace", workspace.Id.ToString("D"));
        command.Parameters.AddWithValue("$organization", workspace.OrganizationId.ToString("D"));
        command.Parameters.AddWithValue("$origin", RepositoryOrigin.Local.ToString());
        var repositoryId = command.Parameters.Add("$repository", SqliteType.Text);
        var checkoutName = command.Parameters.Add("$checkoutName", SqliteType.Text);
        var checkoutNameKey = command.Parameters.Add("$checkoutNameKey", SqliteType.Text);
        var path = command.Parameters.Add("$path", SqliteType.Text);
        var shortName = command.Parameters.Add("$shortName", SqliteType.Text);
        foreach (var checkout in workspace.Repositories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            repositoryId.Value = checkout.RepositoryId.ToString("D");
            checkoutName.Value = checkout.CheckoutName;
            checkoutNameKey.Value = checkout.CheckoutNameKey;
            path.Value = checkouts[checkout.RepositoryId].Path;
            shortName.Value = (object?)checkouts[checkout.RepositoryId].ShortName ?? DBNull.Value;
            command.ExecuteNonQuery();
        }

        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return true;
    }
}
