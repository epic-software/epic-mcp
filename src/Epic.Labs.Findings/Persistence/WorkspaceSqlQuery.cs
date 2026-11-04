using Epic.Domain.Labs;
using Microsoft.Data.Sqlite;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Reads workspace membership from the shared Epic database.
/// </summary>
public static class WorkspaceSqlQuery
{
    /// <summary>
    /// Returns workspace and checkout details for one Epic organization.
    /// </summary>
    public static async Task<IReadOnlyList<WorkspaceCheckout>> ListAsync(string databasePath, Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var options = new SqliteConnectionStringBuilder(FindingsDatabase.ConnectionString(FindingsDatabase.ResolvePath(databasePath)))
        {
            Mode = SqliteOpenMode.ReadOnly
        };
        await using var connection = new SqliteConnection(options.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT w.id, w.code, w.name, a.repository_id, a.checkout_name, r.origin, a.checkout_path
            FROM epic_workspaces w
            LEFT JOIN epic_workspace_repositories a ON a.workspace_id = w.id
            LEFT JOIN epic_repositories r ON r.id = a.repository_id
            WHERE w.organization_id = $organization
            ORDER BY w.code, a.checkout_name_key
            """;
        command.Parameters.AddWithValue("$organization", organizationId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new List<WorkspaceCheckout>();
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetGuid(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : Enum.Parse<RepositoryOrigin>(reader.GetString(5)),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return result;
    }
}

/// <summary>
/// Lists a checkout and its workspace, with an empty checkout for a workspace with no members.
/// </summary>
public sealed record WorkspaceCheckout(Guid WorkspaceId, string Code, string Name, Guid? RepositoryId,
    string? CheckoutName, RepositoryOrigin? Origin, string? CheckoutPath = null);
