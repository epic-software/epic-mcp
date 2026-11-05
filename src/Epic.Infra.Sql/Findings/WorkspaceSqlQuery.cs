using Epic.Domain.Labs;
using Microsoft.Data.Sqlite;

namespace Epic.Infra.Sql.Findings;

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
        var options = EpicDatabase.ConnectionString(databasePath, SqliteOpenMode.ReadOnly);
        await using var connection = new SqliteConnection(options);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT w.WorkspaceId, w.code, w.name, a.RepositoryId, a.CheckoutName, r.origin, a.CheckoutPath
            FROM Workspaces w
            LEFT JOIN WorkspaceRepositories a ON a.WorkspaceId = w.WorkspaceId
            LEFT JOIN Repositories r ON r.RepositoryId = a.RepositoryId
            WHERE w.OrganizationId = $organization
            ORDER BY w.code, a.CheckoutNameKey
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
