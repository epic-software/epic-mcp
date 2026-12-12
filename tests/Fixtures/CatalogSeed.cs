using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;

namespace Epic.Testing;

/// <summary>
/// Registers a fixture workspace and repository in a prepared Epic database so Finding admission can succeed.
/// </summary>
/// <remarks>
/// Finding registration admits only repositories the Workspace catalog knows. Tests that register Findings
/// against a fresh database seed this repository first. The inserts are atomic and idempotent by identity,
/// so several host processes may seed the same database without losing a distinct checkout.
/// </remarks>
internal static class CatalogSeed
{
    /// <summary>
    /// The repository identity shared with <c>CompositionCases.ValidArguments</c> and <c>FixtureIds.Repository</c>.
    /// </summary>
    internal static readonly Guid Repository = new("10000000-0000-0000-0000-000000000001");

    /// <summary>
    /// The workspace that holds every seeded fixture repository.
    /// </summary>
    internal static readonly Guid Workspace = new("10000000-0000-0000-0000-000000000010");

    /// <summary>
    /// Inserts the fixture workspace, repository and checkout when absent in the prepared database.
    /// Uses the shared fixture <see cref="Repository"/> when no repository identity is supplied.
    /// </summary>
    /// <exception cref="SqliteException">An unexpected constraint prevents seeding the complete fixture.</exception>
    internal static async Task EnsureRepositoryAsync(string databasePath, Guid? repository = null, bool hasOwnership = true,
        Guid? workspace = null, Guid? organizationId = null, CancellationToken cancellationToken = default)
    {
        var organization = (organizationId ?? WorkspaceCatalogScope.OrganizationId).ToString("D");
        var repositoryId = (repository ?? Repository).ToString("D");
        var suffix = repositoryId[^4..];
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        string ownerColumn = hasOwnership ? ", OwnerWorkspaceId" : "";
        string ownerValue = hasOwnership ? ", $workspace" : "";
        command.CommandText = $"""
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name)
                VALUES ($workspace, $organization, 'fixture-workspace', 'Fixture workspace')
                ON CONFLICT(WorkspaceId) DO NOTHING;
            INSERT INTO Repositories (RepositoryId, OrganizationId, Origin, ShortName{ownerColumn})
                VALUES ($repository, $organization, 'Local', $shortName{ownerValue})
                ON CONFLICT(RepositoryId) DO NOTHING;
            INSERT INTO WorkspaceRepositories (RepositoryId, WorkspaceId, OrganizationId, CheckoutName, CheckoutNameKey, CheckoutPath)
                VALUES ($repository, $workspace, $organization, $checkout, $checkoutKey, NULL)
                ON CONFLICT(RepositoryId) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$workspace", (workspace ?? Workspace).ToString("D"));
        command.Parameters.AddWithValue("$organization", organization);
        command.Parameters.AddWithValue("$repository", repositoryId);
        command.Parameters.AddWithValue("$shortName", "fixture-" + suffix);
        command.Parameters.AddWithValue("$checkout", "Fixture " + repositoryId);
        command.Parameters.AddWithValue("$checkoutKey", "FIXTURE " + repositoryId.ToUpperInvariant());
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
